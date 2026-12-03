using System.IO.Compression;
using Minkyu.Manager;

internal static class CompatibilityChecks
{
    internal static async Task Run(string source, string assets, string root)
    {
        Directory.CreateDirectory(root);
        if (ApkPreparation.SelectLoaderDexPath(new[] { "classes.dex", "classes5.dex", "classes6.dex" }) != "classes7.dex") throw new Exception("DEX collision not avoided.");
        Console.WriteLine("PASS chooses an unused DEX slot");
        var fixture = Path.Combine(root, "provider-repack.apk");
        if (File.Exists(fixture)) File.Delete(fixture);
        var extra = new byte[] { 100, 101, 120, 10, 48, 51, 53, 0 }; // Synthetic preservation fixture; never installed.
        using (var original = ZipFile.OpenRead(source))
        using (var output = ZipFile.Open(fixture, ZipArchiveMode.Create))
        {
            foreach (var entry in original.Entries)
            {
                if (entry.FullName == LibraryStore.EmbeddedExpansionPath || entry.FullName.StartsWith("META-INF/") || entry.FullName.EndsWith('/')) continue;
                using var input = entry.Open();
                using var target = output.CreateEntry(entry.FullName, CompressionLevel.NoCompression).Open();
                input.CopyTo(target);
            }
            using var added = output.CreateEntry("classes5.dex").Open();
            added.Write(extra);
        }
        var context = new Android.Content.Context(Path.Combine(root, "manager"), assets);
        var prepared = await ApkPreparation.PrepareAsync(context, fixture, _ => { });
        using (var apk = ZipFile.OpenRead(prepared))
        using (var payload = ZipFile.OpenRead(Path.Combine(assets, "loader-payload.zip")))
        {
            using var existing = apk.GetEntry("classes5.dex")!.Open();
            using var memory = new MemoryStream(); existing.CopyTo(memory);
            if (!memory.ToArray().SequenceEqual(extra)) throw new Exception("Provider DEX was overwritten.");
            using var moved = apk.GetEntry("classes6.dex")!.Open();
            using var bundled = payload.GetEntry("classes5.dex")!.Open();
            using var movedBytes = new MemoryStream(); moved.CopyTo(movedBytes);
            using var bundleBytes = new MemoryStream(); bundled.CopyTo(bundleBytes);
            if (!movedBytes.ToArray().SequenceEqual(bundleBytes.ToArray())) throw new Exception("Relocated loader DEX differs.");
        }
        Console.WriteLine("PASS prepares a repack with an existing fifth DEX, preserving both DEX files");
        using (var archive = ZipFile.Open(fixture, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("assets/bin/Data/Managed/Metadata/global-metadata.dat")!;
            using var input = entry.Open(); using var memory = new MemoryStream(); input.CopyTo(memory); input.Dispose(); entry.Delete();
            var bytes = memory.ToArray(); bytes[^1] ^= 1;
            using var changed = archive.CreateEntry("assets/bin/Data/Managed/Metadata/global-metadata.dat").Open(); changed.Write(bytes);
        }
        var repaired = await ApkPreparation.PrepareAsync(context, fixture, _ => { });
        using (var output = ZipFile.OpenRead(repaired))
        using (var original = ZipFile.OpenRead(source))
        {
            var name = "assets/bin/Data/Managed/Metadata/global-metadata.dat";
            using var fixedInput = output.GetEntry(name)!.Open();
            using var originalInput = original.GetEntry(name)!.Open();
            if (!System.Security.Cryptography.SHA256.HashData(fixedInput).SequenceEqual(System.Security.Cryptography.SHA256.HashData(originalInput))) throw new Exception("Repaired metadata differs.");
        }
        Console.WriteLine("PASS provider-modified 6.9.0 metadata is replaced with verified canonical files");
        using (var archive = ZipFile.Open(fixture, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("AndroidManifest.xml")!;
            using var input = entry.Open();
            var manifest = QuestPatcher.Axml.AxmlLoader.LoadDocument(input); input.Dispose(); entry.Delete();
            manifest.Attributes.Single(a => a.Name == "versionName").Value = "6.8.0";
            using var changed = archive.CreateEntry("AndroidManifest.xml").Open();
            QuestPatcher.Axml.AxmlSaver.SaveDocument(changed, manifest);
        }
        try { await ApkPreparation.PrepareAsync(context, fixture, _ => { }); throw new Exception("Different release was repaired as 6.9.0."); }
        catch (InvalidDataException ex) when (ex.Message.StartsWith("Unsupported or damaged APK member:")) { }
        Console.WriteLine("PASS a different release is not repaired as 6.9.0");

    }
}
