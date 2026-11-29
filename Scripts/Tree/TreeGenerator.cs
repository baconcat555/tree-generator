using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

[Tool]
public partial class TreeGenerator : Node3D
{
    [Export]
    public TreeParameters Parameters { get; set; } = new();

    [ExportToolButton("Regenerate Tree")]
    public Callable RegenerateTreeButton => Callable.From(GenerateTree);

    [ExportToolButton("Randomize Seed")]
    public Callable RandomizeSeedButton => Callable.From(RandomizeSeed);

    public IReadOnlyList<BranchSegment> LastBranches => _lastBranches;

    private List<BranchSegment> _lastBranches = new();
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

    public void GenerateTree()
    {
        if (Parameters == null)
            return;

        _lastBranches = BuildBranches(Parameters);

        RenderWireframe(_lastBranches);
        RenderSolid(_lastBranches);
    }

    // ------------------------------------------------------------------
    // The whole tree is in the string; this only reads it back.
    // Symbols: F(length)  R(angle,azimuth)  [  ]
    // ------------------------------------------------------------------

    public static List<BranchSegment> BuildBranches(TreeParameters p)
        => Interpret(LSystemGenerator.Generate(p));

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
    // Scene rendering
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