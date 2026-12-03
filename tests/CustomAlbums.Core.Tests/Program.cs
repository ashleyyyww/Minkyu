using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CustomAlbums.Core;
using Newtonsoft.Json;

var results = new List<object>();
var failures = 0;
var tempRoot = Path.Combine(Path.GetTempPath(), "CustomAlbums-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempRoot);
void Test(string name, Action run)
{
    var timer = Stopwatch.StartNew();
    try
    {
        run();
        results.Add(new { name, passed = true, milliseconds = timer.ElapsedMilliseconds });
        Console.WriteLine("PASS " + name);
    }
    catch (Exception ex)
    {
        failures++;
        results.Add(new { name, passed = false, error = ex.ToString(), milliseconds = timer.ElapsedMilliseconds });
        Console.WriteLine("FAIL " + name + ": " + ex.Message);
    }
}

void Assert(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}

void Reject(Action action)
{
    try
    {
        action();
    }
    catch (InvalidDataException)
    {
        return;
    }

    throw new Exception("Expected InvalidDataException");
}

string Zip(string name, params (string name, byte[] bytes)[] assets)
{
    var path = Path.Combine(tempRoot, name + ".mdm");
    using var file = File.Create(path);
    using var archive = new ZipArchive(file, ZipArchiveMode.Create);
    foreach (var asset in assets)
    {
        using var stream = archive.CreateEntry(asset.name).Open();
        stream.Write(asset.bytes);
    }

    return path;
}

byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value);
var validInfo = Utf8("{\"name\":\"Test\",\"bpm\":120,\"difficulty2\":\"7\",\"searchTags\":[\"test\"]}");
var validBms = Utf8("#PLAYER 3\n#GENRE scene_01\n#BPM 120\n#00014:0101\n#00154:0F0F\n");
var validMusic = new byte[] { 79, 103, 103, 83, 0, 0, 0, 0 };
(string, byte[])[] Valid() => new[] { ("info.json", validInfo), ("map2.bms", validBms), ("music.ogg", validMusic) };
try
{
    Test("out-of-order BPM and measure multipliers", () =>
    {
        var bms = BmsParser.Parse(Utf8("#BPM 120\n#GENRE scene_01\n#00214:01\n#00014:0001\n#00102:0.5\n#00114:0001\n#00008:0001\n#BPM01 240\n"));
        var notes = bms.Events.Where(e => e.Channel == "14").ToArray();
        Assert(notes[0].Seconds == 1m && notes[1].Seconds == 1.75m && notes[2].Seconds == 2m, "Expected 1, 1.75, 2 seconds");
    });
    Test("direct hexadecimal BPM and event ordering", () =>
    {
        var bms = BmsParser.Parse(Utf8("#BPM 120\n#GENRE scene_01\n#00114:01\n#00014:01\n#00015:0P\n#00003:F0\n"));
        Assert(bms.Events[0].Channel == "03" && bms.Events[1].Channel == "15", "Timing and lane events must precede notes.");
        Assert(bms.Events.Last().Seconds == 1m, "F0 is 240 BPM.");
    });
    Test("reject missing and invalid BPM references", () =>
    {
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#00008:ZZ\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 0\n#00014:01\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#00003:ZZ\n")));
    });
    Test("reject malformed pairs and STOP/random timing", () =>
    {
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#00014:001\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#00009:01\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#RANDOM 2\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#ELSE\n#00014:01\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#ELSEIF 2\n#00014:01\n")));
        Reject(() => BmsParser.Parse(Utf8("#BPM 120\n#00014:0101\n"), maxEvents: 1));
    });
    Test("game catalog can discard raw bytes and keep the same chart", () =>
    {
        var path = Zip("parsed-chart", Valid());
        using var normal = MdmArchive.Open(path);
        using var compact = MdmArchive.Open(path, new MdmReadOptions { KeepRawChartBytes = false });
        var chart = normal.Charts[2];
        var parsed = compact.Charts[2];
        Assert(chart.RawBytes.SequenceEqual(validBms) && parsed.RawBytes.Length == 0, "Raw byte retention option was ignored.");
        Assert(chart.Md5 == parsed.Md5 && chart.Events.Select(e => e.Seconds).SequenceEqual(parsed.Events.Select(e => e.Seconds)), "Chart content changed.");
    });
    Test("reject path traversal, rooted paths, symlinks and case collisions", () =>
    {
        foreach (var unsafeName in new[] { "../outside", "/rooted", "a\\b", "C:/absolute", "a/./b", "a//b", "a/../b", "a./b" }
        )
            Reject(() =>
            {
                using var ignored = MdmArchive.Open(Zip(Guid.NewGuid().ToString("N"), Valid().Concat(new[] { (unsafeName, new byte[] { 1 }) }).ToArray()));
            });
        Reject(() =>
        {
            using var ignored = MdmArchive.Open(Zip("duplicate", Valid().Concat(new[] { ("INFO.JSON", validInfo) }).ToArray()));
        });
        var path = Zip("symlink", Valid());
        using (var file = File.Open(path, FileMode.Open))
        using (var archive = new ZipArchive(file, ZipArchiveMode.Update))
            archive.GetEntry("info.json")!.ExternalAttributes = unchecked((int)0xA1FF0000);
        Reject(() =>
        {
            using var ignored = MdmArchive.Open(path);
        });
    });
    Test("enforce compressed, uncompressed, metadata and count limits", () =>
    {
        var path = Zip("limits", Valid());
        foreach (var options in new[]
        {
            new MdmReadOptions
            {
                MaxArchiveBytes = 5
            },
            new MdmReadOptions
            {
                MaxTotalUncompressedBytes = 5
            },
            new MdmReadOptions
            {
                MaxEntryBytes = 5
            },
            new MdmReadOptions
            {
                MaxMetadataBytes = 5
            },
            new MdmReadOptions
            {
                MaxEntries = 1
            },
            new MdmReadOptions
            {
                MaxChartBytes = 5
            }
        }
        )
            Reject(() =>
            {
                using var ignored = MdmArchive.Open(path, options);
            });
        var bomb = Zip("bomb", Valid().Concat(new[] { ("bomb.bin", new byte[100000]) }).ToArray());
        Reject(() =>
        {
            using var ignored = MdmArchive.Open(bomb, new MdmReadOptions { MaxCompressionRatio = 20 });
        });
    });
    Test("metadata numbers, comments and trailing commas", () =>
    {
        var info = Utf8("{ /* comment */ \"name\":\"Numeric\", \"bpm\":179.5, \"difficulty2\":9, \"hideBmsDifficulty\":3, }");
        using var archive = MdmArchive.Open(Zip("numeric", ("info.json", info), ("map2.bms", validBms), ("music.ogg", validMusic)));
        Assert(archive.Metadata.Bpm == "179.5" && archive.Metadata.Difficulties[2] == "9" && archive.Metadata.HiddenDifficulty == "3", "Numeric metadata not preserved.");
    });
    Test("reject corrupted CRC and encrypted central-directory flags", () =>
    {
        foreach (var delta in new[] { 8, 16 }
        )
        {
            var path = Zip("corrupt-" + delta, Valid());
            var bytes = File.ReadAllBytes(path);
            var central = -1;
            for (var i = 0; i + 46 < bytes.Length; i++)
                if (BitConverter.ToUInt32(bytes, i) == 0x02014b50)
                {
                    central = i;
                    break;
                }

            Assert(central >= 0, "Central directory not found in fixture.");
            bytes[central + delta] ^= 1;
            File.WriteAllBytes(path, bytes);
            Reject(() =>
            {
                using var ignored = MdmArchive.Open(path);
            });
        }
    });
    Test("reject ambiguous metadata and incorrect audio", () =>
    {
        foreach (var info in new[]
        {
            "{\"name\":\"A\",\"Name\":\"B\",\"difficulty2\":2}",
            "{\"name\":\"A\",\"name\":\"B\"}",
            "{\"name\":\"A\",\"difficulty2\":{}}",
            "{\"name\":\"A\",\"difficulty2\":2}{}"
        }
        )
            Reject(() =>
            {
                using var ignored = MdmArchive.Open(Zip(Guid.NewGuid().ToString("N"), ("info.json", Utf8(info)), ("map2.bms", validBms), ("music.ogg", validMusic)));
            });
        Reject(() =>
        {
            using var ignored = MdmArchive.Open(Zip("audio", ("info.json", validInfo), ("map2.bms", validBms), ("music.ogg", new byte[] { 1, 2, 3, 4 })));
        });
    });
    Test("read covers independently of charts and validate their contents", () =>
    {
        var cover = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX2QAAAAASUVORK5CYII=");
        var path = Zip("cover-only", ("cover.png", cover), ("map2.bms", Utf8("broken chart")));
        Assert(MdmArchive.ReadCover(path, cover.Length)!.SequenceEqual(cover), "Cover bytes differ.");
        Assert(MdmArchive.ReadCover(Zip("no-cover", Valid()), cover.Length) == null, "Missing cover should be empty.");
        Reject(() => MdmArchive.ReadCover(path, cover.Length - 1));
        Reject(() => MdmArchive.ReadCover(Zip("bad-cover", ("cover.png", new byte[24])), cover.Length));
        var bytes = File.ReadAllBytes(path);
        var central = bytes.AsSpan().IndexOf(new byte[] { 0x50, 0x4b, 0x01, 0x02 });
        Assert(central >= 0, "Central directory not found in fixture.");
        bytes[central + 16] ^= 1;
        File.WriteAllBytes(path, bytes);
        Reject(() => MdmArchive.ReadCover(path, cover.Length));
    });
    Test("legacy chart record hashes update without losing scores", () =>
    {
        const string hash = "abcdef1234567890abcdef1234567890";
        var path = Path.Combine(tempRoot, "chart-records.json");
        File.WriteAllText(path, JsonConvert.SerializeObject(new Dictionary<string, ChartRecord>
        {
            [hash.ToUpperInvariant()] = new ChartRecord { Score = 300, Accuracy = 99, Clears = 3, FullCombo = true }
        }));
        var records = new ChartRecords(path);
        Assert(records.Get(hash)?.Score == 300, "Legacy hash was not found.");
        records.RecordClear(hash, 200, 100, 20, 2, false);
        var record = new ChartRecords(path).Get(hash);
        Assert(record is { Score: 300, Accuracy: 100, Clears: 4, FullCombo: true }, "Score update lost existing data.");
    });
    Test("atomic persistent import, duplicate handling and interrupted input", () =>
    {
        var path = Zip("valid", Valid());
        var library = new AlbumLibrary(Path.Combine(tempRoot, "library"));
        string imported;
        using (var source = new NonSeekableStream(File.OpenRead(path)))
            imported = library.Import(source);
        using (var source = File.OpenRead(path))
            Assert(library.Import(source) == imported, "Duplicate import changed identity.");
        Assert(library.EnumeratePaths().Count() == 1, "Duplicate created another file.");
        using (var a = MdmArchive.Open(imported))
            Assert(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(imported)) && a.Id.Length == 64, "Import changed bytes.");
        var badSource = new MemoryStream(new byte[] { 1, 2, 3 });
        Reject(() => library.Import(badSource));
        Assert(!Directory.EnumerateFiles(library.RootDirectory, "*.pending").Any(), "Failed import left pending file.");
        var reopened = new AlbumLibrary(library.RootDirectory);
        Assert(reopened.EnumeratePaths().Count() == 1, "Import not persistent.");
        using var mdm = MdmArchive.Open(imported);
        using var asset = mdm.OpenAsset("map2.bms");
        using var output = new MemoryStream();
        asset.CopyTo(output);
        Assert(output.ToArray().SequenceEqual(validBms), "Raw BMS changed.");
    });
    Test("cancelled asset extraction preserves caller files and creates no partial output", () =>
    {
        var source = Zip("cancel-extract", ("info.json", validInfo), ("map2.bms", validBms), ("music.ogg", Utf8("OggSplaceholder")));
        using var archive = MdmArchive.Open(source);
        var target = Path.Combine(tempRoot, "cancelled-video.mp4");
        File.WriteAllText(target, "existing file");
        var cancellation = new CancellationToken(true);
        try { archive.ReadAssetBytes("music.ogg", 1024, cancellation); throw new Exception("Cancelled asset read decoded audio."); }
        catch (OperationCanceledException) { }
        try { archive.ExtractAsset("music.ogg", target, cancellation); throw new Exception("Cancellation ignored."); }
        catch (OperationCanceledException) { }
        Assert(File.ReadAllText(target) == "existing file", "Cancellation changed caller's file.");
        File.Delete(target);
        try { archive.ExtractAsset("music.ogg", target, cancellation); throw new Exception("Cancellation ignored."); }
        catch (OperationCanceledException) { }
        Assert(!File.Exists(target), "Cancelled extraction left a partial file.");
        archive.ExtractAsset("music.ogg", target, CancellationToken.None);
        Assert(File.ReadAllText(target) == "OggSplaceholder", "Non-cancelled extraction changed.");
    });
    Test("asset extraction preserves caller files and removes failed partial output", () =>
    {
        var sourcePath = Zip("extract", Valid());
        var targetPath = Path.Combine(tempRoot, "extracted.ogg");
        using (var archive = MdmArchive.Open(sourcePath))
        {
            archive.ExtractAsset("music.ogg", targetPath);
            Assert(File.ReadAllBytes(targetPath).SequenceEqual(validMusic), "Extracted audio changed.");
            try
            {
                archive.ExtractAsset("music.ogg", targetPath);
                throw new Exception("Existing output should not be overwritten.");
            }
            catch (IOException)
            {
            }

            Assert(File.ReadAllBytes(targetPath).SequenceEqual(validMusic), "Caller-owned file was changed.");
        }

        var bytes = File.ReadAllBytes(sourcePath);
        var signatureCount = 0;
        for (var i = 0; i + 46 < bytes.Length; i++)
            if (BitConverter.ToUInt32(bytes, i) == 0x02014b50 && ++signatureCount == 3)
            {
                bytes[i + 16] ^= 1;
                break;
            }

        File.WriteAllBytes(sourcePath, bytes);
        var failedPath = Path.Combine(tempRoot, "failed-extract.ogg");
        using var invalidAsset = MdmArchive.Open(sourcePath);
        Reject(() => invalidAsset.ReadAssetBytes("music.ogg", 1024 * 1024));
        Reject(() => invalidAsset.ExtractAsset("music.ogg", failedPath));
        Assert(!File.Exists(failedPath), "Partial extraction was left on disk.");
    });
    var sourceDirectory = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "charts");
    Directory.CreateDirectory(sourceDirectory);
    foreach (var path in Directory.EnumerateFiles(sourceDirectory, "*.mdm").Order(StringComparer.Ordinal))
        Test("real chart: " + Path.GetFileName(path), () =>
        {
            using var archive = MdmArchive.Open(path);
            Assert(archive.Charts.Count > 0 && archive.Metadata.Name.Length > 0, "No charts or metadata.");
            foreach (var chart in archive.Charts.Values)
            {
                Assert(chart.Events.Count > 0, "Empty chart.");
                for (var i = 1; i < chart.Events.Count; i++)
                    Assert(chart.Events[i].Seconds >= chart.Events[i - 1].Seconds, "Nonmonotonic event timing.");
                Assert(archive.ReadAssetBytes(chart.EntryName, 16 * 1024 * 1024).SequenceEqual(chart.RawBytes), "Chart bytes modified.");
            }

            using var rawZip = ZipFile.OpenRead(path);
            foreach (var name in new[] { archive.MusicEntry, archive.DemoEntry, archive.CoverEntry }.Where(n => n != null))
            {
                using var actual = archive.OpenAsset(name!);
                using var expected = rawZip.GetEntry(name!)!.Open();
                Assert(SHA256.HashData(actual).SequenceEqual(SHA256.HashData(expected)), "Asset bytes modified.");
            }
        });
}
finally
{
    var reportPath = args.Length > 1 ? args[1] : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "parser-tests.json"));
    Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
    File.WriteAllText(reportPath, JsonConvert.SerializeObject(new { timestampUtc = DateTime.UtcNow.ToString("O"), runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, total = results.Count, passed = results.Count - failures, failed = failures, scope = "Host parser, ZIP safety, lossless asset reads and import persistence. No Unity playback or Android execution.", results }, Formatting.Indented));
    Console.WriteLine("Report: " + reportPath);
    Directory.Delete(tempRoot, true);
}

return failures == 0 ? 0 : 1;
sealed class NonSeekableStream(Stream inner) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }
}
