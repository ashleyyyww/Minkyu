using System.IO.Compression;
using Minkyu.Manager;
if (args.Length == 4 && args[0] == "--compat") { await CompatibilityChecks.Run(args[1], args[2], args[3]); return; }
if (args.Length != 3) throw new ArgumentException("Supply source APK, payload directory and output directory.");
var context = new Android.Content.Context(Path.GetFullPath(args[2]), Path.GetFullPath(args[1]));
var progress = new List<int>();
var prepared = await ApkPreparation.PrepareAsync(context, args[0], Console.WriteLine, progress: progress.Add);
if (progress.Count < 10 || progress.Last() != 100 || progress.Zip(progress.Skip(1)).Any(p => p.First > p.Second)) throw new Exception("Preparation progress is missing or moves backwards.");
using var apk = ZipFile.OpenRead(prepared);
if (apk.GetEntry(LibraryStore.EmbeddedExpansionPath) != null) throw new Exception("Bundled OBB was duplicated into prepared APK.");
using (var marker = new StreamReader(apk.GetEntry("assets/lemon_patch_date.txt")!.Open()))
    if ((DateTimeOffset.UtcNow - DateTimeOffset.Parse(marker.ReadToEnd())).Duration() > TimeSpan.FromMinutes(5)) throw new Exception("Native cache timestamp is stale.");
using (var manifestStream = apk.GetEntry("AndroidManifest.xml")!.Open())
using (var bytes = new MemoryStream())
{
    manifestStream.CopyTo(bytes); bytes.Position = 0;
    var manifest = QuestPatcher.Axml.AxmlLoader.LoadDocument(bytes);
    var activities = manifest.Children.Single(e => e.Name == "application").Children.Where(e => e.Name == "activity").ToList();
    foreach (var name in new[] { "app.minkyu.loader.BootstrapActivity", "app.minkyu.loader.LoadingActivity" })
        if (!activities.Any(e => e.Attributes.Any(a => a.Name == "name" && a.Value as string == name))) throw new Exception("Startup activity missing: " + name);
    if (!activities.Single(e => e.Attributes.Any(a => a.Name == "name" && a.Value as string == "app.minkyu.loader.BootstrapActivity")).Children.Any(e => e.Name == "intent-filter")) throw new Exception("Preflight must own the launcher entry.");
}
var store = new LibraryStore(context);
if (!File.Exists(store.ExpansionPath) || !File.Exists(store.ExpansionHashPath)) throw new Exception("Game data missing.");
if (!ApkPreparation.HasCurrentPreparedApk(context)) throw new Exception("Prepared APK receipt missing.");
Console.WriteLine("PASS full APK validation, embedded OBB extraction, loader injection, signing and prepared output verification");
Console.WriteLine(prepared);
