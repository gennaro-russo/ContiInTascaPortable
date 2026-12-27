#!/usr/bin/env bash
# Uso: scripts/pubblica-aggiornamento.sh <apk firmato> "note della versione"
# Copia l'APK in docs/update e scrive latest.json, dopo aver controllato package, versione e firma.
set -euo pipefail
trap 'echo "Interrotto alla riga $LINENO." >&2' ERR
apk="$1"; note="$2"; radice="$(cd "$(dirname "$0")/.." && pwd)"
bt="$(ls -d "${ANDROID_HOME:-$HOME/android-sdk}"/build-tools/* | sort -V | tail -1)"
# L'output si legge per intero prima di tagliarlo: con pipefail, «| head -1» farebbe fermare lo script.
info="$("$bt/aapt2" dump badging "$apk")"; info="${info%%$'\n'*}"
pkg="$(sed -E "s/^package: name='([^']+)'.*/\1/" <<<"$info")"; build="$(sed -E "s/.*versionCode='([^']+)'.*/\1/" <<<"$info")"; ver="$(sed -E "s/.*versionName='([^']+)'.*/\1/" <<<"$info")"
[ "$pkg" = "com.gennaro.contiintasca.portable" ] || { echo "Package inatteso: $pkg"; exit 1; }
firma="$("$bt/apksigner" verify --print-certs "$apk" 2>/dev/null | awk '/certificate SHA-256/ && !f {f=$NF} END {print f}')"
attesa="$(cat "$radice/scripts/firma.sha256")"
[ "$firma" = "$attesa" ] || { echo "Firma diversa da quella delle versioni precedenti: Android rifiuterebbe l'aggiornamento."; exit 1; }
dest="$radice/docs/update"; mkdir -p "$dest"
if [ -f "$dest/latest.json" ] && [ "$(python3 -c "import json;print(json.load(open('$dest/latest.json'))['build'])")" -ge "$build" ]; then echo "La build $build non è più recente di quella pubblicata."; exit 1; fi
rm -f "$dest"/*.apk; nome="ContiInTascaPortable-$ver.apk"; cp "$apk" "$dest/$nome"
VER="$ver" BUILD="$build" NOTE="$note" NOME="$nome" FILE="$dest/$nome" OUT="$dest/latest.json" python3 - <<'P'
import os,json,hashlib
f=os.environ['FILE']
json.dump({"versione":os.environ['VER'],"build":int(os.environ['BUILD']),"note":os.environ['NOTE'],
 "url":"https://raw.githubusercontent.com/gennaro-russo/ContiInTascaPortable/main/docs/update/"+os.environ['NOME'],
 "sha256":hashlib.sha256(open(f,'rb').read()).hexdigest(),"dimensione":os.path.getsize(f)},open(os.environ['OUT'],'w'),ensure_ascii=False,indent=2)
P
echo "Pronto: versione $ver (build $build). Ora commit e push di docs/update."
