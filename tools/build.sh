#!/bin/bash
# בונה את שתי הגרסאות, התקנה וניידת, ל-build/dist
cd "$(dirname "$0")/.." && export PYTHONUTF8=1
b="../../app/bridge"
make() {   # שם, ותוספות
  n=$1; shift; mkdir -p "build/$n"
  python -m PyInstaller --noconfirm --onefile --windowed --name "$n" --icon $b/app.ico --version-file ../../tools/version.txt --collect-data customtkinter \
    --add-data "$b/HfpBridge.exe;bridge" --add-data "$b/Voice.exe;bridge" --add-data "$b/Fax.exe;bridge" --add-data "$b/AppxManifest.xml;bridge" --add-data "$b/logo.png;bridge" --add-data "$b/app.ico;bridge" --add-data "../../app/web;web" --add-data "../../app/whatsnew.txt;." "$@" \
    --paths app --distpath build/dist --workpath "build/$n" --specpath "build/$n" app/main.py > "build/$n.log" 2>&1
  echo "$n exit $?"
}
make Setup & make Portable --add-data "$b/portable.txt;bridge" & wait
