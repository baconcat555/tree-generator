using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

/// <summary>
/// Writes the GA data to CSV so I can plot it later. Call LogGeneration once per generation.
/// It flushes after every generation, so if a run crashes or I cancel it the data is still there.
/// </summary>
public sealed class GaCsvLogger : IDisposable
{
    public sealed class Entry
    {
        public TreeParameters Parameters;
        public TreeFitness.Result Result;
    }

    private readonly System.IO.StreamWriter _individuals;
    private readonly System.IO.StreamWriter _generations;

    public string IndividualsPath { get; }
    public string GenerationsPath { get; }

    /// <param name="folder">e.g. "res://GA_Logs" or "user://ga"</param>
    /// <param name="runName">Prefix for the files. If it's empty I use a timestamp so runs never overwrite each other.</param>
    public GaCsvLogger(string folder, string runName = "")
    {
        if (string.IsNullOrWhiteSpace(runName))
            runName = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

        DirAccess.MakeDirRecursiveAbsolute(folder);
        string dir = ProjectSettings.GlobalizePath(folder.TrimEnd('/'));

        IndividualsPath = System.IO.Path.Combine(dir, runName + "_individuals.csv");
        GenerationsPath = System.IO.Path.Combine(dir, runName + "_generations.csv");

        _individuals = new System.IO.StreamWriter(IndividualsPath, false, new UTF8Encoding(false));
        _generations = new System.IO.StreamWriter(GenerationsPath, false, new UTF8Encoding(false));

        var header = new StringBuilder("tree_id,generation,index,is_elite,on_pareto_front");
        header.Append(",volume,height,moment,drag,volume_score,wind_score,fitness");
        foreach (GeneDefinition g in TreeParameters.GeneDefinitions)
            header.Append(',').Append(g.Name);
        _individuals.WriteLine(header.ToString());

        _generations.WriteLine(
            "tree_id,generation,population,best_fitness,mean_fitness,worst_fitness," +
            "best_volume_score,best_wind_score,mean_volume_score,mean_wind_score,pareto_size");

        GD.Print($"GA logging to {IndividualsPath} and {GenerationsPath}");
    }

    /// <summary>
    /// Logs one generation. 'population' should hold every individual that got scored.
    /// The top 'eliteCount' entries after sorting by fitness get flagged as elites
    /// (pass 0 if I'm not using elitism).
    /// 'treeId' lets one file hold GA runs for many trees (-1 for a single run).
    /// </summary>
    public void LogGeneration(int treeId, int generation, IReadOnlyList<Entry> population, int eliteCount = 0)
    {
        int n = population.Count;
        if (n == 0)
            return;

        bool[] pareto = ParetoFront(population);

        // Elite flags, the top 'eliteCount' by fitness
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        Array.Sort(order, (a, b) => population[b].Result.Fitness.CompareTo(population[a].Result.Fitness));

        var elite = new bool[n];
        for (int i = 0; i < Math.Min(eliteCount, n); i++)
            elite[order[i]] = true;

        double sumFit = 0, sumV = 0, sumW = 0;
        float bestFit = float.MinValue, worstFit = float.MaxValue;
        float bestV = float.MinValue, bestW = float.MinValue;
        int paretoSize = 0;

        for (int i = 0; i < n; i++)
        {
            TreeFitness.Result r = population[i].Result;
            float[] genes = population[i].Parameters.GetGenes();

            var row = new StringBuilder();
            row.Append(treeId).Append(',').Append(generation).Append(',').Append(i)
               .Append(',').Append(elite[i] ? 1 : 0)
               .Append(',').Append(pareto[i] ? 1 : 0)
               .Append(',').Append(F(r.Volume)).Append(',').Append(F(r.Height))
               .Append(',').Append(F(r.Moment)).Append(',').Append(F(r.Drag))
               .Append(',').Append(F(r.VolumeScore)).Append(',').Append(F(r.WindScore))
               .Append(',').Append(F(r.Fitness));

            foreach (float g in genes)
                row.Append(',').Append(F(g));

            _individuals.WriteLine(row.ToString());

            sumFit += r.Fitness; sumV += r.VolumeScore; sumW += r.WindScore;
            bestFit = Math.Max(bestFit, r.Fitness);
            worstFit = Math.Min(worstFit, r.Fitness);
            bestV = Math.Max(bestV, r.VolumeScore);
            bestW = Math.Max(bestW, r.WindScore);
            if (pareto[i]) paretoSize++;
        }

        _generations.WriteLine(string.Join(",",
            treeId.ToString(CultureInfo.InvariantCulture),
            generation.ToString(CultureInfo.InvariantCulture),
            n.ToString(CultureInfo.InvariantCulture),
            F(bestFit), F((float)(sumFit / n)), F(worstFit),
            F(bestV), F(bestW), F((float)(sumV / n)), F((float)(sumW / n)),
            paretoSize.ToString(CultureInfo.InvariantCulture)));

        _individuals.Flush();
        _generations.Flush();
    }

    // Finds the Pareto front, meaning the ones nothing else beats on both objectives (VolumeScore and WindScore, both maximized).
    // It's O(n^2) but that's fine for GA population sizes.
    private static bool[] ParetoFront(IReadOnlyList<Entry> pop)
    {
        int n = pop.Count;
        var front = new bool[n];

        for (int i = 0; i < n; i++)
        {
            bool dominated = false;
            TreeFitness.Result a = pop[i].Result;

            for (int j = 0; j < n && !dominated; j++)
            {
                if (i == j) continue;
                TreeFitness.Result b = pop[j].Result;

                bool noWorse = b.VolumeScore >= a.VolumeScore && b.WindScore >= a.WindScore;
                bool better = b.VolumeScore > a.VolumeScore || b.WindScore > a.WindScore;
                dominated = noWorse && better;
            }

            front[i] = !dominated;
        }

        return front;
    }

    private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        _individuals?.Dispose();
        _generations?.Dispose();
    }
}