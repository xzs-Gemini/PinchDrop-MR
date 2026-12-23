using System.IO;
using LCCCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SceneSetup
{
    private const string MainScene = "Assets/Scenes/MainScene.unity";

    public static void Create()
    {
        Directory.CreateDirectory("Assets/Scenes");
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var cam = new GameObject("Main Camera").AddComponent<Camera>();
        cam.tag = "MainCamera";
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.085f, 0.094f, 0.11f);
        cam.fieldOfView = 54f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 100f;
        cam.allowHDR = true;
        var orbit = cam.gameObject.AddComponent<OrbitCamera>();
        orbit.ResetView();
        var manager = new GameObject("LCCManager").AddComponent<LCCManager>();
        var contents = new GameObject("Synthetic SPZ");
        contents.transform.position = new Vector3(0f, 1.4963f, 0f);
        contents.transform.localScale = new Vector3(1f, 1f, -1f);
        var loader = contents.AddComponent<SpzSceneLoader>();
        loader.manager = manager;
        loader.viewCamera = cam;
        if (!EditorSceneManager.SaveScene(scene, MainScene)) throw new IOException(MainScene);
        EditorBuildSettings.scenes = new[]{new EditorBuildSettingsScene(MainScene, true)};
        AssetDatabase.SaveAssets();
    }

    public static void Validate()
    {
        if (!File.Exists(MainScene)) Create();
        EditorSceneManager.OpenScene(MainScene);
        var view = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
        view.Focus();
        SessionState.SetBool("PinchDrop.Validation", true);
        EditorApplication.isPlaying = true;
    }
}
