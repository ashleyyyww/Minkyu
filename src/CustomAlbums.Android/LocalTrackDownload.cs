using HarmonyLib;
using Il2CppHotfixSystem.Core;
using Il2CppAssets.Scripts.Database;
using System.Collections;
using MelonLoader;

namespace CustomAlbums.Android;

[HarmonyPatch(typeof(HotfixOrchestrator), nameof(HotfixOrchestrator.StartSingleTrackDownloadAsync))]
internal static class LocalTrackDownload
{
    private sealed class DecodeJob(AlbumRecord album)
    {
        internal readonly AlbumRecord Album = album;
        internal readonly CancellationTokenSource Cancellation = new();
        internal Task<AudioAssets.DecodedAudio> Task;
        internal bool Requested;
    }

    private static readonly SemaphoreSlim decoder = new(1);
    private static DecodeJob current;

    internal static Task<AudioAssets.DecodedAudio> Decode(AlbumRecord album, bool requested = true)
    {
        if (current?.Album == album && !current.Task.IsFaulted && !current.Task.IsCanceled)
        {
            current.Requested |= requested;
            return current.Task;
        }

        CancelPreload();
        var job = new DecodeJob(album) { Requested = requested };
        var token = job.Cancellation.Token;
        job.Task = Task.Run(async () =>
        {
            await decoder.WaitAsync(token).ConfigureAwait(false);
            try { return AudioAssets.Decode(album, false, token); }
            finally { decoder.Release(); }
        });
        _ = job.Task.ContinueWith(task =>
        {
            _ = task.Exception;
            lock (job) job.Cancellation.Dispose();
        }, TaskScheduler.Default);
        current = job;
        return job.Task;
    }

    internal static void CancelPreload(Task<AudioAssets.DecodedAudio> task = null)
    {
        var job = current;
        if (job == null || job.Requested || (task != null && job.Task != task)) return;
        current = null;
        try { lock (job) job.Cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    internal static void Release(Task<AudioAssets.DecodedAudio> task)
    {
        if (current?.Task == task) current = null;
    }

    private static bool Prefix(MusicInfo musicInfo, Il2CppSystem.Action onComplete, ref Il2CppSystem.Threading.Tasks.Task __result)
    {
        var album = CustomContentAvailability.Match(musicInfo);
        if (album == null)
            return true;
        try
        {
            album.CheckUnchanged();
            if (ResourceHook.HasMusic(album))
            {
                ResourceHook.PrepareLocalPlayback(album);
                __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                onComplete?.Invoke();
            }
            else
            {
                var completion = new Il2CppSystem.Threading.Tasks.TaskCompletionSource<Il2CppSystem.Object>();
                __result = completion.Task;
                var decoded = Decode(album);
                MelonCoroutines.Start(DecodeAndPublish(album, decoded, completion, onComplete));
            }
        }
        catch (Exception ex)
        {
            Mod.Log.Error("CA_LOCAL_TRACK_PREPARATION_FAILED uid=" + album.Uid + " " + ex);
            var error = new Il2CppSystem.IO.IOException("Local custom track validation or audio decoding failed: " + ex.Message);
            __result = Il2CppSystem.Threading.Tasks.Task.FromException(error);
        }

        return false;
    }

    private static IEnumerator DecodeAndPublish(AlbumRecord album, System.Threading.Tasks.Task<AudioAssets.DecodedAudio> decoded,
        Il2CppSystem.Threading.Tasks.TaskCompletionSource<Il2CppSystem.Object> completion, Il2CppSystem.Action onComplete)
    {
        // Decode on the worker; create Unity objects on the main thread.
        while (!decoded.IsCompleted) yield return null;
        try
        {
            ResourceHook.CompletePlayback(album, decoded.GetAwaiter().GetResult());
            onComplete?.Invoke();
            completion.SetResult(null);
        }
        catch (Exception ex)
        {
            Mod.Log.Error("CA_LOCAL_TRACK_PREPARATION_FAILED uid=" + album.Uid + " " + ex);
            completion.TrySetException(new Il2CppSystem.IO.IOException("Custom song preparation failed: " + ex.Message));
        }
        finally { Release(decoded); }
    }
}

[HarmonyPatch(typeof(Il2Cpp.PnlPreparation), nameof(Il2Cpp.PnlPreparation.OnEnable))]
internal static class CustomAudioPreload
{
    private static void Postfix()
    {
        var album = CustomContentAvailability.Match(GlobalDataBase.dbMusicTag?.CurMusicInfo());
        if (album != null && !ResourceHook.HasMusic(album)) LocalTrackDownload.Decode(album, requested: false);
        else LocalTrackDownload.CancelPreload();
    }
}

[HarmonyPatch(typeof(Il2Cpp.PnlPreparation), nameof(Il2Cpp.PnlPreparation.OnBattleStart))]
internal static class CustomAudioStart
{
    private static object waiting;
    private static Il2Cpp.PnlPreparation waitingPanel;
    private static AlbumRecord waitingAlbum;

    private static bool Prefix(Il2Cpp.PnlPreparation __instance)
    {
        var album = CustomContentAvailability.Match(GlobalDataBase.dbMusicTag?.CurMusicInfo());
        if (album == null || ResourceHook.HasMusic(album)) return true;
        if (waiting != null && waitingPanel == __instance && waitingAlbum == album) return false;
        var attempt = new object();
        waiting = attempt;
        waitingPanel = __instance;
        waitingAlbum = album;
        MelonCoroutines.Start(WaitForAudio(__instance, album, LocalTrackDownload.Decode(album, requested: false), attempt));
        return false;
    }

    private static IEnumerator WaitForAudio(Il2Cpp.PnlPreparation panel, AlbumRecord album,
        System.Threading.Tasks.Task<AudioAssets.DecodedAudio> decoded, object attempt)
    {
        var stillCurrent = false;
        try
        {
            while (ReferenceEquals(waiting, attempt) && panel != null && panel.isActiveAndEnabled &&
                GlobalDataBase.dbMusicTag?.CurMusicInfo()?.uid == album.Uid && !decoded.IsCompleted) yield return null;
            stillCurrent = ReferenceEquals(waiting, attempt);
        }
        finally
        {
            if (ReferenceEquals(waiting, attempt))
            {
                waiting = null;
                waitingPanel = null;
                waitingAlbum = null;
            }
        }
        if (!stillCurrent) yield break;
        if (panel == null || !panel.isActiveAndEnabled || GlobalDataBase.dbMusicTag?.CurMusicInfo()?.uid != album.Uid || !decoded.IsCompleted)
        {
            LocalTrackDownload.CancelPreload(decoded);
            yield break;
        }
        try
        {
            ResourceHook.CompletePlayback(album, decoded.GetAwaiter().GetResult());
            panel.OnBattleStart();
        }
        catch (Exception ex)
        {
            Mod.Log.Error("CA_LOCAL_TRACK_PREPARATION_FAILED uid=" + album.Uid + " " + ex);
        }
        finally { LocalTrackDownload.Release(decoded); }
    }
}
