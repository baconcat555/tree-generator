using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;

/// <summary>
/// Exports a tree resource (TreeInstanceData) as a binary STL.
/// Use the node's "Export STL" button in the editor, or call
/// TreeStlExporter.Export(tree, path) from code.
///
/// The STL is in the tree's own space: trunk base at the origin, upright, with no
/// scene position or RotationAngle applied.
/// </summary>
[Tool]
public partial class TreeStlExporter : Node
{
    [Export] public TreeInstanceData TreeResource { get; set; }

    // Leave empty to save next to the tree resource (same name, .stl)
    [Export(PropertyHint.GlobalSaveFile, "*.stl")]
    public string OutputPath { get; set; } = "";

    // STL has no units (slicers read it as millimetres). Multiplies every vertex.
    [Export] public float Scale { get; set; } = 1f;

    // Godot is Y-up; most slicers and CAD tools are Z-up
    [Export] public bool ZUp { get; set; } = true;

    // Turn on if the exported model looks inside-out in your slicer
    [Export] public bool FlipWinding { get; set; } = false;

    [ExportToolButton("Export STL")]
    public Callable ExportButton => Callable.From(ExportStl);

    public void ExportStl()
    {
        if (TreeResource == null)
        {
            GD.PushError("TreeResource has not been assigned.");
            return;
        }

        string path = OutputPath;

        if (string.IsNullOrWhiteSpace(path))
        {
            if (string.IsNullOrEmpty(TreeResource.ResourcePath))
            {
                GD.PushError("OutputPath is empty and the tree has no file path to save next to.");
                return;
            }

            path = TreeResource.ResourcePath.GetBaseName() + ".stl";
        }

        if (!path.EndsWith(".stl", StringComparison.OrdinalIgnoreCase))
            path += ".stl";

        Error err = Export(TreeResource, path, Scale, ZUp, FlipWinding);
        if (err != Error.Ok)
            GD.PushError($"STL export failed: {err}");
    }

    // ------------------------------------------------------------------
    // Static API
    // ------------------------------------------------------------------

    public static Error Export(
        TreeInstanceData tree,
        string path,
        float scale = 1f,
        bool zUp = true,
        bool flipWinding = false)
    {
        Mesh mesh = ResolveMesh(tree);

        if (mesh == null)
        {
            GD.PushError("The tree has no mesh, and no word/parameters to rebuild one from.");
            return Error.InvalidData;
        }

        return ExportMesh(mesh, path, scale, zUp, flipWinding);
    }

    public static Error ExportMesh(
        Mesh mesh,
        string path,
        float scale = 1f,
        bool zUp = true,
        bool flipWinding = false)
    {
        List<(Vector3 a, Vector3 b, Vector3 c)> triangles = CollectTriangles(mesh, scale, zUp, flipWinding);

        if (triangles.Count == 0)
        {
            GD.PushError("The mesh has no triangles to export.");
            return Error.InvalidData;
        }

        byte[] bytes = BuildBinaryStl(triangles);

        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());

        using Godot.FileAccess file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write);
        if (file == null)
            return Godot.FileAccess.GetOpenError();

        file.StoreBuffer(bytes);

        GD.Print($"Exported STL: {triangles.Count} triangles to {ProjectSettings.GlobalizePath(path)}");
        return Error.Ok;
    }

    // ------------------------------------------------------------------
    // Internals
    // ------------------------------------------------------------------

    // Prefer the saved mesh; otherwise rebuild it from the word (or the parameters)
    private static Mesh ResolveMesh(TreeInstanceData tree)
    {
        if (tree == null)
            return null;

        if (tree.TreeMesh != null && tree.TreeMesh.GetSurfaceCount() > 0)
            return tree.TreeMesh;

        if (tree.Parameters == null)
            return null;

        if (!string.IsNullOrEmpty(tree.Word))
            return SolidTreeMesher.Generate(TreeGenerator.Interpret(tree.Word), tree.Parameters);

        return TreeGenerator.BuildMesh(tree.Parameters, out _);
    }

    private static List<(Vector3 a, Vector3 b, Vector3 c)> CollectTriangles(
        Mesh mesh, float scale, bool zUp, bool flipWinding)
    {
        var result = new List<(Vector3, Vector3, Vector3)>();

        // GetFaces() returns every triangle of the mesh as a flat list (3 vertices each),
        // for any Mesh type. Non-triangle surfaces (lines, points) are ignored.
        Vector3[] faces = mesh.GetFaces();

        for (int i = 0; i + 2 < faces.Length; i += 3)
        {
            Vector3 a = Convert(faces[i], scale, zUp);
            Vector3 b = Convert(faces[i + 1], scale, zUp);
            Vector3 c = Convert(faces[i + 2], scale, zUp);

            // Godot front faces are clockwise; STL wants counter-clockwise
            if (flipWinding)
                result.Add((a, b, c));
            else
                result.Add((a, c, b));
        }

        return result;
    }

    // Y-up -> Z-up is a proper rotation (+90 degrees about X), so winding is preserved
    private static Vector3 Convert(Vector3 v, float scale, bool zUp)
    {
        v *= scale;
        return zUp ? new Vector3(v.X, -v.Z, v.Y) : v;
    }

    private static byte[] BuildBinaryStl(List<(Vector3 a, Vector3 b, Vector3 c)> triangles)
    {
        // Drop zero-area triangles; they have no normal and upset some slicers
        var kept = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n)>(triangles.Count);

        foreach (var (a, b, c) in triangles)
        {
            Vector3 n = (b - a).Cross(c - a);
            if (n.LengthSquared() < 1e-18f)
                continue;

            kept.Add((a, b, c, n.Normalized()));
        }

        using var stream = new MemoryStream(84 + kept.Count * 50);
        using var writer = new BinaryWriter(stream);

        // 80-byte header (must not start with "solid")
        byte[] header = new byte[80];
        byte[] text = Encoding.ASCII.GetBytes("Binary STL exported from Godot TreeStlExporter");
        Array.Copy(text, header, Math.Min(text.Length, header.Length));
        writer.Write(header);

        writer.Write((uint)kept.Count);

        foreach (var (a, b, c, n) in kept)
        {
            WriteVector(writer, n);
            WriteVector(writer, a);
            WriteVector(writer, b);
            WriteVector(writer, c);
            writer.Write((ushort)0); // attribute byte count
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteVector(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }
}