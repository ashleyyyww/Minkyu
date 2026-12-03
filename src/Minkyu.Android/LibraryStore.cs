using Android.Content;
using CustomAlbums.Core;
using Newtonsoft.Json;
using System.IO.Compression;
using System.Security.Cryptography;
using Path = System.IO.Path;

namespace Minkyu.Manager;

public sealed class LibraryItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Difficulty { get; set; } = "";
    public long Bytes { get; set; }
}

public sealed class LibraryStore
{
    public const string ExpansionFileName = "main.637.com.prpr.musedash.obb";
    public const string EmbeddedExpansionPath = "assets/" + ExpansionFileName;
    public const string GamePackage = "com.prpr.musedash";
    public const string Authority = "app.minkyu.manager.library";
    private static readonly object Gate = new();
    private static readonly object MutationGate = new();
    private readonly string root;
    private string Index => Path.Combine(root, "library.json");
    public string ObjectDirectory => Path.Combine(root, "objects");
    public string ExpansionPath => Path.Combine(root, ExpansionFileName);
    public string ExpansionHashPath => Path.Combine(root, "expansion.sha256");
    public string CatalogPath => Path.Combine(root, "launch-catalog.json");
    public string PreparedApk => Path.Combine(Path.GetDirectoryName(root)!, "prepared", "MuseDash-Minkyu.apk");

    public LibraryStore(Context context)
    {
        root = Path.Combine(context.FilesDir!.AbsolutePath, "library");
        Directory.CreateDirectory(ObjectDirectory);
    }

    public List<LibraryItem> Read()
    {
        lock (Gate)
            return File.Exists(Index) ? JsonConvert.DeserializeObject<List<LibraryItem>>(File.ReadAllText(Index)) ?? new() : new();
    }

    public void Save(List<LibraryItem> items)
    {
        lock (Gate)
        {
            var pending = Index + ".pending";
            using (var output = File.Create(pending))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(items, Formatting.Indented));
                output.Write(bytes);
                output.Flush(true);
            }

            File.Move(pending, Index, true);
        }
    }

    public LibraryItem Import(Stream stream)
    {
        lock (MutationGate)
        {
            var items = Read();
            LibraryItem item = null!;
            var alreadyListed = false;
            var library = new AlbumLibrary(ObjectDirectory, new MdmReadOptions { KeepRawChartBytes = false });
            var path = library.Import(stream, archive =>
            {
                var existing = items.FirstOrDefault(i => i.Id == archive.Id);
                if (existing != null)
                {
                    item = existing;
                    alreadyListed = true;
                    return;
                }
                if (items.Count >= 256)
                    throw new InvalidDataException("Your library can have up to 256 songs.");
                item = new LibraryItem
                {
                    Id = archive.Id,
                    Name = archive.Metadata.Name,
                    Author = archive.Metadata.Author,
                    Difficulty = string.Join(" / ", archive.Metadata.Difficulties.Where(d => archive.Charts.ContainsKey(d.Key)).Select(d => d.Value))
                };
            });
            item.Bytes = new FileInfo(path).Length;
            if (!alreadyListed)
            {
                items.Add(item);
                Save(items);
            }
            return item;
        }
    }

    public (LibraryItem Item, bool Moved) ImportAndMove(Func<Stream> openSource, Func<bool> deleteSource)
    {
        lock (MutationGate)
        {
            LibraryItem item;
            using (var source = openSource())
                item = Import(source);
            try
            {
                using (var check = openSource())
                    if (!MatchesSource(check, item)) return (item, false);
                return (item, deleteSource());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return (item, false);
            }
        }
    }

    private static bool MatchesSource(Stream source, LibraryItem item)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long remaining = item.Bytes;
        while (remaining > 0)
        {
            var count = source.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (count == 0) return false;
            hash.AppendData(buffer, 0, count);
            remaining -= count;
        }
        return source.ReadByte() == -1
            && Convert.ToHexString(hash.GetHashAndReset()).Equals(item.Id, StringComparison.OrdinalIgnoreCase);
    }

    public void Remove(string id)
    {
        lock (MutationGate)
        {
            var previous = Read();
            var file = ChartPath(id);
            var items = previous.Where(i => i.Id != id).ToList();
            Save(items);
            try
            {
                // Preserve the song if publishing the updated index fails.
                if (File.Exists(file)) File.Delete(file);
            }
            catch
            {
                // Keep a refused deletion visible in the library.
                Save(previous);
                throw;
            }
        }
    }

    public string ChartPath(string id)
    {
        if (id.Length != 64 || id.Any(c => !char.IsAsciiHexDigit(c)) || id != id.ToLowerInvariant())
            throw new InvalidDataException("Invalid chart identity");
        return Path.Combine(ObjectDirectory, id + ".mdm");
    }

    public byte[]? Cover(LibraryItem item, CancellationToken cancellation = default)
        => MdmArchive.ReadCover(ChartPath(item.Id), 32 * 1024 * 1024, cancellation);

    public string CreateCatalog() => CreateCatalog(out _);

    public string CreateCatalog(out List<LibraryItem> items)
    {
        var session = Guid.NewGuid().ToString("N");
        items = Read();
        if (items.Count > 256)
            throw new InvalidDataException("Your library can have up to 256 songs.");
        var catalog = new
        {
            version = 1,
            session,
            albums = items.Select(i => new { id = i.Id, name = i.Name, uri = $"content://{Authority}/chart/{i.Id}" })
        };
        var pending = CatalogPath + ".pending";
        File.WriteAllText(pending, JsonConvert.SerializeObject(catalog));
        File.Move(pending, CatalogPath, true);
        return session;
    }

    public bool ImportBundledExpansion(ZipArchive apk, Action<string> progress, CancellationToken cancellation = default, Action<int>? percent = null)
    {
        var entry = apk.GetEntry(EmbeddedExpansionPath);
        if (entry == null)
            return false;
        if (entry.Length <= 0 || entry.Length > 4L * 1024 * 1024 * 1024)
            throw new InvalidDataException("Bundled game data has an invalid size.");
        using var source = entry.Open();
        ImportExpansion(source, progress, cancellation, total => percent?.Invoke((int)Math.Min(100, total * 100 / entry.Length)));
        return true;
    }

    public void ImportExpansion(Stream source, Action<string> progress, CancellationToken cancellation = default, Action<long>? copied = null)
    {
        var pending = ExpansionPath + ".pending";
        var pendingHash = ExpansionHashPath + ".pending";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            using (var output = File.Create(pending))
            {
                var buffer = new byte[128 * 1024];
                long total = 0;
                int count;
                long report = 0;
                while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    total += count;
                    if (total > 4L * 1024 * 1024 * 1024)
                        throw new InvalidDataException("Game data exceeds 4 GB.");
                    output.Write(buffer, 0, count);
                    hash.AppendData(buffer, 0, count);
                    copied?.Invoke(total);
                    if (total - report > 64 * 1024 * 1024)
                    {
                        report = total;
                        progress($"Copying game data · {total / 1024 / 1024:N0} MB");
                    }
                }

                if (total == 0)
                    throw new InvalidDataException("Game data is empty.");
                output.Flush(true);
            }

            cancellation.ThrowIfCancellationRequested();
            using (var archive = ZipFile.OpenRead(pending))
                if (!archive.Entries.Any(e => e.FullName.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Select the Muse Dash main.637 OBB archive.");
            File.WriteAllText(pendingHash, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
            File.Move(pending, ExpansionPath, true);
            File.Move(pendingHash, ExpansionHashPath, true);
        }
        finally
        {
            if (File.Exists(pending))
                File.Delete(pending);
            if (File.Exists(pendingHash))
                File.Delete(pendingHash);
        }
    }
}
