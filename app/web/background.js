// שורה אחת בתפריט של העכבר, שמופיעה רק כשהוא על מספר טלפון. המספר נשלח רק לדיבורית שבמחשב הזה.
const APP = "http://127.0.0.1:47815/";
let number = "";

function send(what, text) {
  return fetch(APP + what, { method: "POST", body: text });
}

function tell(text) {
  chrome.notifications.create("diburit", { type: "basic", iconUrl: "icon.png", title: "דיבורית", message: text });
}

chrome.runtime.onInstalled.addListener(async () => {
  await chrome.contextMenus.removeAll();
  chrome.contextMenus.create({ id: "dial", title: "דיבורית - חיוג", contexts: ["page", "frame", "selection", "link", "editable", "image"], visible: false });
  send("hello", "").catch(() => {});
  for (const tab of await chrome.tabs.query({}))          // גם דפים שכבר היו פתוחים
    chrome.scripting.executeScript({ target: { tabId: tab.id, allFrames: true }, files: ["page.js"] }).catch(() => {});
});
chrome.runtime.onStartup.addListener(() => send("hello", "").catch(() => {}));

chrome.runtime.onMessage.addListener((msg) => {
  number = msg.number;
  chrome.contextMenus.update("dial", { visible: !!number, title: "דיבורית - חיוג אל \u202a" + number + "\u202c" }, () => chrome.runtime.lastError);
});

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  let num = number;
  if (!num && tab)                                        // הדפדפן הרדים את התוסף בינתיים: שואלים את הדף
    num = await chrome.tabs.sendMessage(tab.id, "number", { frameId: info.frameId }).catch(() => "");
  if (!num) return;
  try {
    const answer = await send("dial", num);
    if (!answer.ok) throw 0;
  } catch {
    tell("התוכנה דיבורית לא פועלת. הפעל אותה ונסה שוב.");
  }
});
