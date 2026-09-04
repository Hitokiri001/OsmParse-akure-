using System;
using System.IO;
using System.Text;
using UnityEngine;
 
/// <summary>
/// Captures all Unity console output (logs, warnings, errors) and saves
/// them to a text file. Attach to any persistent GameObject in your scene.
///
/// Uses Application.persistentDataPath rather than a Desktop-style
/// "Downloads" folder — the old path (Environment.SpecialFolder.UserProfile
/// + "Downloads") only exists on Windows/Mac/Linux desktops. On Android
/// there's no such folder, so LogSaver silently failed to open its file on
/// every device build ("[LogSaver] Failed to open log file: Could not find
/// a part of the path..."), meaning every prior on-device log had to be
/// captured via Termux/adb logcat instead. persistentDataPath is Unity's
/// own cross-platform "guaranteed writable" API — on Android it resolves to
/// the app's external files directory, pullable via `adb pull` or any file
/// manager, no root required.
/// </summary>
public class LogSaver : MonoBehaviour
{
    // -----------------------------------------------------------------------
    // CONFIGURATION
    // -----------------------------------------------------------------------
 
    [Tooltip("The name of the log file that will be created.")]
    public string LogFileName = "unity_osm_debug.txt";
 
    [Tooltip("Include stack traces for errors.")]
    public bool IncludeStackTrace = true;
 
    [Tooltip("Include timestamp on each line.")]
    public bool IncludeTimestamp = true;
 
    // -----------------------------------------------------------------------
 
    private string _fullLogPath;
    private StreamWriter _writer;
    private readonly object _lock = new object();
 
    private void Awake()
    {
        try
        {
            // Application.persistentDataPath is always writable and always
            // exists on every platform Unity supports — unlike a hardcoded
            // Desktop "Downloads" folder, this works identically in the
            // Editor, on Windows/Mac/Linux standalone, AND on Android/iOS.
            _fullLogPath = Path.Combine(Application.persistentDataPath, LogFileName);
 
            // Open file for writing — overwrites previous log
            _writer = new StreamWriter(_fullLogPath, append: false, encoding: Encoding.UTF8)
            {
                AutoFlush = true  // Write immediately so nothing is lost on crash
            };
 
            _writer.WriteLine("=== Unity OSM Debug Log ===");
            _writer.WriteLine($"Session started : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _writer.WriteLine($"Unity version   : {Application.unityVersion}");
            _writer.WriteLine($"Platform        : {Application.platform}");
            _writer.WriteLine(new string('=', 60));
            _writer.WriteLine();
 
            // Register for log callbacks
            Application.logMessageReceived += OnLogMessage;
 
            Debug.Log($"[LogSaver] Logging actively initialized to: {_fullLogPath}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[LogSaver] Failed to open log file: {e.Message}");
        }
    }
 
    private void OnDestroy()
    {
        Application.logMessageReceived -= OnLogMessage;
 
        if (_writer != null)
        {
            _writer.WriteLine();
            _writer.WriteLine(new string('=', 60));
            _writer.WriteLine($"Session ended : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _writer.Close();
            _writer = null;
        }
    }
 
    private void OnLogMessage(string message, string stackTrace, LogType type)
    {
        if (_writer == null) return;
 
        lock (_lock)
        {
            try
            {
                string timestamp = IncludeTimestamp
                    ? $"[{DateTime.Now:HH:mm:ss.fff}] "
                    : "";
 
                string prefix = type switch
                {
                    LogType.Error     => "[ERROR]   ",
                    LogType.Warning   => "[WARNING] ",
                    LogType.Exception => "[EXCEPT]  ",
                    LogType.Assert    => "[ASSERT]  ",
                    _                 => "[INFO]    "
                };
 
                _writer.WriteLine($"{timestamp}{prefix}{message}");
 
                if (IncludeStackTrace &&
                   (type == LogType.Error || type == LogType.Exception) &&
                   !string.IsNullOrEmpty(stackTrace))
                {
                    _writer.WriteLine("  Stack trace:");
                    foreach (string line in stackTrace.Split('\n'))
                        if (!string.IsNullOrWhiteSpace(line))
                            _writer.WriteLine($"    {line.Trim()}");
                }
 
                _writer.WriteLine();
            }
            catch
            {
                // Silently ignore write errors to avoid infinite log loops
            }
        }
    }
}