using Godot;

[Tool]
[GlobalClass]
public partial class TreeParameters : Resource
{
    // ---------- Inspector buttons ----------
    [ExportToolButton("Shuffle Parameters")]
    public Callable ShuffleButton => Callable.From(Shuffle);

    [ExportToolButton("Reset to Defaults")]
    public Callable ResetButton => Callable.From(ResetToDefaults);

    [ExportGroup("General")]
    [Export(PropertyHint.Range, "1,10,1")]
    public int Iterations { get; set; } = 5;

    [Export]
    public int RandomSeed { get; set; } = 1;

    [ExportGroup("Stochastic Grammar")]
    // Picks the phenotype (A, B or C) at each branch point.
    [Export(PropertyHint.Range, "1,3,0.01")]
    public float GrammarMean { get; set; } = 2.0f;

    [Export(PropertyHint.Range, "0,2,0.01")]
    public float GrammarStdDev { get; set; } = 0.5f;

    // Picks the rotation character (1-6: > < ) ( + -) for each side branch.
    // Mean 1 with a small spread means character 1 shows up most of the time.
    [Export(PropertyHint.Range, "1,6,0.01")]
    public float RotationMean { get; set; } = 1.0f;

    [Export(PropertyHint.Range, "0,3,0.01")]
    public float RotationStdDev { get; set; } = 0.6f;


    [ExportGroup("Phenotype A Lean")]
    // Per-segment pull sideways on A branches only. B and C have none.
    [Export(PropertyHint.Range, "0,0.5,0.005")]
    public float ALeanStrength { get; set; } = 0.12f;

    // Compass direction of the pull (0-360).
    [Export(PropertyHint.Range, "0,360,1")]
    public float ALeanAzimuth { get; set; } = 0.0f;

    // Random variation per segment: strength is multiplied by (1 + g * spread).
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float ALeanStrengthSpread { get; set; } = 0.5f;

    // Random variation of the direction per segment, in degrees.
    [Export(PropertyHint.Range, "0,90,1")]
    public float ALeanAzimuthSpread { get; set; } = 25.0f;


    [ExportGroup("Emergent Bending")]
    // Degrees of bend per segment, one entry per rotation character: > < ) ( + -
    // The defaults make the dominant character bend further the way it turns,
    // which gives a slight lean without any direction being stored.
    [Export]
    public float[] RotationCurvature { get; set; } = { 3.0f, 0.0f, 1.0f, 0.0f, 0.0f, 0.0f };


    // Per-segment pull toward world up, scaled by depth. Negative = droop.
    [Export(PropertyHint.Range, "-1,1,0.01")]
    public float UpwardTropism { get; set; } = 0.15f;

    // Twist about the branch's own axis per segment. Only visible together with a bend,
    // where it turns the bend plane along the branch (a spiral).
    [Export(PropertyHint.Range, "-90,90,0.5")]
    public float SpiralTwist { get; set; } = 0.0f;

    // Extra bend that grows from 0 at the trunk to full strength at the deepest branches.
    [Export(PropertyHint.Range, "-30,30,0.5")]
    public float TipCurvature { get; set; } = 2.0f;

    [ExportGroup("Branch Growth")]
    // Scales the random variation of lengths and angles at each depth.
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float TighteningFactor { get; set; } = 0.65f;

    // Multiplies every segment length by LengthDecay^depth.
    // 1 = no decay (branches keep their full length at every depth).
    // Below 1, deeper branches get shorter, so crown size stops growing with Iterations.
    [Export(PropertyHint.Range, "0.3,1,0.01")]
    public float LengthDecay { get; set; } = 1.0f;

    [Export]
    public float MinimumBranchLength { get; set; } = 0.05f;

    [ExportGroup("Trunk")]
    [Export]
    public float TrunkLength { get; set; } = 2.0f;

    [Export]
    public float TrunkLengthStdDev { get; set; } = 0.0f;

    [ExportGroup("Base A")]
    [Export]
    public float ALength { get; set; } = 0.5f;

    [Export]
    public float ALengthStdDev { get; set; } = 0.25f;

    [Export]
    public float AAngle { get; set; } = 70.0f;

    [Export]
    public float AAngleStdDev { get; set; } = 15.0f;

    [Export]
    public float AAzimuth { get; set; } = 137.5f;

    [Export]
    public float AAzimuthStdDev { get; set; } = 30.0f;

    [ExportGroup("Base B")]
    [Export]
    public float BLength { get; set; } = 0.47f;

    [Export]
    public float BLengthStdDev { get; set; } = 0.25f;

    [Export]
    public float BAngle { get; set; } = 70.0f;

    [Export]
    public float BAngleStdDev { get; set; } = 15.0f;

    [Export]
    public float BAzimuth { get; set; } = 275.0f;

    [Export]
    public float BAzimuthStdDev { get; set; } = 30.0f;

    [ExportGroup("Base C")]
    [Export]
    public float CLength { get; set; } = 0.42f;

    [Export]
    public float CLengthStdDev { get; set; } = 0.25f;

    [Export]
    public float CAngle { get; set; } = 70.0f;

    [Export]
    public float CAngleStdDev { get; set; } = 15.0f;

    [Export]
    public float CAzimuth { get; set; } = 52.5f;

    [Export]
    public float CAzimuthStdDev { get; set; } = 30.0f;

    [ExportGroup("Mesh Generation")]
    [Export]
    public bool GenerateSolidMesh { get; set; } = true;

    [Export]
    public bool GenerateWireframe { get; set; } = true;

    [Export(PropertyHint.Range, "0.01,0.15,0.005")]
    public float VoxelSize { get; set; } = 0.04f;

    [Export(PropertyHint.Range, "0,0.3,0.005")]
    public float BlendRadius { get; set; } = 0.08f;

    [Export]
    public float TrunkRadius { get; set; } = 0.15f;

    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float BranchRadiusTighteningFactor { get; set; } = 0.65f;

    [Export]
    public float MinimumBranchRadius { get; set; } = 0.015f;

    // ---------- Shuffle ----------
    public void Shuffle()
    {
        var rng = new RandomNumberGenerator();
        rng.Randomize();

        // General (kept modest: growth is exponential in Iterations)
        Iterations = rng.RandiRange(3, 7);
        RandomSeed = rng.RandiRange(0, 99999);

        // Stochastic grammar
        GrammarMean = rng.RandfRange(1f, 3f);
        GrammarStdDev = rng.RandfRange(0f, 1f);
        RotationMean = rng.RandfRange(1f, 6f);
        RotationStdDev = rng.RandfRange(0f, 3f);

        // Emergent bending (a new array so the inspector picks up the change)
        var curvature = new float[6];
        for (int i = 0; i < curvature.Length; i++)
            curvature[i] = rng.RandfRange(-10f, 10f);
        RotationCurvature = curvature;

        ALeanStrength = rng.RandfRange(0f, 0.3f);
        ALeanAzimuth = rng.RandfRange(0f, 360f);
        ALeanStrengthSpread = rng.RandfRange(0f, 0.8f);
        ALeanAzimuthSpread = rng.RandfRange(0f, 60f);


        SpiralTwist = rng.RandfRange(-45f, 45f);
        TipCurvature = rng.RandfRange(-15f, 15f);

        // Branch growth
        TighteningFactor = rng.RandfRange(0.4f, 0.9f);
        LengthDecay = rng.RandfRange(0.6f, 1f);

        // Trunk
        TrunkLength = rng.RandfRange(1f, 3.5f);
        TrunkLengthStdDev = rng.RandfRange(0f, 0.5f);

        // Bases A, B, C
        ALength = rng.RandfRange(0.25f, 0.8f);
        ALengthStdDev = rng.RandfRange(0f, 0.3f);
        AAngle = rng.RandfRange(25f, 90f);
        AAngleStdDev = rng.RandfRange(0f, 30f);
        AAzimuth = rng.RandfRange(0f, 360f);
        AAzimuthStdDev = rng.RandfRange(0f, 45f);

        BLength = rng.RandfRange(0.25f, 0.8f);
        BLengthStdDev = rng.RandfRange(0f, 0.3f);
        BAngle = rng.RandfRange(25f, 90f);
        BAngleStdDev = rng.RandfRange(0f, 30f);
        BAzimuth = rng.RandfRange(0f, 360f);
        BAzimuthStdDev = rng.RandfRange(0f, 45f);

        CLength = rng.RandfRange(0.25f, 0.8f);
        CLengthStdDev = rng.RandfRange(0f, 0.3f);
        CAngle = rng.RandfRange(25f, 90f);
        CAngleStdDev = rng.RandfRange(0f, 30f);
        CAzimuth = rng.RandfRange(0f, 360f);
        CAzimuthStdDev = rng.RandfRange(0f, 45f);

        // Radii (mesh toggles and VoxelSize are left alone on purpose,
        // since they affect performance rather than tree shape)
        TrunkRadius = rng.RandfRange(0.08f, 0.3f);
        BranchRadiusTighteningFactor = rng.RandfRange(0.5f, 0.85f);

        NotifyPropertyListChanged(); // refresh the inspector
        EmitChanged();               // tell listeners to regenerate
    }

    // ---------- Reset ----------
    public void ResetToDefaults()
    {
        // A fresh instance holds the default values from the initializers.
        var defaults = new TreeParameters();

        foreach (var prop in GetPropertyList())
        {
            var usage = (PropertyUsageFlags)(long)prop["usage"];

            // Only copy real script-defined, stored properties
            // (skips the tool buttons, "script", resource_name, etc.)
            if (!usage.HasFlag(PropertyUsageFlags.ScriptVariable) ||
                !usage.HasFlag(PropertyUsageFlags.Storage))
                continue;

            var name = (string)prop["name"];
            Set(name, defaults.Get(name));
        }

        NotifyPropertyListChanged();
        EmitChanged();
    }
}