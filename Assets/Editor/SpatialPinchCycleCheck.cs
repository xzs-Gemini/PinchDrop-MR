using System.Collections;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.XR.PXR;

// Run in batch Play Mode. Only the hand samples are synthetic.
[InitializeOnLoad]
public static class SpatialPinchCycleCheck
{
    private const string Active = "PinchDrop.SpatialPinchCycleCheck";
    static SpatialPinchCycleCheck() { EditorApplication.update += StartWhenPlaying; }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/PinchDropMR.unity");
        SessionState.SetBool(Active, true);
        SessionState.SetFloat(Active + ".time", (float)EditorApplication.timeSinceStartup);
        EditorApplication.isPlaying = true;
    }

    private static void StartWhenPlaying()
    {
        if (!SessionState.GetBool(Active, false)) return;
        if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Active + ".time", 0) > 40)
        {
            End(false, "Cycle timed out");
            return;
        }
        if (!EditorApplication.isPlaying || Time.frameCount < 2) return;
        var scene = Object.FindObjectOfType<PhotoToSnow>();
        if (!scene) return;
        if (PhotoToSnow.EditorHandSample == null)
        {
            bool capture = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("PINCHDROP_CAPTURE_SECTORS")) ||
                !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("PINCHDROP_CAPTURE_TRANSITION"));
            scene.head.targetTexture = capture ? new RenderTexture(800, 520, 24) : new RenderTexture(256, 256, 24);
            scene.StartCoroutine(Check(scene));
        }
        // XGRIDS advances its load on camera render callbacks. Batch mode has no visible Game view.
        scene.head.Render();
    }

    private static IEnumerator Check(PhotoToSnow scene)
    {
        bool? contact = false, otherHand = null;
        bool target = true;
        bool rayOnly = true;
        string frames = System.Environment.GetEnvironmentVariable("PINCHDROP_CAPTURE_TRANSITION");
        PhotoToSnow.EditorHandSample = side =>
        {
            bool left = side == HandType.HandLeft;
            bool? pinched = left ? contact : otherHand;
            if (!pinched.HasValue) return null;
            var hand = new HandAimState { aimStatus = HandAimStatus.AimComputed };
            if (pinched.Value) hand.aimStatus |= HandAimStatus.AimIndexPinching;
            if (left && rayOnly) hand.aimStatus |= HandAimStatus.AimRayTouched;
            if (left && target)
            {
                var p = scene.head.transform.parent.InverseTransformPoint(scene.photo.transform.position) - Vector3.forward * .08f;
                hand.aimStatus |= HandAimStatus.AimRayValid;
                hand.aimRayPose.Position = new Vector3f { x=p.x, y=p.y, z=-p.z };
                hand.aimRayPose.Orientation = new Quatf { w=-1 };
            }
            return hand;
        };
        while (!scene.snow.Cached || !scene.photo.enabled) yield return null;
        yield return new WaitForSecondsRealtime(.2f);
        if (scene.snow.Ready) { End(false, "Ray touch opened the card without a pinch"); yield break; }
        Capture(scene, frames, "00-card");
        rayOnly = false;
        contact = true;
        while (!scene.photo.forceRenderingOff) yield return null;
        yield return new WaitForSecondsRealtime(.55f);
        Capture(scene, frames, "01-opening-centre");
        yield return new WaitForSecondsRealtime(.63f);
        if (!Animating(scene)) { End(false, "Expansion skipped the transition"); yield break; }
        Capture(scene, frames, "02-opening-edges");
        while (!Open(scene)) yield return null;
        Capture(scene, frames, "03-open");
        target = false;
        yield return new WaitForSecondsRealtime(.25f);
        if (!Open(scene)) { End(false, "Held pinch closed the first reveal"); yield break; }
        contact = null;
        yield return new WaitForSecondsRealtime(.055f);
        contact = true;
        yield return new WaitForSecondsRealtime(.2f);
        if (!Open(scene)) { End(false, "Tracking reacquisition closed the scene"); yield break; }
        otherHand = true;
        contact = false;
        rayOnly = true;
        yield return new WaitForSecondsRealtime(.25f);
        if (!Open(scene)) { End(false, "Ray touch closed the scene"); yield break; }
        rayOnly = false;
        contact = true;
        float deadline = Time.realtimeSinceStartup + .065f;
        while (!scene.photo.forceRenderingOff && Time.realtimeSinceStartup < deadline) yield return null;
        if (!Animating(scene)) { End(false, "Short free pinch failed while the other hand was held"); yield break; }
        yield return new WaitForSecondsRealtime(.88f);
        if (!Animating(scene)) { End(false, "Closure skipped the animated return"); yield break; }
        Capture(scene, frames, "04-closing-edges");
        yield return new WaitForSecondsRealtime(.49f);
        Capture(scene, frames, "05-closing-card");
        while (scene.photo.forceRenderingOff) yield return null;
        if (scene.frontSurface.activeSelf || scene.surround.activeSelf || scene.snow.Ready || Buffers(scene) != 0 ||
            scene.photo.sharedMaterial.GetFloat("_Dissolve") != 0)
        { End(false, "Card or renderer state did not reset"); yield break; }
        target = true;
        Capture(scene, frames, "06-restored-card");
        yield return new WaitForSecondsRealtime(.25f);
        if (!scene.photo.enabled || scene.snow.Ready) { End(false, "Held close pinch reopened the scene"); yield break; }
        contact = false;
        yield return new WaitForSecondsRealtime(.25f);
        contact = true;
        while (!Open(scene)) yield return null;
        string capture = System.Environment.GetEnvironmentVariable("PINCHDROP_CAPTURE_SECTORS");
        if (!string.IsNullOrEmpty(capture)) yield return StreetSectorCapture.Render(scene, capture);
        End(Open(scene), "Card -> animated open -> animated return -> reopen; brief free pinch, other hand held, ray touch and tracking loss");
    }

    private static int Buffers(PhotoToSnow s) => s.head.GetCommandBuffers(CameraEvent.AfterEverything)
        .Count(b => b.name == "Blend snow with PICO passthrough");
    private static bool SceneVisible(PhotoToSnow s) => s.snow.Ready && s.frontSurface.activeSelf && s.surround.activeSelf && Buffers(s) == 1;
    private static bool Open(PhotoToSnow s) => SceneVisible(s) && !s.photo.enabled;
    private static bool Animating(PhotoToSnow s) => SceneVisible(s) && s.photo.enabled && s.photo.forceRenderingOff;

    private static void Capture(PhotoToSnow scene, string folder, string name)
    {
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        scene.head.Render();
        var previous = RenderTexture.active;
        var target = scene.head.targetTexture;
        RenderTexture.active = target;
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
        pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        pixels.Apply();
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), pixels.EncodeToPNG());
        RenderTexture.active = previous;
        Object.Destroy(pixels);
    }

    private static void End(bool ok, string detail)
    {
        SessionState.SetBool(Active, false);
        PhotoToSnow.EditorHandSample = null;
        Debug.Log("[Spatial cycle] " + (ok ? "PASS " : "FAIL ") + detail);
        EditorApplication.Exit(ok ? 0 : 1);
    }
}
