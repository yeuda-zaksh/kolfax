#!/usr/bin/env bash
# Runs in the release, from the root of the repository: puts "what is new" on extension 1 of the phone line.
# The approved recording when there is one for this whatsnew.txt, otherwise the text, read by the line itself.
# The new one goes up first and only then the other kind is removed, so the extension is never empty.
set -euo pipefail
api=https://www.call2all.co.il/ym/api
if [ -z "${YEMOT_TOKEN:-}" ]; then echo "::notice::YEMOT_TOKEN is not set, the line was not updated"; exit 0; fi
base=${YEMOT_NEWS_PATH%.*}

plain() { sed -e '1s/^\xEF\xBB\xBF//' -e 's/\r$//' app/whatsnew.txt; }
check() {
  echo "$1" | jq -e '.responseStatus == "OK"' >/dev/null && return
  echo "::error::the line did not take the news: $(echo "$1" | jq -r '.message // .responseStatus')"; exit 1
}
remove() {      # כשהקובץ לא קיים אין בזה שגיאה
  curl -sS --retry 3 --form-string "token=$YEMOT_TOKEN" --form-string "what=$1" --form-string "action=delete" \
    "$api/FileAction" | jq -r '"old message: " + .responseStatus'
}

hash=$(plain | sha256sum | cut -d' ' -f1)
approved=$(tr -d '\r\n' < tools/line/news.for 2>/dev/null || true)
if [ -f tools/line/news.wav ] && [ "$hash" = "$approved" ]; then
  answer=$(curl -sS --fail --retry 3 --form-string "token=$YEMOT_TOKEN" --form-string "path=$base.wav" --form-string "convertAudio=1" \
    -F "file=@tools/line/news.wav" "$api/UploadFile")
  check "$answer"
  remove "$base.tts"
  echo "the recording is on the line"
else
  echo "::warning::no approved recording for this whatsnew.txt, the line reads the text by itself"
  version=$(grep -oP 'Version = "\K\d+\.\d+\.\d+' app/ui/core/Util.cs)
  {
    echo "מה חדש בגרסה $version של פקס-קול."
    plain | sed -e 's/^- *//' -e 's/ *← */, ואז /g' -e 's/"//g'
    echo "עד כאן העדכונים."
  } > news.txt
  answer=$(curl -sS --fail --retry 3 --form-string "token=$YEMOT_TOKEN" --form-string "what=$base.tts" -F "contents=<news.txt" "$api/UploadTextFile")
  check "$answer"
  remove "$base.wav"
fi