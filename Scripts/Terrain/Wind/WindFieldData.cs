
using Godot;
using System;


// The wind map that WindFieldSolver saves. Wind and terrain height are stored on a grid
// and sampled with bilinear interpolation, so I can ask for the wind at any world position.
[Tool]
[GlobalClass]
public partial class WindFieldData : Resource
{


    
    [ExportGroup("Grid")]
    [Export] public int Resolution { get; set; }
    [Export] public Vector2 MapOrigin { get; set; }
    [Export] public Vector2 MapSize { get; set; }

    [ExportGroup("Wind Data")]
    [Export] public float[] WindX { get; set; } = Array.Empty<float>();
    [Export] public float[] WindY { get; set; } = Array.Empty<float>();
    [Export] public float[] WindZ { get; set; } = Array.Empty<float>();

    [ExportGroup("Terrain Data")]
    [Export] public float[] Heights { get; set; } = Array.Empty<float>();

    private Vector2 Spacing =>
        new Vector2(
            MapSize.X / (Resolution - 1),
            MapSize.Y / (Resolution - 1)
        );

    public Vector3 SampleWind(Vector3 worldPosition)
    {
        if (!IsValid())
            return Vector3.Zero;

        Vector2 spacing = Spacing;

        float gridX = (worldPosition.X - MapOrigin.X) / spacing.X;
        float gridZ = (worldPosition.Z - MapOrigin.Y) / spacing.Y;

        gridX = Mathf.Clamp(gridX, 0, Resolution - 1);
        gridZ = Mathf.Clamp(gridZ, 0, Resolution - 1);

        return new Vector3(
            Interpolate(WindX, gridX, gridZ),
            Interpolate(WindY, gridX, gridZ),
            Interpolate(WindZ, gridX, gridZ)
        );
    }

    public float SampleHeight(Vector3 worldPosition)
    {
        if (!IsValid())
            return 0.0f;

        Vector2 spacing = Spacing;

        float gridX = (worldPosition.X - MapOrigin.X) / spacing.X;
        float gridZ = (worldPosition.Z - MapOrigin.Y) / spacing.Y;

        gridX = Mathf.Clamp(gridX, 0, Resolution - 1);
        gridZ = Mathf.Clamp(gridZ, 0, Resolution - 1);

        return Interpolate(Heights, gridX, gridZ);
    }

    public bool IsValid()
    {
        int count = Resolution * Resolution;

        return Resolution >= 2 &&
            MapSize.X > 0 &&
            MapSize.Y > 0 &&
            WindX.Length == count &&
            WindY.Length == count &&
            WindZ.Length == count &&
            Heights.Length == count;
    }

    private float Interpolate(float[] field, float x, float z)
    {
        int x0 = (int)x;
        int z0 = (int)z;

        int x1 = Mathf.Min(x0 + 1, Resolution - 1);
        int z1 = Mathf.Min(z0 + 1, Resolution - 1);

        float tx = x - x0;
        float tz = z - z0;

        float a = Mathf.Lerp(
            field[z0 * Resolution + x0],
            field[z0 * Resolution + x1],
            tx
        );

        float b = Mathf.Lerp(
            field[z1 * Resolution + x0],
            field[z1 * Resolution + x1],
            tx
        );

        return Mathf.Lerp(a, b, tz);
    }
}
