using Godot;

/// <summary>Every tree I placed on the island, saved together as one resource.</summary>
[Tool]
[GlobalClass]
public partial class TreeCollection : Resource
{
    [Export] public int PlacementSeed { get; set; }
    [Export] public Godot.Collections.Array<TreeInstanceData> Trees { get; set; } = new();
}