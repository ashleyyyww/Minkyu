using System.Text;
using Android.Content;
using Android.OS;
using Java.IO;
using File = System.IO.File;
using StringBuilder = System.Text.StringBuilder;

namespace Minkyu.Manager;

internal static class Diagnostics
{
    private const string GamePackage = "com.prpr.musedash";
    private const string TimestampFormat = "yyyy-MM-dd HH-mm-ss";
    private const int SectionLimit = 28_000;

    internal static string CreateReport(Context context)
    {
        var text = new StringBuilder();
        text.AppendLine("Minkyu diagnostics");
        text.AppendLine("Generated: " + DateTime.Now.ToString(TimestampFormat));
        text.AppendLine("Minkyu version: " + context.PackageManager?.GetPackageInfo(context.PackageName!, 0)?.VersionName);
        text.AppendLine("Android: " + Build.VERSION.Release + " (SDK " + (int)Build.VERSION.SdkInt + ")");
        text.AppendLine("Device: " + Build.Manufacturer + " " + Build.Model);
        text.AppendLine("Game installed: " + (context.PackageManager?.GetLaunchIntentForPackage(GamePackage) != null));
        text.AppendLine();

        AppendSection(text, "Minkyu app log", ReadLogcat("main", "Minkyu:I", "*:S"));
        AppendSection(text, "Android crash buffer", ReadLogcat("crash", "*:V"));
        AppendSection(text, "MelonLoader log", ReadMelonLog(context, "MelonLoader.log"));
        AppendSection(text, "Full game log", ReadLatestGameLog(context));
        AppendSection(text, "Installed files", ListFiles(context));

        // Leave room for clipboard IPC overhead, even with very large game logs.
        const int clipboardLimit = 150_000;
        var report = text.ToString();
        return report.Length <= clipboardLimit ? report : report[..clipboardLimit] + "\n... trimmed ...";
    }

    private static string ReadLogcat(string bufferName, params string[] filters)
    {
        try
        {
            using var process = Java.Lang.Runtime.GetRuntime()?.Exec(["logcat", "-d", "-b", bufferName, "-t", "1000", "-v", "time", ..filters]);
            if (process == null)
                return "<logcat unavailable>";
            using var reader = new BufferedReader(new InputStreamReader(process.InputStream!));
            var buffer = new StringBuilder();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                buffer.AppendLine(line);
                if (buffer.Length > SectionLimit * 2)
                    buffer.Remove(0, buffer.Length - SectionLimit - 1);
            }

            return buffer.Length == 0 ? "<empty>" : buffer.ToString();
        }
        catch (Exception ex)
        {
            return "<logcat failed: " + ex.Message + ">";
        }
    }

    private static string ReadMelonLog(Context context, string name)
    {
        foreach (var path in new[]
        {
            "/storage/emulated/0/MelonLoader/" + GamePackage + "/MelonLoader/Logs/" + name,
            "/storage/emulated/0/MelonLoader/" + GamePackage + "/MelonLoader/Logs/Latest.log"
        })
        {
            try
            {
                if (File.Exists(path))
                    return ReadLogTail(path);
            }
            catch (Exception ex)
            {
                return "<could not read " + path + ": " + ex.Message + ">";
            }
        }

        return "<not found>";
    }

    private static string ReadLatestGameLog(Context context)
    {
        try
        {
            var root = new Java.IO.File("/storage/emulated/0/Android/data/" + GamePackage + "/files/Logs");
            if (!root.Exists())
                return "<not found>";
            var newest = root.ListFiles()?
                .Where(f => f.IsFile)
                .OrderByDescending(f => f.LastModified())
                .FirstOrDefault();
            return newest == null ? "<not found>" : ReadLogTail(newest.AbsolutePath);
        }
        catch (Exception ex)
        {
            return "<could not read game log: " + ex.Message + ">";
        }
    }

    private static string ListFiles(Context context)
    {
        var text = new StringBuilder();
        try
        {
            var files = context.FilesDir!.AbsolutePath;
            text.AppendLine("files: " + files);
            foreach (var path in Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories).Take(200))
                text.AppendLine("  " + path[(files.Length + 1)..] + "  " + new FileInfo(path).Length);
        }
        catch (Exception ex)
        {
            text.AppendLine("<listing failed: " + ex.Message + ">");
        }

        return text.ToString();
    }

    private static string ReadLogTail(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        const int maxBytes = 64 * 1024;
        var trimmed = input.Length > maxBytes;
        if (trimmed) input.Seek(-maxBytes, SeekOrigin.End);
        // Limit the read even when the game is still appending to the file.
        var bytes = new byte[maxBytes];
        var count = 0;
        int read;
        while (count < bytes.Length && (read = input.Read(bytes, count, bytes.Length - count)) > 0) count += read;
        var text = Encoding.UTF8.GetString(bytes, 0, count);
        if (trimmed)
        {
            var newline = text.IndexOf('\n');
            if (newline >= 0) text = text[(newline + 1)..];
            text = "... earlier entries trimmed ...\n" + text;
        }
        return text;
    }

    private static void AppendSection(StringBuilder text, string title, string body)
    {
        text.AppendLine("===== " + title + " =====");
        // Keep every section represented and retain the most recent log entries.
        if (body.Length > SectionLimit) body = "... earlier entries trimmed ...\n" + body[^SectionLimit..];
        text.AppendLine(string.IsNullOrWhiteSpace(body) ? "<empty>" : body);
        text.AppendLine();
    }

}
