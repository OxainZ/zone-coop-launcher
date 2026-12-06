// Checks that the lobby hands a game relay credentials: node test/turn.mjs [base url]
const base = process.argv[2] ?? "http://127.0.0.1:8787";
const id = String(0x0110000100000000n | BigInt(1 + Math.floor(Math.random() * 0xfffffffe)));
const ws = new WebSocket(`${base.replace(/^http/, "ws")}/ws?id=${id}`);
const timer = setTimeout(() => { console.log("FAIL no relay credentials within 10 s"); process.exit(1); }, 10000);
ws.onmessage = (e) => {
  const m = JSON.parse(e.data);
  if (m.t !== "turn") return;
  const n = m.servers.split(",").length;
  const ok = n === 4 && m.user.split(",").length === n && m.pass.split(",").length === n;
  console.log(`${ok ? "PASS" : "FAIL"} relay credentials for ${n} servers`);
  clearTimeout(timer);
  ws.close();
  process.exit(ok ? 0 : 1);
};
ws.onerror = () => { console.log("FAIL could not connect"); process.exit(1); };
