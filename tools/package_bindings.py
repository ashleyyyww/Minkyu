"""Build-time only: package bindings produced from the supported Android APK."""
import hashlib
import pathlib
import sys
import zipfile
root = pathlib.Path(__file__).resolve().parents[1]
source = pathlib.Path(sys.argv[1]).resolve()
output = root / "dependencies/bindings-637.zip"
files = sorted(p for p in source.iterdir() if p.suffix in (".dll", ".db"))
if not any(p.name == "Assembly-CSharp.dll" for p in files):
    raise ValueError("Android game bindings missing")
manifest = ["745f9bb6cc1337555d1c90b07af797469aa0cd23a63a182f90f6d5a4aaa9079f"]
for p in files:
    manifest.append(f"{p.name}\t{p.stat().st_size}\t{hashlib.sha256(p.read_bytes()).hexdigest()}")
with zipfile.ZipFile(output, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
    for p in files:
        info = zipfile.ZipInfo(p.name, (2000, 1, 1, 0, 0, 0))
        info.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(info, p.read_bytes())
    info = zipfile.ZipInfo("manifest.tsv", (2000, 1, 1, 0, 0, 0))
    info.compress_type = zipfile.ZIP_DEFLATED
    z.writestr(info, "\n".join(manifest) + "\n")
print(f"Bundled {len(files)} Android binding files, {output.stat().st_size} compressed bytes")
