using System;
using System.IO;
using System.Linq;
using Unity.XR.CoreUtils;
using Unity.XR.PXR;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;

public static class PicoIntegrationCheck
{
    private const BuildTargetGroup Group = BuildTargetGroup.Android;
    private const string ScenePath = "Assets/Scenes/PICO_TestScene.unity";

    public static void Configure()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            throw new InvalidOperationException("Select Android before configuring PICO.");

        PlayerSettings.SetScriptingBackend(Group, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
        PlayerSettings.SetApiCompatibilityLevel(Group, ApiCompatibilityLevel.NET_Standard_2_0);
        PlayerSettings.SetApplicationIdentifier(Group, "com.pinchdrop.vr");
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
        EditorUserBuildSettings.development = false;

        if (!AssetDatabase.IsValidFolder("Assets/XR"))
            AssetDatabase.CreateFolder("Assets", "XR");
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget))
        {
            perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
        }
        if (!perTarget.HasManagerSettingsForBuildTarget(Group))
            perTarget.CreateDefaultManagerSettingsForBuildTarget(Group);
        var general = perTarget.SettingsForBuildTarget(Group);
        general.InitManagerOnStart = true;
        if (!general.Manager.activeLoaders.OfType<PXR_Loader>().Any() &&
            !XRPackageMetadataStore.AssignLoader(general.Manager, typeof(PXR_Loader).FullName, Group))
            throw new InvalidOperationException("PICO loader assignment failed.");
        EditorUtility.SetDirty(perTarget);
        EditorUtility.SetDirty(general);

        const string settingsPath = "Assets/XR/Settings/PXR_Settings.asset";
        var settings = AssetDatabase.LoadAssetAtPath<PXR_Settings>(settingsPath);
        if (settings == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/XR/Settings"))
                AssetDatabase.CreateFolder("Assets/XR", "Settings");
            settings = ScriptableObject.CreateInstance<PXR_Settings>();
            AssetDatabase.CreateAsset(settings, settingsPath);
        }
        EditorBuildSettings.AddConfigObject("Unity.XR.PXR.Settings", settings, true);
        settings.stereoRenderingModeAndroid = PXR_Settings.StereoRenderingModeAndroid.Multiview;
        EditorUtility.SetDirty(settings);
        if (!File.Exists(ScenePath)) CreateTestScene();
        var otherScenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath)
            .Select(s => new EditorBuildSettingsScene(s.path, false));
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }.Concat(otherScenes).ToArray();
        AssetDatabase.SaveAssets();
    }

    private static void CreateTestScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("XR Origin");
        var offset = new GameObject("Camera Offset");
        offset.transform.SetParent(root.transform, false);
        var head = new GameObject("Main Camera");
        head.transform.SetParent(offset.transform, false);
        head.tag = "MainCamera";
        var camera = head.AddComponent<Camera>();
        camera.nearClipPlane = 0.05f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.15f, 0.23f, 0.32f);
        head.AddComponent<AudioListener>();
        var tracking = head.AddComponent<TrackedPoseDriver>();
        tracking.positionInput = new InputActionProperty(new InputAction("Head position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3"));
        tracking.rotationInput = new InputActionProperty(new InputAction("Head rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion"));
        tracking.trackingStateInput = new InputActionProperty(new InputAction("Tracking state", binding: "<XRHMD>/trackingState", expectedControlType: "Integer"));
        var origin = root.AddComponent<XROrigin>();
        origin.Origin = root;
        origin.CameraFloorOffsetObject = offset;
        origin.Camera = camera;
        origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        root.AddComponent<PXR_Manager>();
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Floor";
        var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.name = "Head tracking reference";
        marker.transform.position = new Vector3(0, 1.4f, 2);
        marker.transform.localScale = Vector3.one * 0.35f;
        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(45, -35, 0);
        if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException(ScenePath);
    }

    public static void Verify()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(Group);
        var enabled = EditorBuildSettings.scenes.Where(s => s.enabled).ToArray();
        var origin = UnityEngine.Object.FindObjectOfType<XROrigin>();
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android ||
            !BuildPipeline.IsBuildTargetSupported(Group, BuildTarget.Android) ||
            PlayerSettings.GetScriptingBackend(Group) != ScriptingImplementation.IL2CPP ||
            PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64 ||
            !PluginImporter.GetImporters(BuildTarget.Android).Any(p => p.assetPath.EndsWith("/LCCSDK.dll", StringComparison.Ordinal)) ||
            (int)PlayerSettings.Android.minSdkVersion < 29 ||
            !PlayerSettings.GetGraphicsAPIs(BuildTarget.Android).SequenceEqual(new[] { GraphicsDeviceType.Vulkan }) ||
            GraphicsSettings.defaultRenderPipeline != null || QualitySettings.renderPipeline != null ||
            PlayerSettings.colorSpace != ColorSpace.Gamma || general == null || !general.InitManagerOnStart ||
            !(general.Manager.activeLoaders.Single() is PXR_Loader) ||
            PXR_Settings.GetSettings().stereoRenderingModeAndroid != PXR_Settings.StereoRenderingModeAndroid.Multiview ||
            enabled.Length != 1 || enabled[0].path != ScenePath || origin == null || origin.Camera != Camera.main ||
            origin.GetComponent<PXR_Manager>() == null || origin.Camera.GetComponent<TrackedPoseDriver>() == null ||
            UnityEngine.Object.FindObjectOfType<SpzSceneLoader>() != null)
            throw new InvalidOperationException("Android XR configuration or scene verification failed.");
        var output = "Library/PicoAndroidScriptCheck";
        Directory.CreateDirectory(output);
        var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings {
            group = Group, target = BuildTarget.Android
        }, output);
        if (result.assemblies == null || result.assemblies.Count == 0 ||
            !File.Exists(Path.Combine(output, "Assembly-CSharp.dll")))
            throw new InvalidOperationException("Android player scripts did not compile.");
        Debug.Log($"[PinchDrop PICO] PASS Android assemblies={result.assemblies.Count}, XR={general.Manager.activeLoaders[0].GetType().FullName}, Vulkan Multiview, Built-in Gamma, ARM64 IL2CPP, scene={ScenePath}");
    }
}
