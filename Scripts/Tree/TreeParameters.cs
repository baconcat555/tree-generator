using System;
using Godot;

/// <summary>
/// One evolvable parameter. It has a name, an allowed range, and a way to read and write it
/// on a TreeParameters. The list in TreeParameters.GeneDefinitions is the
/// one place that defines the genome layout.
/// </summary>
public sealed class GeneDefinition
{
    public string Name { get; }
    // Matches the inspector categories (General, Shape, Bending, Orientation, Jitter, Thickness)
    public string Group { get; }
    public float Min { get; }
    public float Max { get; }
    public bool IsInteger { get; }

    private readonly Func<TreeParameters, float> _get;
    private readonly Action<TreeParameters, float> _set;

    public GeneDefinition(
        string name, string group, float min, float max, bool isInteger,
        Func<TreeParameters, float> get,
        Action<TreeParameters, float> set)
    {
        Name = name;
        Group = group;
        Min = min;
        Max = max;
        IsInteger = isInteger;
        _get = get;
        _set = set;
    }

    public float Get(TreeParameters p) => _get(p);

    // Clamps to [Min, Max] and rounds integer genes before it writes
    public void Set(TreeParameters p, float value)
    {
        value = Mathf.Clamp(value, Min, Max);
        if (IsInteger)
            value = Mathf.Round(value);
        _set(p, value);
    }

    // Where the value sits between Min and Max, as 0..1
    public float Normalize(float value) => Mathf.Clamp((value - Min) / (Max - Min), 0f, 1f);
    public float Denormalize(float t) => Mathf.Lerp(Min, Max, Mathf.Clamp(t, 0f, 1f));
}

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

    // This only drives the jitter. The skeleton comes purely from the other parameters.
    [Export]
    public int RandomSeed { get; set; } = 1;

    [ExportGroup("Shape")]
    [Export]
    public float TrunkLength { get; set; } = 3.0f;

    // Segments per branch. A child sprouts after every segment except the first.
    [Export(PropertyHint.Range, "2,8,1")]
    public int Segments { get; set; } = 4;

    // Child length as a fraction of its parent's total length.
    [Export(PropertyHint.Range, "0.3,0.9,0.01")]
    public float LengthRatio { get; set; } = 0.65f;

    // Angle in degrees between a child and its parent.
    [Export(PropertyHint.Range, "10,90,0.5")]
    public float BranchAngle { get; set; } = 45.0f;

    // Roll between one child and the next (137.5 is the golden angle, it gives an even spread).
    [Export(PropertyHint.Range, "0,360,0.5")]
    public float Divergence { get; set; } = 137.5f;

    [ExportGroup("Bending")]
    // Pull toward world up on each segment. Negative makes it droop.
    [Export(PropertyHint.Range, "-0.5,0.5,0.005")]
    public float Tropism { get; set; } = 0.1f;

    // Sideways pull on each segment (toward the wind for example) and the compass direction it goes.
    [Export(PropertyHint.Range, "0,0.5,0.005")]
    public float LeanStrength { get; set; } = 0.0f;

    [Export(PropertyHint.Range, "0,360,1")]
    public float LeanAzimuth { get; set; } = 0.0f;

    [ExportGroup("Jitter")]
    // Random variation for each individual. If all of these are 0 I get one tree per parameter set.
    // Length is a fraction (0.1 means +-10%), angle and azimuth are in degrees.
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float LengthJitter { get; set; } = 0.1f;

    [Export(PropertyHint.Range, "0,45,0.5")]
    public float AngleJitter { get; set; } = 5.0f;

    [Export(PropertyHint.Range, "0,90,0.5")]
    public float AzimuthJitter { get; set; } = 10.0f;

    [ExportGroup("Thickness")]
    [Export]
    public float TrunkRadius { get; set; } = 0.15f;

    // Child radius as a fraction of the parent's radius where it forks.
    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float BranchRadiusTighteningFactor { get; set; } = 0.65f;

    // How thick the tip is compared to the base of the branch (fraction of base radius).
    [Export(PropertyHint.Range, "0.1,1,0.01")]
    public float Taper { get; set; } = 0.7f;

    [Export]
    public float MinimumBranchRadius { get; set; } = 0.015f;

    [ExportGroup("Orientation")]
    // Yaw of the whole tree around world up, in degrees. The L-system itself doesn't use it.
    [Export(PropertyHint.Range, "0,360,0.5")]
    public float RotationAngle { get; set; } = 0.0f;

    [ExportGroup("Mesh Generation")]
    [Export]
    public bool GenerateSolidMesh { get; set; } = true;

    [Export]
    public bool GenerateWireframe { get; set; } = true;

    [Export(PropertyHint.Range, "0.01,0.15,0.005")]
    public float VoxelSize { get; set; } = 0.04f;

    [Export(PropertyHint.Range, "0,0.3,0.005")]
    public float BlendRadius { get; set; } = 0.08f;

    // ------------------------------------------------------------------
    // Genome (for the genetic algorithm)
    //
    // All the parameters the L-system generator reads, plus RotationAngle.
    // Left out on purpose: Mesh Generation (VoxelSize, BlendRadius and the preview
    // toggles) since those only change the meshing and not the tree's structure.
    //
    // Min and Max follow the inspector ranges. TrunkLength, TrunkRadius and
    // MinimumBranchRadius don't have a range hint, so I picked their bounds here.
    // Group lets me choose which genes a given algorithm varies.
    // ------------------------------------------------------------------

    public static readonly GeneDefinition[] GeneDefinitions =
    {
        // Shape
        new("TrunkLength",  "Shape",       1f,    12f,    false, p => p.TrunkLength,  (p, v) => p.TrunkLength = v),
        new("Segments",     "Shape",       2f,    8f,     true,  p => p.Segments,     (p, v) => p.Segments = (int)v),
        new("LengthRatio",  "Shape",       0.3f,  0.9f,   false, p => p.LengthRatio,  (p, v) => p.LengthRatio = v),
        new("BranchAngle",  "Shape",       10f,   90f,    false, p => p.BranchAngle,  (p, v) => p.BranchAngle = v),
        new("Divergence",   "Shape",       0f,    360f,   false, p => p.Divergence,   (p, v) => p.Divergence = v),

        // Bending
        new("Tropism",      "Bending",     -0.5f, 0.5f,   false, p => p.Tropism,      (p, v) => p.Tropism = v),
        new("LeanStrength", "Bending",     0f,    0.5f,   false, p => p.LeanStrength, (p, v) => p.LeanStrength = v),
        new("LeanAzimuth",  "Bending",     0f,    360f,   false, p => p.LeanAzimuth,  (p, v) => p.LeanAzimuth = v),

        // General
        new("Iterations",   "General",     1f,    6f,     true,  p => p.Iterations,   (p, v) => p.Iterations = (int)v),
        new("RandomSeed",   "General",     0f,    99999f, true,  p => p.RandomSeed,   (p, v) => p.RandomSeed = (int)v),

        // Jitter
        new("LengthJitter",  "Jitter",     0f,    1f,     false, p => p.LengthJitter,  (p, v) => p.LengthJitter = v),
        new("AngleJitter",   "Jitter",     0f,    45f,    false, p => p.AngleJitter,   (p, v) => p.AngleJitter = v),
        new("AzimuthJitter", "Jitter",     0f,    90f,    false, p => p.AzimuthJitter, (p, v) => p.AzimuthJitter = v),

        // Thickness
        new("TrunkRadius",   "Thickness",  0.02f, 0.6f,   false, p => p.TrunkRadius,   (p, v) => p.TrunkRadius = v),
        new("BranchRadiusTighteningFactor", "Thickness", 0.1f, 1f, false,
            p => p.BranchRadiusTighteningFactor, (p, v) => p.BranchRadiusTighteningFactor = v),
        new("Taper",         "Thickness",  0.1f,  1f,     false, p => p.Taper,         (p, v) => p.Taper = v),
        new("MinimumBranchRadius", "Thickness", 0.005f, 0.1f, false,
            p => p.MinimumBranchRadius, (p, v) => p.MinimumBranchRadius = v),
    };

    public static int GeneCount => GeneDefinitions.Length;

    /// <summary>The current gene values, in GeneDefinitions order.</summary>
    public float[] GetGenes()
    {
        float[] genes = new float[GeneDefinitions.Length];
        for (int i = 0; i < genes.Length; i++)
            genes[i] = GeneDefinitions[i].Get(this);
        return genes;
    }

    /// <summary>
    /// Writes the gene values back into this resource, in GeneDefinitions order.
    /// Each value gets clamped to its gene's range and integer genes get rounded.
    /// </summary>
    public void SetGenes(float[] genes)
    {
        if (genes == null || genes.Length != GeneDefinitions.Length)
        {
            GD.PushError($"Expected {GeneDefinitions.Length} genes, got {genes?.Length ?? 0}.");
            return;
        }

        for (int i = 0; i < genes.Length; i++)
            GeneDefinitions[i].Set(this, genes[i]);

        NotifyPropertyListChanged();
        EmitChanged();
    }

    /// <summary>
    /// A copy of this resource with the genes applied. Anything that isn't a gene
    /// (the Mesh Generation settings) just carries over as is.
    /// </summary>
    public TreeParameters WithGenes(float[] genes)
    {
        var copy = (TreeParameters)Duplicate();
        copy.SetGenes(genes);
        return copy;
    }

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
        // A new instance already has the default values from the initializers.
        var defaults = new TreeParameters();

        foreach (var prop in GetPropertyList())
        {
            var usage = (PropertyUsageFlags)(long)prop["usage"];

            // Only copy the real stored properties that come from the script
            // (that skips the tool buttons, "script", resource_name and so on)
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