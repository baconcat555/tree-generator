
using Godot;

[Tool]
public partial class WindFieldVisualizer : Node3D
{
    [ExportGroup("Wind Data")]
    [Export] public WindFieldData WindData { get; set; }

    [ExportGroup("Visualization")]
    [Export] public float SampleSpacing = 25.0f;
    [Export] public float ArrowScale = 1.5f;
    [Export] public float ArrowHeight = 2.0f;
    [Export] public float MaximumArrowLength = 30.0f;
    [Export] public float ArrowHeadSize = 0.25f;

    [ExportGroup("Appearance")]
    [Export] public Color ArrowColor = Colors.Cyan;

    private ImmediateMesh arrowMesh;
    private MeshInstance3D meshInstance;
    private StandardMaterial3D arrowMaterial;

    [ExportToolButton("Generate Wind Arrows")]
    public Callable GenerateButton =>
        Callable.From(GenerateVisualization);

    [ExportToolButton("Clear Wind Arrows")]
    public Callable ClearButton =>
        Callable.From(ClearVisualization);

    public override void _Ready()
    {
        CreateMesh();
    }

    private void CreateMesh()
    {
        if (meshInstance != null)
            return;

        arrowMesh = new ImmediateMesh();

        arrowMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = ArrowColor
        };

        meshInstance = new MeshInstance3D
        {
            Name = "WindArrows",
            Mesh = arrowMesh,
            MaterialOverride = arrowMaterial
        };

        AddChild(meshInstance);
    }

    // ---------------------------------------------------------
    // VISUALIZATION
    // ---------------------------------------------------------

    public void GenerateVisualization()
    {
        if (WindData == null || !WindData.IsValid())
        {
            GD.PushError(
                "WindFieldVisualizer: WindData is missing or invalid."
            );
            return;
        }

        CreateMesh();

        arrowMesh.ClearSurfaces();

        arrowMaterial.AlbedoColor = ArrowColor;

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

        GD.Print("Wind visualization generated.");
    }

    public void ClearVisualization()
    {
        if (arrowMesh != null)
            arrowMesh.ClearSurfaces();
    }

    // ---------------------------------------------------------
    // ARROW GENERATION
    // ---------------------------------------------------------

    private void DrawWindArrow(float x, float z)
    {
        Vector3 samplePosition = new Vector3(x, 0, z);

        Vector3 wind = WindData.SampleWind(samplePosition);

        float speed = wind.Length();

        if (speed < 0.01f)
            return;

        Vector3 direction = wind.Normalized();

        float arrowLength = Mathf.Min(
            speed * ArrowScale,
            MaximumArrowLength
        );

        float terrainHeight = WindData.SampleHeight(samplePosition);

        Vector3 start = new Vector3(
            x,
            terrainHeight + ArrowHeight,
            z
        );

        Vector3 end = start + direction * arrowLength;

        Vector3 side = direction.Cross(Vector3.Up).Normalized();

        if (side.LengthSquared() < 0.001f)
            side = direction.Cross(Vector3.Right).Normalized();

        float headLength = arrowLength * ArrowHeadSize;
        float headWidth = headLength * 0.5f;

        Vector3 headBase = end - direction * headLength;

        Vector3 headLeft = headBase + side * headWidth;
        Vector3 headRight = headBase - side * headWidth;

        AddLine(start, end);
        AddLine(end, headLeft);
        AddLine(end, headRight);
    }

    // ---------------------------------------------------------
    // LINE GENERATION
    // ---------------------------------------------------------

    private void AddLine(Vector3 start, Vector3 end)
    {
        arrowMesh.SurfaceAddVertex(ToLocal(start));
        arrowMesh.SurfaceAddVertex(ToLocal(end));
    }
}
