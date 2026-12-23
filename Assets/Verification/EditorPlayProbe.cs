#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

public sealed class EditorPlayProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Attach()
    {
        if (SessionState.GetBool("PinchDrop.Validation", false))
        {
            SessionState.SetBool("PinchDrop.Validation", false);
            new GameObject("Temporary Play Mode measurement").AddComponent<EditorPlayProbe>();
        }
    }

    private readonly List<string> console = new List<string>();
    private readonly string folder = Path.GetFullPath("Verification");
    private void OnEnable() => Application.logMessageReceived += Record;
    private void OnDisable() => Application.logMessageReceived -= Record;
    private void Record(string text, string stack, LogType type)
    {
        if (type != LogType.Log || text.StartsWith("[PinchDrop]"))
            console.Add(type + " " + text + (type == LogType.Error || type == LogType.Exception ? "\n" + stack : ""));
    }

    private IEnumerator Start()
    {
        var loader = FindObjectOfType<SpzSceneLoader>();
        var orbit = Camera.main.GetComponent<OrbitCamera>();
        double limit = Time.realtimeSinceStartupAsDouble + 45;
        while (!loader.Loaded && Time.realtimeSinceStartupAsDouble < limit) yield return null;
        if (!loader.Loaded) { Finish("Load timed out"); yield break; }
        Debug.Log($"[PinchDrop] QA {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType}");
        yield return new WaitForSecondsRealtime(2);
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "front.png"));
        yield return new WaitForSecondsRealtime(1);
        var rows = new List<string> { "seconds,frame_ms,unity_allocated_bytes,process_private_bytes" };
        var process = System.Diagnostics.Process.GetCurrentProcess();
        long privateBytes = 0, allocated = 0;
        double baseline = Time.realtimeSinceStartupAsDouble;
        double previous = baseline;
        double nextSample = 0;
        int stage = 0;
        while (Time.realtimeSinceStartupAsDouble - baseline < 30)
        {
            yield return null;
            double now = Time.realtimeSinceStartupAsDouble;
            double t = now - baseline;
            if (t >= nextSample)
            {
                process.Refresh();
                privateBytes = process.PrivateMemorySize64;
                allocated = Profiler.GetTotalAllocatedMemoryLong();
                nextSample = t + 0.5;
            }
            rows.Add(FormattableString.Invariant($"{t:F5},{(now-previous)*1000:F4},{allocated},{privateBytes}"));
            previous = now;
            if (t > 8 && t < 13) orbit.Orbit(Time.unscaledDeltaTime * 3, 0);
            if (stage == 0 && t > 13) { orbit.Zoom(1); stage++; }
            if (stage == 1 && t > 15) { ScreenCapture.CaptureScreenshot(Path.Combine(folder, "orbit.png")); stage++; }
            if (stage == 2 && t > 20) { orbit.ResetView(); stage++; }
        }
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "return.png"));
        File.WriteAllLines(Path.Combine(folder, "frames.csv"), rows);
        yield return new WaitForSecondsRealtime(1);
        Finish("Complete");
    }

    private void Finish(string result)
    {
        File.WriteAllLines(Path.Combine(folder,"play-console.txt"), console);
        File.WriteAllText(Path.Combine(folder,"play-result.txt"), result);
        EditorApplication.isPlaying = false;
    }
}
#endif
