// Fireside lobby: the server list and the introduction (signalling) service for Anomaly co-op.
//
// Every running game keeps one WebSocket open to /ws?id=<player id>. Through it:
//   - a host announces its session, which then appears in GET /servers;
//   - two games exchange the small "signal" messages that let them punch a direct
//     connection through their routers (GameNetworkingSockets ICE). Game traffic
//     itself never passes through here;
//   - each game gets short-lived credentials for Cloudflare's TURN relay, which ICE
//     falls back to when no direct path exists (strict NAT, UDP-blocking networks).
//     Needs the TURN_KEY_ID / TURN_KEY_SECRET secrets; without them games still
//     connect directly where they can.
//
// One Durable Object holds every socket: a friends-scale lobby, not a global service.

import { DurableObject } from "cloudflare:workers";

export interface Env {
  LOBBY: DurableObjectNamespace<Lobby>;
  TURN_KEY_ID?: string;
  TURN_KEY_SECRET?: string;
  CF_ACCOUNT_ID?: string;
  CF_ANALYTICS_TOKEN?: string;   // Account Analytics read: the relay spending cap
  TURN_CAP_GB?: string;
}

// The relay spending cap is checked at most this often (analytics lag ~30 s).
const USAGE_CHECK_MS = 10 * 60 * 1000;

// This month's (UTC) relay egress for the whole account: what Cloudflare bills, and what
// the 1,000 GB free allowance counts.
async function relayEgressThisMonth(accountId: string, token: string): Promise<number> {
  const now = new Date();
  const from = `${now.getUTCFullYear()}-${String(now.getUTCMonth() + 1).padStart(2, "0")}-01`;
  const to = now.toISOString().slice(0, 10);
  if (!/^[0-9a-f]{32}$/.test(accountId)) throw new Error("bad CF_ACCOUNT_ID");
  // Values inlined (all three are checked formats), so no schema type names are needed.
  const query = `{ viewer { accounts(filter: { accountTag: "${accountId}" }) {
      callsTurnUsageAdaptiveGroups(limit: 1, filter: { date_geq: "${from}", date_leq: "${to}" }) { sum { egressBytes } }
    } } }`;
  const res = await fetch("https://api.cloudflare.com/client/v4/graphql", {
    method: "POST",
    headers: { Authorization: `Bearer ${token.trim()}`, "Content-Type": "application/json" },
    body: JSON.stringify({ query }),
  });
  const body = await res.json() as any;
  if (!res.ok || body.errors?.length) throw new Error(`analytics ${res.status}: ${JSON.stringify(body.errors ?? body)}`);
  const rows = body.data?.viewer?.accounts?.[0]?.callsTurnUsageAdaptiveGroups ?? [];
  return rows.reduce((n: number, r: any) => n + Number(r.sum?.egressBytes ?? 0), 0);
}

// Credentials live 48 h (Cloudflare's maximum), and Cloudflare drops a relayed connection
// soon after the set it started with expires; a running connection cannot switch to a new
// set. So sets are kept fresh: one fetched set is shared for 10 minutes only (a burst of
// connects still costs one API call), and games renew theirs every 6 h. A relayed
// session therefore lasts at least ~42 h.
const TURN_TTL_S = 48 * 3600;
const TURN_SHARE_MS = 10 * 60 * 1000;
// Relay transports in the order ICE should try them: UDP first, then TCP and TLS on
// web ports for networks that block UDP.
const TURN_URLS = [
  "turn:turn.cloudflare.com:3478?transport=udp",
  "turn:turn.cloudflare.com:443?transport=udp",
  "turn:turn.cloudflare.com:80?transport=tcp",
  "turns:turn.cloudflare.com:443?transport=tcp",
];

const MAX_MESSAGE = 16 * 1024;     // signals are a few hundred bytes; bound abuse
const MAX_SIGNAL = 4096;           // one ICE signal's base64
const MAX_LISTED = 100;            // /servers entries
const SOCKETS_PER_IP = 8;          // a household or a test PC runs a few games, not dozens
const HOSTS_PER_IP = 3;
const TURN_EVERY_MS = 60 * 1000;   // a game asks again every few minutes at most
// Token bucket per socket: a burst of ICE signals, then a few messages a second.
const BURST = 40, PER_SEC = 10;

// The game's player id: SteamID64 shape 0x01100001_xxxxxxxx (see xrr_lobby.cpp self_id),
// in canonical decimal, so "0076…" cannot pose as "76…".
const ID_LO = 0x0110000100000001n, ID_HI = 0x01100001ffffffffn;
function validId(s: string): boolean {
  if (!/^[1-9][0-9]{16,19}$/.test(s)) return false;
  const v = BigInt(s);
  return v >= ID_LO && v <= ID_HI;
}

interface HostInfo {
  name: string;
  map: string;
  players: number;
  max: number;
  build: string;
}

interface Attachment {
  id: string;
  ip: string;
  keyHash?: string;   // sha256 of the game's per-run key: only that game may take the id over
  since: number;
  host?: HostInfo;
  hostSince?: number;
}

async function sha256(s: string): Promise<string> {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));
  return [...new Uint8Array(d)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

function clean(s: unknown, max: number): string {
  return String(s ?? "").replace(/[^\p{L}\p{N} _\-'.()\[\]#:]/gu, "").slice(0, max).trim();
}

function int(n: unknown, lo: number, hi: number): number {
  const v = Math.floor(Number(n));
  return Number.isFinite(v) ? Math.min(hi, Math.max(lo, v)) : lo;
}

export class Lobby extends DurableObject<Env> {
  turnCache?: { msg: string; until: number };
  turnPending?: Promise<string | null>;
  // In memory only: reset when the object hibernates, which is fine for flood control.
  buckets = new WeakMap<WebSocket, { tokens: number; at: number; turnAt: number }>();

  // {"t":"turn","servers":"a,b","user":"u","pass":"p"}: flat strings, so the game's
  // minimal JSON reader can take them as they are.
  async turnMessage(): Promise<string | null> {
    if (!this.env.TURN_KEY_ID || !this.env.TURN_KEY_SECRET) return null;
    if (!(await this.relayAllowed())) { this.turnCache = undefined; return null; }
    if (this.turnCache && this.turnCache.until > Date.now()) return this.turnCache.msg;
    // Simultaneous connects share one Cloudflare call.
    this.turnPending ??= this.fetchTurn().finally(() => { this.turnPending = undefined; });
    return this.turnPending;
  }

  usage?: { at: number; gb: number; over: boolean };

  // The spending cap. Passes already handed out stay valid (up to 48 h), so the cap sits
  // below the 1,000 GB free allowance. If the usage check itself fails (no or expired
  // token), the relay stays on: the cap is a safeguard, not a switch.
  async relayAllowed(): Promise<boolean> {
    const token = this.env.CF_ANALYTICS_TOKEN, account = this.env.CF_ACCOUNT_ID;
    if (!token || !account) return true;
    if (this.usage && Date.now() - this.usage.at < USAGE_CHECK_MS) return !this.usage.over;
    const cap = Number(this.env.TURN_CAP_GB ?? "800");
    try {
      const gb = await relayEgressThisMonth(account, token) / 1e9;
      this.usage = { at: Date.now(), gb, over: Number.isFinite(cap) && gb >= cap };
    } catch (e) {
      console.error("relay usage check", String(e));
      this.usage = { at: Date.now(), gb: NaN, over: false };
    }
    return !this.usage.over;
  }

  async fetchTurn(): Promise<string | null> {
    // Trimmed: a secret piped in from Windows PowerShell (rotate-turn-key.ps1) ends in CRLF.
    const keyId = this.env.TURN_KEY_ID!.trim(), keySecret = this.env.TURN_KEY_SECRET!.trim();
    const res = await fetch(
      `https://rtc.live.cloudflare.com/v1/turn/keys/${keyId}/credentials/generate-ice-servers`,
      {
        method: "POST",
        headers: { Authorization: `Bearer ${keySecret}`, "Content-Type": "application/json" },
        body: JSON.stringify({ ttl: TURN_TTL_S }),
      });
    if (!res.ok) { console.error("turn credentials", res.status, await res.text()); return null; }
    const data = await res.json() as { iceServers: { urls: string[]; username?: string; credential?: string }[] };
    const turn = data.iceServers.find((s) => s.username && s.credential);
    if (!turn) return null;
    const user = turn.username!, pass = turn.credential!;
    const msg = JSON.stringify({ t: "turn", servers: TURN_URLS.join(","),
      user: TURN_URLS.map(() => user).join(","), pass: TURN_URLS.map(() => pass).join(",") });
    this.turnCache = { msg, until: Date.now() + TURN_SHARE_MS };
    return msg;
  }

  async sendTurn(ws: WebSocket): Promise<void> {
    try {
      const msg = await this.turnMessage();
      if (msg) ws.send(msg);
    } catch (e) { console.error("turn", String(e)); }
  }

  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    // Keep-alive pings are answered without waking the object.
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair('{"t":"ping"}', '{"t":"pong"}'));
  }

  async fetch(request: Request): Promise<Response> {
    const url = new URL(request.url);
    if (url.pathname === "/servers") return Response.json(this.servers(url.searchParams.get("build")));
    if (url.pathname === "/relay") {
      // on = relay passes handed out, usage checked; capped = over TURN_CAP_GB this month;
      // unchecked = no usage token, or the check failed (relay stays on).
      const allowed = await this.relayAllowed();
      const checked = !!this.usage && Number.isFinite(this.usage.gb);
      return Response.json({ relay: !allowed ? "capped" : checked ? "on" : "unchecked" });
    }

    const id = url.searchParams.get("id") ?? "";
    if (!validId(id)) return new Response("bad id", { status: 400 });
    const key = url.searchParams.get("key") ?? "";
    if (key && !/^[0-9a-f]{32}$/.test(key)) return new Response("bad key", { status: 400 });
    const keyHash = key ? await sha256(key) : undefined;
    const ip = request.headers.get("CF-Connecting-IP") ?? "unknown";

    // One socket per player id. A reconnect of the same game (same key) replaces its stale
    // socket; anyone else asking for an id that is live is refused, so a listed host's
    // public id cannot be taken over. (0.3.0 games send no key and can still be replaced.)
    const live = this.ctx.getWebSockets(id).filter((ws) => ws.readyState === WebSocket.OPEN);
    for (const old of live) {
      const a = old.deserializeAttachment() as Attachment | null;
      if (a?.keyHash && a.keyHash !== keyHash) return new Response("id in use", { status: 409 });
    }
    const fromIp = this.ctx.getWebSockets(`ip:${ip}`)
      .filter((ws) => ws.readyState === WebSocket.OPEN && !live.includes(ws));
    if (fromIp.length >= SOCKETS_PER_IP) return new Response("too many connections", { status: 429 });

    for (const old of live) {
      try { old.close(4000, "replaced"); } catch { /* already closing */ }
    }

    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server, [id, `ip:${ip}`]);
    server.serializeAttachment({ id, ip, keyHash, since: Date.now() } satisfies Attachment);
    this.buckets.set(server, { tokens: BURST, at: Date.now(), turnAt: Date.now() });
    this.ctx.waitUntil(this.sendTurn(server));
    return new Response(null, { status: 101, webSocket: client });
  }

  servers(build: string | null) {
    const list = [];
    for (const ws of this.ctx.getWebSockets()) {
      if (ws.readyState !== WebSocket.OPEN) continue;
      const a = ws.deserializeAttachment() as Attachment | null;
      if (!a?.host) continue;
      if (build !== null && a.host.build !== build) continue;
      list.push({ id: a.id, ...a.host, since: a.hostSince });
    }
    list.sort((x, y) => (y.players - x.players) || x.name.localeCompare(y.name));
    return list.slice(0, MAX_LISTED);
  }

  // False when the socket is sending faster than any game does; it is then closed.
  allow(ws: WebSocket): boolean {
    const now = Date.now();
    let b = this.buckets.get(ws);
    if (!b) { b = { tokens: BURST, at: now, turnAt: 0 }; this.buckets.set(ws, b); }
    b.tokens = Math.min(BURST, b.tokens + (now - b.at) / 1000 * PER_SEC);
    b.at = now;
    if (b.tokens < 1) return false;
    b.tokens -= 1;
    return true;
  }

  async webSocketMessage(ws: WebSocket, raw: string | ArrayBuffer): Promise<void> {
    if (!this.allow(ws)) {
      try { ws.close(1008, "too many messages"); } catch { /* gone */ }
      return;
    }
    if (typeof raw !== "string" || raw.length > MAX_MESSAGE) return;
    let msg: any;
    try { msg = JSON.parse(raw); } catch { return; }
    const me = ws.deserializeAttachment() as Attachment;

    switch (msg?.t) {
      case "signal": {
        // Forward an introduction message to one other player, tagged with the sender.
        const to = String(msg.to ?? "");
        if (!validId(to) || typeof msg.d !== "string" || msg.d.length > MAX_SIGNAL) return;
        const out = JSON.stringify({ t: "signal", from: me.id, d: msg.d });
        for (const peer of this.ctx.getWebSockets(to)) {
          try { peer.send(out); } catch { /* peer went away */ }
        }
        return;
      }
      case "host": {
        const build = clean(msg.build, 40);
        if (!build) return;
        if (!me.host) {
          const hosting = this.ctx.getWebSockets(`ip:${me.ip}`).filter((s) => s !== ws &&
            s.readyState === WebSocket.OPEN && (s.deserializeAttachment() as Attachment | null)?.host);
          if (hosting.length >= HOSTS_PER_IP) return;
        }
        const max = int(msg.max, 1, 64);
        const host: HostInfo = {
          name: clean(msg.name, 40) || "Unnamed Zone",
          map: clean(msg.map, 40),
          players: Math.min(int(msg.players, 1, 64), max),
          max,
          build,
        };
        ws.serializeAttachment({ ...me, host, hostSince: me.hostSince ?? Date.now() } satisfies Attachment);
        return;
      }
      case "turn": {
        // A long session refreshing its relay credentials, or a retry after a failed fetch.
        const b = this.buckets.get(ws);
        if (b && Date.now() - b.turnAt < TURN_EVERY_MS) return;
        if (b) b.turnAt = Date.now();
        await this.sendTurn(ws);
        return;
      }
      case "unhost": {
        const { host: _h, hostSince: _s, ...rest } = me;
        ws.serializeAttachment(rest satisfies Attachment);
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
    if (url.pathname === "/relay" && request.method === "GET") {
      const res = await lobby.fetch(request);
      return new Response(res.body, { status: res.status, headers: { "Content-Type": "application/json", "Cache-Control": "no-store" } });
    }
    if (url.pathname === "/ws") {
      if (request.headers.get("Upgrade") !== "websocket") return new Response("Expected Upgrade: websocket", { status: 426 });
      return lobby.fetch(request);
    }
    if (url.pathname === "/") return new Response("Fireside lobby. GET /servers for the session list.\n");
    return new Response("not found", { status: 404 });
  },
};
