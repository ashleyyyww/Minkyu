using CustomAlbums.Core;
using Newtonsoft.Json;
using UnityEngine;

namespace CustomAlbums.Android;

internal sealed class AlbumRecord
{
    internal MdmArchive Archive { get; init; }
    internal long SourceLength { get; init; }
    internal DateTime SourceModified { get; init; }
    public string Path { get; init; }
    public string Id { get; init; }
    public int Index { get; init; }
    public string AssetPrefix => AlbumCatalog.AssetStem + Id;
    public string Uid => "999-" + Index;
    public AlbumMetadata Metadata { get; init; }
    public IReadOnlyDictionary<int, BmsChart> Charts { get; init; }

    internal void CheckUnchanged()
    {
        var file = new FileInfo(Path);
        if (!file.Exists || file.Length != SourceLength || file.LastWriteTimeUtc != SourceModified)
            throw new InvalidDataException("Custom album changed after registration; restart the game to reload it");
    }

    internal byte[] ReadAsset(string name, int maxBytes, CancellationToken cancellation = default)
    {
        lock (Archive)
        {
            cancellation.ThrowIfCancellationRequested();
            CheckUnchanged();
            return Archive.ReadAssetBytes(name, maxBytes, cancellation);
        }
    }
}

internal static class AlbumCatalog
{
    internal const string AssetStem = "album_android_";
    private static readonly Dictionary<string, AlbumRecord> byHash = new(StringComparer.Ordinal);
    public const string AlbumJson = "ALBUM1000";
    public const string PackageUid = "music_package_999";
    public static readonly List<AlbumRecord> Albums = new();
    public static string Root { get; private set; }

    public static void Load()
    {
        Root = System.IO.Path.Combine(Application.persistentDataPath, "CustomAlbums");
        var inbox = System.IO.Path.Combine(Root, "Inbox");
        Directory.CreateDirectory(inbox);
        var options = new MdmReadOptions { KeepRawChartBytes = false };
        var library = new AlbumLibrary(System.IO.Path.Combine(Root, "Library"), options);
        var managedPaths = MinkyuLibraryBridge.Load(Root);
        foreach (var file in Directory.EnumerateFiles(inbox, "*.mdm"))
        {
            try
            {
                using var stream = File.OpenRead(file);
                library.Import(stream);
            }
            catch (Exception ex)
            {
                Mod.Log.Error("Import rejected " + System.IO.Path.GetFileName(file) + ": " + ex.Message);
            }
        }

        var indexPath = System.IO.Path.Combine(Root, "uid-index.json");
        var index = File.Exists(indexPath) ? JsonConvert.DeserializeObject<Dictionary<string, int>>(File.ReadAllText(indexPath)) ?? new() : new Dictionary<string, int>();
        var next = index.Count == 0 ? 0 : checked(index.Values.Max() + 1);
        byHash.Clear();
        foreach (var album in Albums) album.Archive.Dispose();
        Albums.Clear();
        foreach (var file in library.EnumeratePaths().Concat(managedPaths).OrderBy(x => x, StringComparer.Ordinal))
        {
            MdmArchive archive = null;
            try
            {
                archive = MdmArchive.Open(file, options);
                if (byHash.ContainsKey(archive.Id)) continue;
                if (!index.TryGetValue(archive.Id, out var id))
                    index[archive.Id] = id = next++;
                var source = new FileInfo(file);
                var album = new AlbumRecord { Path = file, Archive = archive, SourceLength = source.Length, SourceModified = source.LastWriteTimeUtc,
                    Id = archive.Id, Index = id, Metadata = archive.Metadata, Charts = archive.Charts };
                byHash.Add(archive.Id, album);
                Albums.Add(album);
                archive = null; // AlbumRecord owns the archive.
            }
            catch (Exception ex)
            {
                Mod.Log.Error("Library entry rejected: " + ex.Message);
            }
            finally { archive?.Dispose(); }
        }

        var temporary = indexPath + ".pending";
        File.WriteAllText(temporary, JsonConvert.SerializeObject(index, Formatting.Indented));
        File.Move(temporary, indexPath, true);
        Mod.Log.Msg("CA_LIBRARY_READY albums=" + Albums.Count + " inbox=" + inbox);
    }

    public static AlbumRecord FindAsset(string name)
    {
        const int hashLength = 64;
        var separator = AssetStem.Length + hashLength;
        if (name.Length <= separator || name[separator] != '_' || !name.StartsWith(AssetStem, StringComparison.Ordinal))
            return null;
        return byHash.GetValueOrDefault(name.Substring(AssetStem.Length, hashLength));
    }
}
