using System;
using System.Collections.Generic;
using Godot;

[Tool]
public partial class TreePlacer : Node3D
{
    [ExportGroup("References")]
    [Export] public Node3D TerrainNode { get; set; }              // the Terrain3D node
    [Export] public TerrainGenerator TerrainSettings { get; set; } // for WaterLevel / BeachHeight
    [Export] public BiomeMapData BiomeMap { get; set; }
    [Export] public WindFieldData WindField { get; set; }          // optional; wind is zero without it
    [Export] public Texture2D DensityTexture { get; set; }         // red channel = chance of a tree (0..1)

    [ExportGroup("Placement")]
    [Export] public int TreeCount { get; set; } = 10;
    [Export] public int PlacementSeed { get; set; } = 1;
    [Export] public float MinSpacing { get; set; } = 10f;
    [Export] public int MaxAttempts { get; set; } = 20000;

    [ExportGroup("Templates By Biome")]
    // Each slot takes either an exported tree (TreeInstanceData, its Parameters are used)
    // or a plain TreeParameters resource.
    // Template is used for any biome that doesn't have its own template below.
    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource Template { get; set; } = new TreeParameters();

    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource PlainsTemplate { get; set; }

    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource MountainTemplate { get; set; }

    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource SwampTemplate { get; set; }

    [ExportGroup("Trees")]
    // Multiplies TrunkLength on every tree (branch lengths follow via LengthRatio)
    [Export] public float HeightScale { get; set; } = 2f;
    // Off (default): every tree uses its template's seed, iterations, jitter and thickness.
    // On: each tree additionally gets its own random L-system seed.
    [Export] public bool RandomizeTreeSeeds { get; set; } = false;
    [Export] public Material TreeMaterial { get; set; }

    [ExportGroup("Output")]
    // Meshes go to <OutputFolder>/Meshes/tree_000.res, the collection to <OutputFolder>/TreeCollection.tres
    [Export(PropertyHint.Dir)] public string OutputFolder { get; set; } = "res://Trees";
    [Export] public TreeCollection Collection { get; set; }

    [ExportToolButton("Generate Trees")]
    public Callable GenerateButton => Callable.From(GenerateTrees);

    [ExportToolButton("Spawn Trees")]
    public Callable SpawnButton => Callable.From(SpawnTrees);

    [ExportToolButton("Clear Trees")]
    public Callable ClearButton => Callable.From(ClearTrees);

    private const string ContainerName = "PlacedTrees";

    private struct Placement
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector3 Wind;
        public BiomeType Biome;
    }

    public override void _Ready()
    {
        // Cheap: just instances the saved meshes. Generation only happens on the button.
        if (Collection != null)
            SpawnTrees();
    }

    // ------------------------------------------------------------------
    // Generate: pick spots, run GA, build + save meshes, save collection
    // ------------------------------------------------------------------

    public void GenerateTrees()
    {
        if (!ValidateReferences(out Image density))
            return;

        var rng = new Random(PlacementSeed);
        List<Placement> placements = PickPlacements(rng, density);

        if (placements.Count == 0)
        {
            GD.PushError("No valid tree locations found. Check the density texture and biome map.");
            return;
        }

        string folder = OutputFolder.TrimEnd('/');
        string meshFolder = folder + "/Meshes";
        DirAccess.MakeDirRecursiveAbsolute(meshFolder);
        DeleteOldMeshes(meshFolder);

        var trees = new Godot.Collections.Array<TreeInstanceData>();

        for (int i = 0; i < placements.Count; i++)
        {
            Placement pl = placements[i];

            TreeParameters p = GetTemplate(pl.Biome).Duplicate() as TreeParameters;
            if (RandomizeTreeSeeds)
                p.RandomSeed = rng.Next();

            // Genetic algorithm hook (currently returns the template unchanged)
            p = TreeEvolver.Evolve(pl.Wind, pl.Normal, p) ?? p;

            // Applied last so it is always the final size multiplier
            p.TrunkLength *= HeightScale;

            string word = LSystemGenerator.Generate(p);
            List<TreeGenerator.BranchSegment> branches = TreeGenerator.Interpret(word);
            ArrayMesh mesh = SolidTreeMesher.Generate(branches, p);

            if (mesh.GetSurfaceCount() == 0)
            {
                GD.PushWarning($"Tree {i} produced an empty mesh, skipping.");
                continue;
            }

            string meshPath = $"{meshFolder}/tree_{i:000}.res";
            Error err = ResourceSaver.Save(mesh, meshPath);
            if (err != Error.Ok)
            {
                GD.PushError($"Failed to save {meshPath}: {err}");
                continue;
            }

            // Makes the saved file the mesh's identity, so the collection stores a
            // reference to the .res instead of embedding the mesh.
            mesh.TakeOverPath(meshPath);

            trees.Add(new TreeInstanceData
            {
                Position = pl.Position,
                Normal = pl.Normal,
                Wind = pl.Wind,
                Biome = pl.Biome,
                Word = word,
                Parameters = p,
                Genes = p.GetGenes(),
                TreeMesh = mesh
            });
        }

        SaveCollection(folder + "/TreeCollection.tres", trees);
        SpawnTrees();
    }

    // Biome-specific template if one is assigned, otherwise the default Template
    private TreeParameters GetTemplate(BiomeType biome)
    {
        Resource specific = biome switch
        {
            BiomeType.Plains => PlainsTemplate,
            BiomeType.Mountain => MountainTemplate,
            BiomeType.Swamp => SwampTemplate,
            _ => null
        };

        return ToParameters(specific) ?? ToParameters(Template);
    }

    // Accepts a TreeParameters, or an exported TreeInstanceData (uses its Parameters)
    private static TreeParameters ToParameters(Resource resource)
    {
        return resource switch
        {
            TreeParameters p => p,
            TreeInstanceData d => d.Parameters,
            _ => null
        };
    }

    private void SaveCollection(string path, Godot.Collections.Array<TreeInstanceData> trees)
    {
        TreeCollection collection = Collection;

        if (collection == null && ResourceLoader.Exists(path))
            collection = ResourceLoader.Load<TreeCollection>(path);

        bool isNew = collection == null;
        if (isNew)
            collection = new TreeCollection();

        collection.PlacementSeed = PlacementSeed;
        collection.Trees = trees;

        if (!isNew)
            collection.EmitChanged();

        // Keep the existing path if it has one (mutating in place keeps references alive)
        string savePath = string.IsNullOrEmpty(collection.ResourcePath) ? path : collection.ResourcePath;

        Error err = ResourceSaver.Save(collection, savePath);
        if (err != Error.Ok)
        {
            GD.PushError($"Failed to save tree collection to {savePath}: {err}");
            return;
        }

        if (collection.ResourcePath != savePath)
            collection.TakeOverPath(savePath);

        Collection = collection;
        GD.Print($"Saved {trees.Count} trees to {savePath}");
    }

    private static void DeleteOldMeshes(string meshFolder)
    {
        using DirAccess dir = DirAccess.Open(meshFolder);
        if (dir == null)
            return;

        foreach (string file in dir.GetFiles())
        {
            if (file.StartsWith("tree_") && file.EndsWith(".res"))
                dir.Remove(file);
        }
    }

    // ------------------------------------------------------------------
    // Picking locations
    // ------------------------------------------------------------------

    private bool ValidateReferences(out Image density)
    {
        density = null;

        if (TerrainNode == null) { GD.PushError("TerrainNode has not been assigned."); return false; }
        if (TerrainSettings == null) { GD.PushError("TerrainSettings has not been assigned."); return false; }
        if (ToParameters(Template) == null)
        {
            GD.PushError("Template must be a TreeParameters, or an exported tree that has Parameters.");
            return false;
        }

        if (BiomeMap == null || !BiomeMap.IsValid())
        {
            GD.PushError("BiomeMap is missing or invalid. Save a biome map from the TerrainGenerator first.");
            return false;
        }

        if (DensityTexture == null)
        {
            GD.PushError("DensityTexture has not been assigned.");
            return false;
        }

        density = DensityTexture.GetImage();
        if (density == null || density.IsEmpty())
        {
            GD.PushError("DensityTexture has no image yet (a NoiseTexture2D generates lazily; open it in the inspector and retry).");
            return false;
        }

        return true;
    }

    private List<Placement> PickPlacements(Random rng, Image density)
    {
        var result = new List<Placement>();

        GodotObject terrainData = TerrainNode.Get("data").AsGodotObject();
        if (terrainData == null)
        {
            GD.PushError("Could not access Terrain3D data.");
            return result;
        }

        // The density texture is stretched over the same area as the biome map
        Vector2 origin = BiomeMap.MapOrigin;
        Vector2 size = BiomeMap.MapSize;

        float minHeight = TerrainSettings.WaterLevel + TerrainSettings.BeachHeight; // above this = not beach
        float minSpacingSq = MinSpacing * MinSpacing;

        for (int attempt = 0; attempt < MaxAttempts && result.Count < TreeCount; attempt++)
        {
            float u = (float)rng.NextDouble();
            float v = (float)rng.NextDouble();

            // 1. Noise texture as the distribution: accept with probability = density
            if (rng.NextDouble() >= SampleDensity(density, u, v))
                continue;

            float x = origin.X + u * size.X;
            float z = origin.Y + v * size.Y;

            // 2. Biome filter: no desert (and no open ocean)
            BiomeType biome = BiomeMap.SampleBiome(new Vector3(x, 0f, z));
            if (biome == BiomeType.Desert || biome == BiomeType.Ocean)
                continue;

            // 3. Beach filter: must be above the sand band
            float height = GetHeight(terrainData, x, z);
            if (float.IsNaN(height) || height < minHeight)
                continue;

            // 4. Spacing
            Vector3 position = new Vector3(x, height, z);
            bool tooClose = false;
            foreach (Placement other in result)
            {
                if (position.DistanceSquaredTo(other.Position) < minSpacingSq)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose)
                continue;

            Vector3 normal = GetNormal(terrainData, x, z, height);
            Vector3 wind = WindField != null ? WindField.SampleWind(position) : Vector3.Zero;

            result.Add(new Placement { Position = position, Normal = normal, Wind = wind, Biome = biome });
        }

        if (result.Count < TreeCount)
            GD.PushWarning($"Only found {result.Count} of {TreeCount} tree locations in {MaxAttempts} attempts.");

        return result;
    }

    private static float SampleDensity(Image image, float u, float v)
    {
        int px = Mathf.Clamp((int)(u * (image.GetWidth() - 1)), 0, image.GetWidth() - 1);
        int py = Mathf.Clamp((int)(v * (image.GetHeight() - 1)), 0, image.GetHeight() - 1);
        return image.GetPixel(px, py).R;
    }

    private static float GetHeight(GodotObject data, float x, float z)
    {
        return data.Call("get_height", new Vector3(x, 0f, z)).AsSingle();
    }

    // Surface normal from central differences of the heightmap
    private static Vector3 GetNormal(GodotObject data, float x, float z, float centerHeight)
    {
        const float step = 1f;

        float hl = GetHeight(data, x - step, z);
        float hr = GetHeight(data, x + step, z);
        float hd = GetHeight(data, x, z - step);
        float hu = GetHeight(data, x, z + step);

        if (float.IsNaN(hl)) hl = centerHeight;
        if (float.IsNaN(hr)) hr = centerHeight;
        if (float.IsNaN(hd)) hd = centerHeight;
        if (float.IsNaN(hu)) hu = centerHeight;

        return new Vector3(hl - hr, 2f * step, hd - hu).Normalized();
    }

    // ------------------------------------------------------------------
    // Spawning (from the saved collection)
    // ------------------------------------------------------------------

    public void SpawnTrees()
    {
        ClearTrees();

        if (Collection == null)
        {
            GD.PushWarning("No TreeCollection assigned. Generate trees first.");
            return;
        }

        // Not given an Owner on purpose: these are rebuilt from the collection,
        // so they don't get baked into the .tscn.
        var container = new Node3D { Name = ContainerName };
        AddChild(container);

        for (int i = 0; i < Collection.Trees.Count; i++)
        {
            TreeInstanceData data = Collection.Trees[i];
            if (data == null || data.TreeMesh == null)
                continue;

            var instance = new MeshInstance3D
            {
                Name = $"Tree_{i:000}",
                Mesh = data.TreeMesh,
                MaterialOverride = TreeMaterial
            };

            container.AddChild(instance);
            instance.GlobalPosition = data.Position;

            // Yaw from the tree's RotationAngle (0 by default, so no visible change)
            if (data.Parameters != null)
                instance.RotateY(Mathf.DegToRad(data.Parameters.RotationAngle));
        }
    }

    public void ClearTrees()
    {
        Node container = GetNodeOrNull(ContainerName);
        if (container == null)
            return;

        RemoveChild(container);
        container.Free();
    }
}