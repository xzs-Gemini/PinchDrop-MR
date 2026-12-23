using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class PicoDesktopSmoke
{
    private const string Active = "PinchDrop.PicoDesktopSmoke";

    static PicoDesktopSmoke()
    {
        EditorApplication.update += Observe;
    }

    public static void Run()
    {
        if (Unity.XR.PXR.Debugger.PXR_PicoDebuggerSO.Instance == null)
            throw new System.InvalidOperationException("PICO debugger configuration is unavailable.");
        AssetDatabase.SaveAssets();
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        SessionState.SetFloat(Active + ".start", (float)EditorApplication.timeSinceStartup);
        SessionState.SetBool(Active, true);
        EditorApplication.isPlaying = true;
    }

    private static void Observe()
    {
        if (!SessionState.GetBool(Active, false)) return;
        if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Active + ".start", 0) > 65)
        {
            Debug.LogError("[PinchDrop desktop] MainScene load timeout");
            SessionState.SetBool(Active, false);
            EditorApplication.Exit(1);
            return;
        }
        if (!EditorApplication.isPlaying || Time.frameCount < 5) return;
        var loader = Object.FindObjectOfType<SpzSceneLoader>();
        if (!loader || !loader.Loaded || !Camera.main || !Camera.main.GetComponent<OrbitCamera>()) return;
        Debug.Log($"[PinchDrop desktop] PASS MainScene synthetic.spz, load={loader.LoadMilliseconds:F1} ms, graphics={SystemInfo.graphicsDeviceType}");
        SessionState.SetBool(Active, false);
        EditorApplication.Exit(0);
    }
}
