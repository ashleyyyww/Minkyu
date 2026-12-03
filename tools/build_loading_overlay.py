import argparse
import os
import pathlib
import subprocess
import shutil
p = argparse.ArgumentParser()
p.add_argument("--java", required=True)
p.add_argument("--android", required=True)
a = p.parse_args()
r = pathlib.Path(__file__).resolve().parents[1]
out = r / "build/loading-overlay"
classes = out / "classes"
if classes.exists():
    assert classes.resolve().is_relative_to(r.resolve())
    shutil.rmtree(classes)
classes.mkdir(parents=True, exist_ok=True)
android = pathlib.Path(a.android)
jar = android / "platforms/android-36/android.jar"
java = pathlib.Path(a.java) / "bin"
stub = out / "stub-source/com/unity3d/player/UnityPlayerActivity.java"
stub.parent.mkdir(parents=True, exist_ok=True)
stub.write_text("package com.unity3d.player; public class UnityPlayerActivity extends android.app.Activity {}")
stubs = out / "stubs"
stubs.mkdir(exist_ok=True)
subprocess.run([str(java / "javac.exe"), "--release", "8", "-cp", str(jar), "-d", str(stubs), str(stub)], check=True)
subprocess.run([str(java / "jar.exe"), "cf", str(out / "unity-stub.jar"), "-C", str(stubs), "."], check=True)
sources = sorted((r / "src/LoadingOverlay").rglob("*.java"))
subprocess.run([str(java / "javac.exe"), "--release", "8", "-cp", str(jar) + os.pathsep + str(stubs), "-d", str(classes), *map(str, sources)], check=True)
subprocess.run([str(java / "jar.exe"), "cf", str(out / "overlay.jar"), "-C", str(classes), "."], check=True)
env = dict(os.environ, JAVA_HOME=a.java)
subprocess.run([str(android / "build-tools/36.0.0/d8.bat"), "--min-api", "24", "--lib", str(jar), "--output", str(out), str(out / "overlay.jar")], check=True, env=env)
print("Built native loading overlay and early launch activity")
