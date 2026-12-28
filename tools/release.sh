#!/bin/bash
# מפרסם גרסה בגיטלאב: קוד, קבצים, עמוד גרסה, ובסוף latest.json שמודיע לתוכנות שיש עדכון.
# usage: release.sh <תיקייה עם Setup.exe ו-Portable.exe> <קובץ טקסט: מה חדש. אותו טקסט כמו app/whatsnew.txt>
# צריך glab מחובר לחשבון, וקוד שכבר נשמר ב-git
set -e
dist="$(cd "$1" && pwd)"; notes="$(cd "$(dirname "$2")" && pwd)/$(basename "$2")"; cd "$(dirname "$0")/.."; export PYTHONUTF8=1
v=$(sed -n 's/^VERSION = "\([0-9.]*\)\.0".*/\1/p' app/setup_bridge.py); [ -n "$v" ]
P='projects/YAHBDK%2Fdiburit'; pkg="$P/packages/generic/diburit/$v"; site="https://gitlab.com/api/v4/$pkg"
[ -z "$(git status --porcelain)" ] || { echo "יש שינויים שלא נשמרו ב-git"; exit 1; }
if glab api "$P/releases/v$v" >/dev/null 2>&1; then echo "גרסה $v כבר פורסמה"; exit 1; fi
again() { for n in 1 2 3 4 5 6 7 8; do "$@" && return 0; echo "ניסיון $n לא הצליח, מנסה שוב"; sleep 10; done; return 1; }     # אינטרנט חלש
fetch() { local t; t=$(mktemp); for n in 1 2 3 4 5 6; do curl -sSfL -C - -o "$t" "$1" 2>/dev/null && break; [ "$(curl -s -o /dev/null -w "%{http_code}" -IL "$1")" = 404 ] && break; sleep 5; done; cat "$t"; command rm -f -- "${t:?}"; }
push() { again git -c credential.helper= -c credential.helper='!glab auth git-credential' push "$@"; }
push origin HEAD:main
sum() { sha256sum "$1" | cut -d' ' -f1; }
for x in Setup Portable; do
  # כבר עלה בניסיון קודם שנעצר באמצע
  if [ "$(fetch "$site/Diburit-$x.exe" | sha256sum | cut -d' ' -f1)" = "$(sum "$dist/$x.exe")" ]; then echo "already there $x"; continue; fi
  again glab api --silent --method PUT "$pkg/Diburit-$x.exe" --input "$dist/$x.exe" -H "Content-Type: application/octet-stream"
  # מה שיורדים הוא בדיוק מה שנבנה
  [ "$(fetch "$site/Diburit-$x.exe" | sha256sum | cut -d' ' -f1)" = "$(sum "$dist/$x.exe")" ] || { echo "הקובץ $x לא עלה כמו שצריך"; exit 1; }
  echo "uploaded $x"
done
"${PYTHON:-python}" - "$v" "$site" "$notes" "$dist" <<'PY'
import hashlib, json, os, sys, time
v, site, notes, dist = sys.argv[1:]; text = open(notes, encoding="utf-8").read().strip(); out = {"version": v, "notes": text}
for key, name in (("setup", "Setup"), ("portable", "Portable")):
    data = open(os.path.join(dist, name + ".exe"), "rb").read(); out[key] = {"url": f"{site}/Diburit-{name}.exe", "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}
json.dump(out, open("latest.json", "w", encoding="utf-8", newline="\n"), ensure_ascii=False, indent=2)
old = json.load(open("versions.json", encoding="utf-8"))       # הרשימה שממנה אפשר לחזור לגרסה קודמת
json.dump([{"version": v, "date": time.strftime("%d.%m.%Y"), **{k: out[k] for k in ("notes", "setup", "portable")}}, *(x for x in old if x["version"] != v)],
          open("versions.json", "w", encoding="utf-8", newline="\n"), ensure_ascii=False, indent=1)
links = [{"name": n, "url": out[k]["url"], "link_type": "package", "direct_asset_path": "/" + f} for n, k, f in (("דיבורית - התקנה", "setup", "Diburit-Setup.exe"), ("דיבורית - ניידת", "portable", "Diburit-Portable.exe"))]
body = f"<div dir=\"rtl\">\n\nנוצר על ידי @YAHBDK\n\n{text}\n\n</div>\n\nSHA-256:\n\n- Diburit-Setup.exe `{out['setup']['sha256']}`\n- Diburit-Portable.exe `{out['portable']['sha256']}`\n"
json.dump({"tag_name": "v" + v, "ref": "main", "name": "דיבורית " + v.removesuffix(".0"), "description": body, "assets": {"links": links}}, open(os.path.join(dist, "release.json"), "w", encoding="utf-8"), ensure_ascii=False)
PY
glab api --method POST "$P/releases" --input "$dist/release.json" -H "Content-Type: application/json" >/dev/null; echo "release v$v"
git add latest.json versions.json; git commit -q -m "גרסה $v זמינה לעדכון" -m "$COMMIT_TRAILER"; push origin HEAD:main
echo "DONE $v"
