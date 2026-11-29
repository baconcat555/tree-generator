using Godot;

public static class TreeEvolver
{
    /// <summary>
    /// Genetic algorithm hook. Given the local wind, the ground normal and a
    /// template, return the tree parameters that should grow at this spot.
    /// Currently a stub: returns the template unchanged.
    /// </summary>
    /// <param name="wind">Wind vector sampled at the tree's location.</param>
    /// <param name="normal">Terrain surface normal at the tree's location.</param>
    /// <param name="template">Starting tree parameters (a per-tree copy; safe to mutate).</param>
    public static TreeParameters Evolve(Vector3 wind, Vector3 normal, TreeParameters template)
    {
        // TODO: genetic algorithm
        return template;
    }
}