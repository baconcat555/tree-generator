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
    [Export(PropertyHint.Range, "1,6,1")]
    public int Iterations { get; set; } = 4;

    // Only drives jitter. The skeleton is a pure function of the other parameters.
    [Export]
    public int RandomSeed { get; set; } = 1;

    [ExportGroup("Shape")]
    [Export]
    public float TrunkLength { get; set; } = 3.0f;

    // Segments per branch. Children sprout after every segment except the first.
    [Export(PropertyHint.Range, "2,8,1")]
    public int Segments { get; set; } = 4;

    // Child length as a fraction of the parent's total length.
    [Export(PropertyHint.Range, "0.3,0.9,0.01")]
    public float LengthRatio { get; set; } = 0.65f;

    // Degrees between a child and its parent.
    [Export(PropertyHint.Range, "10,90,0.5")]
    public float BranchAngle { get; set; } = 45.0f;

    // Roll between successive children (137.5 = golden angle, even spread).
    [Export(PropertyHint.Range, "0,360,0.5")]
    public float Divergence { get; set; } = 137.5f;

    [ExportGroup("Bending")]
    // Per-segment pull toward world up. Negative = droop.
    [Export(PropertyHint.Range, "-0.5,0.5,0.005")]
    public float Tropism { get; set; } = 0.1f;

    // Per-segment sideways pull (e.g. toward the wind) and its compass direction.
    [Export(PropertyHint.Range, "0,0.5,0.005")]
    public float LeanStrength { get; set; } = 0.0f;

    [Export(PropertyHint.Range, "0,360,1")]
    public float LeanAzimuth { get; set; } = 0.0f;

    [ExportGroup("Jitter")]
    // Random variation per individual. All 0 = one tree per parameter set.
    // Length is a fraction (0.1 = +-10%); angle and azimuth are degrees.
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float LengthJitter { get; set; } = 0.1f;

    [Export(PropertyHint.Range, "0,45,0.5")]
    public float AngleJitter { get; set; } = 5.0f;

    [Export(PropertyHint.Range, "0,90,0.5")]
    public float AzimuthJitter { get; set; } = 10.0f;

    [ExportGroup("Thickness")]
    [Export]
    public float TrunkRadius { get; set; } = 0.15f;

    // Child radius as a fraction of the parent's radius at the fork.
    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float BranchRadiusTighteningFactor { get; set; } = 0.65f;

    // Radius at the tip of a branch as a fraction of its base radius.
    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float Taper { get; set; } = 0.7f;

    [Export]
    public float MinimumBranchRadius { get; set; } = 0.015f;

    [ExportGroup("Mesh Generation")]
    [Export]
    public bool GenerateSolidMesh { get; set; } = true;

    [Export]
    public bool GenerateWireframe { get; set; } = true;

    [Export(PropertyHint.Range, "0.01,0.15,0.005")]
    public float VoxelSize { get; set; } = 0.04f;

    [Export(PropertyHint.Range, "0,0.3,0.005")]
    public float BlendRadius { get; set; } = 0.08f;

    // ---------- Shuffle ----------
    public void Shuffle()
    {
        var rng = new RandomNumberGenerator();
        rng.Randomize();

        Iterations = rng.RandiRange(3, 5);
        RandomSeed = rng.RandiRange(0, 99999);

        TrunkLength = rng.RandfRange(2f, 4f);
        Segments = rng.RandiRange(3, 6);
        LengthRatio = rng.RandfRange(0.45f, 0.8f);
        BranchAngle = rng.RandfRange(25f, 70f);
        Divergence = rng.RandfRange(0f, 360f);

        Tropism = rng.RandfRange(-0.1f, 0.25f);
        LeanStrength = rng.RandfRange(0f, 0.2f);
        LeanAzimuth = rng.RandfRange(0f, 360f);

        LengthJitter = rng.RandfRange(0f, 0.2f);
        AngleJitter = rng.RandfRange(0f, 10f);
        AzimuthJitter = rng.RandfRange(0f, 20f);

        TrunkRadius = rng.RandfRange(0.08f, 0.25f);
        BranchRadiusTighteningFactor = rng.RandfRange(0.5f, 0.8f);
        Taper = rng.RandfRange(0.5f, 0.9f);

        NotifyPropertyListChanged();
        EmitChanged();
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