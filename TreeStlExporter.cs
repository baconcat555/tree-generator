using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;

/// <summary>
/// Exports a tree resource (TreeInstanceData) as a binary STL, set up for 3D printing.
/// I use the node's "Export STL" button in the editor, or call
/// TreeStlExporter.Export(tree, path, options) from code.
///
/// The STL is in the tree's own space, trunk at the origin and upright, with no
/// scene position or RotationAngle applied. The lowest point ends up at Z=0 (or Y=0).
/// </summary>
[Tool]
public partial class TreeStlExporter : Node
{
    [Export] public TreeInstanceData TreeResource { get; set; }

    // Leave empty to save it next to the tree resource (same name, .stl)
    [Export(PropertyHint.GlobalSaveFile, "*.stl")]
    public string OutputPath { get; set; } = "";

    [ExportGroup("Size")]
    // If this is above 0 the tree gets scaled so its height is exactly this many mm (Scale is ignored).
    [Export] public float TargetHeightMm { get; set; } = 120f;
    // Only used when TargetHeightMm is 0. STL has no units (slicers read it as mm).
    [Export] public float Scale { get; set; } = 1f;

    [ExportGroup("Printability")]
    // Radius added to every branch (mm). The thinnest branches end up about 2x this wide.
    // 0 turns it off. About 0.4 works for a 0.4 mm nozzle.
    [Export] public float ThickenMm { get; set; } = 0.4f;
    // Disconnected pieces whose largest dimension is smaller than this (mm) get deleted. 0 turns it off.
    [Export] public float RemoveSmallPartsMm { get; set; } = 3f;
    [Export] public bool AddBase { get; set; } = true;
    // 0 is automatic (based on the trunk footprint)
    [Export] public float BaseRadiusMm { get; set; } = 0f;
    [Export] public float BaseThicknessMm { get; set; } = 2f;

    [ExportGroup("Orientation")]
    // Godot is Y up but most slicers and CAD tools are Z up
    [Export] public bool ZUp { get; set; } = true;
    // The mesh gets auto oriented outward so I should rarely need this.
    // Only turn this on if the final model still looks inside out in my slicer.
    [Export] public bool FlipWinding { get; set; } = false;

    [ExportToolButton("Export STL")]
    public Callable ExportButton => Callable.From(ExportStl);

    public class StlOptions
    {
        public float Scale = 1f;
        public float TargetHeightMm = 0f;
        public float ThickenMm = 0f;
        public float RemoveSmallPartsMm = 0f;
        public bool AddBase = false;
        public float BaseRadiusMm = 0f;
        public float BaseThicknessMm = 2f;
        public bool ZUp = true;
        public bool FlipWinding = false;
    }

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

        var options = new StlOptions
        {
            Scale = Scale,
            TargetHeightMm = TargetHeightMm,
            ThickenMm = ThickenMm,
            RemoveSmallPartsMm = RemoveSmallPartsMm,
            AddBase = AddBase,
            BaseRadiusMm = BaseRadiusMm,
            BaseThicknessMm = BaseThicknessMm,
            ZUp = ZUp,
            FlipWinding = FlipWinding
        };

        Error err = Export(TreeResource, path, options);
        if (err != Error.Ok)
            GD.PushError($"STL export failed: {err}");
    }

    // ------------------------------------------------------------------
    // Static API
    // ------------------------------------------------------------------

    public static Error Export(TreeInstanceData tree, string path, StlOptions options = null)
    {
        Mesh mesh = ResolveMesh(tree);

        if (mesh == null)
        {
            GD.PushError("The tree has no mesh, and no word/parameters to rebuild one from.");
            return Error.InvalidData;
        }

        return ExportMesh(mesh, path, options);
    }

    public static Error ExportMesh(Mesh mesh, string path, StlOptions options = null)
    {
        options ??= new StlOptions();

        if (!BuildPrintMesh(mesh, options, out List<Vector3> verts, out List<int> idx))
        {
            GD.PushError("The mesh has no triangles to export.");
            return Error.InvalidData;
        }

        byte[] bytes = BuildBinaryStl(verts, idx, options.FlipWinding, out int count);

        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());

        using Godot.FileAccess file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write);
        if (file == null)
            return Godot.FileAccess.GetOpenError();

        file.StoreBuffer(bytes);

        GD.Print($"Exported STL: {count} triangles to {ProjectSettings.GlobalizePath(path)}");
        return Error.Ok;
    }

    // ------------------------------------------------------------------
    // Mesh resolution
    // ------------------------------------------------------------------

    // Use the saved mesh if there is one, otherwise rebuild it from the word (or the parameters)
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

    // ------------------------------------------------------------------
    // Print mesh pipeline
    // ------------------------------------------------------------------

private static bool BuildPrintMesh(Mesh mesh, StlOptions o, out List<Vector3> verts, out List<int> idx)
{
    verts = new List<Vector3>();
    idx = new List<int>();
    return BuildPrintMeshCore(mesh, o, verts, idx);
}

private static bool BuildPrintMeshCore(Mesh mesh, StlOptions o, List<Vector3> verts, List<int> idx)
{
    // GetFaces() returns every triangle as a flat list (3 vertices each)
    Vector3[] faces = mesh.GetFaces();
    if (faces.Length < 3)
        return false;

    // 1. Convert the axes. Godot front faces are clockwise so I swap b and c so the
    //    working mesh is counter-clockwise (the outward normal is the cross product).
    var pts = new Vector3[faces.Length];
    for (int i = 0; i + 2 < faces.Length; i += 3)
    {
        pts[i] = ConvertAxes(faces[i], o.ZUp);
        pts[i + 1] = ConvertAxes(faces[i + 2], o.ZUp);
        pts[i + 2] = ConvertAxes(faces[i + 1], o.ZUp);
    }

    // 2. Scale
    float height = 0f;
    {
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (Vector3 p in pts)
        {
            float u = Up(p, o.ZUp);
            lo = Math.Min(lo, u);
            hi = Math.Max(hi, u);
        }
        height = hi - lo;
    }

    float scale = o.Scale;
    if (o.TargetHeightMm > 0f)
    {
        if (height <= 1e-6f)
        {
            GD.PushError("Mesh has no height; cannot scale to TargetHeightMm.");
            return false;
        }
        scale = o.TargetHeightMm / height;
    }

    for (int i = 0; i < pts.Length; i++)
        pts[i] *= scale;

    // 3. Weld the vertices (needed for connectivity and smooth thickening)
    var lookup = new Dictionary<(long, long, long), int>();
    const float weldStep = 0.001f; // mm

    int Weld(Vector3 p)
    {
        var key = ((long)Math.Round(p.X / weldStep), (long)Math.Round(p.Y / weldStep), (long)Math.Round(p.Z / weldStep));
        if (!lookup.TryGetValue(key, out int id))
        {
            id = verts.Count;
            verts.Add(p);
            lookup[key] = id;
        }
        return id;
    }

    for (int i = 0; i + 2 < pts.Length; i += 3)
    {
        int a = Weld(pts[i]), b = Weld(pts[i + 1]), c = Weld(pts[i + 2]);
        if (a == b || b == c || a == c)
            continue;
        idx.Add(a); idx.Add(b); idx.Add(c);
    }

    if (idx.Count == 0)
        return false;

    // 4. Make sure the winding points outward (the signed volume has to be positive)
    if (SignedVolume(verts, idx) < 0f)
    {
        for (int i = 0; i < idx.Count; i += 3)
            (idx[i + 1], idx[i + 2]) = (idx[i + 2], idx[i + 1]);
    }

    // 5. Remove tiny floating pieces
    if (o.RemoveSmallPartsMm > 0f)
        RemoveSmallComponents(verts, idx, o.RemoveSmallPartsMm);

    // 6. Thicken, push every vertex outward along its smooth normal
    if (o.ThickenMm > 0f)
        Thicken(verts, idx, o.ThickenMm);

    // 7. Drop it to the bed, then add a base
    float minUp = float.MaxValue;
    foreach (Vector3 v in verts)
        minUp = Math.Min(minUp, Up(v, o.ZUp));

    // Trunk footprint radius, the farthest horizontal reach among the lowest vertices
    float footprint = 0f;
    float footprintBand = minUp + Math.Max(0.5f, height * scale * 0.02f);
    foreach (Vector3 v in verts)
    {
        if (Up(v, o.ZUp) <= footprintBand)
            footprint = Math.Max(footprint, Horizontal(v, o.ZUp).Length());
    }

    for (int i = 0; i < verts.Count; i++)
        verts[i] = ShiftUp(verts[i], -minUp, o.ZUp);

    if (o.AddBase && o.BaseThicknessMm > 0f)
    {
        float radius = o.BaseRadiusMm > 0f ? o.BaseRadiusMm : footprint * 2f + 2f;
        AddBaseDisc(verts, idx, radius, o.BaseThicknessMm, o.ZUp);

        // Drop it again so the bottom of the base sits at 0
        for (int i = 0; i < verts.Count; i++)
            verts[i] = ShiftUp(verts[i], o.BaseThicknessMm, o.ZUp);
    }

    return idx.Count > 0;
}

    // Y up to Z up is a proper rotation (+90 degrees about X) so the winding stays the same
    private static Vector3 ConvertAxes(Vector3 v, bool zUp)
        => zUp ? new Vector3(v.X, -v.Z, v.Y) : v;

    private static float Up(Vector3 v, bool zUp) => zUp ? v.Z : v.Y;

    private static Vector2 Horizontal(Vector3 v, bool zUp) => zUp ? new Vector2(v.X, v.Y) : new Vector2(v.X, v.Z);

    private static Vector3 ShiftUp(Vector3 v, float amount, bool zUp)
        => zUp ? new Vector3(v.X, v.Y, v.Z + amount) : new Vector3(v.X, v.Y + amount, v.Z);

    private static float SignedVolume(List<Vector3> v, List<int> idx)
    {
        double sum = 0;
        for (int i = 0; i < idx.Count; i += 3)
        {
            Vector3 a = v[idx[i]], b = v[idx[i + 1]], c = v[idx[i + 2]];
            sum += a.Dot(b.Cross(c));
        }
        return (float)(sum / 6.0);
    }

    private static void RemoveSmallComponents(List<Vector3> verts, List<int> idx, float minSize)
    {
        int n = verts.Count;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        for (int i = 0; i < idx.Count; i += 3)
        {
            int ra = Find(idx[i]), rb = Find(idx[i + 1]), rc = Find(idx[i + 2]);
            parent[rb] = ra;
            parent[Find(rc)] = Find(ra);
        }

        var mins = new Dictionary<int, Vector3>();
        var maxs = new Dictionary<int, Vector3>();

        for (int i = 0; i < n; i++)
        {
            int r = Find(i);
            if (!mins.ContainsKey(r))
            {
                mins[r] = verts[i];
                maxs[r] = verts[i];
            }
            else
            {
                mins[r] = mins[r].Min(verts[i]);
                maxs[r] = maxs[r].Max(verts[i]);
            }
        }

        var kept = new List<int>(idx.Count);
        int removed = 0;

        for (int i = 0; i < idx.Count; i += 3)
        {
            int r = Find(idx[i]);
            Vector3 size = maxs[r] - mins[r];
            float largest = Math.Max(size.X, Math.Max(size.Y, size.Z));

            if (largest < minSize)
            {
                removed++;
                continue;
            }

            kept.Add(idx[i]); kept.Add(idx[i + 1]); kept.Add(idx[i + 2]);
        }

        if (removed > 0)
            GD.Print($"Removed {removed} triangles belonging to tiny disconnected parts.");

        idx.Clear();
        idx.AddRange(kept);
    }

    private static void Thicken(List<Vector3> verts, List<int> idx, float amount)
    {
        var normals = new Vector3[verts.Count];

        // Weighted by area (the cross product's length is proportional to the area)
        for (int i = 0; i < idx.Count; i += 3)
        {
            Vector3 a = verts[idx[i]], b = verts[idx[i + 1]], c = verts[idx[i + 2]];
            Vector3 n = (b - a).Cross(c - a);
            normals[idx[i]] += n;
            normals[idx[i + 1]] += n;
            normals[idx[i + 2]] += n;
        }

        for (int i = 0; i < verts.Count; i++)
        {
            if (normals[i].LengthSquared() > 1e-18f)
                verts[i] += normals[i].Normalized() * amount;
        }
    }

    private static void AddBaseDisc(List<Vector3> verts, List<int> idx, float radius, float thickness, bool zUp)
    {
        const int segments = 64;
        const float overlap = 0.5f; // sinks into the trunk so the shells fuse together in the slicer

        // Built in Z up space (u is height), then mapped to the output space
        Vector3 Map(float x, float y, float u) => zUp ? new Vector3(x, y, u) : new Vector3(x, u, -y);

        float bottom = -thickness;
        float top = overlap;

        int baseIndex = verts.Count;
        int bc = baseIndex;     // bottom center
        int tc = baseIndex + 1; // top center
        verts.Add(Map(0, 0, bottom));
        verts.Add(Map(0, 0, top));

        int ringStart = verts.Count;
        for (int i = 0; i < segments; i++)
        {
            float angle = Mathf.Tau * i / segments;
            float x = Mathf.Cos(angle) * radius;
            float y = Mathf.Sin(angle) * radius;
            verts.Add(Map(x, y, bottom)); // ringStart + 2i
            verts.Add(Map(x, y, top));    // ringStart + 2i + 1
        }

        for (int i = 0; i < segments; i++)
        {
            int j = (i + 1) % segments;
            int b0 = ringStart + 2 * i, t0 = b0 + 1;
            int b1 = ringStart + 2 * j, t1 = b1 + 1;

            // top (faces up), bottom (faces down), side (faces out); all counter-clockwise
            idx.Add(tc); idx.Add(t0); idx.Add(t1);
            idx.Add(bc); idx.Add(b1); idx.Add(b0);
            idx.Add(b0); idx.Add(b1); idx.Add(t1);
            idx.Add(b0); idx.Add(t1); idx.Add(t0);
        }
    }

    // ------------------------------------------------------------------
    // Binary STL
    // ------------------------------------------------------------------

    private static byte[] BuildBinaryStl(List<Vector3> verts, List<int> idx, bool flipWinding, out int count)
    {
        var kept = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n)>(idx.Count / 3);

        for (int i = 0; i + 2 < idx.Count; i += 3)
        {
            Vector3 a = verts[idx[i]], b = verts[idx[i + 1]], c = verts[idx[i + 2]];
            if (flipWinding)
                (b, c) = (c, b);

            // Drop the zero area triangles, they have no normal and some slicers don't like them
            Vector3 n = (b - a).Cross(c - a);
            if (n.LengthSquared() < 1e-18f)
                continue;

            kept.Add((a, b, c, n.Normalized()));
        }

        count = kept.Count;

        using var stream = new MemoryStream(84 + kept.Count * 50);
        using var writer = new BinaryWriter(stream);

        // 80 byte header (it can't start with "solid")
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