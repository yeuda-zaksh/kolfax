// מוצא את מספר הטלפון שמתחת לעכבר, או את מה שסומן. לא משנה את הדף ולא שולח ממנו שום דבר אחר.
(() => {
  if (globalThis.diburitOn) return;
  globalThis.diburitOn = true;
  let last = "", x = 0, y = 0, target = null, timer = 0;
  const LIKE = /(?:\+|\*)?\(?\d(?:[\d ()\u00a0.\-\u2010-\u2015\u05be\u200e\u200f\u202a-\u202e\u2066-\u2069]*\d)?/g;

  function clean(s) {
    s = s.trim();
    const d = s.replace(/\D/g, "");
    if (s[0] === "+") return "+" + (d.startsWith("9720") ? "972" + d.slice(4) : d);
    return (s[0] === "*" ? "*" : "") + d;
  }
  // מספר שנראה בוודאות כמו טלפון, כדי שהשורה לא תופיע על תאריכים ומחירים
  const phone = (n) => /^(0[23489]\d{7}|0[57]\d{8}|\+\d{9,15}|972\d{8,9}|1[5-9]\d{8}|\*\d{4,5})$/.test(n);

  function inText(text, at) {                             // at: מקום העכבר בטקסט, או -1 לכל הטקסט
    const found = [];
    for (const m of text.matchAll(LIKE)) {
      if (at >= 0 && (at < m.index || at > m.index + m[0].length)) continue;
      const n = clean(m[0]);
      if (phone(n)) { found.push(n); continue; }
      let from = m.index;                                 // כמה מספרים ברצף, עם רווח ביניהם
      for (const part of m[0].split(/(\s+)/)) {
        const p = clean(part);
        if (phone(p) && (at < 0 || (at >= from && at <= from + part.length))) found.push(p);
        from += part.length;
      }
    }
    return found[0] || "";
  }

  function under() {
    const link = target?.closest?.('a[href^="tel:" i], a[href^="callto:" i]');
    if (link) {
      let h = link.getAttribute("href").replace(/^[a-z]+:/i, "");
      try { h = decodeURIComponent(h); } catch {}
      const n = clean(h.split(/[;,?]/)[0]);
      if (n.replace(/\D/g, "").length >= 3) return n;
    }
    const chosen = String(getSelection() || "").trim();
    if (chosen && chosen.length < 60) {
      const n = inText(chosen, -1) || (/^[+*]?[\d\s().\-]+$/.test(chosen) ? clean(chosen) : "");
      if (n.replace(/\D/g, "").length >= 3 && n.length <= 16) return n;
    }
    if (target && /^(INPUT|TEXTAREA)$/.test(target.tagName))
      return target.type === "password" ? "" : inText(String(target.value).slice(0, 60), -1);
    const c = document.caretPositionFromPoint ? document.caretPositionFromPoint(x, y) : null;
    const r = c ? null : document.caretRangeFromPoint?.(x, y);
    const node = c ? c.offsetNode : r?.startContainer, at = c ? c.offset : r?.startOffset;
    if (node?.nodeType === 3 && target?.contains(node)) {
      const n = inText(node.data, at);
      if (n) return n;
    }
    // מספר שמפוצל לכמה חלקים, למשל קידומת מודגשת
    for (let e = target, i = 0; e && i < 3; e = e.parentElement, i++) {
      const t = (e.textContent || "");
      if (t.length < 40 && inText(t, -1)) return inText(t, -1);
    }
    return "";
  }

  function look(always) {
    let n = "";
    try { n = under(); } catch {}
    if (n === last && !always) return;
    last = n;
    try { chrome.runtime.sendMessage({ number: n }).catch(() => {}); } catch {}     // התוסף הוסר בינתיים
  }
  const at = (e) => { x = e.clientX; y = e.clientY; target = e.composedPath?.()[0] || e.target; if (target?.nodeType !== 1) target = null; };

  addEventListener("mousemove", (e) => {
    at(e);
    if (!timer) timer = setTimeout(() => { timer = 0; look(false); }, 120);
  }, { capture: true, passive: true });
  addEventListener("mousedown", (e) => { if (e.button === 2) { at(e); look(true); } }, true);
  chrome.runtime.onMessage.addListener((m, _, reply) => { if (m === "number") reply(last); });
})();
