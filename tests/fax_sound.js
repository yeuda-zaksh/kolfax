// בדיקה עם קול אמיתי: Fax.exe פעמיים ברמקול של המחשב, בעוצמה נמוכה מאוד. node tests/fax_sound.js <מסמך>
const { spawn, spawnSync } = require("child_process"), fs = require("fs"), os = require("os"), path = require("path");
const exe = path.join(__dirname, "..", "app", "bridge", "Fax.exe"), doc = process.argv[2], tmp = fs.mkdtempSync(path.join(os.tmpdir(), "fax-"));
const T0 = Date.now();
function open(name) {
  const p = spawn(exe, ["--rehearsal", ...(name === "b" ? ["--hush"] : []), "--folder", path.join(tmp, name)]), me = { all: [], p, say: s => p.stdin.write(s + "\n") };
  let buf = ""; p.stdout.setEncoding("utf8").on("data", d => { buf += d; let i; while ((i = buf.indexOf("\n")) >= 0) { { const m = JSON.parse(buf.slice(0, i)); me.all.push(m); if (process.env.TRACE && m.event !== "progress") console.log(((Date.now() - T0) / 1000).toFixed(1), name, JSON.stringify(m).slice(0, 130)); } buf = buf.slice(i + 1); } });
  me.wait = (f, sec) => new Promise((ok, bad) => { const end = Date.now() + sec * 1000, t = setInterval(() => { const m = me.all.find(f); if (m) { clearInterval(t); ok(m); } else if (Date.now() > end) { clearInterval(t); bad(new Error(name + " timeout " + JSON.stringify(me.all.slice(-6)))); } }, 50); });
  return me;
}
const ev = (e, x = {}) => m => m.event === e && Object.keys(x).every(k => m[k] === x[k]), sleep = s => new Promise(r => setTimeout(r, s * 1000));
(async () => {
  const a = open("a"), b = open("b"); let n = 0; const ok = (c, t) => { console.log(c ? "PASS" : "FAIL", t); if (!c) n++; };
  await a.wait(ev("hello"), 5); a.say("send " + doc); ok((await a.wait(ev("sent"), 5)).why === "nocall", "no call, nothing is sent"); a.all.length = 0;
  a.say("listen"); b.say("listen"); await a.wait(ev("listening"), 5); await b.wait(ev("listening"), 5);
  a.say("send " + doc); let s = await a.wait(ev("sent"), 90), r = await b.wait(ev("received"), 5);
  ok(s.ok === "True" && path.basename(r.path) === path.basename(doc) && fs.statSync(r.path).size > 0, "two-way " + s.seconds + "s"); console.log("file " + r.path);
  a.all.length = b.all.length = 0; const big = path.join(tmp, "other.bin"); fs.writeFileSync(big, require("crypto").randomBytes(6000)); a.say("send " + big); await a.wait(ev("sending"), 10); await sleep(3); a.say("deaf");
  ok((await a.wait(ev("sent"), 3)).why === "nocall", "hang up in the middle"); a.all.length = 0; a.say("listen"); await a.wait(ev("listening"), 5); await sleep(4);
  a.say("deaf"); const closed = await a.wait(m => m.event === "log" && m.text.startsWith("closed"), 4); ok(closed.text.endsWith("out=0"), "next call stays quiet: " + closed.text);
  b.say("deaf"); await sleep(.5); a.all.length = b.all.length = 0; a.say("listen"); b.say("listen"); await a.wait(ev("listening"), 5); await b.wait(ev("listening"), 5); a.say("letter " + doc); s = await a.wait(ev("sent"), 40);
  r = await b.wait(ev("received"), 5).catch(e => null); ok(s.ok === "True" && s.kind === "letter", "one-way " + s.seconds + "s"); if (r) console.log("file " + r.path); else ok(false, "one-way document arrived");
  const off = b.all.findIndex(ev("hush", { on: "True" })); ok(off >= 0 && off < b.all.findIndex(ev("received")), "speakers off while a document arrives"); await b.wait(ev("hush", { on: "False" }), 8); ok(true, "speakers back on");
  a.all.length = 0; a.say("test"); await a.wait(ev("sending"), 5); await sleep(2); a.say("stop"); ok((await a.wait(ev("sent"), 3)).why === "stopped", "test stops");
  for (const x of [a, b]) x.say("quit"); await sleep(3); ok(a.p.exitCode === 0 && b.p.exitCode === 0, "both closed"); process.exit(n);
})().catch(e => { console.log("FAIL", e.message); process.exit(1); });
