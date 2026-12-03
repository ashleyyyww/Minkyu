"""Developer build step. Players never run this: the manager ships the resulting bundle."""
import argparse
import hashlib
import json
import pathlib
import shutil
import subprocess
import zipfile
p = argparse.ArgumentParser()
p.add_argument("--apk", required=True)
a = p.parse_args()
r = pathlib.Path(__file__).resolve().parents[1]
work = r / "build/game-637"
work.mkdir(parents=True, exist_ok=True)
expected = {
    "lib/arm64-v8a/libil2cpp.so": "745f9bb6cc1337555d1c90b07af797469aa0cd23a63a182f90f6d5a4aaa9079f",
    "assets/bin/Data/Managed/Metadata/global-metadata.dat": "11927e0e546f7dbe35609d5eee0809e72ebd7054bf6b7de2caf88dab978b6673",
}
with zipfile.ZipFile(a.apk) as apk:
    for member, digest in expected.items():
        target = work / pathlib.PurePosixPath(member).name
        with apk.open(member) as src, target.open("wb") as out:
            shutil.copyfileobj(src, out, 1024 * 1024)
        if hashlib.sha256(target.read_bytes()).hexdigest() != digest:
            raise ValueError("Unsupported Android game build: " + member)
dump = r / "build/cpp2il-637"
subprocess.run(["dotnet", "run", "--project", str(r / "tools/Cpp2ILHost"), "-c", "Release", "--",
               str(work / "libil2cpp.so"), str(work / "global-metadata.dat"), str(dump)], check=True)
unity = r / "build/unity-libs"
with zipfile.ZipFile(r / "dependencies/UnityDependencies_2019.4.41.zip") as z:
    z.extractall(unity)
host = r / "build/host-generator"
host.mkdir(parents=True, exist_ok=True)
for dll in (r / "tools/melon_data/MelonLoader/net8").glob("*.dll"):
    shutil.copyfile(dll, host / dll.name)
subprocess.run(["dotnet", "run", "--project", str(r / "src/LoaderPatcher"), "-c", "Release", "--", "--tolerate-unstrip",
               str(r / "tools/melon_data/MelonLoader/net8/Il2CppInterop.Generator.dll"), str(host / "Il2CppInterop.Generator.dll")], check=True)
subprocess.run(["dotnet", "run", "--project", str(r / "tools/InteropGenerator"), "-c", "Release", "-p:LoaderLib=" + str(host), "--",
               str(dump), str(unity), str(work / "libil2cpp.so"), str(r / "build/android-bindings-637")], check=True)
subprocess.run(["python", str(r / "tools/package_bindings.py"), str(r / "build/android-bindings-637")], check=True)
