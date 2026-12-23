using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using LCCCore;
using UnityEngine;
using UnityEngine.Networking;

public sealed class SnowScene : MonoBehaviour
{
    public LCCManager manager;
    public string edgeCacheVersion;
    public string spatialArchive = "StreetEdges.lccpack";
    public int spatialCapacity = 2;
    public Shader streetSplatShader;
    public bool Cached { get; private set; }
    public bool Ready { get; private set; }
    public bool CanStartLoad => Cached && !loading;
    private enum Tier { Coarse, Medium, Fine, Edges }
    private static readonly string[] Folders = { "coarse", "medium", "fine", "edges" };
    private LCCCore.Renderer rendererInstance;
    private StreetSplatRenderer streetRenderer;
    private readonly bool[] unavailable = new bool[4];
    private bool spatial;
    private bool hidden;
    private string directory;
    private Tier active, candidate;
    private bool loading, expanded;
    private float frameSeconds, candidateSince, nextUpgrade;
    private Transform viewer;
    private Vector3 entryPosition;
    public bool Failed { get; private set; }


    public IEnumerator Prepare(bool useSurfaces = false)
    {
        spatial = useSurfaces;
        string cacheVersion = spatial ? edgeCacheVersion : "snow-dc6d8cb58855eb6";
        directory = Path.Combine(Application.persistentDataPath, cacheVersion);
        string metadata = Path.Combine(directory, spatial ? "edges" : "coarse", "meta.lcc2");
        if (!File.Exists(metadata))
        {
            string url = Application.streamingAssetsPath + "/" + (spatial ? spatialArchive : "SnowStreet.lccpack");
            if (!url.Contains("://")) url = new Uri(url).AbsoluteUri;
            using (var request = UnityWebRequest.Get(url))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) { Fail(request.error); yield break; }
                byte[] archive = request.downloadHandler.data;
                var unpack = Task.Run(() => Extract(archive, directory));
                while (!unpack.IsCompleted) yield return null;
                if (unpack.IsFaulted) { Fail(unpack.Exception.GetBaseException().Message); yield break; }
            }
        }

        if (spatial && streetSplatShader && SystemInfo.graphicsShaderLevel >= 45)
        {
            string path = Path.Combine(directory, "edges", "data", "3dgs", "snow.spz");
            var read = StreetSplatRenderer.ReadAsync(path);
            while (!read.IsCompleted) yield return null;
            if (read.IsFaulted) { Fail(read.Exception.GetBaseException().Message); yield break; }
            streetRenderer = new StreetSplatRenderer(read.Result, streetSplatShader, Camera.main, transform);
        }
        Cached = true;
    }

    public void LoadAtPose()
    {
        try
        {
            hidden = false;
            if (streetRenderer != null)
            {
                streetRenderer.Show();
                Ready = true;
                return;
            }
            if (rendererInstance == null)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                manager.SetPlatformType(PlatformType.Pico);
                manager.SetVRPerformance(true);
                int capacity = spatial ? spatialCapacity : 67;
#else
                manager.SetPlatformType(PlatformType.PC);
                manager.SetMainCamera(Camera.main);
                int capacity = spatial ? Mathf.Max(11, spatialCapacity) : 67;
#endif
                manager.SetMaxBufferSplat(capacity);
                manager.SetMaxRenderSplats(capacity);
                rendererInstance = manager.GetRender(transform);
                if (rendererInstance == null) throw new InvalidOperationException("LCC mobile renderer unavailable");
            }
            else
            {
                rendererInstance.SetEnable(true);
            }
            viewer = Camera.main.transform;
            entryPosition = viewer.position;
            manager.SetAlpha(0f);
            if (spatial)
            {
                SelectTier(Tier.Edges);
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            // The previous medium-first path saturated the GPU during the reveal.
            SelectTier(Tier.Coarse);
#else
            SelectTier(Tier.Medium);
#endif
        }
        catch (Exception error) { Fail(error.Message); }
    }

    private static void Extract(byte[] bytes, string directory)
    {
        string staging = directory + ".partial";
        Directory.CreateDirectory(staging);
        using (var archive = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read))
        {
            foreach (var entry in archive.Entries)
            {
                string root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                string file = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                if (!file.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException(entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var input = entry.Open())
                using (var output = File.Create(file)) input.CopyTo(output);
            }
        }
        Directory.Move(staging, directory);
    }

    private void SelectTier(Tier tier)
    {
        // SDK 2.3.0 MobileLOD allows one Renderer. Unload preserves its manager registration.
        loading = true;
        if (Ready) rendererInstance.Unload();
        LoadTier(tier, Ready);
    }

    private void LoadTier(Tier tier, bool canRestore)
    {
        string path = Path.Combine(directory, Folders[(int)tier], "meta.lcc2");
        rendererInstance.Load(path, null, () => Activate(tier), message =>
        {
            if (hidden)
            {
                loading = false;
                return;
            }
            unavailable[(int)tier] = true;
            if (canRestore)
            {
                Debug.LogWarning("[PinchDrop MR] Restoring previous snow detail: " + message);
                LoadTier(active, false);
                return;
            }
            loading = false;
            Fail(message);
        });
    }

    private void Activate(Tier tier)
    {
        if (hidden)
        {
            rendererInstance.Unload();
            loading = false;
            Ready = false;
            return;
        }
        if (expanded) manager.SetAlpha(1f);
        active = candidate = tier;
        loading = false;
        Ready = true;
        candidateSince = Time.unscaledTime;
        Debug.Log("[PinchDrop MR] XGRIDS snow active: " + tier);
    }

    public void SetOpacity(float alpha)
    {
        if (streetRenderer != null) streetRenderer.SetOpacity(alpha);
        else manager.SetAlpha(alpha);
    }
    public void Hide()
    {
        hidden = true;
        expanded = Ready = false;
        if (streetRenderer != null)
        {
            streetRenderer.Hide();
            return;
        }
        manager.SetAlpha(0f);
        rendererInstance.SetEnable(false);
        if (!loading) rendererInstance.Unload();
    }
    public void FinishReveal()
    {
        expanded = true;
        frameSeconds = 1f/72f;
        nextUpgrade = Time.unscaledTime + 6f;
    }

    private void Update()
    {
        streetRenderer?.Update();
        if (spatial || !expanded || loading || !Ready || !viewer) return;
        float now = Time.unscaledTime;
        frameSeconds = Mathf.Lerp(frameSeconds, Mathf.Min(Time.unscaledDeltaTime, .2f), .08f);
        Tier desired = active;
        float forward = Vector3.Dot(viewer.position - entryPosition, transform.forward);
        if (active != Tier.Coarse && frameSeconds > .032f)
            desired = (Tier)((int)active - 1);
        else if (active == Tier.Fine && forward < .1f)
            desired = Tier.Medium;
        else if (now > nextUpgrade && frameSeconds < .0175f)
        {
            if (active == Tier.Coarse && forward > .12f) desired = Tier.Medium;
            if (active == Tier.Medium && forward > .27f) desired = Tier.Fine;
        }
        if (unavailable[(int)desired]) desired = active;
        if (candidate != desired)
        {
            candidate = desired;
            candidateSince = now;
        }
        if (candidate == active || now - candidateSince < 2.5f) return;
        if ((int)desired < (int)active) nextUpgrade = now + 30f;
        SelectTier(desired);
    }

    private void Fail(string message)
    {
        Failed = true;
        Debug.LogError("[PinchDrop MR] Snow load failed: " + message);
    }

    private void OnDestroy()
    {
        streetRenderer?.Dispose();
        rendererInstance?.Dispose();
    }
}


