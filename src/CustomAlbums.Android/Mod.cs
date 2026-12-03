using MelonLoader;

[assembly: MelonInfo(typeof(CustomAlbums.Android.Mod), "CustomAlbums Android", "0.1.0", "CustomAlbums Android contributors")]
namespace CustomAlbums.Android;

public sealed class Mod : MelonMod
{
    public static bool DialogueEnabled { get; set; }

    public static string GetAlbumPath(string uid) => AlbumCatalog.Albums.FirstOrDefault(a => a.Uid == uid)?.Path;

    public static T ReadAlbum<T>(string uid, Func<CustomAlbums.Core.MdmArchive, T> reader)
    {
        var album = AlbumCatalog.Albums.FirstOrDefault(a => a.Uid == uid)
            ?? throw new FileNotFoundException("Custom album unavailable");
        using var archive = CustomAlbums.Core.MdmArchive.Open(album.Path);
        return reader(archive);
    }

    public static byte[] ReadAlbumAsset(string uid, string name, int maxBytes) => ReadAlbum(uid, archive => archive.ReadAssetBytes(name, maxBytes));

    public static CustomAlbums.Core.ChartRecord GetPersonalBest(string uid, int difficulty) => CustomRecords.Get(uid, difficulty);

    public static string GetChartHash(string uid, int difficulty)
    {
        var album = AlbumCatalog.Albums.FirstOrDefault(a => a.Uid == uid);
        return album != null && album.Charts.TryGetValue(difficulty, out var chart) ? chart.Md5 : null;
    }

    internal static bool Ready { get; private set; }
    internal static MelonLogger.Instance Log { get; private set; }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        if (!Ready) return;
        UnityEngine.AndroidJavaClass unity = null, overlay = null;
        UnityEngine.AndroidJavaObject activity = null;
        try
        {
            unity = new UnityEngine.AndroidJavaClass("com.unity3d.player.UnityPlayer");
            activity = unity.GetStatic<UnityEngine.AndroidJavaObject>("currentActivity");
            overlay = new UnityEngine.AndroidJavaClass("app.minkyu.loader.LoadingOverlay");
            overlay.CallStatic("hide", activity);
            LoggerInstance.Msg("MK_LOADING_COMPLETE scene=" + sceneName);
        }
        catch (Exception ex) { LoggerInstance.Warning("MK_LOADING_UI " + ex.Message); }
        finally
        {
            ReleaseJava(overlay);
            ReleaseJava(activity);
            ReleaseJava(unity);
        }
    }

    private static void ReleaseJava(UnityEngine.AndroidJavaObject reference)
    {
        try { reference?.Dispose(); }
        catch (Exception ex) { Log?.Warning("MK_LOADING_UI_RELEASE " + ex.Message); }
    }

    public override void OnInitializeMelon()
    {
        Log = LoggerInstance;
        try
        {
            AlbumCatalog.Load();
            CustomRecords.Guard(CustomRecords.Initialize);
            ResourceHook.Attach();
            AchievementIsolationHook.Attach();
            Ready = true;
            LoggerInstance.Msg("CA_ANDROID_INITIALIZED");
        }
        catch (Exception ex)
        {
            LoggerInstance.Error("CA_INITIALIZATION_FAILED " + ex);
        }
    }
}
