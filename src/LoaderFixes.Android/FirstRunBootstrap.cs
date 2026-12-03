using MelonLoader;
using MelonLoader.Utils;
using System.Security.Cryptography;
using JNISharp.NativeInterface;
using Microsoft.Win32.SafeHandles;

namespace Minkyu.LoaderFixes;

public static class FirstRunBootstrap
{
    public static void CopyAssets()
    {
        try { CopyAssetsCore(); }
        catch (Exception ex)
        {
            LoadingProgress.Report("Setup failed - prepare the game again in Minkyu", 0);
            MelonLogger.Error("MK_BOOTSTRAP_FAILED " + ex);
            throw;
        }
    }

    private static void CopyAssetsCore()
    {
        LoadingProgress.Report("Checking game files", 5);
        var root = MelonEnvironment.MelonBaseDirectory;
        var copied = 0;
        foreach (var relative in new[]
        {
            "Mods/CustomAlbums.Android.dll",
            "Mods/Minkyu.LocalUnlock.dll",
            "Mods/Minkyu.Mods.Android.dll",
            "UserLibs/CustomAlbums.Core.dll",
            "UserLibs/Newtonsoft.Json.dll",
            "UserLibs/NVorbis.dll",
            "UserLibs/NLayer.dll"
        })
        {
            var bytes = APKAssetManager.GetAssetBytes("copyToBase/" + relative);
            if (bytes.Length == 0)
                throw new InvalidDataException("Empty bundled dependency " + relative);
            var destination = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (File.Exists(destination))
            {
                using var existing = File.OpenRead(destination);
                if (existing.Length == bytes.Length && SHA256.HashData(existing).SequenceEqual(SHA256.HashData(bytes)))
                    continue;
            }

            var pending = destination + ".minkyu-pending";
            File.WriteAllBytes(pending, bytes);
            File.Move(pending, destination, true);
            copied++;
        }

        MelonLogger.Msg("MK_BOOTSTRAP_ASSETS_READY copied=" + copied);
        LoadingProgress.Report("Getting ready", 15);
        var bindingTarget = MelonEnvironment.Il2CppAssembliesDirectory;
        var gameIdentity = GameIdentity();
        if (Minkyu.Shared.BundledBindings.IsInstalled(bindingTarget, gameIdentity))
        {
            // Extract the bundle only when it is new or a wrapper is missing, so a normal launch
            // does not pay to unpack 20 MB out of the APK before Unity even starts.
            MelonLogger.Msg("MK_BUNDLED_BINDINGS_READY reused=true runtimeGeneration=false");
            LoadingProgress.Report("Getting ready", 60);
        }
        else
        {
            var bindingZip = Path.Combine(root, "minkyu-bindings.pending.zip");
            try
            {
                using (var source = APKAssetManager.GetAssetStream("minkyu/bindings-637.zip"))
                using (var output = File.Create(bindingZip))
                {
                    var buffer = new byte[64 * 1024];
                    long total = 0;
                    int count;
                    while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += count;
                        if (total > 32L * 1024 * 1024) throw new InvalidDataException("Binding archive too large.");
                        output.Write(buffer, 0, count);
                    }
                }

                using var bindings = File.OpenRead(bindingZip);
                Minkyu.Shared.BundledBindings.Install(bindings, bindingTarget,
                    (done, total) => LoadingProgress.Report($"Getting ready {done}/{total}", 15 + done * 45 / total));
            }
            finally
            {
                if (File.Exists(bindingZip)) File.Delete(bindingZip);
            }

            MelonLogger.Msg("MK_BUNDLED_BINDINGS_READY runtimeGeneration=false");
        }
        Minkyu.Shared.BundledBindings.RecordGameIdentity(bindingTarget, gameIdentity);
        LoadingProgress.Report("Checking game data", 65);
        // Unity needs the OBB before game scripts run; the regular mod initializes too late.
        ImportExpansion();
        MountExpansion();
        SuppressRepackExtractor();
        LoadingProgress.Report("Starting Muse Dash", 95);
    }

    private static string GameIdentity()
    {
        try
        {
            using var unity = JNI.FindClass("com/unity3d/player/UnityPlayer");
            using var activity = JNI.GetStaticObjectField<JObject>(unity, JNI.GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;"));
            using var activityClass = JNI.GetObjectClass(activity);
            using var info = JNI.CallObjectMethod<JString>(activity, JNI.GetMethodID(activityClass, "getPackageCodePath", "()Ljava/lang/String;"));
            var path = JNI.GetJStringString(info);
            using var stream = File.OpenRead(path);
            var buffer = new byte[1 << 20];
            var read = (int)Math.Min(stream.Length, buffer.Length);
            stream.ReadExactly(buffer.AsSpan(0, read));
            var head = new byte[read];
            Array.Copy(buffer, head, read);
            return $"{path.Length}:{stream.Length}:{Convert.ToHexString(SHA256.HashData(head))}";
        }
        catch (Exception ex)
        {
            MelonLogger.Msg("MK_GAME_IDENTITY_UNAVAILABLE " + ex.Message);
            return "";
        }
    }

    private static void MountExpansion()
    {
        using var unity = JNI.FindClass("com/unity3d/player/UnityPlayer");
        using var activity = JNI.GetStaticObjectField<JObject>(unity, JNI.GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;"));
        using var activityClass = JNI.GetObjectClass(activity);
        using var directory = JNI.CallObjectMethod<JObject>(activity, JNI.GetMethodID(activityClass, "getObbDir", "()Ljava/io/File;"));
        using var directoryClass = JNI.GetObjectClass(directory);
        using var path = JNI.CallObjectMethod<JString>(directory, JNI.GetMethodID(directoryClass, "getAbsolutePath", "()Ljava/lang/String;"));
        var expansion = Path.Combine(JNI.GetJStringString(path), "main.637.com.prpr.musedash.obb");
        if (!File.Exists(expansion)) throw new FileNotFoundException("Open Muse Dash from Minkyu to finish setup.", expansion);
        using var assets = JNI.CallObjectMethod<JObject>(activity, JNI.GetMethodID(activityClass, "getAssets", "()Landroid/content/res/AssetManager;"));
        using var assetClass = JNI.GetObjectClass(assets);
        var add = JNI.GetMethodID(assetClass, "addAssetPath", "(Ljava/lang/String;)I");
        if (JNI.ExceptionCheck())
        {
            var error = JNI.ExceptionOccurred(); JNI.ExceptionClear();
            throw new IOException("Game data could not be mounted: " + error.GetMessage());
        }
        using var expansionString = JNI.NewString(expansion);
        var cookie = JNI.CallMethod<int>(assets, add, new JValue(expansionString));
        if (JNI.ExceptionCheck())
        {
            var error = JNI.ExceptionOccurred(); JNI.ExceptionClear();
            throw new IOException("Game data could not be mounted: " + error.GetMessage());
        }
        if (cookie == 0) throw new IOException("Android could not open the game data archive.");
        MelonLogger.Msg("MK_GAME_DATA_MOUNTED cookie=" + cookie);
    }

    // The resold APK ships its own com.android.support.DataExtractor, which shows an
    // "Extracting OBBs..." dialog and re-runs on every launch because the embedded archive
    // it wants is gone. Recording its completion flag stops it presenting that dialog.
    private static void SuppressRepackExtractor()
    {
        try
        {
            using var unity = JNI.FindClass("com/unity3d/player/UnityPlayer");
            using var activity = JNI.GetStaticObjectField<JObject>(unity, JNI.GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;"));
            using var activityClass = JNI.GetObjectClass(activity);
            using var application = JNI.CallObjectMethod<JObject>(activity, JNI.GetMethodID(activityClass, "getApplicationContext", "()Landroid/content/Context;"));
            var context = application ?? activity;
            using var packageName = JNI.CallObjectMethod<JString>(context, JNI.GetMethodID(JNI.GetObjectClass(context), "getPackageName", "()Ljava/lang/String;"));
            var prefsName = JNI.GetJStringString(packageName) + "_dataprefs";
            using var mode = JNI.NewString("0");
            using var name = JNI.NewString(prefsName);
            using var prefs = JNI.CallObjectMethod<JObject>(context,
                JNI.GetMethodID(JNI.GetObjectClass(context), "getSharedPreferences", "(Ljava/lang/String;I)Landroid/content/SharedPreferences;"),
                new JValue(name), new JValue(0));
            if (prefs == null || !prefs.Valid())
            {
                MelonLogger.Msg("MK_REPACK_EXTRACTOR_SKIPPED missing_prefs");
                return;
            }
            using var prefsClass = JNI.GetObjectClass(prefs);
            using var editor = JNI.CallObjectMethod<JObject>(prefs, JNI.GetMethodID(prefsClass, "edit", "()Landroid/content/SharedPreferences$Editor;"));
            if (editor == null || !editor.Valid())
            {
                MelonLogger.Msg("MK_REPACK_EXTRACTOR_SKIPPED missing_editor");
                return;
            }
            using var editorClass = JNI.GetObjectClass(editor);
            using var key = JNI.NewString("extracted");
            JNI.CallObjectMethod<JObject>(editor,
                JNI.GetMethodID(editorClass, "putBoolean", "(Ljava/lang/String;Z)Landroid/content/SharedPreferences$Editor;"),
                new JValue(key), new JValue(true));
            JNI.CallVoidMethod(editor, JNI.GetMethodID(editorClass, "apply", "()V"));
            MelonLogger.Msg("MK_REPACK_EXTRACTOR_SUPPRESSED prefs=" + prefsName);
        }
        catch (Exception ex)
        {
            MelonLogger.Msg("MK_REPACK_EXTRACTOR_SKIPPED " + ex.Message);
        }
    }

    private static void ImportExpansion()
    {
        static JObject Call(JObject obj, string name, string signature, params JValue[] args) => JNI.CallObjectMethod<JObject>(obj, JNI.GetMethodID(JNI.GetObjectClass(obj), name, signature), args);
        static string StringExtra(JObject intent, string name)
        {
            using var key = JNI.NewString(name);
            using var value = JNI.CallObjectMethod<JString>(intent, JNI.GetMethodID(JNI.GetObjectClass(intent), "getStringExtra", "(Ljava/lang/String;)Ljava/lang/String;"), new JValue(key));
            return value == null || !value.Valid() ? "" : JNI.GetJStringString(value);
        }

        using var unity = JNI.FindClass("com/unity3d/player/UnityPlayer");
        using var activity = JNI.GetStaticObjectField<JObject>(unity, JNI.GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;"));
        using var intent = Call(activity, "getIntent", "()Landroid/content/Intent;");
        var uri = StringExtra(intent, "minkyu.expansion");
        if (string.IsNullOrEmpty(uri))
            return;
        if (uri != "content://app.minkyu.manager.library/expansion")
            throw new InvalidDataException("Unexpected expansion provider");
        var sha = StringExtra(intent, "minkyu.expansion.sha256");
        if (sha.Length != 64 || !sha.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid expansion hash");
        using var directory = Call(activity, "getObbDir", "()Ljava/io/File;");
        using var path = JNI.CallObjectMethod<JString>(directory, JNI.GetMethodID(JNI.GetObjectClass(directory), "getAbsolutePath", "()Ljava/lang/String;"));
        var location = JNI.GetJStringString(path);
        Directory.CreateDirectory(location);
        var destination = Path.Combine(location, "main.637.com.prpr.musedash.obb");
        var verification = System.Diagnostics.Stopwatch.StartNew();
        if (Minkyu.Shared.LaunchFileVerification.Verify(destination, sha, 4L * 1024 * 1024 * 1024, out var receiptReused))
        {
            MelonLogger.Msg($"MK_BOOTSTRAP_OBB_READY reused=true verificationMs={verification.ElapsedMilliseconds} receiptReused={receiptReused}");
            return;
        }

        using var resolver = Call(activity, "getContentResolver", "()Landroid/content/ContentResolver;");
        using var uriClass = JNI.FindClass("android/net/Uri");
        using var uriString = JNI.NewString(uri);
        using var parsed = JNI.CallStaticObjectMethod<JObject>(uriClass, JNI.GetStaticMethodID(uriClass, "parse", "(Ljava/lang/String;)Landroid/net/Uri;"), new JValue(uriString));
        using var mode = JNI.NewString("r");
        using var parcel = Call(resolver, "openFileDescriptor", "(Landroid/net/Uri;Ljava/lang/String;)Landroid/os/ParcelFileDescriptor;", new JValue(parsed), new JValue(mode));
        if (JNI.ExceptionCheck())
        {
            var error = JNI.ExceptionOccurred();
            JNI.ExceptionClear();
            throw new IOException(error.GetMessage());
        }

        if (parcel == null || !parcel.Valid())
            throw new IOException("Manager did not grant expansion access");
        var fd = JNI.CallMethod<int>(parcel, JNI.GetMethodID(JNI.GetObjectClass(parcel), "detachFd", "()I"));
        if (fd < 0)
            throw new IOException("Expansion descriptor unavailable");
        var pending = destination + ".minkyu-pending";
        MelonLogger.Msg("MK_BOOTSTRAP_OBB_BEGIN");
        try
        {
            using (var handle = new SafeFileHandle((IntPtr)fd, true))
            using (var source = new FileStream(handle, FileAccess.Read))
            using (var output = File.Create(pending))
            {
                var buffer = new byte[128 * 1024];
                long total = 0;
                long reported = 0;
                int count;
                while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += count;
                    if (total > 4L * 1024 * 1024 * 1024)
                        throw new InvalidDataException("Expansion exceeds limit");
                    output.Write(buffer, 0, count);
                    if (total - reported >= 64L * 1024 * 1024)
                    {
                        reported = total;
                        LoadingProgress.Report($"Loading game data {total / 1024 / 1024} MB", 70);
                    }
                }

                if (total == 0)
                    throw new InvalidDataException("Empty expansion");
                output.Flush(true);
            }

            using (var imported = File.OpenRead(pending))
                if (!Convert.ToHexString(SHA256.HashData(imported)).Equals(sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Expansion hash mismatch");
            File.Move(pending, destination, true);
            MelonLogger.Msg("MK_BOOTSTRAP_OBB_READY reused=false");
        }
        finally
        {
            if (File.Exists(pending))
                File.Delete(pending);
            JNI.CallVoidMethod(parcel, JNI.GetMethodID(JNI.GetObjectClass(parcel), "close", "()V"));
        }
    }
}

public static class BootstrapEntrypoint
{
    public static void Install(string payload)
    {
        var assembly = System.Reflection.Assembly.Load(Convert.FromBase64String(payload));
        assembly.GetType("Minkyu.LoaderFixes.FirstRunBootstrap")!.GetMethod("CopyAssets")!.Invoke(null, null);
    }
}
