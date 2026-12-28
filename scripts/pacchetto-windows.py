#!/usr/bin/env python3
"""Uso: scripts/pacchetto-windows.py "note della versione"
Compila l'app Windows (anche da Linux), crea lo zip in docs/update e scrive latest-windows.json.
Gli zip delle versioni precedenti non vengono cancellati: si tolgono a mano con «git rm»."""
import hashlib, json, pathlib, re, subprocess, sys, tempfile, zipfile

radice = pathlib.Path(__file__).resolve().parent.parent
dest = radice / "docs" / "update"
prog = radice / "src" / "Windows" / "Windows.csproj"
testo = prog.read_text(encoding="utf-8")
ver = re.search(r"<Version>([^<]+)<", testo)[1]
build = int(re.search(r"<FileVersion>\d+\.\d+\.\d+\.(\d+)<", testo)[1])
android = (radice / "src" / "Android" / "Android.csproj").read_text(encoding="utf-8")
ver_android = re.search(r"<ApplicationDisplayVersion>([^<]+)<", android)[1]
build_android = int(re.search(r"<ApplicationVersion>(\d+)<", android)[1])
if (ver, build) != (ver_android, build_android):
    sys.exit(f"Versioni diverse: Windows {ver} ({build}), Android {ver_android} ({build_android}).")

app = pathlib.Path(tempfile.mkdtemp(prefix="cit-windows-"))
subprocess.run(["dotnet", "publish", str(prog), "-c", "Release", "-o", str(app), "-v", "quiet"], check=True)
for f in ("ContiInTascaPortable.exe", "wwwroot/index.html", "wwwroot/_content/MudBlazor/MudBlazor.min.js"):
    if not (app / f).is_file():
        sys.exit(f"Manca {f}: pacchetto non creato.")

dest.mkdir(parents=True, exist_ok=True)
nome = f"ContiInTascaPortable-windows-{ver}.zip"
with zipfile.ZipFile(dest / nome, "w", zipfile.ZIP_DEFLATED) as z:
    for f in sorted(app.rglob("*")):
        rel = f.relative_to(app).as_posix()
        if f.is_file() and not rel.endswith((".pdb", ".xml", ".endpoints.json")):
            z.write(f, rel)
dati = (dest / nome).read_bytes()
(dest / "latest-windows.json").write_text(json.dumps({
    "versione": ver, "build": build, "note": sys.argv[1],
    "url": "https://raw.githubusercontent.com/gennaro-russo/ContiInTascaPortable/main/docs/update/" + nome,
    "sha256": hashlib.sha256(dati).hexdigest(), "dimensione": len(dati)}, ensure_ascii=False, indent=2), encoding="utf-8")
print(f"Pronto: Windows {ver} (build {build}), {len(dati) / 1048576:.0f} MB.")
