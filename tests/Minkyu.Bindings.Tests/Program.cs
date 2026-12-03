using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Minkyu.Shared;
var root = Path.Combine(Path.GetTempPath(), "MinkyuBindings-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
int failures = 0, passed = 0;
void Test(string name, Action test) { try { test(); passed++; Console.WriteLine("PASS " + name); } catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + " " + ex); } }
void Assert(bool ok, string why) { if (!ok) throw new Exception(why); }
byte[] Bundle(string name = "Assembly-CSharp.dll", bool corrupt = false, bool wrongBuild = false, bool extra = false, string dataText = "binding fixture")
{
    using var memory = new MemoryStream();
    using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
    {
        var data = Encoding.UTF8.GetBytes(dataText);
        var hash = Convert.ToHexString(SHA256.HashData(data));
        using (var writer = new StreamWriter(zip.CreateEntry("manifest.tsv").Open()))
            writer.WriteLine((wrongBuild ? new string('0',64) : BundledBindings.GameHash) + "\n" + name + "\t" + data.Length + "\t" + hash);
        if (corrupt) data[0] ^= 1;
        using (var output = zip.CreateEntry(name).Open()) output.Write(data);
        if (extra) using (zip.CreateEntry("extra.dll").Open()) { }
    }
    return memory.ToArray();
}
void Install(byte[] data, string directory) { using var source = new MemoryStream(data); BundledBindings.Install(source,directory,(_,_)=>{}); }
void Rejected(byte[] data, string directory) { try { Install(data,directory); throw new Exception("Invalid bundle accepted."); } catch (InvalidDataException) { } }
try
{
Test("installs and reuses verified bindings", () => {
    var dir=Path.Combine(root,"valid"); Install(Bundle(),dir);
    var path=Path.Combine(dir,"Assembly-CSharp.dll"); var time=File.GetLastWriteTimeUtc(path);
    Install(Bundle(),dir); Assert(File.GetLastWriteTimeUtc(path)==time,"Valid file rewritten.");
});
Test("repairs corrupt cache", () => { var dir=Path.Combine(root,"repair"); Install(Bundle(),dir); File.WriteAllText(Path.Combine(dir,"Assembly-CSharp.dll"),"bad"); Install(Bundle(),dir); Assert(File.ReadAllText(Path.Combine(dir,"Assembly-CSharp.dll"))=="binding fixture","Not repaired."); });
Test("repairs a same-size corrupted file the stamp cannot see", () => { var dir=Path.Combine(root,"samesize"); Install(Bundle(),dir); var path=Path.Combine(dir,"Assembly-CSharp.dll"); var bytes=File.ReadAllBytes(path); bytes[0]^=1; File.WriteAllBytes(path,bytes); File.Delete(Path.Combine(dir,".minkyu-bindings.stamp")); Install(Bundle(),dir); Assert(File.ReadAllText(path)=="binding fixture","Same-size corruption survived."); });
Test("IsInstalled reports a usable cache and rejects an empty one", () => {
    var dir=Path.Combine(root,"detect");
    Assert(!BundledBindings.IsInstalled(dir,"id"),"Empty folder reported as installed.");
    Install(Bundle(),dir);
    BundledBindings.RecordGameIdentity(dir,"id");
    Assert(BundledBindings.IsInstalled(dir,"id"),"Completed install not detected.");
    File.Delete(Path.Combine(dir,"Assembly-CSharp.dll"));
    Assert(!BundledBindings.IsInstalled(dir,"id"),"Missing wrapper still reported as installed.");
    Assert(!BundledBindings.IsInstalled(dir,"other"),"Stale identity reported as installed.");
});
Test("second launch skips rehashing when nothing changed", () => {
    var dir=Path.Combine(root,"fast"); Install(Bundle(),dir);
    var path=Path.Combine(dir,"Assembly-CSharp.dll");
    File.SetLastWriteTimeUtc(path,new DateTime(2001,1,1,0,0,0,DateTimeKind.Utc));
    var stamp=Path.Combine(dir,".minkyu-bindings.stamp");
    Assert(File.Exists(stamp),"Stamp not written.");
    Install(Bundle(),dir);
    Assert(File.GetLastWriteTimeUtc(path)==new DateTime(2001,1,1,0,0,0,DateTimeKind.Utc),"File was re-verified and rewritten.");
});
Test("stamp for another bundle reinstalls", () => {
    var dir=Path.Combine(root,"stale"); Install(Bundle(),dir);
    File.WriteAllText(Path.Combine(dir,".minkyu-bindings.stamp"),new string('0',64));
    Install(Bundle(),dir);
    Assert(File.ReadAllText(Path.Combine(dir,".minkyu-bindings.stamp"))!=new string('0',64),"Stale stamp kept.");
});
Test("rejects hash mismatch without replacing working files", () => { var dir=Path.Combine(root,"bad"); Install(Bundle(),dir); Rejected(Bundle(corrupt:true, dataText:"replacement binding fixture"),dir); Assert(File.ReadAllText(Path.Combine(dir,"Assembly-CSharp.dll"))=="binding fixture","Working cache lost."); Assert(!Directory.Exists(dir+".minkyu-pending"),"Staging remains."); });
Test("rejects wrong game build", () => Rejected(Bundle(wrongBuild:true),Path.Combine(root,"wrong")));
Test("rejects traversal", () => Rejected(Bundle(name:"../Assembly-CSharp.dll"),Path.Combine(root,"traversal")));
Test("rejects unlisted files", () => Rejected(Bundle(extra:true),Path.Combine(root,"extra")));
Test("recovers interrupted staging", () => { var dir=Path.Combine(root,"interrupted"); Directory.CreateDirectory(dir+".minkyu-pending"); File.WriteAllText(Path.Combine(dir+".minkyu-pending","partial"),"bad"); Install(Bundle(),dir); Assert(File.Exists(Path.Combine(dir,"Assembly-CSharp.dll")),"No recovery."); });
if (args.Length > 0) Test("installs actual 6.9.0 bundle", () => { using var source=File.OpenRead(args[0]); var dir=Path.Combine(root,"actual"); BundledBindings.Install(source,dir,(_,_)=>{}); Assert(Directory.GetFiles(dir,"*.dll").Length>=121 && File.Exists(Path.Combine(dir,"UnityEngine.CoreModule.dll")),"Incomplete Android wrappers."); });
Test("legacy cache without inventory is rechecked once", () => {
    var dir=Path.Combine(root,"legacy"); Install(Bundle(),dir); BundledBindings.RecordGameIdentity(dir,"id");
    File.Delete(Path.Combine(dir,".minkyu-bindings.inventory"));
    Assert(!BundledBindings.IsInstalled(dir,"id"),"Legacy cache accepted without inventory.");
    Install(Bundle(),dir); Assert(BundledBindings.IsInstalled(dir,"id"),"Inventory not migrated.");
});
if (args.Length > 0) Test("detects a missing or truncated secondary wrapper", () => {
    using var source=File.OpenRead(args[0]); var dir=Path.Combine(root,"secondary"); BundledBindings.Install(source,dir,(_,_)=>{});
    BundledBindings.RecordGameIdentity(dir,"id"); Assert(BundledBindings.IsInstalled(dir,"id"),"Valid cache rejected.");
    var path=Path.Combine(dir,"UnityEngine.CoreModule.dll"); var content=File.ReadAllBytes(path);
    File.Delete(path); Assert(!BundledBindings.IsInstalled(dir,"id"),"Missing Unity wrapper accepted.");
    File.WriteAllBytes(path,content[..^1]); Assert(!BundledBindings.IsInstalled(dir,"id"),"Truncated Unity wrapper accepted.");
    File.WriteAllBytes(path,content); Assert(BundledBindings.IsInstalled(dir,"id"),"Repaired cache rejected.");
});
}
finally { Directory.Delete(root,true); }
Console.WriteLine($"RESULT passed={passed} failed={failures}"); return failures==0?0:1;
