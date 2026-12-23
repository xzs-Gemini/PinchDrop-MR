using System.IO;
using System.Text;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

[ScriptedImporter(1, "snowmesh")]
public sealed class StreetMeshImporter : ScriptedImporter
{
    public override void OnImportAsset(AssetImportContext context)
    {
        using var reader = new BinaryReader(File.OpenRead(context.assetPath));
        int nameLength = reader.ReadInt32();
        int vertexCount = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        bool hasColours = reader.ReadInt32() != 0;
        string textureName = Encoding.ASCII.GetString(reader.ReadBytes(nameLength));
        var positions = new Vector3[vertexCount];
        var uv = new Vector2[vertexCount];
        var colours = new Color32[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            colours[i] = hasColours
                ? new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte())
                : new Color32(255, 255, 255, 255);
        }
        var indices = new int[indexCount];
        for (int i = 0; i < indexCount; i++) indices[i] = reader.ReadInt32();
        if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException(context.assetPath);
        var mesh = new Mesh { name = textureName, indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = positions;
        mesh.uv = uv;
        mesh.colors32 = colours;
        mesh.triangles = indices;
        mesh.UploadMeshData(true);
        context.AddObjectToAsset("mesh", mesh);
        context.SetMainObject(mesh);
    }
}
