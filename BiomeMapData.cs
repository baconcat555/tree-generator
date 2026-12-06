using Godot;
using System;

public enum BiomeType
{
    Desert = 0,
    Plains = 1,
    Mountain = 2,
    Swamp = 3,
    Ocean = 4
}

// The biome map that TerrainGenerator saves, so TreePlacer can ask what biome is at any spot.
[Tool]
[GlobalClass]
public partial class BiomeMapData : Resource
{
    [ExportGroup("Grid")]
    [Export] public int Resolution { get; set; }
    [Export] public Vector2 MapOrigin { get; set; }
    [Export] public Vector2 MapSize { get; set; }

    [ExportGroup("Biome Data")]
    // One byte per cell, the biome that wins in that cell
    [Export] public byte[] Biomes { get; set; } = Array.Empty<byte>();

    // Four bytes per cell (Desert, Plains, Mountain, Swamp). 0..255 maps to a 0..1 blend weight
    [Export] public byte[] Weights { get; set; } = Array.Empty<byte>();

    private Vector2 Spacing =>
        new Vector2(
            MapSize.X / (Resolution - 1),
            MapSize.Y / (Resolution - 1)
        );

    public bool IsValid()
    {
        int count = Resolution * Resolution;

        return Resolution >= 2 &&
            MapSize.X > 0 &&
            MapSize.Y > 0 &&
            Biomes.Length == count &&
            Weights.Length == count * 4;
    }

    /// <summary>The main biome at a world position, taken from the nearest cell.</summary>
    public BiomeType SampleBiome(Vector3 worldPosition)
    {
        if (!IsValid())
            return BiomeType.Plains;

        Vector2 spacing = Spacing;

        int x = Mathf.Clamp(
            Mathf.RoundToInt((worldPosition.X - MapOrigin.X) / spacing.X),
            0, Resolution - 1);
        int z = Mathf.Clamp(
            Mathf.RoundToInt((worldPosition.Z - MapOrigin.Y) / spacing.Y),
            0, Resolution - 1);

        return (BiomeType)Biomes[z * Resolution + x];
    }

    /// <summary>
    /// Smooth blend weights at a world position.
    /// X = Desert, Y = Plains, Z = Mountain, W = Swamp.
    /// Over open ocean they are all 0.
    /// </summary>
    public Vector4 SampleWeights(Vector3 worldPosition)
    {
        if (!IsValid())
            return Vector4.Zero;

        Vector2 spacing = Spacing;

        float gx = Mathf.Clamp((worldPosition.X - MapOrigin.X) / spacing.X, 0, Resolution - 1);
        float gz = Mathf.Clamp((worldPosition.Z - MapOrigin.Y) / spacing.Y, 0, Resolution - 1);

        int x0 = (int)gx;
        int z0 = (int)gz;
        int x1 = Mathf.Min(x0 + 1, Resolution - 1);
        int z1 = Mathf.Min(z0 + 1, Resolution - 1);

        float tx = gx - x0;
        float tz = gz - z0;

        float desert   = InterpolateWeight(0, x0, z0, x1, z1, tx, tz);
        float plains   = InterpolateWeight(1, x0, z0, x1, z1, tx, tz);
        float mountain = InterpolateWeight(2, x0, z0, x1, z1, tx, tz);
        float swamp    = InterpolateWeight(3, x0, z0, x1, z1, tx, tz);

        return new Vector4(desert, plains, mountain, swamp);
    }

    /// <summary>How much of one biome is at a world position (0..1). Ocean is just 1 or 0.</summary>
    public float SampleBiomeWeight(Vector3 worldPosition, BiomeType biome)
    {
        if (biome == BiomeType.Ocean)
            return SampleBiome(worldPosition) == BiomeType.Ocean ? 1.0f : 0.0f;

        Vector4 w = SampleWeights(worldPosition);
        switch (biome)
        {
            case BiomeType.Desert:   return w.X;
            case BiomeType.Plains:   return w.Y;
            case BiomeType.Mountain: return w.Z;
            default:                 return w.W;
        }
    }

    private float InterpolateWeight(int channel, int x0, int z0, int x1, int z1, float tx, float tz)
    {
        float a = Mathf.Lerp(Weight(x0, z0, channel), Weight(x1, z0, channel), tx);
        float b = Mathf.Lerp(Weight(x0, z1, channel), Weight(x1, z1, channel), tx);
        return Mathf.Lerp(a, b, tz);
    }

    private float Weight(int x, int z, int channel)
    {
        return Weights[(z * Resolution + x) * 4 + channel] / 255.0f;
    }
}