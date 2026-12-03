"""Package verified local game inputs for streaming, offline repack compatibility."""
import hashlib
from pathlib import Path
import zipfile
root = Path(__file__).resolve().parents[1]
records = [
    ("lib/arm64-v8a/libil2cpp.so", "745f9bb6cc1337555d1c90b07af797469aa0cd23a63a182f90f6d5a4aaa9079f"),
    ("assets/bin/Data/Managed/Metadata/global-metadata.dat", "11927e0e546f7dbe35609d5eee0809e72ebd7054bf6b7de2caf88dab978b6673"),
]
output = root / "dependencies/loader/compatibility-637.zip"
output.parent.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(output.with_suffix(".pending"), "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
    for name, expected in records:
        source = root / "build/game-637" / Path(name).name
        with source.open("rb") as stream:
            digest = hashlib.sha256()
            while chunk := stream.read(128 * 1024): digest.update(chunk)
        if digest.hexdigest() != expected: raise ValueError("Local compatibility input differs: " + name)
        archive.write(source, name)
output.with_suffix(".pending").replace(output)
print("Packaged verified offline compatibility files", output.stat().st_size)
