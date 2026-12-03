using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Minkyu.Shared;

// Streaming verification keeps the working buffer at 64 KiB, regardless of bundle size.
// A stamp records the bundle that produced the current files, so a launch only re-hashes
// the 100+ MB of wrappers when the bundle changes or a file is missing or resized.
public static class BundledBindings
{
    public const string GameHash = "745f9bb6cc1337555d1c90b07af797469aa0cd23a63a182f90f6d5a4aaa9079f";
    private const string StampName = ".minkyu-bindings.stamp";
    private const string InventoryName = ".minkyu-bindings.inventory";
    public static void Install(Stream bundle, string destination, Action<int, int> progress)
    {
        using var zip = new ZipArchive(bundle, ZipArchiveMode.Read);
        var manifest = zip.GetEntry("manifest.tsv") ?? throw new InvalidDataException("Binding manifest missing.");
        if (manifest.Length > 128 * 1024 || zip.Entries.Count > 512)
            throw new InvalidDataException("Binding manifest exceeds limits.");
        string fingerprint;
        using (var hashing = manifest.Open())
            fingerprint = Convert.ToHexString(SHA256.HashData(hashing));
        using var reader = new StreamReader(manifest.Open(), Encoding.UTF8);
        if (reader.ReadLine() != GameHash)
            throw new InvalidDataException("Bindings target a different game build.");
        var records = new Dictionary<string, (long Size, string Hash)>(StringComparer.Ordinal);
        long total = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var fields = line.Split('\t');
            if (fields.Length != 3 || fields[0].IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || fields[0].StartsWith('.') ||
                !(fields[0].EndsWith(".dll", StringComparison.Ordinal) || fields[0].EndsWith(".db", StringComparison.Ordinal)) ||
                !long.TryParse(fields[1], out var size) || size <= 0 || size > 64L * 1024 * 1024 ||
                fields[2].Length != 64 || fields[2].Any(c => !char.IsAsciiHexDigit(c)) ||
                !records.TryAdd(fields[0], (size, fields[2])))
                throw new InvalidDataException("Invalid binding record.");
            total += size;
            if (total > 256L * 1024 * 1024) throw new InvalidDataException("Bindings exceed size limit.");
        }
        if (!records.ContainsKey("Assembly-CSharp.dll") || zip.Entries.Count != records.Count + 1 ||
            zip.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != zip.Entries.Count ||
            zip.Entries.Any(e => e.FullName != "manifest.tsv" && (!records.TryGetValue(e.FullName, out var record) || e.Length != record.Size)))
            throw new InvalidDataException("Binding bundle inventory differs from manifest.");
        Directory.CreateDirectory(destination);
        if (MatchesStamp(destination, fingerprint, records))
        {
            WriteInventory(destination, fingerprint, records);
            progress(records.Count, records.Count);
            return;
        }

        var staging = destination + ".minkyu-pending";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        try
        {
            int done = 0;
            foreach (var (name, record) in records)
            {
                var current = Path.Combine(destination, name);
                if (!Matches(current, record.Size, record.Hash))
                {
                    using (var input = zip.GetEntry(name)!.Open())
                    using (var output = File.Create(Path.Combine(staging, name)))
                    {
                        var buffer = new byte[64 * 1024];
                        long copied = 0;
                        int count;
                        while ((count = input.Read(buffer)) > 0)
                        {
                            copied += count;
                            if (copied > record.Size) throw new InvalidDataException("Oversized binding.");
                            output.Write(buffer, 0, count);
                        }
                        if (copied != record.Size) throw new InvalidDataException("Truncated binding.");
                        output.Flush(true);
                    }
                    if (!Matches(Path.Combine(staging, name), record.Size, record.Hash))
                        throw new InvalidDataException("Binding integrity check failed: " + name);
                }
                progress(++done, records.Count);
            }
            // Publish only after every staged file has passed verification.
            foreach (var path in Directory.GetFiles(staging))
                File.Move(path, Path.Combine(destination, Path.GetFileName(path)), true);
            WriteStamp(destination, fingerprint);
            WriteInventory(destination, fingerprint, records);
        }
        finally { Directory.Delete(staging, true); }
    }

    public const string GameIdentityName = ".minkyu-game-identity";

    /// <summary>
    /// Check installation identity and every wrapper's size before skipping installation.
    /// </summary>
    public static bool IsInstalled(string destination, string gameIdentity)
    {
        try
        {
            var stamp = Path.Combine(destination, StampName);
            if (!File.Exists(stamp))
                return false;
            var fingerprint = File.ReadAllText(stamp).Trim();
            if (fingerprint.Length != 64 || fingerprint.Any(c => !char.IsAsciiHexDigit(c)))
                return false;
            var identity = Path.Combine(destination, GameIdentityName);
            if (string.IsNullOrEmpty(gameIdentity) || !File.Exists(identity) || File.ReadAllText(identity).Trim() != gameIdentity)
                return false;
            var inventory = Path.Combine(destination, InventoryName);
            if (!File.Exists(inventory) || new FileInfo(inventory).Length > 128 * 1024) return false;
            using var reader = File.OpenText(inventory);
            if (reader.ReadLine() != fingerprint) return false;
            var names = new HashSet<string>(StringComparer.Ordinal);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var fields = line.Split('\t');
                if (fields.Length != 2 || fields[0].StartsWith('.') || fields[0].IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
                    !(fields[0].EndsWith(".dll", StringComparison.Ordinal) || fields[0].EndsWith(".db", StringComparison.Ordinal)) ||
                    !long.TryParse(fields[1], out var size) || size <= 0 || size > 64L * 1024 * 1024 ||
                    !names.Add(fields[0]) || names.Count > 512) return false;
                var file = new FileInfo(Path.Combine(destination, fields[0]));
                if (!file.Exists || file.Length != size) return false;
            }
            return names.Contains("Assembly-CSharp.dll");
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void WriteInventory(string destination, string fingerprint, Dictionary<string, (long Size, string Hash)> records)
    {
        var path = Path.Combine(destination, InventoryName);
        using (var writer = new StreamWriter(path + ".pending", false, new UTF8Encoding(false)))
        {
            writer.WriteLine(fingerprint);
            foreach (var (name, record) in records) writer.WriteLine(name + "\t" + record.Size);
        }
        File.Move(path + ".pending", path, true);
    }

    public static void RecordGameIdentity(string destination, string gameIdentity)
    {
        try
        {
            Directory.CreateDirectory(destination);
            File.WriteAllText(Path.Combine(destination, GameIdentityName), gameIdentity);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void ResetBindings(string destination)
    {
        try
        {
            if (Directory.Exists(destination))
                Directory.Delete(destination, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>True when every listed wrapper is present at its recorded size.</summary>
    private static bool MatchesStamp(string destination, string fingerprint, Dictionary<string, (long Size, string Hash)> records)
    {
        try
        {
            var stamp = Path.Combine(destination, StampName);
            if (!File.Exists(stamp) || File.ReadAllText(stamp).Trim() != fingerprint)
                return false;
            foreach (var (name, record) in records)
                if (!File.Exists(Path.Combine(destination, name)) || new FileInfo(Path.Combine(destination, name)).Length != record.Size)
                    return false;
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void WriteStamp(string destination, string fingerprint)
    {
        var stamp = Path.Combine(destination, StampName);
        var pending = stamp + ".pending";
        File.WriteAllText(pending, fingerprint);
        File.Move(pending, stamp, true);
    }

    private static bool Matches(string path, long size, string hash)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != size) return false;
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input)).Equals(hash, StringComparison.OrdinalIgnoreCase);
    }
}
