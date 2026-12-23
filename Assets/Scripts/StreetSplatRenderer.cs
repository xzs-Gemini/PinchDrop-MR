using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

// Draws the original degree-zero street splats, using a shared depth order for
// both eyes and submitting only splats that may reach the padded stereo frustum.
internal sealed class StreetSplatRenderer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Splat
    {
        public Vector4 centreAndRadius, color, covariance0, covariance1;
    }

    private struct View
    {
        public Vector3 centre, forward, right, up;
        public float tanX, tanY;
    }

    private const int Bins = 1 << 15;
    private static readonly int Data = Shader.PropertyToID("_Splats");
    private static readonly int Order = Shader.PropertyToID("_VisibleOrder");
    private static readonly int Opacity = Shader.PropertyToID("_StreetOpacity");
    private const CameraEvent DrawEvent = CameraEvent.AfterForwardAlpha;
    private readonly Splat[] splats;
    private readonly GraphicsBuffer splatBuffer;
    private readonly GraphicsBuffer[] orders;
    private readonly uint[] sorted, candidates;
    private readonly ushort[] keys;
    private readonly int[] histogram = new int[Bins];
    private readonly Camera camera;
    private readonly Transform space;
    private readonly Material material;
    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private readonly CommandBuffer commands = new CommandBuffer { name = "Draw visible snow splats" };
    private int buffer, visible;
    private View lastView;
    private Task<int> sorting;
    private float opacity;
    private bool drawing;

    public static Task<byte[]> ReadAsync(string path) => Task.Run(() =>
    {
        using (var stream = File.OpenRead(path))
        using (var zip = new GZipStream(stream, CompressionMode.Decompress))
        using (var raw = new MemoryStream())
        {
            zip.CopyTo(raw);
            return raw.ToArray();
        }
    });

    public StreetSplatRenderer(byte[] raw, Shader shader, Camera camera, Transform space)
    {
        this.camera = camera;
        this.space = space;
        splats = Decode(raw);
        int count = splats.Length;
        sorted = new uint[count];
        candidates = new uint[count];
        keys = new ushort[count];
        splatBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 64);
        splatBuffer.SetData(splats);
        orders = new[] { new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 4),
                         new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 4) };
        material = new Material(shader);
        camera.AddCommandBuffer(DrawEvent, commands);
    }

    public void Show()
    {
        drawing = true;
        lastView = GetView();
        // There may still be a worker finishing the last, hidden view.
        if (sorting != null) sorting.GetAwaiter().GetResult();
        sorting = null;
        Upload(Sort(lastView));
        Debug.Log($"[PinchDrop MR] Street renderer selected {visible:N0}/{splats.Length:N0} original splats.");
    }

    public void SetOpacity(float value)
    {
        if (opacity == value) return;
        opacity = value;
        Record();
    }

    public void Hide()
    {
        drawing = false;
        opacity = 0;
        commands.Clear();
    }

    public void Update()
    {
        if (!drawing) return;
        if (sorting != null)
        {
            if (!sorting.IsCompleted) return;
            Upload(sorting.GetAwaiter().GetResult());
            sorting = null;
        }
        View view = GetView();
        if (Vector3.Dot(view.forward, lastView.forward) > .9998f &&
            Vector3.Dot(view.up, lastView.up) > .9998f &&
            (view.centre - lastView.centre).sqrMagnitude < .0064f) return;
        lastView = view;
        sorting = Task.Run(() => Sort(view));
    }

    private void Upload(int count)
    {
        visible = count;
        buffer = 1 - buffer;
        if (visible > 0) orders[buffer].SetData(sorted, 0, 0, visible);
        Record();
    }

    private void Record()
    {
        commands.Clear();
        if (!drawing || visible == 0 || opacity <= 0) return;
        properties.SetBuffer(Data, splatBuffer);
        properties.SetBuffer(Order, orders[buffer]);
        properties.SetFloat(Opacity, opacity);
        commands.DrawProcedural(space.localToWorldMatrix, material, 0, MeshTopology.Triangles, visible * 6, 1, properties);
    }

    private View GetView()
    {
        var pose = camera.transform;
        var matrix = space.worldToLocalMatrix;
        var left = camera.stereoEnabled ? camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left) : camera.projectionMatrix;
        var right = camera.stereoEnabled ? camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right) : left;
        return new View
        {
            centre = matrix.MultiplyPoint3x4(pose.position),
            right = matrix.MultiplyVector(pose.right).normalized,
            up = matrix.MultiplyVector(pose.up).normalized,
            forward = matrix.MultiplyVector(pose.forward).normalized,
            tanX = 1.25f * Mathf.Max((1 + Mathf.Abs(left.m02)) / left.m00, (1 + Mathf.Abs(right.m02)) / right.m00),
            tanY = 1.25f * Mathf.Max((1 + Mathf.Abs(left.m12)) / left.m11, (1 + Mathf.Abs(right.m12)) / right.m11),
        };
    }

    private int Sort(View view)
    {
        Array.Clear(histogram, 0, histogram.Length);
        int count = 0;
        var origin = view.centre;
        var forward = view.forward;
        var right = view.right;
        var up = view.up;
        float expandX = (float)Math.Sqrt(1 + view.tanX * view.tanX);
        float expandY = (float)Math.Sqrt(1 + view.tanY * view.tanY);
        for (int i = 0; i < splats.Length; i++)
        {
            var p = splats[i].centreAndRadius;
            if (splats[i].color.w < 1f / 255f) continue;
            float x = p.x - origin.x, y = p.y - origin.y, z = p.z - origin.z;
            float depth = x * forward.x + y * forward.y + z * forward.z;
            // Pad for eye separation, lateral motion and the pending worker result.
            float pad = p.w + .16f;
            if (depth <= -pad) continue;
            if (Math.Abs(x * right.x + y * right.y + z * right.z) > depth * view.tanX + pad * expandX ||
                Math.Abs(x * up.x + y * up.y + z * up.z) > depth * view.tanY + pad * expandY) continue;
            int key = (int)((Bins - 1) * Math.Max(0, depth) / (Math.Max(0, depth) + 4));
            candidates[count] = (uint)i;
            keys[count] = (ushort)key;
            histogram[key]++;
            count++;
        }
        int head = 0;
        for (int i = Bins - 1; i >= 0; i--)
        {
            int size = histogram[i];
            histogram[i] = head;
            head += size;
        }
        for (int i = 0; i < count; i++) sorted[histogram[keys[i]]++] = candidates[i];
        return count;
    }

    private static Splat[] Decode(byte[] raw)
    {
        if (raw.Length < 16 || BitConverter.ToUInt32(raw, 0) != 0x5053474e ||
            BitConverter.ToInt32(raw, 4) != 3 || raw[12] != 0 || raw[13] > 24)
            throw new InvalidDataException("Expected degree-zero SPZ v3 street splats.");
        int n = BitConverter.ToInt32(raw, 8);
        if (n <= 0 || raw.LongLength != 16L + 20L * n) throw new InvalidDataException("Invalid street splat count.");
        float step = 1f / (1 << raw[13]);
        int alpha = 16 + 9 * n, rgb = alpha + n, scale = rgb + 3 * n, rotation = scale + 3 * n;
        var result = new Splat[n];
        var q = new float[4];
        var scales = new float[256];
        for (int i = 0; i < scales.Length; i++) scales[i] = Mathf.Exp(i / 16f - 10);
        for (int i = 0; i < n; i++)
        {
            int p = 16 + 9 * i, c = rgb + 3 * i, s = scale + 3 * i;
            uint packed = BitConverter.ToUInt32(raw, rotation + 4 * i);
            int largest = (int)(packed >> 30);
            float sum = 0;
            for (int j = 3; j >= 0; j--)
            {
                if (j == largest) continue;
                float value = (packed & 511) * (.70710678f / 511);
                q[j] = (packed & 512) != 0 ? -value : value;
                sum += value * value;
                packed >>= 10;
            }
            q[largest] = Mathf.Sqrt(Mathf.Max(0, 1 - sum));
            var rot = new Quaternion(q[0], q[1], q[2], q[3]);
            float sx = scales[raw[s]], sy = scales[raw[s + 1]], sz = scales[raw[s + 2]];
            var a = rot * new Vector3(sx, 0, 0);
            var b = rot * new Vector3(0, sy, 0);
            var d = rot * new Vector3(0, 0, sz);
            var x = new Vector3(a.x, b.x, d.x);
            var y = new Vector3(a.y, b.y, d.y);
            var z = new Vector3(a.z, b.z, d.z);
            const float dc = .28209479f / (.15f * 255);
            result[i] = new Splat
            {
                centreAndRadius = new Vector4(ReadPosition(raw, p) * step, ReadPosition(raw, p + 3) * step,
                    ReadPosition(raw, p + 6) * step, 3.34f * Mathf.Max(sx, Mathf.Max(sy, sz))),
                color = new Vector4(Mathf.Clamp01(.5f + dc * (raw[c] - 127.5f)),
                    Mathf.Clamp01(.5f + dc * (raw[c + 1] - 127.5f)),
                    Mathf.Clamp01(.5f + dc * (raw[c + 2] - 127.5f)), raw[alpha + i] / 255f),
                covariance0 = new Vector4(Vector3.Dot(x, x), Vector3.Dot(x, y), Vector3.Dot(x, z), Vector3.Dot(y, y)),
                covariance1 = new Vector4(Vector3.Dot(y, z), Vector3.Dot(z, z), 0, 0),
            };
        }
        return result;
    }

    private static int ReadPosition(byte[] raw, int index) => (raw[index] | raw[index + 1] << 8 | raw[index + 2] << 16) << 8 >> 8;

    public void Dispose()
    {
        if (camera) camera.RemoveCommandBuffer(DrawEvent, commands);
        commands.Release();
        splatBuffer.Dispose();
        foreach (var order in orders) order.Dispose();
        UnityEngine.Object.Destroy(material);
    }
}
