using Godot;

/// <summary>All trees placed on the island, saved as a single resource.</summary>
[Tool]
[GlobalClass]
public partial class TreeCollection : Resource
{
    [Export] public int PlacementSeed { get; set; }
    [Export] public Godot.Collections.Array<TreeInstanceData> Trees { get; set; } = new();
}