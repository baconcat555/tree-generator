using System;
using System.Globalization;
using System.Text;
using Godot;

public static class LSystemGenerator
{
    // Word format: F(length)  R(angle,azimuth)  T(x,y,z)  [  ]
    private readonly record struct Phenotype(
        float Length, float LengthSd,
        float Angle, float AngleSd,
        float Azimuth, float AzimuthSd,
        bool Leans);

    public static string Generate(TreeParameters p)
    {
        Random rng = new(p.RandomSeed);
        StringBuilder sb = new();

        sb.Append("F(").Append(Num(p.TrunkLength * (1f + Gaussian(rng) * p.TrunkLengthStdDev))).Append(')');
        Grow(sb, p, rng, 0);

        return sb.ToString();
    }

    // One branch point: pick a phenotype, then  F [turn Grow] F roll [turn Grow] F
    private static void Grow(StringBuilder sb, TreeParameters p, Random rng, int depth)
    {
        if (depth >= p.Iterations)
            return;

        Phenotype s = Profile(p, Pick(rng, p.GrammarMean, p.GrammarStdDev, 3));

        Segment(sb, p, rng, depth, s);
        Branch(sb, p, rng, depth, s);
        sb.Append("R(0,137.5)"); // roll so the node is not one flat plane
        Segment(sb, p, rng, depth, s);
        Branch(sb, p, rng, depth, s);
        Segment(sb, p, rng, depth, s);
    }

    private static void Branch(StringBuilder sb, TreeParameters p, Random rng, int depth, Phenotype s)
    {
        int rotation = Pick(rng, p.RotationMean, p.RotationStdDev, 6);
        float sign = rotation % 2 == 0 ? 1f : -1f;

        float scale = Mathf.Pow(p.TighteningFactor, depth + 1);
        float angle = sign * s.Angle + Gaussian(rng) * s.AngleSd * scale;
        float azimuth = s.Azimuth + Gaussian(rng) * s.AzimuthSd * scale;

        sb.Append("[R(").Append(Num(angle)).Append(',').Append(Num(azimuth)).Append(')');
        Grow(sb, p, rng, depth + 1);
        sb.Append(']');
    }

    private static void Segment(StringBuilder sb, TreeParameters p, Random rng, int depth, Phenotype s)
    {
        // Only phenotype A leans. Strength and direction both vary per segment,
        // so the tree leans on average but every branch is a little different.
        if (s.Leans)
        {
            float strength = Mathf.Max(0f, p.ALeanStrength * (1f + Gaussian(rng) * p.ALeanStrengthSpread));
            float az = Mathf.DegToRad(p.ALeanAzimuth + Gaussian(rng) * p.ALeanAzimuthSpread);

            if (strength > 1e-4f)
            {
                sb.Append("T(").Append(Num(strength * Mathf.Cos(az))).Append(",0,")
                  .Append(Num(strength * Mathf.Sin(az))).Append(')');
            }
        }

        float sigma = s.LengthSd * Mathf.Pow(p.TighteningFactor, depth);
        float decay = Mathf.Pow(p.LengthDecay, depth);
        float length = Mathf.Max(s.Length * decay * (1f + Gaussian(rng) * sigma), p.MinimumBranchLength);

        sb.Append("F(").Append(Num(length)).Append(')');
    }

    private static Phenotype Profile(TreeParameters p, int index) => index switch
    {
        0 => new(p.ALength, p.ALengthStdDev, p.AAngle, p.AAngleStdDev, p.AAzimuth, p.AAzimuthStdDev, true),
        1 => new(p.BLength, p.BLengthStdDev, p.BAngle, p.BAngleStdDev, p.BAzimuth, p.BAzimuthStdDev, false),
        _ => new(p.CLength, p.CLengthStdDev, p.CAngle, p.CAngleStdDev, p.CAzimuth, p.CAzimuthStdDev, false),
    };

    private static int Pick(Random rng, float mean, float stdDev, int count)
    {
        int value = (int)Math.Round(mean + Gaussian(rng) * stdDev);
        return Math.Clamp(value, 1, count) - 1;
    }

    private static float Gaussian(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
    }

    private static string Num(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}