using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

public static class TreeEvolver
{
    public sealed class Options
    {
        public int PopulationSize = 24;
        public int Generations = 15;
        public int EliteCount = 2;
        public int TournamentSize = 3;
        public float CrossoverRate = 0.8f;
        public float MutationRate = 0.15f;      // chance that each gene mutates
        public float MutationStrength = 0.1f;   // standard deviation, as a fraction of the gene's range
        public float InitialSpread = 0.15f;     // how far the first population spreads out around the template

        // LeanStrength = wind speed * this, clamped to the gene's range (0..0.5). This one doesn't evolve.
        public float LeanPerWindSpeed = 0.05f;
    
        public int Seed = 1;
        public float HeightScale = 1f;          // the same multiplier the placer puts on TrunkLength later

        // Turn the tree so the wind blows along its local +X before evolving.
        // This needs real wind. With none, RotationAngle stays as it is.
        public bool AlignToWind = true;

        // Genes that get copied from the template and never change
        public HashSet<string> FrozenGenes = new() { "RandomSeed", "Iterations" };

        public TreeFitness.Settings Fitness = new();

        public GaCsvLogger Logger;              // optional
        public int TreeId = -1;
        public bool UseParallel = true;
    }

    // Angle genes wrap around (359 goes to 2) instead of clamping at the ends
    private static readonly HashSet<string> CircularGenes = new() { "LeanAzimuth", "Divergence" };

    /// <summary>
    /// The RotationAngle (degrees) that makes the wind blow along the tree's local +X.
    /// Returns null if there isn't any real horizontal wind.
    /// </summary>
    public static float? WindAlignedYaw(Vector3 wind)
    {
        if (new Vector2(wind.X, wind.Z).Length() < 1e-3f)
            return null;

        float yaw = -Mathf.RadToDeg(Mathf.Atan2(wind.Z, wind.X));
        return Mathf.PosMod(yaw, 360f);
    }

    /// <summary>
    /// The genetic algorithm entry point. It points the tree into the wind, then evolves the shape
    /// genes for this spot and writes the best ones back into 'template'
    /// (a copy for each tree, so it's safe to change).
    /// If options is null it just gives the template back unchanged.
    /// </summary>
    public static TreeParameters Evolve(Vector3 wind, Vector3 normal, TreeParameters template, Options o = null)
    {
        // 'normal' isn't scored yet. Trees grow along world up so the slope doesn't change the wire.
        _ = normal;

        if (o == null || template == null)
            return template;

        // I set the orientation once here, before making any scratch copies.
        // RotationAngle isn't a gene so nothing below changes it.
// I set the orientation once here, before making any scratch copies.
// RotationAngle isn't a gene so nothing below changes it.
if (o.AlignToWind && WindAlignedYaw(wind) is float yaw)
{
    template.RotationAngle = yaw;
    template.LeanAzimuth = 0f; // downwind in the aligned frame

    // The lean comes from the wind, not the GA
    float speed = new Vector2(wind.X, wind.Z).Length();
    template.LeanStrength = Mathf.Clamp(speed * o.LeanPerWindSpeed, 0f, 0.5f);

    o.FrozenGenes ??= new HashSet<string>();
    o.FrozenGenes.Add("LeanAzimuth");
    o.FrozenGenes.Add("LeanStrength");
}

        GeneDefinition[] defs = TreeParameters.GeneDefinitions;
        int geneCount = defs.Length;
        int n = Math.Max(o.PopulationSize, 2);
        int elite = Math.Clamp(o.EliteCount, 0, n - 1);
        int generations = Math.Max(o.Generations, 1);
        var rng = new Random(o.Seed);

        var frozen = new bool[geneCount];
        var circular = new bool[geneCount];
        for (int i = 0; i < geneCount; i++)
        {
            frozen[i] = o.FrozenGenes != null && o.FrozenGenes.Contains(defs[i].Name);
            circular[i] = CircularGenes.Contains(defs[i].Name);
        }

        // ---- Initial population: the template plus some scattered copies of it ----
        float[] seedGenes = template.GetGenes();
        for (int i = 0; i < geneCount; i++)
            seedGenes[i] = Fit(defs[i], seedGenes[i]);

        var genomes = new float[n][];
        var scratch = new TreeParameters[n]; // one scoring object for each slot (made here on the main thread)

        for (int k = 0; k < n; k++)
        {
            scratch[k] = (TreeParameters)template.Duplicate(); // carries the wind-aligned RotationAngle
            genomes[k] = (float[])seedGenes.Clone();

            if (k > 0)
                Mutate(genomes[k], defs, frozen, circular, rng, 1f, o.InitialSpread);
        }

        var results = new TreeFitness.Result[n];
        var entries = new List<GaCsvLogger.Entry>(n);

        float[] bestGenes = (float[])seedGenes.Clone();
        float bestFitness = float.MinValue;
        float baselineFitness = 0f;

        for (int gen = 0; gen < generations; gen++)
        {
            // Genes go into the scratch objects (main thread), then I score them in parallel (pure math)
            for (int k = 0; k < n; k++)
                for (int g = 0; g < geneCount; g++)
                    defs[g].Set(scratch[k], genomes[k][g]);

            void Score(int k)
            {
                TreeParameters p = scratch[k];
                float original = p.TrunkLength;
                p.TrunkLength = original * o.HeightScale;
                try { results[k] = TreeFitness.Evaluate(p, wind, o.Fitness); }
                finally { p.TrunkLength = original; }
            }

            if (o.UseParallel)
            {
                Parallel.For(0, n,
                    new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, System.Environment.ProcessorCount) },
                    Score);
            }
            else
            {
                for (int k = 0; k < n; k++)
                    Score(k);
            }

            if (gen == 0)
                baselineFitness = results[0].Fitness; // slot 0 is the untouched template

            for (int k = 0; k < n; k++)
            {
                if (results[k].Fitness > bestFitness)
                {
                    bestFitness = results[k].Fitness;
                    bestGenes = (float[])genomes[k].Clone();
                }
            }

            if (o.Logger != null)
            {
                entries.Clear();
                for (int k = 0; k < n; k++)
                    entries.Add(new GaCsvLogger.Entry { Parameters = scratch[k], Result = results[k] });

                o.Logger.LogGeneration(o.TreeId, gen, entries, elite);
            }

            if (gen == generations - 1)
                break;

            genomes = NextGeneration(genomes, results, defs, frozen, circular, rng, o, elite);
        }

        GD.Print($"GA tree {o.TreeId}: fitness {baselineFitness:0.000} -> {bestFitness:0.000}");

        template.SetGenes(bestGenes);
        return template;
    }

    // ------------------------------------------------------------------
    // Breeding
    // ------------------------------------------------------------------

    private static float[][] NextGeneration(
        float[][] genomes, TreeFitness.Result[] results, GeneDefinition[] defs,
        bool[] frozen, bool[] circular, Random rng, Options o, int elite)
    {
        int n = genomes.Length;
        var next = new float[n][];

        // Elitism, the best individuals pass through unchanged
        int[] order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        Array.Sort(order, (a, b) => results[b].Fitness.CompareTo(results[a].Fitness));

        for (int i = 0; i < elite; i++)
            next[i] = (float[])genomes[order[i]].Clone();

        for (int k = elite; k < n; k++)
        {
            float[] a = genomes[Tournament(results, rng, o.TournamentSize)];
            float[] b = genomes[Tournament(results, rng, o.TournamentSize)];

            float[] child = (float[])a.Clone();

            if (rng.NextDouble() < o.CrossoverRate)
            {
                // Uniform crossover
                for (int g = 0; g < child.Length; g++)
                    if (!frozen[g] && rng.NextDouble() < 0.5)
                        child[g] = b[g];
            }

            Mutate(child, defs, frozen, circular, rng, o.MutationRate, o.MutationStrength);
            next[k] = child;
        }

        return next;
    }

    private static int Tournament(TreeFitness.Result[] results, Random rng, int size)
    {
        int best = rng.Next(results.Length);
        for (int i = 1; i < Math.Max(size, 1); i++)
        {
            int challenger = rng.Next(results.Length);
            if (results[challenger].Fitness > results[best].Fitness)
                best = challenger;
        }
        return best;
    }

    // Gaussian step in normalized (0..1) gene space so every gene moves in proportion to its range
    private static void Mutate(
        float[] genes, GeneDefinition[] defs, bool[] frozen, bool[] circular,
        Random rng, float rate, float strength)
    {
        for (int g = 0; g < genes.Length; g++)
        {
            if (frozen[g] || rng.NextDouble() >= rate)
                continue;

            float t = defs[g].Normalize(genes[g]) + Gaussian(rng) * strength;

            if (circular[g])
                t -= MathF.Floor(t); // wrap into 0..1 instead of clamping

            genes[g] = Fit(defs[g], defs[g].Denormalize(t));
        }
    }

    private static float Fit(GeneDefinition def, float value)
    {
        value = Math.Clamp(value, def.Min, def.Max);
        return def.IsInteger ? MathF.Round(value) : value;
    }

    private static float Gaussian(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
    }
}