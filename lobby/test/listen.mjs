// Debug aid: hold a lobby socket as <id> and print every message it receives.
// node test/listen.mjs <base url> <id> [seconds]
const [base = "http://127.0.0.1:8787", id = "111", secs = "60"] = process.argv.slice(2);
const ws = new WebSocket(`${base.replace(/^http/, "ws")}/ws?id=${id}`);
ws.onopen = () => console.log(new Date().toISOString(), "open as", id);
ws.onmessage = (e) => console.log(new Date().toISOString(), "recv", String(e.data).slice(0, 200));
ws.onclose = (e) => console.log(new Date().toISOString(), "closed", e.code, e.reason);
setTimeout(() => { ws.close(); process.exit(0); }, Number(secs) * 1000);
