using System.IO.Compression;
using System.Text;
using Minkyu.Manager;
using Newtonsoft.Json.Linq;

var root = Path.Combine(Path.GetTempPath(), "MinkyuMoveTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var results = new List<object>();
var failures = 0;
void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

void Test(string name, Action action)
{
    try
    {
        action();
        results.Add(new { name, passed = true });
        Console.WriteLine("PASS " + name);
    }
    catch (Exception ex)
    {
        failures++;
        results.Add(new { name, passed = false, error = ex.ToString() });
        Console.WriteLine("FAIL " + name + " " + ex);
    }
}

LibraryStore Store(string name) => new(new Android.Content.Context(Path.Combine(root, name)));
byte[] Chart(string title)
{
    using var memory = new MemoryStream();
    using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
    {
        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }

        Add("info.json", new JObject { ["name"] = title, ["bpm"] = 120, ["difficulty2"] = "7" }.ToString());
        Add("map2.bms", "#PLAYER 3\n#BPM 120\n#00014:0101\n");
        Add("music.ogg", "OggSplaceholder");
    }

    return memory.ToArray();
}

try
{
Test("bundled 6.9.0 OBB imports without a separate file", () =>
{
    using var obbBytes = new MemoryStream();
    using (var obb = new ZipArchive(obbBytes, ZipArchiveMode.Create, true))
    using (var writer = new StreamWriter(obb.CreateEntry("test.bundle").Open()))
        writer.Write("asset fixture");
    using var apkBytes = new MemoryStream();
    using (var apk = new ZipArchive(apkBytes, ZipArchiveMode.Create, true))
    using (var target = apk.CreateEntry(LibraryStore.EmbeddedExpansionPath).Open())
        target.Write(obbBytes.ToArray());
    apkBytes.Position = 0;
    using var source = new ZipArchive(apkBytes, ZipArchiveMode.Read);
    var store = Store("bundled");
    Assert(store.ImportBundledExpansion(source, _ => { }), "Bundled OBB not detected.");
    Assert(File.ReadAllBytes(store.ExpansionPath).SequenceEqual(obbBytes.ToArray()), "OBB contents changed.");
    Assert(File.ReadAllText(store.ExpansionHashPath) == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(obbBytes.ToArray())).ToLowerInvariant(), "Expansion hash differs from the imported file.");
    Assert(Path.GetFileName(store.ExpansionPath) == "main.637.com.prpr.musedash.obb", "Incorrect build name.");
});
Test("APK without bundled data requests external data", () =>
{
    using var memory = new MemoryStream();
    using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true)) { }
    memory.Position = 0;
    using var source = new ZipArchive(memory, ZipArchiveMode.Read);
    Assert(!Store("external").ImportBundledExpansion(source, _ => { }), "Missing OBB reported as imported.");
});
Test("cancelled expansion import leaves no partial data", () =>
{
    var store = Store("cancelled-obb");
    using var source = new MemoryStream(new byte[32]);
    try
    {
        store.ImportExpansion(source, _ => { }, new CancellationToken(true));
        throw new Exception("Cancellation was ignored.");
    }
    catch (OperationCanceledException) { }
    Assert(!File.Exists(store.ExpansionPath) && !File.Exists(store.ExpansionPath + ".pending"), "Partial data retained.");
});
var bytes = Chart("Move test");
Test("move preserves validated app copy before removing source", () =>
{
    var store = Store("move");
    var source = Path.Combine(root, "download.mdm");
    File.WriteAllBytes(source, bytes);
    var result = store.ImportAndMove(() => File.OpenRead(source), () =>
    {
        var item = store.Read().Single();
        Assert(File.ReadAllBytes(store.ChartPath(item.Id)).SequenceEqual(bytes), "Source deleted before app copy was saved.");
        File.Delete(source);
        return true;
    });
    Assert(result.Moved && !File.Exists(source), "Source remained after move.");
    Assert(File.ReadAllBytes(store.ChartPath(result.Item.Id)).SequenceEqual(bytes), "Stored song changed.");
});
Test("invalid archive never deletes source", () =>
{
    var store = Store("invalid");
    var deleted = false;
    try
    {
        store.ImportAndMove(() => new MemoryStream(new byte[] { 1, 2, 3 }), () =>
        {
            deleted = true;
            return true;
        });
        throw new Exception("Invalid file accepted.");
    }
    catch (InvalidDataException)
    {
    }

    Assert(!deleted && store.Read().Count == 0, "Invalid source deleted or registered.");
});
Test("changed source is retained after successful import", () =>
{
    var store = Store("changed");
    var opened = 0;
    var deleted = false;
    var result = store.ImportAndMove(() => new MemoryStream(++opened == 1 ? bytes : Chart("Changed")), () =>
    {
        deleted = true;
        return true;
    });
    Assert(!result.Moved && !deleted && store.Read().Count == 1, "Changed source was deleted.");
});
Test("provider refusal retains app copy and reports source kept", () =>
{
    var store = Store("refused");
    var result = store.ImportAndMove(() => new MemoryStream(bytes), () => false);
    Assert(!result.Moved && File.Exists(store.ChartPath(result.Item.Id)), "Refused deletion lost imported song.");
    result = store.ImportAndMove(() => new MemoryStream(bytes), () => throw new UnauthorizedAccessException());
    Assert(!result.Moved && store.Read().Count == 1, "Access denial lost or duplicated song.");
});
Test("duplicate reimport moves source without duplicating app song", () =>
{
    var store = Store("duplicate");
    using (var stream = new MemoryStream(bytes))
        store.Import(stream);
    var removed = false;
    var result = store.ImportAndMove(() => new MemoryStream(bytes), () =>
    {
        removed = true;
        return true;
    });
    Assert(result.Moved && removed && store.Read().Count == 1, "Duplicate move did not deduplicate.");
    Assert(Directory.EnumerateFiles(store.ObjectDirectory, "*.mdm").Count() == 1, "Duplicate file retained.");
});
Test("delete removes stored mdm and catalog entry only", () =>
{
    var store = Store("delete");
    using var first = new MemoryStream(bytes);
    var item = store.Import(first);
    using var otherStream = new MemoryStream(Chart("Keep me"));
    var other = store.Import(otherStream);
    store.Remove(item.Id);
    Assert(!File.Exists(store.ChartPath(item.Id)), "Deleted song file remains.");
    Assert(store.Read().Single().Id == other.Id && File.Exists(store.ChartPath(other.Id)), "Other song was removed.");
    var catalog = store.CreateCatalog();
    Assert(JObject.Parse(File.ReadAllText(store.CatalogPath))["albums"]!.Count() == 1, "Deleted song in launch catalog.");
});
Test("failed index update never deletes the stored song", () =>
{
    var store = Store("remove-failure");
    using var input = new MemoryStream(bytes);
    var item = store.Import(input);
    var pendingIndex = Path.Combine(root, "remove-failure", "library", "library.json.pending");
    Directory.CreateDirectory(pendingIndex);
    try { store.Remove(item.Id); throw new Exception("Index write failure ignored."); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    Assert(File.Exists(store.ChartPath(item.Id)), "Song deleted before index was saved.");
    Assert(store.Read().Single().Id == item.Id, "Working index changed after failed save.");
});
if (OperatingSystem.IsWindows()) Test("refused file deletion restores the library entry", () =>
{
    var store = Store("remove-locked");
    using var input = new MemoryStream(bytes);
    var item = store.Import(input);
    using var locked = new FileStream(store.ChartPath(item.Id), FileMode.Open, FileAccess.Read, FileShare.None);
    try { store.Remove(item.Id); throw new Exception("Locked file deletion unexpectedly succeeded."); }
    catch (IOException) { }
    Assert(File.Exists(store.ChartPath(item.Id)) && store.Read().Single().Id == item.Id, "Refused deletion hid the song.");
});
Test("full library rejects a new song while retaining its source", () =>
{
    var store = Store("capacity");
    store.Save(Enumerable.Range(0, 256).Select(i => new LibraryItem { Id = i.ToString("x64"), Name = "Song " + i }).ToList());
    var deleted = false;
    try
    {
        store.ImportAndMove(() => new MemoryStream(bytes), () => { deleted = true; return true; });
        throw new Exception("Library limit ignored.");
    }
    catch (InvalidDataException) { }
    Assert(!Directory.EnumerateFiles(store.ObjectDirectory).Any(), "Rejected import left a chart on disk.");
    Assert(!deleted && store.Read().Count == 256, "Full library deleted the source or changed its index.");
    store.CreateCatalog();
});
Test("duplicate import still succeeds at the library limit", () =>
{
    var store = Store("capacity-duplicate");
    using var input = new MemoryStream(bytes);
    var item = store.Import(input);
    var items = store.Read();
    items.AddRange(Enumerable.Range(0, 255).Select(i => new LibraryItem { Id = i.ToString("x64"), Name = "Song " + i }));
    store.Save(items);
    using var duplicate = new MemoryStream(bytes);
    Assert(store.Import(duplicate).Id == item.Id && store.Read().Count == 256, "Duplicate rejected or registered twice.");
});
Test("old disabled songs migrate to ordinary library songs", () =>
{
    var store = Store("legacy");
    using var stream = new MemoryStream(bytes);
    var item = store.Import(stream);
    var index = Path.Combine(root, "legacy", "library", "library.json");
    var json = JArray.Parse(File.ReadAllText(index));
    json[0]!["Enabled"] = false;
    json[0]!["Collection"] = "Old group";
    File.WriteAllText(index, json.ToString());
    store.CreateCatalog();
    Assert(JObject.Parse(File.ReadAllText(store.CatalogPath))["albums"]!.Single()["id"]!.Value<string>() == item.Id, "Old disabled song stayed hidden.");
    store.Save(store.Read());
    var migrated = File.ReadAllText(index);
    Assert(!migrated.Contains("Enabled") && !migrated.Contains("Collection"), "Removed fields still saved.");
});
}
finally
{
var output = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(AppContext.BaseDirectory, "library-tests.json");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output, Newtonsoft.Json.JsonConvert.SerializeObject(new { passed = results.Count - failures, failed = failures, androidDocumentProviderTested = false, tests = results }, Newtonsoft.Json.Formatting.Indented));
Console.WriteLine($"RESULT passed={results.Count - failures} failed={failures}");
Directory.Delete(root, true);
}
return failures == 0 ? 0 : 1;
