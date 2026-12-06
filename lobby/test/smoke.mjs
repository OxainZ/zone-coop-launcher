// Smoke test against a running lobby: node test/smoke.mjs [base url]
// A host announces, appears in /servers, a peer signals it and gets a reply, the host leaves.
const base = process.argv[2] ?? "http://127.0.0.1:8787";
const wsBase = base.replace(/^http/, "ws");

function open(id) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(`${wsBase}/ws?id=${id}`);
    ws.inbox = [];
    ws.onmessage = (e) => ws.inbox.push(JSON.parse(e.data));
    ws.onopen = () => resolve(ws);
    ws.onerror = (e) => reject(new Error("ws error " + id));
  });
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const servers = async () => (await fetch(`${base}/servers`)).json();
let failures = 0;
const check = (ok, what) => { console.log(`${ok ? "PASS" : "FAIL"} ${what}`); if (!ok) failures++; };

const host = await open("111");
const peer = await open("222");

host.send(JSON.stringify({ t: "host", name: "Oxain's Zone <script>", map: "l01_escape", players: 1, max: 5, build: "coop-0.1.0" }));
await sleep(300);
let list = await servers();
check(list.length === 1 && list[0].id === "111", "host listed in /servers");
check(list[0]?.name === "Oxain's Zone script", "server name sanitised: " + list[0]?.name);
check((await (await fetch(`${base}/servers?build=other`)).json()).length === 0, "build filter hides other builds");

peer.send(JSON.stringify({ t: "signal", to: "111", d: "aGVsbG8=" }));
await sleep(300);
check(host.inbox.some((m) => m.t === "signal" && m.from === "222" && m.d === "aGVsbG8="), "peer -> host signal delivered with sender id");
host.send(JSON.stringify({ t: "signal", to: "222", d: "cmVwbHk=" }));
await sleep(300);
check(peer.inbox.some((m) => m.t === "signal" && m.from === "111"), "host -> peer reply delivered");

peer.send('{"t":"ping"}');
await sleep(300);
check(peer.inbox.some((m) => m.t === "pong"), "ping answered");

host.send(JSON.stringify({ t: "unhost" }));
await sleep(300);
check((await servers()).length === 0, "unhost removes the server");

host.send(JSON.stringify({ t: "host", name: "again", map: "x", players: 1, max: 2, build: "b" }));
await sleep(300);
host.close();
await sleep(500);
check((await servers()).length === 0, "closing the socket removes the server");

peer.close();
console.log(failures ? `${failures} FAILED` : "ALL PASSED");
process.exit(failures ? 1 : 0);
