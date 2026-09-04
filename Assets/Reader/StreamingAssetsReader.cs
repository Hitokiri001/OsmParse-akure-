// StreamingAssetsReader.cs
// Android-safe StreamingAssets file reading.
//
// On Android, StreamingAssets files are packed INSIDE the compressed APK
// (accessed via a jar:file://...!/assets/... path). System.IO.File cannot
// read that at all — File.Exists, File.ReadAllBytes, File.OpenRead all
// silently fail against it. This works perfectly in the Editor, where
// StreamingAssets really is just a folder on disk, which is exactly why
// OsmLoader/SRTMHeightmap/SplatmapLoader all worked fine in Play Mode but
// produced nothing (no terrain, no roads, no vegetation, player falling
// through empty space) in an actual on-device build.
//
// UnityWebRequest is the only API that can read from inside the APK on
// Android — but it must be created and driven from the main thread. This
// class is the bridge: it exposes a plain Task<byte[]> that's safe to
// await from anywhere (including the background Task.Run threads
// OsmLoader/TileCache already use), and internally hops onto the main
// thread via a coroutine to actually run the UnityWebRequest.
//
// Add this component once, anywhere in the scene, before any reads happen
// (the same GameObject as WorldStreamer is a reasonable place — it's
// already the home for similar cross-cutting infrastructure like
// UnityMainThread).

using System;
using System.Collections;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

public class StreamingAssetsReader : MonoBehaviour
{
    static StreamingAssetsReader _instance;
    static int _mainThreadId;

    // Guarantees this exists BEFORE any scene's Awake() methods run —
    // removes the manual "add this component somewhere in the scene" setup
    // step entirely, and with it the exact failure mode this replaced:
    // SRTMHeightmap.Awake() (or any other reader) racing ahead of this
    // component's own Awake() and finding no instance yet.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        if (_instance != null) return;
        var go = new GameObject("[StreamingAssetsReader]");
        DontDestroyOnLoad(go);
        go.AddComponent<StreamingAssetsReader>(); // Awake() below sets _instance synchronously
    }

    void Awake()
    {
        if (_instance != null && _instance != this) { Destroy(gameObject); return; }
        _instance = this;
        _mainThreadId = Thread.CurrentThread.ManagedThreadId; // Awake() always runs on the main thread
        DontDestroyOnLoad(gameObject);
    }

    /// <summary>
    /// Reads a file given its FULL path (same contract as the old
    /// File.ReadAllBytes(path) calls this replaces — e.g. the result of
    /// Path.Combine(Application.streamingAssetsPath, "SRTM/foo.raw"), not a
    /// path relative to anything). Safe to call — and await — from any
    /// thread. Returns null if the file doesn't exist or the read failed,
    /// matching the old File.Exists()==false contract rather than throwing,
    /// so existing "missing tile = empty result" handling doesn't need to
    /// change at call sites.
    /// </summary>
    public static Task<byte[]> ReadBytesAsync(string fullPath)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // Real Android device build — StreamingAssets lives inside the
        // compressed APK (jar:file://...!/assets/...), which System.IO
        // genuinely cannot read. UnityWebRequest is the only API that can
        // reach it, and it must run on the main thread.
        var tcs = new TaskCompletionSource<byte[]>();

        if (_instance == null)
        {
            Debug.LogError("[StreamingAssetsReader] No instance in scene — this " +
                            "shouldn't happen given the RuntimeInitializeOnLoadMethod bootstrap.");
            tcs.SetResult(null);
            return tcs.Task;
        }

        if (IsMainThread())
            _instance.StartCoroutine(_instance.ReadCoroutine(fullPath, tcs));
        else
            UnityMainThread.Dispatch(() => _instance.StartCoroutine(_instance.ReadCoroutine(fullPath, tcs)));

        return tcs.Task;
#else
        // Editor and Standalone (Windows/Mac/Linux) — StreamingAssets is a
        // real folder on disk here, and System.IO works fine. No main-thread
        // restriction either, unlike UnityWebRequest, so this is safe to
        // call from a background thread directly with no coroutine hop.
        // Deliberately NOT routed through UnityWebRequest here — its
        // file:// URI parsing broke on ordinary local paths (spaces/certain
        // characters caused "Curl error 3: URL rejected" on every single
        // read), and it was never actually needed on this platform anyway.
        try
        {
            return Task.FromResult(File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[StreamingAssetsReader] Failed to read {fullPath}: {e.Message}");
            return Task.FromResult<byte[]>(null);
        }
#endif
    }

    IEnumerator ReadCoroutine(string fullPath, TaskCompletionSource<byte[]> tcs)
    {
        // file:// scheme needed on most desktop platforms for a local path;
        // Application.streamingAssetsPath on Android already returns a full
        // jar:file://...!/assets/... URI with its own scheme, so don't
        // double-prefix it.
        string uri = fullPath.Contains("://") ? fullPath : "file://" + fullPath;

        using var request = UnityWebRequest.Get(uri);
        yield return request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
        {
            tcs.SetResult(null); // not found / failed — treated as "empty", not an exception
            yield break;
        }

        tcs.SetResult(request.downloadHandler.data);
    }

    static bool IsMainThread() => Thread.CurrentThread.ManagedThreadId == _mainThreadId;
}
