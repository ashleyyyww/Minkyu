using System.Security.Cryptography;

namespace Minkyu.Shared;

internal static class LaunchFileVerification
{
    // AppContext shares this process-only receipt across the early loader and mod contexts.
    // File identity checks avoid hashing the same large OBB twice during one launch.
    internal const string ReceiptKey = "Minkyu.ExpansionVerification.v1";
    private const string SidecarSuffix = ".minkyu-verified";

    internal static bool Verify(string path, string expectedSha, long maximumBytes, out bool reused)
    {
        reused = false;
        var file = new FileInfo(Path.GetFullPath(path));
        if (!file.Exists || file.Length <= 0 || file.Length > maximumBytes)
            return false;
        var length = file.Length;
        var modified = file.LastWriteTimeUtc.Ticks;
        var sha = expectedSha.ToLowerInvariant();
        if (reused = MatchesReceipt(file.FullName, sha, length, modified))
            return true;

        AppContext.SetData(ReceiptKey, null);
        using var stream = File.OpenRead(file.FullName);
        if (stream.Length != length)
            return false;
        var actualSha = Convert.ToHexString(SHA256.HashData(stream));
        file.Refresh();
        if (!actualSha.Equals(sha, StringComparison.OrdinalIgnoreCase) || !file.Exists || file.Length != length || file.LastWriteTimeUtc.Ticks != modified)
            return false;
        StoreReceipt(file.FullName, sha, length, modified);
        return true;
    }

    // The sidecar survives process death, so a normal launch trusts size and timestamp
    // instead of re-reading a two gigabyte expansion before Unity starts.
    private static bool MatchesReceipt(string fullPath, string sha, long length, long modified)
    {
        if (AppContext.GetData(ReceiptKey) is object[] receipt && receipt.Length == 4 &&
            receipt[0] is string verifiedPath && verifiedPath == fullPath &&
            receipt[1] is string verifiedSha && verifiedSha == sha &&
            receipt[2] is long verifiedLength && verifiedLength == length &&
            receipt[3] is long verifiedTime && verifiedTime == modified)
            return true;

        try
        {
            var sidecar = fullPath + SidecarSuffix;
            var stamp = new FileInfo(sidecar);
            if (!stamp.Exists || stamp.Length > 160)
                return false;
            var parts = File.ReadAllText(sidecar).Trim().Split(' ');
            if (parts.Length != 3 ||
                !long.TryParse(parts[1], out var stampLength) || stampLength != length ||
                !long.TryParse(parts[2], out var stampTime) || stampTime != modified ||
                !parts[0].Equals(sha, StringComparison.OrdinalIgnoreCase))
                return false;
            AppContext.SetData(ReceiptKey, new object[] { fullPath, sha, length, modified });
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void StoreReceipt(string fullPath, string sha, long length, long modified)
    {
        AppContext.SetData(ReceiptKey, new object[] { fullPath, sha, length, modified });
        try
        {
            var sidecar = fullPath + SidecarSuffix;
            File.WriteAllText(sidecar + ".pending", $"{sha} {length} {modified}");
            File.Move(sidecar + ".pending", sidecar, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
