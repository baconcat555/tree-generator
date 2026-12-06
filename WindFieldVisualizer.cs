
using Godot;

// Shows the saved wind field in the scene as a heatmap and arrows so I can check that it looks right.
[Tool]
public partial class WindFieldVisualizer : Node3D
{
    [ExportGroup("Wind Data")]
    [Export] public WindFieldData WindData { get; set; }

    [ExportGroup("Visualization")]
    [Export] public bool ShowHeatmap = true;
    [Export] public bool ShowArrows = true;
    [Export] public float SampleSpacing = 20.0f;
    [Export] public float ArrowScale = 1.5f;
    [Export] public float MaximumArrowLength = 30.0f;
    [Export] public float ArrowHeadSize = 0.25f;
    [Export] public bool HideZeroWindCells = false;

    [ExportGroup("Heatmap")]
    [Export] public float HeatmapHeight = 0.75f;
    [Export] public float SpeedRange = 40.0f;
    [Export(PropertyHint.Range, "0,1")]
    public float HeatmapOpacity = 0.8f;

    [ExportGroup("Arrows")]
    [Export] public float ArrowHeight = 2.0f;
    [Export] public float MinimumArrowSpeed = 0.1f;

    [ExportGroup("Colors")]
    [Export] public Color ZeroWindColor = new Color(0.02f, 0.04f, 0.2f);
    [Export] public Color SlowColor = new Color(0.05f, 0.15f, 1.0f);
    [Export] public Color MediumColor = new Color(0.0f, 0.9f, 1.0f);
    [Export] public Color FastColor = new Color(1.0f, 0.9f, 0.0f);
    [Export] public Color VeryFastColor = new Color(1.0f, 0.05f, 0.0f);

    [ExportGroup("Inspector Buttons")]
    [ExportToolButton("Generate Wind Visualization")]
    public Callable GenerateButton =>
        Callable.From(GenerateVisualization);

    [ExportToolButton("Clear Wind Visualization")]
    public Callable ClearButton =>
        Callable.From(ClearVisualization);

    private ImmediateMesh heatmapMesh;
    private ImmediateMesh arrowMesh;

    private MeshInstance3D heatmapInstance;
    private MeshInstance3D arrowInstance;

    private StandardMaterial3D heatmapMaterial;
    private StandardMaterial3D arrowMaterial;

    // ---------------------------------------------------------
    // INITIALIZATION
    // ---------------------------------------------------------

    public override void _Ready()
    {
        CreateMeshes();
    }

    private void CreateMeshes()
    {
        if (IsInstanceValid(heatmapInstance) &&
            IsInstanceValid(arrowInstance))
        {
            return;
        }

        heatmapMesh = new ImmediateMesh();
        arrowMesh = new ImmediateMesh();

        heatmapMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };

        arrowMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true
        };

        heatmapInstance = new MeshInstance3D
        {
            Name = "WindHeatmap",
            Mesh = heatmapMesh,
            MaterialOverride = heatmapMaterial
        };

        arrowInstance = new MeshInstance3D
        {
            Name = "WindArrows",
            Mesh = arrowMesh,
            MaterialOverride = arrowMaterial
        };

        AddChild(heatmapInstance);
        AddChild(arrowInstance);

        if (Owner != null)
        {
            heatmapInstance.Owner = Owner;
            arrowInstance.Owner = Owner;
        }
        else if (Engine.IsEditorHint())
        {
            Node editedRoot = GetTree().EditedSceneRoot;

            if (editedRoot != null)
            {
                heatmapInstance.Owner = editedRoot;
                arrowInstance.Owner = editedRoot;
            }
        }
    }

    // ---------------------------------------------------------
    // VALIDATION
    // ---------------------------------------------------------

    private bool ValidateWindData()
    {
        if (WindData == null)
        {
            GD.PushError(
                "WindFieldVisualizer: No WindData resource assigned."
            );
            return false;
        }

        int resolution = WindData.Resolution;

        if (resolution < 2)
        {
            GD.PushError(
                $"WindFieldVisualizer: Invalid resolution: {resolution}"
            );
            return false;
        }

        int expectedCount = resolution * resolution;

        if (WindData.WindX == null ||
            WindData.WindY == null ||
            WindData.WindZ == null ||
            WindData.Heights == null)
        {
            GD.PushError(
                "WindFieldVisualizer: One or more wind arrays are null."
            );
            return false;
        }

        if (WindData.WindX.Length != expectedCount ||
            WindData.WindY.Length != expectedCount ||
            WindData.WindZ.Length != expectedCount ||
            WindData.Heights.Length != expectedCount)
        {
            GD.PushError(
                "WindFieldVisualizer: Wind array sizes do not match " +
                $"resolution {resolution}. Expected {expectedCount}, " +
                $"got X:{WindData.WindX.Length}, " +
                $"Y:{WindData.WindY.Length}, " +
                $"Z:{WindData.WindZ.Length}, " +
                $"Heights:{WindData.Heights.Length}."
            );
            return false;
        }

        if (WindData.MapSize.X <= 0 ||
            WindData.MapSize.Y <= 0)
        {
            GD.PushError(
                "WindFieldVisualizer: Invalid map size."
            );
            return false;
        }

        return true;
    }

    // ---------------------------------------------------------
    // GENERATION
    // ---------------------------------------------------------

    public void GenerateVisualization()
    {
        if (!ValidateWindData())
            return;

        if (SampleSpacing <= 0 ||
            SpeedRange <= 0)
        {
            GD.PushError(
                "SampleSpacing and SpeedRange must be positive."
            );
            return;
        }

        CreateMeshes();

        heatmapMesh.ClearSurfaces();
        arrowMesh.ClearSurfaces();

        if (ShowHeatmap)
            GenerateHeatmap();

        if (ShowArrows)
            GenerateArrows();

        GD.Print(
            $"Wind visualization generated. " +
            $"Resolution: {WindData.Resolution}, " +
            $"Spacing: {SampleSpacing}"
        );
    }

    public void ClearVisualization()
    {
        if (IsInstanceValid(heatmapMesh))
            heatmapMesh.ClearSurfaces();

        if (IsInstanceValid(arrowMesh))
            arrowMesh.ClearSurfaces();
    }

    // ---------------------------------------------------------
    // HEATMAP
    // ---------------------------------------------------------

    private void GenerateHeatmap()
    {
        heatmapMesh.SurfaceBegin(
            Mesh.PrimitiveType.Triangles,
            heatmapMaterial
        );

        int cellsX = Mathf.Max(
            1,
            Mathf.CeilToInt(WindData.MapSize.X / SampleSpacing)
        );

        int cellsZ = Mathf.Max(
            1,
            Mathf.CeilToInt(WindData.MapSize.Y / SampleSpacing)
        );

        for (int x = 0; x < cellsX; x++)
        {
            for (int z = 0; z < cellsZ; z++)
            {
                float x0 = WindData.MapOrigin.X +
                    WindData.MapSize.X * x / cellsX;

                float x1 = WindData.MapOrigin.X +
                    WindData.MapSize.X * (x + 1) / cellsX;

                float z0 = WindData.MapOrigin.Y +
                    WindData.MapSize.Y * z / cellsZ;

                float z1 = WindData.MapOrigin.Y +
                    WindData.MapSize.Y * (z + 1) / cellsZ;

                Vector3 a = GetSurfacePosition(x0, z0);
                Vector3 b = GetSurfacePosition(x1, z0);
                Vector3 c = GetSurfacePosition(x0, z1);
                Vector3 d = GetSurfacePosition(x1, z1);

                Color colorA = GetWindColor(x0, z0);
                Color colorB = GetWindColor(x1, z0);
                Color colorC = GetWindColor(x0, z1);
                Color colorD = GetWindColor(x1, z1);

                if (HideZeroWindCells &&
                    IsZeroWind(colorA) &&
                    IsZeroWind(colorB) &&
                    IsZeroWind(colorC) &&
                    IsZeroWind(colorD))
                {
                    continue;
                }

                AddTriangle(a, colorA, c, colorC, b, colorB);
                AddTriangle(b, colorB, c, colorC, d, colorD);
            }
        }

        heatmapMesh.SurfaceEnd();
    }

    private void AddTriangle(
        Vector3 a, Color colorA,
        Vector3 b, Color colorB,
        Vector3 c, Color colorC)
    {
        heatmapMesh.SurfaceSetColor(colorA);
        heatmapMesh.SurfaceAddVertex(ToLocal(a));

        heatmapMesh.SurfaceSetColor(colorB);
        heatmapMesh.SurfaceAddVertex(ToLocal(b));

        heatmapMesh.SurfaceSetColor(colorC);
        heatmapMesh.SurfaceAddVertex(ToLocal(c));
    }

    private bool IsZeroWind(Color color)
    {
        return color == ZeroWindColor;
    }

    // ---------------------------------------------------------
    // COLOR MAPPING
    // ---------------------------------------------------------

    private Color GetWindColor(float x, float z)
    {
        Vector3 wind = WindData.SampleWind(
            new Vector3(x, 0, z)
        );

        float speed = GetHorizontalSpeed(wind);

        if (speed < 0.001f)
        {
            Color zero = ZeroWindColor;
            zero.A = HeatmapOpacity;
            return zero;
        }

        float t = Mathf.Clamp(
            speed / SpeedRange,
            0.0f,
            1.0f
        );

        Color color;

        if (t < 0.33f)
        {
            color = SlowColor.Lerp(
                MediumColor,
                t / 0.33f
            );
        }
        else if (t < 0.66f)
        {
            color = MediumColor.Lerp(
                FastColor,
                (t - 0.33f) / 0.33f
            );
        }
        else
        {
            color = FastColor.Lerp(
                VeryFastColor,
                (t - 0.66f) / 0.34f
            );
        }

        color.A = HeatmapOpacity;

        return color;
    }

    private float GetHorizontalSpeed(Vector3 wind)
    {
        return new Vector2(wind.X, wind.Z).Length();
    }

    // ---------------------------------------------------------
    // ARROWS
    // ---------------------------------------------------------

    private void GenerateArrows()
    {
        arrowMesh.SurfaceBegin(
            Mesh.PrimitiveType.Lines,
            arrowMaterial
        );

        int samplesX = Mathf.Max(
            2,
            Mathf.CeilToInt(WindData.MapSize.X / SampleSpacing) + 1
        );

        int samplesZ = Mathf.Max(
            2,
            Mathf.CeilToInt(WindData.MapSize.Y / SampleSpacing) + 1
        );

        for (int x = 0; x < samplesX; x++)
        {
            for (int z = 0; z < samplesZ; z++)
            {
                float worldX = WindData.MapOrigin.X +
                    WindData.MapSize.X * x / (samplesX - 1);

                float worldZ = WindData.MapOrigin.Y +
                    WindData.MapSize.Y * z / (samplesZ - 1);

                DrawWindArrow(worldX, worldZ);
            }
        }

        arrowMesh.SurfaceEnd();
    }

    private void DrawWindArrow(float x, float z)
    {
        Vector3 wind = WindData.SampleWind(
            new Vector3(x, 0, z)
        );

        Vector2 horizontalWind = new Vector2(
            wind.X,
            wind.Z
        );

        float speed = horizontalWind.Length();

        if (speed < MinimumArrowSpeed)
            return;

        Vector2 direction2D = horizontalWind / speed;

        Vector3 direction = new Vector3(
            direction2D.X,
            0,
            direction2D.Y
        );

        float arrowLength = Mathf.Min(
            speed * ArrowScale,
            MaximumArrowLength
        );

        Vector3 start = GetSurfacePosition(x, z);
        start.Y += ArrowHeight;

        Vector3 end = start + direction * arrowLength;

        Vector3 side = direction.Cross(Vector3.Up).Normalized();

        float headLength = arrowLength * ArrowHeadSize;
        float headWidth = headLength * 0.5f;

        Vector3 headBase = end - direction * headLength;

        Vector3 headLeft = headBase + side * headWidth;
        Vector3 headRight = headBase - side * headWidth;

        Color color = GetWindColor(x, z);
        color.A = 1.0f;

        AddArrowLine(start, end, color);
        AddArrowLine(end, headLeft, color);
        AddArrowLine(end, headRight, color);
    }

    private void AddArrowLine(
        Vector3 start,
        Vector3 end,
        Color color)
    {
        arrowMesh.SurfaceSetColor(color);
        arrowMesh.SurfaceAddVertex(ToLocal(start));

        arrowMesh.SurfaceSetColor(color);
        arrowMesh.SurfaceAddVertex(ToLocal(end));
    }

    // ---------------------------------------------------------
    // TERRAIN POSITION
    // ---------------------------------------------------------

    private Vector3 GetSurfacePosition(float x, float z)
    {
        float height = WindData.SampleHeight(
            new Vector3(x, 0, z)
        );

        return new Vector3(
            x,
            height + HeatmapHeight,
            z
        );
    }
}
