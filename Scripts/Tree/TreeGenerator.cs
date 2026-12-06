using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

/// <summary>
/// Preview and export tool for one tree.
/// I tweak Parameters, watch the preview, then press "Export Tree" to save a
/// TreeInstanceData (.tres) that has the word, the full TreeParameters and the mesh (.res).
/// </summary>
[Tool]
public partial class TreeGenerator : Node3D
{
    [ExportGroup("Tree")]
    [Export]
    public TreeParameters Parameters { get; set; } = new();

    [ExportGroup("Export")]
    [Export(PropertyHint.Dir)]
    public string ExportFolder { get; set; } = "res://Trees/Exported";

    [Export]
    public string ExportName { get; set; } = "Tree";

    // On: names go Tree_001, Tree_002 and so on so nothing gets overwritten. Off: it overwrites <ExportName>.
    [Export]
    public bool AutoNumber { get; set; } = true;

    [ExportGroup("Export Conditions")]
    // Saved on the exported tree (this is what the genetic algorithm sees for this individual).
    [Export]
    public BiomeType Biome { get; set; } = BiomeType.Plains;

    [Export]
    public Vector3 Wind { get; set; } = Vector3.Zero;

    [Export]
    public Vector3 Normal { get; set; } = Vector3.Up;

    [ExportToolButton("Export Tree")]
    public Callable ExportTreeButton => Callable.From(ExportTree);

    [ExportToolButton("Regenerate Tree")]
    public Callable RegenerateTreeButton => Callable.From(GenerateTree);

    [ExportToolButton("Randomize Seed")]
    public Callable RandomizeSeedButton => Callable.From(RandomizeSeed);

    public IReadOnlyList<BranchSegment> LastBranches => _lastBranches;
    public string LastWord => _lastWord;

    private List<BranchSegment> _lastBranches = new();
    private string _lastWord = "";
    private MeshInstance3D _solidMesh;
    private MeshInstance3D _wireMesh;
    private StandardMaterial3D _wireMaterial;

    public struct BranchSegment
    {
        public Vector3 Start;
        public Vector3 End;
        public float Radius;
        public int Depth;
        public int ParentIndex; // -1 for the root
    }

    private struct Turtle
    {
        public Vector3 Position;
        public Basis Rotation;
        public float Radius;
        public int Depth;
        public int LastSegment;
    }

    public override void _Ready()
    {
        if (!Engine.IsEditorHint())
            GenerateTree();
    }

    private void RandomizeSeed()
    {
        if (Parameters == null)
            return;

        Parameters.RandomSeed = (int)GD.Randi();
        GenerateTree();
    }

    // ------------------------------------------------------------------
    // Preview
    // ------------------------------------------------------------------

    public void GenerateTree()
    {
        if (Parameters == null)
            return;

        _lastWord = LSystemGenerator.Generate(Parameters);
        _lastBranches = Interpret(_lastWord);

        RenderWireframe(_lastBranches);
        RenderSolid(_lastBranches);
    }

    // ------------------------------------------------------------------
    // Export
    // ------------------------------------------------------------------

    /// <summary>
    /// Saves the current tree as a TreeInstanceData resource:
    ///   &lt;ExportFolder&gt;/&lt;name&gt;.tres        word + full TreeParameters + mesh reference
    ///   &lt;ExportFolder&gt;/&lt;name&gt;_mesh.res    the solid mesh
    /// This always builds the solid mesh no matter what the preview toggles are set to.
    /// </summary>
    public void ExportTree()
    {
        if (Parameters == null)
        {
            GD.PushError("Parameters has not been assigned.");
            return;
        }

        ArrayMesh mesh = BuildMesh(Parameters, out string word);

        if (mesh.GetSurfaceCount() == 0)
        {
            GD.PushError("The tree produced an empty mesh, nothing exported.");
            return;
        }

        string folder = ExportFolder.TrimEnd('/');
        DirAccess.MakeDirRecursiveAbsolute(folder);

        ResolvePaths(folder, SanitizeName(ExportName), out string dataPath, out string meshPath);

        Error err = ResourceSaver.Save(mesh, meshPath);
        if (err != Error.Ok)
        {
            GD.PushError($"Failed to save mesh to {meshPath}: {err}");
            return;
        }

        // Once it's saved, the file is the mesh's identity, so the .tres references it
        // instead of embedding it.
        mesh.TakeOverPath(meshPath);

        var data = new TreeInstanceData
        {
            Position = Vector3.Zero,
            Normal = Normal,
            Wind = Wind,
            Biome = Biome,
            Word = word,
            // Snapshot of every parameter that made this word
            Parameters = Parameters.Duplicate() as TreeParameters,
            Genes = Parameters.GetGenes(),
            TreeMesh = mesh
        };

        err = ResourceSaver.Save(data, dataPath);
        if (err != Error.Ok)
        {
            GD.PushError($"Failed to save tree to {dataPath}: {err}");
            return;
        }

        data.TakeOverPath(dataPath);
        GD.Print($"Exported tree to {dataPath} (seed {Parameters.RandomSeed}, {word.Length} chars in word)");
    }

    private void ResolvePaths(string folder, string baseName, out string dataPath, out string meshPath)
    {
        dataPath = $"{folder}/{baseName}.tres";
        meshPath = $"{folder}/{baseName}_mesh.res";

        if (!AutoNumber)
            return;

        for (int i = 1; i < 10000; i++)
        {
            string name = $"{baseName}_{i:000}";
            dataPath = $"{folder}/{name}.tres";
            meshPath = $"{folder}/{name}_mesh.res";

            if (!FileAccess.FileExists(dataPath) && !FileAccess.FileExists(meshPath))
                return;
        }
    }

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Tree";

        StringBuilder sb = new();
        foreach (char c in name.Trim())
            sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');

        return sb.ToString();
    }

    // ------------------------------------------------------------------
    // Pipeline (shared, so TreePlacer or the genetic algorithm can use it too)
    //   parameters -> word -> branches -> mesh
    // ------------------------------------------------------------------

    public static ArrayMesh BuildMesh(TreeParameters p, out string word)
    {
        word = LSystemGenerator.Generate(p);
        return SolidTreeMesher.Generate(Interpret(word), p);
    }

    public static List<BranchSegment> BuildBranches(TreeParameters p)
        => Interpret(LSystemGenerator.Generate(p));

    // ------------------------------------------------------------------
    // The whole tree lives in the string, this just reads it back.
    // Symbols: F(length)  R(angle,azimuth)  [  ]  U(amount)  T(x,y,z)  !(radius)
    // ------------------------------------------------------------------

    public static List<BranchSegment> Interpret(string word)
    {
        List<BranchSegment> branches = new();
        Stack<Turtle> stack = new();
        Turtle t = new() { Rotation = Basis.Identity, LastSegment = -1 };

        int i = 0;
        while (i < word.Length)
        {
            char c = word[i++];

            // Optional "(a,b,...)" arguments.
            float[] args = null;
            if (i < word.Length && word[i] == '(')
            {
                int end = word.IndexOf(')', i);
                args = Array.ConvertAll(
                    word.Substring(i + 1, end - i - 1).Split(','),
                    s => float.Parse(s, CultureInfo.InvariantCulture));
                i = end + 1;
            }

            switch (c)
            {
                case 'F':
                {
                    Vector3 dir = (t.Rotation * Vector3.Up).Normalized();
                    Vector3 next = t.Position + dir * args[0];

                    branches.Add(new BranchSegment
                    {
                        Start = t.Position,
                        End = next,
                        Radius = t.Radius,
                        Depth = t.Depth,
                        ParentIndex = t.LastSegment
                    });

                    t.Position = next;
                    t.LastSegment = branches.Count - 1;
                    break;
                }

                case 'R':
                    t.Rotation = Rotate(t.Rotation, args[0], args[1]);
                    break;

                case '[':
                    stack.Push(t);
                    t.Depth++;
                    break;

                case ']':
                    if (stack.Count > 0)
                        t = stack.Pop();
                    break;

                case 'U':
                    t.Rotation = TurnToward(t.Rotation, Vector3.Up, args[0]);
                    break;

                case 'T':
                    t.Rotation = Bend(t.Rotation, new Vector3(args[0], args[1], args[2]));
                    break;

                case '!':
                    t.Radius = Math.Max(args[0], 0f);
                    break;
            }
        }

        return branches;
    }

    private static Basis Rotate(Basis rotation, float angleDegrees, float azimuthDegrees)
    {
        rotation = rotation.Rotated(rotation.Y, Mathf.DegToRad(azimuthDegrees));
        rotation = rotation.Rotated(rotation.X, Mathf.DegToRad(angleDegrees));
        return rotation.Orthonormalized();
    }

    private static Basis TurnToward(Basis rotation, Vector3 target, float amount)
    {
        Vector3 heading = (rotation * Vector3.Up).Normalized();
        Vector3 goal = heading + target * amount;
        if (goal.LengthSquared() < 1e-6f)
            return rotation;

        Quaternion swing = new(heading, goal.Normalized());
        return (new Basis(swing) * rotation).Orthonormalized();
    }

    private static Basis Bend(Basis rotation, Vector3 bias)
    {
        Vector3 current = (rotation * Vector3.Up).Normalized();
        Vector3 target = current + bias;

        if (target.LengthSquared() < 0.000001f)
            return rotation;

        Quaternion swing = new(current, target.Normalized());
        return (new Basis(swing) * rotation).Orthonormalized();
    }

    // ------------------------------------------------------------------
    // Scene rendering (preview)
    // ------------------------------------------------------------------

    private MeshInstance3D GetOrCreateMeshNode(ref MeshInstance3D meshNode, string nodeName)
    {
        if (meshNode != null && GodotObject.IsInstanceValid(meshNode))
            return meshNode;

        meshNode = GetNodeOrNull<MeshInstance3D>(nodeName);

        if (meshNode == null)
        {
            meshNode = new MeshInstance3D { Name = nodeName };
            AddChild(meshNode);

            if (Engine.IsEditorHint() && IsInsideTree())
            {
                Node editedScene = GetTree().EditedSceneRoot;

                if (editedScene != null)
                    meshNode.Owner = editedScene;
            }
        }

        return meshNode;
    }

    private void RenderWireframe(List<BranchSegment> branches)
    {
        MeshInstance3D node = GetOrCreateMeshNode(ref _wireMesh, "BranchWireframe");

        node.Visible = Parameters.GenerateWireframe;

        if (!Parameters.GenerateWireframe)
            return;

        if (branches.Count == 0)
        {
            node.Mesh = null;
            return;
        }

        Vector3[] vertices = new Vector3[branches.Count * 2];

        for (int i = 0; i < branches.Count; i++)
        {
            vertices[i * 2] = branches[i].Start;
            vertices[i * 2 + 1] = branches[i].End;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;

        ArrayMesh mesh = new();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);

        _wireMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.35f, 0.20f, 0.10f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };

        node.Mesh = mesh;
        node.MaterialOverride = _wireMaterial;
    }

    private void RenderSolid(List<BranchSegment> branches)
    {
        MeshInstance3D node = GetOrCreateMeshNode(ref _solidMesh, "GeneratedTree");

        node.Visible = Parameters.GenerateSolidMesh;

        if (!Parameters.GenerateSolidMesh)
            return;

        node.Mesh = SolidTreeMesher.Generate(branches, Parameters);
    }
}