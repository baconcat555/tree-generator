using Godot;

/// <summary>
/// One placed tree: where it is, the conditions it grew under, the L-system word
/// that produced it, and the mesh built from that word.
/// The mesh is saved as its own .res file in the output folder; this resource
/// just references it, so the .tres stays small and the meshes stay reusable.
/// </summary>
[Tool]
[GlobalClass]
public partial class TreeInstanceData : Resource
{
    [ExportGroup("Placement")]
    [Export] public Vector3 Position { get; set; }
    [Export] public Vector3 Normal { get; set; } = Vector3.Up;
    [Export] public Vector3 Wind { get; set; }
    [Export] public BiomeType Biome { get; set; } = BiomeType.Plains;

    [ExportGroup("Tree")]
    // The L-system output. Interpret() + SolidTreeMesher can rebuild the mesh from this.
    [Export(PropertyHint.MultilineText)] public string Word { get; set; } = "";
    // The (possibly evolved) parameters that produced the word.
    [Export] public TreeParameters Parameters { get; set; }
    // Flat genome for the genetic algorithm, in TreeParameters.GeneDefinitions order.
    [Export] public float[] Genes { get; set; } = System.Array.Empty<float>();
    // External .res in the tree mesh folder.
    [Export] public Mesh TreeMesh { get; set; }
}