// Smoke test against a running lobby: node test/smoke.mjs [base url]
// A host announces, appears in /servers, a peer signals it and gets a reply, the host leaves;
// nobody else can take a live id over, and malformed ids are refused.
const base = process.argv[2] ?? "http://127.0.0.1:8787";
const wsBase = base.replace(/^http/, "ws");

// Ids in the game's shape (0x01100001_xxxxxxxx), random so a live lobby's real players are untouched.
const gameId = () => String(0x0110000100000000n | BigInt(1 + Math.floor(Math.random() * 0xfffffffe)));
const newKey = () => [...crypto.getRandomValues(new Uint8Array(16))].map((b) => b.toString(16).padStart(2, "0")).join("");

function open(id, key) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(`${wsBase}/ws?id=${id}` + (key ? `&key=${key}` : ""));
    ws.inbox = [];
    ws.onmessage = (e) => ws.inbox.push(JSON.parse(e.data));
    ws.onopen = () => resolve(ws);
    ws.onerror = () => reject(new Error("refused"));
  });
}
const refused = (id, key) => open(id, key).then((ws) => { ws.close(); return false; }, () => true);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const servers = async () => (await fetch(`${base}/servers`)).json();
let failures = 0;
const check = (ok, what) => { console.log(`${ok ? "PASS" : "FAIL"} ${what}`); if (!ok) failures++; };

const HOST = gameId(), PEER = gameId(), hostKey = newKey();
const host = await open(HOST, hostKey);
const peer = await open(PEER, newKey());

host.send(JSON.stringify({ t: "host", name: "Oxain's Zone <script>", map: "l01_escape", players: 9, max: 5, build: "coop-smoke" }));
await sleep(300);
let mine = (await servers()).find((s) => s.id === HOST);
check(!!mine, "host listed in /servers");
check(mine?.name === "Oxain's Zone script", "server name sanitised: " + mine?.name);
check(mine?.players === 5, "players capped at max: " + mine?.players);
check(!(await (await fetch(`${base}/servers?build=other`)).json()).some((s) => s.id === HOST), "build filter hides other builds");

peer.send(JSON.stringify({ t: "signal", to: HOST, d: "aGVsbG8=" }));
await sleep(300);
check(host.inbox.some((m) => m.t === "signal" && m.from === PEER && m.d === "aGVsbG8="), "peer -> host signal delivered with sender id");
host.send(JSON.stringify({ t: "signal", to: PEER, d: "cmVwbHk=" }));
await sleep(300);
check(peer.inbox.some((m) => m.t === "signal" && m.from === HOST), "host -> peer reply delivered");

check(await refused(HOST, newKey()), "live id cannot be taken with another key");
check(await refused(HOST), "live id cannot be taken without a key");
check(await refused("0" + HOST), "non-canonical id refused");
check(await refused("111"), "id outside the game's range refused");
check(host.readyState === WebSocket.OPEN, "real host still connected");

peer.send('{"t":"ping"}');
await sleep(300);
check(peer.inbox.some((m) => m.t === "pong"), "ping answered");

host.send(JSON.stringify({ t: "unhost" }));
await sleep(300);
check(!(await servers()).some((s) => s.id === HOST), "unhost removes the server");

// The same game reconnecting (same key) replaces its old socket.
const again = await open(HOST, hostKey);
await sleep(300);
check(host.readyState !== WebSocket.OPEN, "same-key reconnect replaces the old socket");

again.send(JSON.stringify({ t: "host", name: "again", map: "x", players: 1, max: 2, build: "b" }));
await sleep(300);
check((await servers()).some((s) => s.id === HOST), "re-hosted after reconnect");
again.close();
await sleep(500);
check(!(await servers()).some((s) => s.id === HOST), "closing the socket removes the server");

peer.close();
console.log(failures ? `${failures} FAILED` : "ALL PASSED");
process.exit(failures ? 1 : 0);
