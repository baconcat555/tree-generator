using System.Collections.Generic;
using Godot;

// A skeleton view of one tree built from its L-system word. It works out the radius
// of each segment, which segments connect to which, and totals like height, length and volume.
public sealed class TreeStructure
{
    public string Word { get; }
    public IReadOnlyList<TreeGenerator.BranchSegment> Segments { get; }
    public float[] Radius { get; }            // one per segment, same index as Segments
    public List<int>[] Children { get; }      // one list per segment, holds the segments that start where it ends
    public List<int> Tips { get; } = new();   // segments with nothing growing off them

    public Vector3 Base => Segments.Count > 0 ? Segments[0].Start : Vector3.Zero;

    // The last depth 0 segment is the top of the main trunk.
    public int TrunkTipIndex { get; }
    public Vector3 TrunkTip => Segments.Count > 0 ? Segments[TrunkTipIndex].End : Vector3.Zero;

    public int BranchCount => Segments.Count;
    public float Height { get; }
    public float TotalLength { get; }
    public float TotalVolume { get; }
    public Vector3 CenterOfMass { get; }      // segment midpoints, weighted by volume

    public static TreeStructure Build(TreeParameters p)
    {
        string word = LSystemGenerator.Generate(p);
        return new TreeStructure(word, TreeGenerator.Interpret(word), p);
    }

    private TreeStructure(string word, List<TreeGenerator.BranchSegment> segs, TreeParameters p)
    {
        Word = word;
        Segments = segs;
        Radius = new float[segs.Count];
        Children = new List<int>[segs.Count];

        float volume = 0f, length = 0f, maxY = 0f;
        Vector3 moment = Vector3.Zero;
        int trunkTip = 0;

        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            Children[i] = new List<int>();

            // This follows the tightening parameters. If SolidTreeMesher ever computes radii differently I need to change this too.
            Radius[i] = Mathf.Max(
                p.TrunkRadius * Mathf.Pow(p.BranchRadiusTighteningFactor, s.Depth),
                p.MinimumBranchRadius);

            float len = (s.End - s.Start).Length();
            float vol = Mathf.Pi * Radius[i] * Radius[i] * len;

            volume += vol;
            length += len;
            moment += (s.Start + s.End) * 0.5f * vol;
            maxY = Mathf.Max(maxY, Mathf.Max(s.Start.Y, s.End.Y));
            if (s.Depth == 0) trunkTip = i;
        }

        for (int i = 0; i < segs.Count; i++)
            if (segs[i].ParentIndex >= 0)
                Children[segs[i].ParentIndex].Add(i);

        for (int i = 0; i < segs.Count; i++)
            if (Children[i].Count == 0) Tips.Add(i);

        TrunkTipIndex = trunkTip;
        Height = maxY;
        TotalLength = length;
        TotalVolume = volume;
        CenterOfMass = volume > 0f ? moment / volume : Vector3.Zero;
    }
}