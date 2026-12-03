# Building

Use .NET SDK 10.0.301 with the Android workload, JDK 21, Python 3.9 or newer,
Android platform 36 and build-tools 36.0.0. Set `JAVA_HOME` and `ANDROID_HOME`.

The compatibility bundle needs these files from the supported Muse Dash 6.9.0 APK:

- `build/game-637/libil2cpp.so`
- `build/game-637/global-metadata.dat`

The build checks their hashes. Keep game files and signing keys out of Git.

```powershell
dotnet workload install android
python tools/prepare_dependencies.py
$env:SOURCE_DATE_EPOCH = git show -s --format=%ct HEAD
pwsh scripts/build.ps1
python tools/verify_release.py artifacts/Minkyu-unsigned.apk
```

The output is `artifacts/Minkyu-unsigned.apk`. Sign it with your own key to install it.
An APK signed with a different key cannot update the published app.

`dependencies.lock.json` pins the downloads and reference bundles. The build compiles
the mods and loader patches, then packages them with the loading screen and Android
bindings. Players don't need a PC, root or a binding generator.

## Tests

```powershell
dotnet run --project tests/CustomAlbums.Core.Tests -c Release
dotnet run --project tests/CustomAlbums.MinkyuBridge.Tests -c Release
dotnet run --project tests/Minkyu.Library.Tests -c Release
dotnet run --project tests/Minkyu.Bindings.Tests -c Release -- dependencies/bindings-637.zip
dotnet run --project tests/Minkyu.ModLogic.Tests -c Release
```

These cover chart parsing, library changes, binding installation and the manager's
content bridge. They run with Android stubs. Startup, touch input, audio and gameplay
still need device testing.

To run APK preparation with a local game file:

```powershell
dotnet run --project tests/Minkyu.Preparation.Tests -c Release -- path/to/game.apk dependencies/loader artifacts/preparation-test
```

To check repack compatibility:

```powershell
dotnet run --project tests/Minkyu.Preparation.Tests -c Release -- --compat path/to/game.apk dependencies/loader artifacts/compatibility-test
```

## Android bindings

The build uses the pinned bundle at `build-support/android-6.9.0-bindings.zip`.
These are generated native-call wrappers. Don't replace them with PC wrappers.
To regenerate them:

```powershell
python tools/prepare_bindings.py --apk path/to/MuseDash-6.9.0.apk
```

Review the output before updating the bundle and its hash in the lock file.
The older API reference bundle contains declarations and throwing stubs.

## Releases

Update the app version and version code, then add notes in `.github/releases/<tag>.md`.
Run the Release workflow on main with the matching `minkyu-X.Y.Z` tag.
It runs the tests, builds and signs the APK, checks the bundled files and publishes
Minkyu.apk with its checksum and build record. It creates the tag after the checks pass.
The workflow reads the compatibility inputs from the maintainer's draft build-files release.

Signing uses `MINKYU_RELEASE_KEYSTORE_BASE64`, `MINKYU_RELEASE_PASSWORD` and
`MINKYU_LEGACY_KEYSTORE_BASE64` in Actions secrets. Keep the existing keys and
`build-support/minkyu.lineage` so installed copies can update.

Minkyu keeps a separate game-signing key in its app data. Uninstalling Minkyu deletes
that key and its imported songs. A new key cannot update a game signed by the old one.

To check a published build:

```sh
gh attestation verify Minkyu.apk --repo ashleyyyww/Minkyu
```

## Startup

The Android launcher transfers and verifies the expansion before Unity starts, then
mounts it before `UnityPlayerActivity.onCreate`. The managed loader also checks the
expansion. A saved receipt avoids hashing the whole file on every launch.

The JNI and native value-copy patches are required by the Android build. Check a fresh
installation and repeated launches when changing them. Also check imports, deletion,
original and custom songs, results, and return to selection. A physical 4 GB phone
has not been tested.
