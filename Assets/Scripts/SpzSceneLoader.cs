using System;
using System.IO;
using LCCCore;
using UnityEngine;

[DefaultExecutionOrder(100)]
public sealed class SpzSceneLoader : MonoBehaviour
{
    public LCCManager manager;
    public Camera viewCamera;
    public bool Loaded { get; private set; }
    public double LoadMilliseconds { get; private set; }
    private LCCCore.Renderer sceneRenderer;
    private string status = "Loading synthetic.spz";
    private double started;

    private void Start()
    {
        try
        {
            string path = Path.Combine(Application.streamingAssetsPath, "synthetic.spz");
            if (!File.Exists(path)) throw new FileNotFoundException("Missing SPZ", path);
            manager.SetPlatformType(PlatformType.PC);
            manager.SetMainCamera(viewCamera);
            sceneRenderer = manager.GetRender(transform);
            if (sceneRenderer == null) throw new InvalidOperationException("LCCManager.GetRender returned null");
            started = Time.realtimeSinceStartupAsDouble;
            sceneRenderer.Load(path, progress => status = $"Loading synthetic.spz  {progress:P0}", OnLoaded, OnError);
        }
        catch (Exception ex) { OnError(ex.Message); }
    }

    private void OnLoaded()
    {
        Loaded = true;
        LoadMilliseconds = (Time.realtimeSinceStartupAsDouble - started) * 1000;
        sceneRenderer.GetBounds(out Vector3 max, out Vector3 min);
        status = "synthetic.spz   |   Drag to orbit   ·   Scroll to zoom   ·   R to reset";
        Debug.Log($"[PinchDrop] Loaded {sceneRenderer.GetSourceType()} in {LoadMilliseconds:F1} ms. SDK bounds min={min:F4} max={max:F4}");
    }

    private void OnError(string message)
    {
        status = "Load failed: " + message;
        Debug.LogError("[PinchDrop] " + status, this);
    }

    private void OnGUI() => GUI.Box(new Rect(10, 10, Mathf.Min(Screen.width - 20, 440), 25), status);

    private void OnDestroy()
    {
        sceneRenderer?.Dispose();
        sceneRenderer = null;
    }
}
