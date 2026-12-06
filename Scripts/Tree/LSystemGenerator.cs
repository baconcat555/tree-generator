using System;
using System.Globalization;
using System.Text;
using Godot;

// Turns a TreeParameters into an L-system word (just a string that describes the whole tree).
public static class LSystemGenerator
{
    // Word format: !(radius)  F(length)  R(angle,azimuth)  T(x,y,z)  [  ]
    // These are the same symbols TreeGenerator reads back in.

    // Gives me gaussian random numbers (Box-Muller) so the jitter is centered around zero.
    private sealed class Jitter(Random rng)
    {
        public float Next()
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = rng.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
    }

    public static string Generate(TreeParameters p)
    {
        Jitter j = new(new Random(p.RandomSeed));
        StringBuilder sb = new();
        Grow(sb, p, j, 0, p.TrunkLength, p.TrunkRadius);
        return sb.ToString();
    }

    // Grows one branch as a run of segments. After every segment except the first I roll a bit and sprout a child branch.
    private static void Grow(StringBuilder sb, TreeParameters p, Jitter j, int depth, float length, float radius)
    {
        int n = Math.Max(p.Segments, 1);
        float segLength = length / n;

        float az = Mathf.DegToRad(p.LeanAzimuth);
        string bias = $"T({Num(p.LeanStrength * Mathf.Cos(az))},{Num(p.Tropism)},{Num(p.LeanStrength * Mathf.Sin(az))})";

        for (int i = 0; i < n; i++)
        {
            float gLength = j.Next();
            float gAngle = j.Next();
            float gAzimuth = j.Next();

            // Taper makes the radius shrink from the base value down to base * Taper at the tip.
            float r = Radius(p, radius, (float)i / n);
            sb.Append("!(").Append(Num(r)).Append(')');
            sb.Append(bias);
            sb.Append("F(").Append(Num(Mathf.Max(segLength * (1f + gLength * p.LengthJitter), 0.01f))).Append(')');

            if (depth >= p.Iterations || i == 0)
                continue;

            float childRadius = Radius(p, radius, (float)(i + 1) / n) * p.BranchRadiusTighteningFactor;
            float angle = p.BranchAngle + gAngle * p.AngleJitter;
            float roll = p.Divergence + gAzimuth * p.AzimuthJitter;

            sb.Append("R(0,").Append(Num(roll)).Append(')');
            sb.Append("[R(").Append(Num(angle)).Append(",0)");
            Grow(sb, p, j, depth + 1, length * p.LengthRatio, childRadius);
            sb.Append(']');
        }
    }

    private static float Radius(TreeParameters p, float baseRadius, float t)
        => Mathf.Max(baseRadius * Mathf.Lerp(1f, p.Taper, t), p.MinimumBranchRadius);

    private static string Num(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
}