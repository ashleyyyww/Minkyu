import hashlib
import io
import json
import pathlib
import sys
import zipfile

root = pathlib.Path(__file__).resolve().parents[1]
apk = root / "artifacts/Minkyu.apk"
if len(sys.argv) > 1:
    apk = pathlib.Path(sys.argv[1]).resolve()
with zipfile.ZipFile(apk) as archive:
    names = archive.namelist()
    if any(n.endswith((".pdb", ".mdb", ".pem", ".keystore", ".jks")) for n in names):
        raise ValueError("Unexpected symbols or keys")
    with zipfile.ZipFile(
        io.BytesIO(archive.read("assets/loader-payload.zip"))
    ) as payload:
        manifest = json.loads(archive.read("assets/loader-payload.json"))
        if set(payload.namelist()) != {r["path"] for r in manifest["files"]}:
            raise ValueError("Payload inventory mismatch")
        for record in manifest["files"]:
            data = payload.read(record["path"])
            if (
                len(data) != record["size"]
                or hashlib.sha256(data).hexdigest() != record["sha256"]
            ):
                raise ValueError("Payload hash mismatch")
        if any(
            n.endswith(
                ("global-metadata.dat", "libil2cpp.so", ".mdm", ".obb", ".pdb", ".mdb")
            )
            or "/Il2CppAssemblies/" in n
            for n in payload.namelist()
        ):
            raise ValueError("Unexpected game input or symbols")
        if payload.read("classes5.dex")[:4] != b"dex\n":
            raise ValueError("Native loading overlay DEX missing")
        runtime_rows = [line.split("\t") for line in payload.read("assets/minkyu/runtime-files.tsv").decode("utf-8").splitlines()]
        runtime_paths = {"assets/" + row[0] for row in runtime_rows}
        if len(runtime_paths) != len(runtime_rows) or runtime_paths != {name for name in payload.namelist() if name.startswith("assets/MelonLoader/")}:
            raise ValueError("Runtime cache manifest inventory mismatch")
        for name, size, sha in runtime_rows:
            data = payload.read("assets/" + name)
            if len(data) != int(size) or not data or hashlib.sha256(data).hexdigest() != sha:
                raise ValueError("Runtime cache manifest integrity mismatch")
        with zipfile.ZipFile(io.BytesIO(payload.read("assets/minkyu/bindings-637.zip"))) as bindings:
            lines = bindings.read("manifest.tsv").decode("utf-8").splitlines()
            if lines[0] != manifest["source"]["libil2cppSha256"]:
                raise ValueError("Bindings target the wrong game")
            records = [line.split("\t") for line in lines[1:]]
            if len(records) + 1 != len(bindings.namelist()):
                raise ValueError("Binding inventory mismatch")
            for name, size, sha in records:
                data = bindings.read(name)
                if len(data) != int(size) or hashlib.sha256(data).hexdigest() != sha:
                    raise ValueError("Binding integrity mismatch")
        for project in ["CustomAlbums.Android", "Minkyu.LocalUnlock", "Minkyu.Mods.Android"]:
            expected = (
                root / "src" / project / "bin/Release/net8.0" / (project + ".dll")
            )
            if (
                payload.read("assets/copyToBase/Mods/" + project + ".dll")
                != expected.read_bytes()
            ):
                raise ValueError("Mod differs from this build")
        expected_core = root / "src/CustomAlbums.Core/bin/Release/netstandard2.0/CustomAlbums.Core.dll"
        if payload.read("assets/copyToBase/UserLibs/CustomAlbums.Core.dll") != expected_core.read_bytes():
            raise ValueError("Core library differs from this build")
    with zipfile.ZipFile(io.BytesIO(archive.read("assets/compatibility-637.zip"))) as compatibility:
        expected_core = {
            "lib/arm64-v8a/libil2cpp.so": "745f9bb6cc1337555d1c90b07af797469aa0cd23a63a182f90f6d5a4aaa9079f",
            "assets/bin/Data/Managed/Metadata/global-metadata.dat": "11927e0e546f7dbe35609d5eee0809e72ebd7054bf6b7de2caf88dab978b6673",
        }
        if set(compatibility.namelist()) != set(expected_core): raise ValueError("Compatibility inventory differs")
        for name, digest in expected_core.items():
            if hashlib.sha256(compatibility.read(name)).hexdigest() != digest: raise ValueError("Compatibility input differs")
    if "lib/arm64-v8a/libaot-Minkyu.dll.so" not in names:
        raise ValueError("Manager AOT library missing")
print("Verified APK payload and source-built mods")
