
using Godot;
using System;

[Tool]
public partial class WindFieldSolver : Node3D
{
    [ExportGroup("References")]
    [Export] public Node3D TerrainNode { get; set; }

    [ExportGroup("Output")]
    [Export] public string OutputPath = "res://WindFieldData.tres";

    [ExportGroup("Grid")]
    [Export] public int Resolution = 128;
    [Export] public Vector2 MapOrigin = new Vector2(-500, -500);
    [Export] public Vector2 MapSize = new Vector2(1000, 1000);

    [ExportGroup("Wind")]
    [Export] public Vector2 WindDirection = new Vector2(1, 0);
    [Export] public float WindSpeed = 10.0f;

    [ExportGroup("Solver")]
    [Export] public int Iterations = 500;
    [Export] public int PressureIterations = 20;
    [Export] public float Diffusion = 0.05f;
    [Export] public float TerrainInfluence = 0.15f;
    [Export] public float TerrainDrag = 0.02f;
    [Export] public float Relaxation = 0.1f;

    [ExportGroup("Sampling")]
    [Export] public float GradientSampleDistance = 2.0f;
    [Export] public float VerticalWindScale = 0.2f;

    private float[,] heightGrid;
    private float[,] u;
    private float[,] v;

    private float[,] uTemp;
    private float[,] vTemp;

    private float[,] pressure;
    private float[,] pressureTemp;
    private float[,] divergence;

    private Vector2 spacing;

    private GodotObject terrainData;

    private bool generated = false;

    [ExportToolButton("Generate and Save Wind Field")]
    public Callable GenerateButton => Callable.From(GenerateAndSave);

    // ---------------------------------------------------------
    // GENERATION AND SAVING
    // ---------------------------------------------------------

    public void GenerateAndSave()
    {
        if (!GenerateWind())
            return;

        WindFieldData resource = CreateWindResource();

        Error error = ResourceSaver.Save(resource, OutputPath);

        if (error != Error.Ok)
        {
            GD.PushError(
                $"Failed to save wind field to {OutputPath}: {error}"
            );
            return;
        }

        GD.Print($"Wind field saved to {OutputPath}");
    }

    public bool GenerateWind()
    {
        generated = false;

        if (!InitializeTerrain())
            return false;

        if (Resolution < 3)
        {
            GD.PushError("Wind grid resolution must be at least 3.");
            return false;
        }

        if (MapSize.X <= 0 || MapSize.Y <= 0)
        {
            GD.PushError("Wind map dimensions must be positive.");
            return false;
        }

        GD.Print("Generating wind field...");

        InitializeGrid();
        SampleTerrain();

        Vector2 direction = WindDirection.Normalized();

        if (direction.LengthSquared() < 0.001f)
            direction = Vector2.Right;

        InitializeWind(direction);

        for (int i = 0; i < Iterations; i++)
        {
            Advect();
            ApplyTerrainInfluence();
            DiffuseVelocity();
            ProjectVelocity();

            if (i % 100 == 0)
                GD.Print("Wind solver iteration: ", i);
        }

        generated = true;

        GD.Print("Wind field generation complete.");

        return true;
    }

    private bool InitializeTerrain()
    {
        if (TerrainNode == null)
        {
            GD.PushError("WindFieldSolver: TerrainNode is not assigned.");
            return false;
        }

        terrainData = TerrainNode.Get("data").AsGodotObject();

        if (terrainData == null)
        {
            GD.PushError("Could not access Terrain3D data.");
            return false;
        }

        return true;
    }

    private WindFieldData CreateWindResource()
    {
        float[] windX = new float[Resolution * Resolution];
        float[] windY = new float[Resolution * Resolution];
        float[] windZ = new float[Resolution * Resolution];
        float[] heights = new float[Resolution * Resolution];

        for (int z = 0; z < Resolution; z++)
        {
            for (int x = 0; x < Resolution; x++)
            {
                int index = z * Resolution + x;

                Vector2 gradient = GetGridGradient(x, z);

                float verticalWind = (
                    u[x, z] * gradient.X +
                    v[x, z] * gradient.Y
                ) * VerticalWindScale;

                windX[index] = u[x, z];
                windY[index] = verticalWind;
                windZ[index] = v[x, z];
                heights[index] = heightGrid[x, z];
            }
        }

        return new WindFieldData
        {
            Resolution = Resolution,
            MapOrigin = MapOrigin,
            MapSize = MapSize,
            WindX = windX,
            WindY = windY,
            WindZ = windZ,
            Heights = heights
        };
    }

    // ---------------------------------------------------------
    // GRID INITIALIZATION
    // ---------------------------------------------------------

    private void InitializeGrid()
    {
        heightGrid = new float[Resolution, Resolution];

        u = new float[Resolution, Resolution];
        v = new float[Resolution, Resolution];

        uTemp = new float[Resolution, Resolution];
        vTemp = new float[Resolution, Resolution];

        pressure = new float[Resolution, Resolution];
        pressureTemp = new float[Resolution, Resolution];

        divergence = new float[Resolution, Resolution];

        spacing = new Vector2(
            MapSize.X / (Resolution - 1),
            MapSize.Y / (Resolution - 1)
        );
    }

    private void SampleTerrain()
    {
        for (int x = 0; x < Resolution; x++)
        {
            for (int z = 0; z < Resolution; z++)
            {
                Vector2 position = GridToWorld(x, z);

                heightGrid[x, z] = GetTerrainHeight(position);
            }
        }
    }

    private Vector2 GridToWorld(int x, int z)
    {
        return new Vector2(
            MapOrigin.X + x * spacing.X,
            MapOrigin.Y + z * spacing.Y
        );
    }

    private float GetTerrainHeight(Vector2 position)
    {
        return terrainData.Call(
            "get_height",
            new Vector3(position.X, 0, position.Y)
        ).AsSingle();
    }

    // ---------------------------------------------------------
    // WIND INITIALIZATION
    // ---------------------------------------------------------

    private void InitializeWind(Vector2 direction)
    {
        for (int x = 0; x < Resolution; x++)
        {
            for (int z = 0; z < Resolution; z++)
            {
                u[x, z] = direction.X * WindSpeed;
                v[x, z] = direction.Y * WindSpeed;
            }
        }
    }

    // ---------------------------------------------------------
    // ADVECTION
    // ---------------------------------------------------------

    private void Advect()
    {
        for (int x = 1; x < Resolution - 1; x++)
        {
            for (int z = 1; z < Resolution - 1; z++)
            {
                float backX = x - u[x, z] * Relaxation / spacing.X;
                float backZ = z - v[x, z] * Relaxation / spacing.Y;

                backX = Mathf.Clamp(backX, 0, Resolution - 1);
                backZ = Mathf.Clamp(backZ, 0, Resolution - 1);

                uTemp[x, z] = Interpolate(u, backX, backZ);
                vTemp[x, z] = Interpolate(v, backX, backZ);
            }
        }

        CopyInterior(uTemp, u);
        CopyInterior(vTemp, v);

        ApplyBoundary();
    }

    private float Interpolate(float[,] field, float x, float z)
    {
        x = Mathf.Clamp(x, 0, Resolution - 1);
        z = Mathf.Clamp(z, 0, Resolution - 1);

        int x0 = (int)x;
        int z0 = (int)z;

        int x1 = Mathf.Min(x0 + 1, Resolution - 1);
        int z1 = Mathf.Min(z0 + 1, Resolution - 1);

        float tx = x - x0;
        float tz = z - z0;

        float a = Mathf.Lerp(field[x0, z0], field[x1, z0], tx);
        float b = Mathf.Lerp(field[x0, z1], field[x1, z1], tx);

        return Mathf.Lerp(a, b, tz);
    }

    // ---------------------------------------------------------
    // TERRAIN INFLUENCE
    // ---------------------------------------------------------

    private void ApplyTerrainInfluence()
    {
        for (int x = 1; x < Resolution - 1; x++)
        {
            for (int z = 1; z < Resolution - 1; z++)
            {
                Vector2 gradient = GetGridGradient(x, z);

                float uphillFlow =
                    new Vector2(u[x, z], v[x, z]).Dot(gradient);

                uTemp[x, z] = u[x, z] -
                    gradient.X * uphillFlow * TerrainInfluence;

                vTemp[x, z] = v[x, z] -
                    gradient.Y * uphillFlow * TerrainInfluence;

                float slope = gradient.Length();

                float drag = Mathf.Clamp(
                    TerrainDrag * slope,
                    0.0f,
                    0.5f
                );

                uTemp[x, z] *= 1.0f - drag;
                vTemp[x, z] *= 1.0f - drag;
            }
        }

        CopyInterior(uTemp, u);
        CopyInterior(vTemp, v);

        ApplyBoundary();
    }

    private Vector2 GetGridGradient(int x, int z)
    {
        int x0 = Mathf.Max(x - 1, 0);
        int x1 = Mathf.Min(x + 1, Resolution - 1);

        int z0 = Mathf.Max(z - 1, 0);
        int z1 = Mathf.Min(z + 1, Resolution - 1);

        float dhdx = (
            heightGrid[x1, z] -
            heightGrid[x0, z]
        ) / ((x1 - x0) * spacing.X);

        float dhdz = (
            heightGrid[x, z1] -
            heightGrid[x, z0]
        ) / ((z1 - z0) * spacing.Y);

        return new Vector2(dhdx, dhdz);
    }

    // ---------------------------------------------------------
    // DIFFUSION
    // ---------------------------------------------------------

    private void DiffuseVelocity()
    {
        if (Diffusion <= 0)
            return;

        float coefficient = Diffusion;

        for (int x = 1; x < Resolution - 1; x++)
        {
            for (int z = 1; z < Resolution - 1; z++)
            {
                uTemp[x, z] = u[x, z] + coefficient *
                (
                    u[x + 1, z] +
                    u[x - 1, z] +
                    u[x, z + 1] +
                    u[x, z - 1] -
                    4.0f * u[x, z]
                );

                vTemp[x, z] = v[x, z] + coefficient *
                (
                    v[x + 1, z] +
                    v[x - 1, z] +
                    v[x, z + 1] +
                    v[x, z - 1] -
                    4.0f * v[x, z]
                );
            }
        }

        CopyInterior(uTemp, u);
        CopyInterior(vTemp, v);

        ApplyBoundary();
    }

    // ---------------------------------------------------------
    // PRESSURE PROJECTION
    // ---------------------------------------------------------

    private void ProjectVelocity()
    {
        for (int x = 1; x < Resolution - 1; x++)
        {
            for (int z = 1; z < Resolution - 1; z++)
            {
                divergence[x, z] = 0.5f *
                (
                    (u[x + 1, z] - u[x - 1, z]) +
                    (v[x, z + 1] - v[x, z - 1])
                );
            }
        }

        for (int x = 0; x < Resolution; x++)
        {
            for (int z = 0; z < Resolution; z++)
            {
                pressure[x, z] = 0;
                pressureTemp[x, z] = 0;
            }
        }

        for (int iteration = 0; iteration < PressureIterations; iteration++)
        {
            for (int x = 1; x < Resolution - 1; x++)
            {
                for (int z = 1; z < Resolution - 1; z++)
                {
                    pressureTemp[x, z] = 0.25f *
                    (
                        pressure[x + 1, z] +
                        pressure[x - 1, z] +
                        pressure[x, z + 1] +
                        pressure[x, z - 1] -
                        divergence[x, z]
                    );
                }
            }

            CopyInterior(pressureTemp, pressure);
        }

        for (int x = 1; x < Resolution - 1; x++)
        {
            for (int z = 1; z < Resolution - 1; z++)
            {
                u[x, z] -= 0.5f *
                    (pressure[x + 1, z] - pressure[x - 1, z]);

                v[x, z] -= 0.5f *
                    (pressure[x, z + 1] - pressure[x, z - 1]);
            }
        }

        ApplyBoundary();
    }

    // ---------------------------------------------------------
    // BOUNDARY CONDITIONS
    // ---------------------------------------------------------

    private void ApplyBoundary()
    {
        Vector2 direction = WindDirection.Normalized();

        if (direction.LengthSquared() < 0.001f)
            direction = Vector2.Right;

        for (int i = 0; i < Resolution; i++)
        {
            u[0, i] = direction.X * WindSpeed;
            v[0, i] = direction.Y * WindSpeed;

            u[Resolution - 1, i] = direction.X * WindSpeed;
            v[Resolution - 1, i] = direction.Y * WindSpeed;

            u[i, 0] = direction.X * WindSpeed;
            v[i, 0] = direction.Y * WindSpeed;

            u[i, Resolution - 1] = direction.X * WindSpeed;
            v[i, Resolution - 1] = direction.Y * WindSpeed;
        }
    }

    // ---------------------------------------------------------
    // ARRAY UTILITIES
    // ---------------------------------------------------------

    private void CopyInterior(float[,] source, float[,] destination)
    {
        for (int x = 1; x < Resolution - 1; x++)
        {
            for (int z = 1; z < Resolution - 1; z++)
            {
                destination[x, z] = source[x, z];
            }
        }
    }
}
