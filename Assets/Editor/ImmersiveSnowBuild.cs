using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LCCCore;
using Unity.XR.CoreUtils;
using Unity.XR.PXR;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class ImmersiveSnowBuild
{
    private const string ScenePath = "Assets/Scenes/PinchDropMR.unity";
    private const string ArtPath = "Assets/SnowStreet/";

    public static void Export()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/PICO_TestScene.unity");
        var rig = scene.GetRootGameObjects().Single(o => o.GetComponent<XROrigin>());
        foreach (var item in scene.GetRootGameObjects().Where(o => o != rig))
            UnityEngine.Object.DestroyImmediate(item);
        var head = rig.GetComponent<XROrigin>().Camera;
        head.clearFlags = CameraClearFlags.SolidColor;
        head.backgroundColor = Color.clear;
        head.allowHDR = head.allowMSAA = false;
        head.nearClipPlane = .045f;
        // The tracked-floor pose can place the far SPZ background up to 194 m away.
        head.farClipPlane = 210f;

        var photo = GameObject.CreatePrimitive(PrimitiveType.Quad);
        photo.name = "Snow street photo";
        UnityEngine.Object.DestroyImmediate(photo.GetComponent<Collider>());
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtPath+"SnowStreet.jpg");
        var photoMat = MaterialAsset("Photo", "PinchDrop/Photo Dissolve");
        photoMat.mainTexture = texture;
        EditorUtility.SetDirty(photoMat);
        photo.GetComponent<MeshRenderer>().sharedMaterial = photoMat;
        photo.transform.localScale = new Vector3(.245f,.245f*texture.height/texture.width,1f);

        var snow = new GameObject("Snow street - world space").AddComponent<SnowScene>();
        string selectedArchive = Environment.GetEnvironmentVariable("PINCHDROP_SPATIAL_ARCHIVE");
        snow.spatialArchive = string.IsNullOrEmpty(selectedArchive) ? "StreetSectors.lccpack" : selectedArchive;
        string archivePath = "Assets/StreamingAssets/" + snow.spatialArchive;
        using (var archive = ZipFile.OpenRead(archivePath))
        using (var reader = new StreamReader(archive.GetEntry("edges/meta.lcc2").Open()))
        {
            int count = JsonUtility.FromJson<IndexHeader>(reader.ReadToEnd()).totalSplats;
            if (count <= 0) throw new InvalidDataException(archivePath);
            snow.spatialCapacity = Mathf.Max(11, Mathf.CeilToInt(count / 10000f));
        }
        using (var file = File.OpenRead(archivePath))
        using (var hash = System.Security.Cryptography.SHA256.Create())
            snow.edgeCacheVersion = "street-edges-" + BitConverter.ToString(hash.ComputeHash(file), 0, 8).Replace("-", "");
        snow.manager = new GameObject("XGRIDS LCC Manager").AddComponent<LCCManager>();
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(ArtPath+"BlendTriangle.asset");
        if (!mesh)
        {
            mesh = new Mesh {name="Stereo coverage", vertices=new[]{new Vector3(-12,-12,2),new Vector3(36,-12,2),new Vector3(-12,36,2)}, triangles=new[]{0,1,2}};
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, ArtPath+"BlendTriangle.asset");
        }
        var entry = new GameObject("Photo pinch").AddComponent<PhotoToSnow>();
        entry.head=head;
        entry.photo=photo.GetComponent<MeshRenderer>();
        entry.snow=snow;
        entry.frontSurface = new GameObject("Photo detail on Gaussian depth");
        entry.frontSurface.transform.SetParent(snow.transform, false);
        entry.surround = new GameObject("Street sides and snow banks");
        bool useDistanceMesh = snow.spatialArchive == "StreetSeamNear.lccpack";
        bool leftSeam = useDistanceMesh || snow.spatialArchive == "StreetSectorsSeam.lccpack";
        if (useDistanceMesh || (leftSeam && Environment.GetEnvironmentVariable("PINCHDROP_STREET_SPLATS") == "1"))
        {
            snow.streetSplatShader = Shader.Find("PinchDrop/Street Splats");
            if (!snow.streetSplatShader) throw new InvalidDataException("Missing street splat shader");
        }
        string coveragePath = ArtPath + (leftSeam ? "Spatial/SectorSeamCoverage.png" : "Spatial/SectorCoverage.png");
        var coverageImporter = (TextureImporter)AssetImporter.GetAtPath(coveragePath);
        if (coverageImporter.sRGBTexture || coverageImporter.mipmapEnabled ||
            coverageImporter.npotScale != TextureImporterNPOTScale.None)
        {
            coverageImporter.sRGBTexture = coverageImporter.mipmapEnabled = false;
            coverageImporter.npotScale = TextureImporterNPOTScale.None;
            coverageImporter.wrapMode = TextureWrapMode.Clamp;
            coverageImporter.textureCompression = TextureImporterCompression.Uncompressed;
            coverageImporter.SaveAndReimport();
        }
        entry.sectorCoverage = AssetDatabase.LoadAssetAtPath<Texture2D>(coveragePath);
        if (!entry.sectorCoverage) throw new InvalidDataException(coveragePath);
        foreach (var path in Directory.GetFiles(ArtPath + "Spatial", "*.snowmesh").OrderBy(p => p))
        {
            bool front = Path.GetFileNameWithoutExtension(path) == "Front";
            AddSurface(path.Replace('\\','/'), front ? entry.frontSurface : entry.surround, front, leftSeam);
        }
        if (useDistanceMesh) AddDistanceSurfaces(entry.frontSurface);
        if (entry.frontSurface.transform.childCount == 0 || entry.surround.transform.childCount == 0)
            throw new InvalidDataException("Missing baked snow street geometry");
        // Both legacy entrance props stand inside the two reconstructed sectors.
        // Omitting each whole prop avoids leaving its base below the photographic footprint.
        entry.frontSurface.SetActive(false);
        entry.surround.SetActive(false);
        entry.blendMesh=mesh;
        entry.roomMaterial=MaterialAsset("Room", "PinchDrop/Room Visibility");
        if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException(ScenePath);
        EditorBuildSettings.scenes = new[]{new EditorBuildSettingsScene(ScenePath,true)}.Concat(
            EditorBuildSettings.scenes.Where(s=>s.path!=ScenePath).Select(s=>new EditorBuildSettingsScene(s.path,false))).ToArray();

        PlayerSettings.productName="PinchDrop MR";
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android,"com.pinchdrop.mr.snow");
        PlayerSettings.preserveFramebufferAlpha=true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.Vulkan});
        var settings=PXR_Settings.GetSettings();
        settings.stereoRenderingModeAndroid=PXR_Settings.StereoRenderingModeAndroid.Multiview;
        EditorUtility.SetDirty(settings);
        var config=PXR_ProjectSetting.GetProjectConfig();
        config.videoSeeThrough=true;
        config.handTracking=true;
        config.handTrackingSupportType=HandTrackingSupport.HandsOnly;
        config.openMRC=false;
        EditorUtility.SetDirty(config);
        PXR_ProjectSetting.SaveAssets();
        AssetDatabase.SaveAssets();
        if (GraphicsSettings.defaultRenderPipeline || QualitySettings.renderPipeline) throw new InvalidOperationException("Built-in required.");
        string gradle=Environment.GetEnvironmentVariable("PINCHDROP_GRADLE");
        if (string.IsNullOrEmpty(gradle)) throw new InvalidOperationException("Set PINCHDROP_GRADLE to the Gradle export directory.");
        EditorUserBuildSettings.exportAsGoogleAndroidProject=true;
        var result=BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes=new[]{ScenePath}, target=BuildTarget.Android, locationPathName=gradle });
        if (result.summary.result!=BuildResult.Succeeded) throw new InvalidOperationException(result.summary.result.ToString());
    }

    [Serializable]
    private sealed class IndexHeader { public int totalSplats; }

    private static Material MaterialAsset(string name, string shaderName)
    {
        string path=ArtPath+name+".mat";
        var material=AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material) return material;
        material=new Material(Shader.Find(shaderName)) {enableInstancing=true};
        AssetDatabase.CreateAsset(material,path);
        return material;
    }

    private static void AddSurface(string path, GameObject parent, bool front, bool leftSeam)
    {
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (!mesh) throw new InvalidDataException(path);
        string part = Path.GetFileNameWithoutExtension(path);
        string textureName = front ? "StreetColour" : part.Substring("Side_".Length);
        var material = MaterialAsset("Spatial/" + part, "PinchDrop/Street Surface");
        if (front)
            material.shader = Shader.Find(leftSeam ? "PinchDrop/Street Front" : "PinchDrop/Street Surface");
        if (textureName != "Solid")
        {
            string imagePath = ArtPath + "Spatial/" + textureName + ".png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(imagePath);
            var wrap = textureName.StartsWith("Bark") ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            bool sky = textureName == "DuskAtmosphereGradient";
            var compression = sky ? TextureImporterCompression.Uncompressed : TextureImporterCompression.Compressed;
            if (importer.npotScale != TextureImporterNPOTScale.None || importer.wrapMode != wrap ||
                importer.filterMode != FilterMode.Trilinear || importer.anisoLevel != 4 || importer.maxTextureSize != 4096 ||
                importer.textureCompression != compression)
            {
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = wrap;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 4;
                importer.maxTextureSize = 4096;
                importer.textureCompression = compression;
                importer.SaveAndReimport();
            }
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(imagePath);
            if (!material.mainTexture) throw new InvalidDataException(imagePath);
        }
        string variant = front ? "STREET_FRONT" : textureName == "StreetTree" ? "STREET_TREE" :
            textureName == "RoadSnow_WorldRGB" ? "STREET_SNOW" : textureName == "DuskAtmosphereGradient" ? "STREET_SKY" : null;
        if (variant != null) material.EnableKeyword(variant);
        if (front)
            material.SetVector("_FrontLeftFade", leftSeam ? new Vector4(.105f,.143f,0,0) : new Vector4(0,.055f,0,0));
        if (!front && variant != "STREET_SKY")
            material.EnableKeyword("STREET_SECTOR_CUT");
        if (variant == "STREET_SNOW")
            material.SetTexture("_Grain", AssetDatabase.LoadAssetAtPath<Texture2D>(ArtPath+"Spatial/SnowGrain.png"));
        material.renderQueue = front ? 2000 : 1950;
        material.SetInt("_DepthTest", (int)(front ? CompareFunction.Always : CompareFunction.LessEqual));
        EditorUtility.SetDirty(material);
        var item = new GameObject(part);
        item.transform.SetParent(parent.transform, false);
        item.AddComponent<MeshFilter>().sharedMesh = mesh;
        var surface = item.AddComponent<MeshRenderer>();
        surface.sharedMaterial = material;
        surface.shadowCastingMode = ShadowCastingMode.Off;
        surface.receiveShadows = false;
    }

    private static void AddDistanceSurfaces(GameObject parent)
    {
        const string folder = ArtPath + "Spatial/Distance/";
        var paths = Directory.GetFiles(folder, "*.snowmesh").OrderBy(path => path).ToArray();
        if (paths.Length == 0) throw new InvalidDataException("Missing baked street distance meshes");
        foreach (string path in paths)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            string image = folder + name + ".png";
            var import = (TextureImporter)AssetImporter.GetAtPath(image);
            if (import == null) throw new InvalidDataException(image);
            if (import.textureCompression != TextureImporterCompression.Uncompressed ||
                import.npotScale != TextureImporterNPOTScale.None || import.filterMode != FilterMode.Trilinear ||
                import.wrapMode != TextureWrapMode.Clamp || import.alphaIsTransparency)
            {
                import.textureCompression = TextureImporterCompression.Uncompressed;
                import.npotScale = TextureImporterNPOTScale.None;
                import.filterMode = FilterMode.Trilinear;
                import.wrapMode = TextureWrapMode.Clamp;
                import.alphaIsTransparency = false;
                import.SaveAndReimport();
            }
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(folder + name + ".snowmesh");
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(image);
            if (!mesh || !texture) throw new InvalidDataException(path);
            var material = MaterialAsset("Spatial/Distance/" + name, "PinchDrop/Street Distance");
            material.mainTexture = texture;
            float yaw = (int.Parse(name.Substring("Field".Length), System.Globalization.CultureInfo.InvariantCulture) - 180) * Mathf.Deg2Rad;
            material.SetVector("_BakeForward", new Vector4(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw), 0));
            EditorUtility.SetDirty(material);
            var surface = new GameObject(name);
            surface.transform.SetParent(parent.transform, false);
            surface.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = surface.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

}
