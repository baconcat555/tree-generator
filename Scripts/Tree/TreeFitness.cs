using System;
using System.Collections.Generic;
using Godot;

public enum VolumeMode
{
    Crown, // bounding box of the whole tree (rewards filling up space)
    Wood   // adds up pi * r^2 * length (rewards thick, heavy trees)
}

/// <summary>
/// Scores a tree from its branch segments (the wire), so no meshing is needed.
///   VolumeScore = cbrt(volume) / VolumeReference   (maximize)
///   WindScore   = 1 / (1 + overturning moment / MomentReference)   (maximize)
/// I still measure height and it can be weighted, but its weight defaults to 0.
/// </summary>
public static class TreeFitness
{
    public sealed class Settings
    {
        public float AirDensity = 1f;
        public float DragCoefficient = 1.1f;
        public float FallbackWindSpeed = 1f;

        public VolumeMode VolumeMode = VolumeMode.Crown;
        public float VolumeReference = 5f;   // cbrt(volume) where VolumeScore = 1. Crown is about 5 and Wood about 1, I tune this from the CSV.
        public float HeightReference = 10f;
        public float MomentReference = 1f;   // moment where WindScore = 0.5

        public float VolumeWeight = 1f;
        public float HeightWeight = 0f;
        public float WindWeight = 1f;
    }

    public struct Result
    {
        public float Volume;       // depends on VolumeMode
        public float Height;       // height of the volume weighted centroid (just info unless HeightWeight > 0)
        public float Moment;       // overturning moment about the base (I want this small)
        public float Drag;
        public float VolumeScore;  // cbrt(Volume) / VolumeReference
        public float HeightScore;  // Height / HeightReference
        public float WindScore;    // 1 / (1 + Moment / MomentReference)
        public float Fitness;

        public override string ToString()
            => $"volume {Volume:0.00}, height {Height:0.00}, moment {Moment:0.000}, wind score {WindScore:0.000}, fitness {Fitness:0.000}";
    }

    public static Result Evaluate(TreeParameters p, Vector3 wind, Settings s = null)
    {
        List<TreeGenerator.BranchSegment> branches = TreeGenerator.BuildBranches(p);
        Vector3 localWind = wind.Rotated(Vector3.Up, -Mathf.DegToRad(p.RotationAngle));
        return Evaluate(branches, localWind, s);
    }

    public static Result Evaluate(IReadOnlyList<TreeGenerator.BranchSegment> branches, Vector3 localWind, Settings s = null)
    {
        s ??= new Settings();
        var result = new Result();

        if (branches == null || branches.Count == 0)
            return result;

        Vector3 basePoint = branches[0].Start;

        // ---- Wood volume, centroid height and bounding box, all in one pass ----
        double woodVolume = 0, weightedHeight = 0;
        Vector3 lo = branches[0].Start, hi = lo;

        foreach (var b in branches)
        {
            float len = b.Start.DistanceTo(b.End);
            double volume = Math.PI * b.Radius * b.Radius * len;
            float midHeight = (b.Start.Y + b.End.Y) * 0.5f - basePoint.Y;

            woodVolume += volume;
            weightedHeight += volume * midHeight;

            Vector3 r = Vector3.One * b.Radius;
            lo = lo.Min(b.Start - r).Min(b.End - r);
            hi = hi.Max(b.Start + r).Max(b.End + r);
        }

        result.Height = woodVolume > 1e-12 ? (float)(weightedHeight / woodVolume) : 0f;

        Vector3 size = hi - lo;
        result.Volume = s.VolumeMode == VolumeMode.Crown
            ? size.X * size.Y * size.Z
            : (float)woodVolume;

        // ---- Wind ----
        float horizontalSpeed = new Vector2(localWind.X, localWind.Z).Length();

        if (horizontalSpeed > 1e-3f)
        {
            WindLoad(branches, basePoint, localWind, s, out result.Moment, out result.Drag);
        }
        else
        {
            const int directions = 8;
            float moment = 0f, drag = 0f;

            for (int i = 0; i < directions; i++)
            {
                float a = Mathf.Tau * i / directions;
                var w = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * s.FallbackWindSpeed;
                WindLoad(branches, basePoint, w, s, out float m, out float d);
                moment += m;
                drag += d;
            }

            result.Moment = moment / directions;
            result.Drag = drag / directions;
        }

        result.VolumeScore = MathF.Cbrt(Mathf.Max(result.Volume, 0f)) / Mathf.Max(s.VolumeReference, 1e-6f);
        result.HeightScore = result.Height / Mathf.Max(s.HeightReference, 1e-6f);
        result.WindScore = 1f / (1f + result.Moment / Mathf.Max(s.MomentReference, 1e-6f));

        result.Fitness = s.VolumeWeight * result.VolumeScore
                       + s.HeightWeight * result.HeightScore
                       + s.WindWeight * result.WindScore;
        return result;
    }

    private static void WindLoad(
        IReadOnlyList<TreeGenerator.BranchSegment> branches, Vector3 basePoint, Vector3 wind,
        Settings s, out float moment, out float drag)
    {
        Vector3 totalForce = Vector3.Zero;
        Vector3 totalTorque = Vector3.Zero;
        float k = 0.5f * s.AirDensity * s.DragCoefficient;

        foreach (var b in branches)
        {
            Vector3 axis = b.End - b.Start;
            float len = axis.Length();
            if (len < 1e-6f)
                continue;

            axis /= len;

            Vector3 normalWind = wind - axis * axis.Dot(wind);
            float speed = normalWind.Length();
            if (speed < 1e-6f)
                continue;

            float projectedArea = 2f * b.Radius * len;
            Vector3 force = normalWind * (k * projectedArea * speed);

            Vector3 mid = (b.Start + b.End) * 0.5f;
            totalForce += force;
            totalTorque += (mid - basePoint).Cross(force);
        }

        drag = totalForce.Length();
        moment = totalTorque.Length();
    }
}