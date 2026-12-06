using Godot;

/// <summary>
/// One placed tree. It holds where the tree is, the wind and terrain it grew in, the
/// L-system word that made it, and the mesh built from that word.
/// The mesh gets saved as its own .res file in the output folder and this resource
/// just points to it, which keeps the .tres small and lets me reuse the meshes.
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
    // The L-system output. I can rebuild the mesh from this with Interpret() and SolidTreeMesher.
    [Export(PropertyHint.MultilineText)] public string Word { get; set; } = "";
    // The parameters that made the word (they might have been evolved).
    [Export] public TreeParameters Parameters { get; set; }
    // The genome the genetic algorithm works on, in the same order as TreeParameters.GeneDefinitions.
    [Export] public float[] Genes { get; set; } = System.Array.Empty<float>();
    // Points to the .res in the tree mesh folder.
    [Export] public Mesh TreeMesh { get; set; }
}