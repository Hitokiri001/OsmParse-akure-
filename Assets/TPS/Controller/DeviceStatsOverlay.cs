// DeviceStatsOverlay.cs
// On-device performance overlay — FPS, CPU/GPU frame time, and memory —
// readable directly on the phone with no PC or Profiler connection required.
// Toggled by MobileInputReader's ToggleProfiler action.
//
// Uses FrameTimingManager for CPU/GPU timing — this is the API built exactly
// for this use case, unlike the Editor's Profiler window it works in a
// release/device build with no development-build or Profiler connection
// needed. GPU timing support varies by platform/GPU driver; where it's
// unsupported gpuFrameTime reads 0, and that's shown as "n/a" on the overlay
// rather than silently displaying a misleading number.
//
// Rendered via OnGUI — deliberately no Canvas/TMP dependency, since this is
// a debug tool that should work regardless of what UI assets exist (or
// don't) in the project.

using UnityEngine;

public class DeviceStatsOverlay : MonoBehaviour
{
    [Header("Update Rate")]
    [Tooltip("How often the displayed numbers refresh, in seconds. Refreshing " +
             "every frame makes the text itself unreadable (flickering digits).")]
    public float RefreshInterval = 0.5f;

    bool  _visible;
    float _refreshTimer;

    float _fps;
    float _frameMs;
    float _cpuMs;
    float _gpuMs;
    long  _usedMemoryBytes;
    long  _reservedMemoryBytes;

    readonly FrameTiming[] _frameTimings = new FrameTiming[1];

    public void Toggle() => _visible = !_visible;
    public void SetVisible(bool visible) => _visible = visible;

    void Update()
    {
        if (!_visible) return;

        // Needs a capture call before its cached data is fresh — cheap,
        // safe to call every frame while the overlay is visible.
        FrameTimingManager.CaptureFrameTimings();

        _refreshTimer += Time.unscaledDeltaTime;
        if (_refreshTimer < RefreshInterval) return;
        _refreshTimer = 0f;

        _fps     = 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
        _frameMs = Time.unscaledDeltaTime * 1000f;

        uint count = FrameTimingManager.GetLatestTimings((uint)_frameTimings.Length, _frameTimings);
        if (count > 0)
        {
            _cpuMs = (float)_frameTimings[0].cpuFrameTime;
            _gpuMs = (float)_frameTimings[0].gpuFrameTime;
        }

        _usedMemoryBytes     = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
        _reservedMemoryBytes = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
    }

    void OnGUI()
    {
        if (!_visible) return;

        var style = new GUIStyle(GUI.skin.box)
        {
            alignment = TextAnchor.UpperLeft,
            fontSize  = 28,
            wordWrap  = false
        };
        style.normal.textColor = Color.white;

        string gpuLine = _gpuMs > 0f
            ? $"GPU: {_gpuMs:F2} ms"
            : "GPU: n/a (unsupported on this device/driver)";

        string text =
            $"FPS: {_fps:F0}  ({_frameMs:F2} ms/frame)\n" +
            $"CPU: {_cpuMs:F2} ms\n" +
            gpuLine + "\n" +
            $"Mem used: {BytesToMB(_usedMemoryBytes):F0} MB\n" +
            $"Mem reserved: {BytesToMB(_reservedMemoryBytes):F0} MB";

        GUI.Box(new Rect(16, 16, 440, 170), text, style);
    }

    static float BytesToMB(long bytes) => bytes / (1024f * 1024f);
}
