// Zone lobby: the server list and the introduction (signalling) service for Anomaly co-op.
//
// Every running game keeps one WebSocket open to /ws?id=<player id>. Through it:
//   - a host announces its session, which then appears in GET /servers;
//   - two games exchange the small "signal" messages that let them punch a direct
//     connection through their routers (GameNetworkingSockets ICE). Game traffic
//     itself never passes through here.
//
// One Durable Object holds every socket: a friends-scale lobby, not a global service.

import { DurableObject } from "cloudflare:workers";

export interface Env {
  LOBBY: DurableObjectNamespace<Lobby>;
}

const MAX_MESSAGE = 16 * 1024;     // signals are a few hundred bytes; bound abuse
const ID_RE = /^[0-9]{1,20}$/;     // the game's u64 player id, as decimal

interface HostInfo {
  name: string;
  map: string;
  players: number;
  max: number;
  build: string;
}

interface Attachment {
  id: string;
  since: number;
  host?: HostInfo;
  hostSince?: number;
}

function clean(s: unknown, max: number): string {
  return String(s ?? "").replace(/[^\p{L}\p{N} _\-'.()\[\]#:]/gu, "").slice(0, max).trim();
}

function int(n: unknown, lo: number, hi: number): number {
  const v = Math.floor(Number(n));
  return Number.isFinite(v) ? Math.min(hi, Math.max(lo, v)) : lo;
}

export class Lobby extends DurableObject<Env> {
  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    // Keep-alive pings are answered without waking the object.
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair('{"t":"ping"}', '{"t":"pong"}'));
  }

  async fetch(request: Request): Promise<Response> {
    const url = new URL(request.url);
    if (url.pathname === "/servers") return Response.json(this.servers(url.searchParams.get("build")));

    const id = url.searchParams.get("id") ?? "";
    if (!ID_RE.test(id)) return new Response("bad id", { status: 400 });

    // One socket per player id: a reconnect replaces the stale one.
    for (const old of this.ctx.getWebSockets(id)) {
      try { old.close(4000, "replaced"); } catch { /* already closing */ }
    }

    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server, [id]);
    server.serializeAttachment({ id, since: Date.now() } satisfies Attachment);
    return new Response(null, { status: 101, webSocket: client });
  }

  servers(build: string | null) {
    const list = [];
    for (const ws of this.ctx.getWebSockets()) {
      if (ws.readyState !== WebSocket.OPEN) continue;
      const a = ws.deserializeAttachment() as Attachment | null;
      if (!a?.host) continue;
      if (build && a.host.build !== build) continue;
      list.push({ id: a.id, ...a.host, since: a.hostSince });
    }
    list.sort((x, y) => (y.players - x.players) || x.name.localeCompare(y.name));
    return list;
  }

  async webSocketMessage(ws: WebSocket, raw: string | ArrayBuffer): Promise<void> {
    if (typeof raw !== "string" || raw.length > MAX_MESSAGE) return;
    let msg: any;
    try { msg = JSON.parse(raw); } catch { return; }
    const me = ws.deserializeAttachment() as Attachment;

    switch (msg?.t) {
      case "signal": {
        // Forward an introduction message to one other player, tagged with the sender.
        const to = String(msg.to ?? "");
        if (!ID_RE.test(to) || typeof msg.d !== "string") return;
        const out = JSON.stringify({ t: "signal", from: me.id, d: msg.d });
        for (const peer of this.ctx.getWebSockets(to)) {
          try { peer.send(out); } catch { /* peer went away */ }
        }
        return;
      }
      case "host": {
        const host: HostInfo = {
          name: clean(msg.name, 40) || "Unnamed Zone",
          map: clean(msg.map, 40),
          players: int(msg.players, 1, 64),
          max: int(msg.max, 1, 64),
          build: clean(msg.build, 40),
        };
        ws.serializeAttachment({ ...me, host, hostSince: me.hostSince ?? Date.now() } satisfies Attachment);
        return;
      }
      case "unhost": {
        ws.serializeAttachment({ id: me.id, since: me.since } satisfies Attachment);
        return;
      }
    }
  }

  async webSocketClose(ws: WebSocket, code: number, reason: string): Promise<void> {
    if (code >= 1000 && code < 5000 && ![1004, 1005, 1006, 1015].includes(code)) ws.close(code, reason);
    else ws.close();
  }

  async webSocketError(ws: WebSocket): Promise<void> {
    try { ws.close(1011, "error"); } catch { /* gone */ }
  }
}

export default {
  async fetch(request: Request, env: Env): Promise<Response> {
    const url = new URL(request.url);
    const lobby = env.LOBBY.getByName("main");

    if (url.pathname === "/servers" && request.method === "GET") {
      const res = await lobby.fetch(request);
      const headers = new Headers(res.headers);
      headers.set("Access-Control-Allow-Origin", "*");
      headers.set("Cache-Control", "no-store");
      return new Response(res.body, { status: res.status, headers });
    }
    if (url.pathname === "/ws") {
      if (request.headers.get("Upgrade") !== "websocket") return new Response("Expected Upgrade: websocket", { status: 426 });
      return lobby.fetch(request);
    }
    if (url.pathname === "/") return new Response("Zone co-op lobby. GET /servers for the session list.\n");
    return new Response("not found", { status: 404 });
  },
};
