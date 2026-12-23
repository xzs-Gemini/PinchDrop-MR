using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

public static class StreetSectorCapture
{
    // Exercise the same camera, archive and XGRIDS renderer used by the build scene.
    public static IEnumerator Render(PhotoToSnow entry, string path)
    {
        Directory.CreateDirectory(path);
        var camera = entry.head;
        var rig = camera.transform.root;
        var rotation = rig.rotation;
        var position = rig.position;
        var oldTarget = camera.targetTexture;
        var target = new RenderTexture(800, 520, 24);
        camera.targetTexture = target;
        camera.aspect = 800f / 520f;
        camera.fieldOfView = 62f;
        var materials = entry.surround.GetComponentsInChildren<MeshRenderer>()
            .Select(m => m.sharedMaterial).Distinct().Where(m => m.IsKeywordEnabled("STREET_SECTOR_CUT")).ToArray();
        bool compareLean = System.Environment.GetEnvironmentVariable("PINCHDROP_CAPTURE_LEAN") == "1";
        foreach (int angle in new[] {0,-42,42,-68,68,-120,120})
        {
            rig.SetPositionAndRotation(position,rotation);
            rig.RotateAround(camera.transform.position, Vector3.up, angle);
            yield return new WaitForSecondsRealtime(.15f);
            Save(camera,path,angle,"sectors");
            if (angle == 0) continue;
            entry.snow.SetOpacity(0);
            yield return new WaitForSecondsRealtime(.1f);
            Save(camera,path,angle,"no-splats");
            foreach (var mat in materials) mat.DisableKeyword("STREET_SECTOR_CUT");
            yield return null;
            Save(camera,path,angle,"legacy-geometry");
            foreach (var mat in materials) mat.EnableKeyword("STREET_SECTOR_CUT");
            entry.snow.SetOpacity(1);
            if (compareLean && Mathf.Abs(angle) == 42)
            {
                Vector3 centre = rig.position;
                Vector3 shift = rotation * Vector3.right * .15f;
                rig.position = centre - shift;
                yield return new WaitForSecondsRealtime(.15f);
                Save(camera,path,angle,"lean-left");
                rig.position = centre + shift;
                yield return new WaitForSecondsRealtime(.15f);
                Save(camera,path,angle,"lean-right");
            }
        }
        rig.SetPositionAndRotation(position,rotation);
        camera.targetTexture = oldTarget;
        Object.Destroy(target);
    }

    private static void Save(Camera camera, string path, int angle, string variant)
    {
        camera.Render();
        var previous = RenderTexture.active;
        var render = camera.targetTexture;
        RenderTexture.active = render;
        var pixels = new Texture2D(render.width,render.height,TextureFormat.RGB24,false);
        pixels.ReadPixels(new Rect(0,0,render.width,render.height),0,0);
        pixels.Apply();
        File.WriteAllBytes(Path.Combine(path,$"{angle}_{variant}.png"),pixels.EncodeToPNG());
        Object.Destroy(pixels);
        RenderTexture.active = previous;
    }
}
