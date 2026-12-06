using System;
using System.Collections.Generic;
using Godot;

// Picks spots for the trees on the terrain, evolves each one for the wind at its spot (genetic algorithm),
// then builds the meshes and saves everything. The work happens from the "Evolve Trees" and "Generate Trees" buttons.
[Tool]
public partial class TreePlacer : Node3D
{
    [ExportGroup("References")]
    [Export] public Node3D TerrainNode { get; set; }              // the Terrain3D node
    [Export] public TerrainGenerator TerrainSettings { get; set; } // used for WaterLevel and BeachHeight
    [Export] public BiomeMapData BiomeMap { get; set; }
    [Export] public WindFieldData WindField { get; set; }          // optional, wind is zero without it
    [Export] public Texture2D DensityTexture { get; set; }         // the red channel is the chance of a tree (0..1)

    [ExportGroup("Placement")]
    [Export] public int TreeCount { get; set; } = 10;
    [Export] public int PlacementSeed { get; set; } = 1;
    [Export] public float MinSpacing { get; set; } = 10f;
    [Export] public int MaxAttempts { get; set; } = 20000;

    [ExportGroup("Mesh Resolution (testing)")]
    // When this is on these replace VoxelSize and BlendRadius from every template.
    // Bigger voxels are much faster (the cost is roughly 1 / VoxelSize^3).
    [Export] public bool OverrideResolution { get; set; } = false;
    [Export(PropertyHint.Range, "0.02,0.5,0.005")] public float VoxelSize { get; set; } = 0.12f;
    [Export(PropertyHint.Range, "0,0.5,0.005")] public float BlendRadius { get; set; } = 0.08f;

    [ExportGroup("Performance")]
    // Builds all the trees at once on worker threads. I turn this off to debug or if memory gets tight.
    [Export] public bool ParallelGeneration { get; set; } = true;

    [ExportGroup("Tree Overrides")]
    // Overrides only apply when the meshes get built (Generate), never during Evolve.
    // When on, this replaces Iterations on every tree (the cost grows fast since each step multiplies the branch count)
    [Export] public bool OverrideIterations { get; set; } = false;
    [Export(PropertyHint.Range, "1,6,1")] public int IterationsOverride { get; set; } = 4;

    // When on, this replaces the four thickness values on every tree
    [Export] public bool OverrideRadius { get; set; } = false;
    [Export(PropertyHint.Range, "0.02,0.6,0.005")] public float TrunkRadiusOverride { get; set; } = 0.3f;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float BranchRadiusTighteningOverride { get; set; } = 0.75f;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float TaperOverride { get; set; } = 0.8f;
    [Export(PropertyHint.Range, "0.005,0.1,0.005")] public float MinimumBranchRadiusOverride { get; set; } = 0.04f;

    [ExportGroup("Genetic Algorithm")]
    // Where "Evolve Trees" saves its result (it gets created automatically if I leave this empty)
    [Export] public TreeCollection EvolvedCollection { get; set; }
    // On: "Generate Trees" builds the meshes from EvolvedCollection (no GA, same spots).
    // Off (or nothing evolved yet): it picks new spots from the templates.
    [Export] public bool UseEvolvedTrees { get; set; } = true;
    [Export(PropertyHint.Range, "4,200,1")] public int PopulationSize { get; set; } = 24;
    [Export(PropertyHint.Range, "1,200,1")] public int Generations { get; set; } = 15;
    [Export(PropertyHint.Range, "0,20,1")] public int EliteCount { get; set; } = 2;
    [Export(PropertyHint.Range, "1,10,1")] public int TournamentSize { get; set; } = 3;
    [Export(PropertyHint.Range, "0,1,0.01")] public float MutationRate { get; set; } = 0.15f;
    [Export(PropertyHint.Range, "0,0.5,0.005")] public float MutationStrength { get; set; } = 0.1f;

    [ExportSubgroup("Fitness")]
    [Export] public VolumeMode VolumeMode { get; set; } = VolumeMode.Crown;
    [Export] public float VolumeWeight { get; set; } = 1f;
    [Export] public float WindWeight { get; set; } = 1f;
    [Export] public float HeightWeight { get; set; } = 0f;   // optional extra, off by default
    [Export] public float VolumeReference { get; set; } = 5f;
    [Export] public float MomentReference { get; set; } = 1f;
    [Export] public float HeightReference { get; set; } = 10f;

    [ExportSubgroup("Logging")]
    [Export] public bool LogGaToCsv { get; set; } = true;
    [Export(PropertyHint.Dir)] public string GaLogFolder { get; set; } = "res://GA_Logs";

    [ExportGroup("Templates By Biome")]
    // Each slot takes either an exported tree (TreeInstanceData, it uses its Parameters)
    // or a plain TreeParameters resource.
    // Template gets used for any biome that doesn't have its own template below.
    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource Template { get; set; } = new TreeParameters();

    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource PlainsTemplate { get; set; }

    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource MountainTemplate { get; set; }

    [Export(PropertyHint.ResourceType, "TreeInstanceData,TreeParameters")]
    public Resource SwampTemplate { get; set; }

    [ExportGroup("Trees")]
    // Multiplies TrunkLength on every tree (the branch lengths follow through LengthRatio)
    [Export] public float HeightScale { get; set; } = 2f;
    // Off (default): every tree uses its template's seed, iterations, jitter and thickness.
    // On: each tree also gets its own random L-system seed.
    [Export] public bool RandomizeTreeSeeds { get; set; } = false;
    // Turns each tree so the local wind blows along its +X axis, and leans it downwind.
    // Needs a WindField.
    [Export] public bool AlignToWind { get; set; } = true;
    // LeanStrength = wind speed * this (max 0.5). This doesn't evolve.
    [Export(PropertyHint.Range, "0,0.5,0.005")] public float LeanPerWindSpeed { get; set; } = 0.05f;
    [Export] public Material TreeMaterial { get; set; }

    [ExportGroup("Output")]
    // Meshes go to <OutputFolder>/Meshes/tree_000.res, the collection goes to <OutputFolder>/TreeCollection.tres,
    // and the evolved parameters go to <OutputFolder>/EvolvedTrees.tres
    [Export(PropertyHint.Dir)] public string OutputFolder { get; set; } = "res://Trees";
    [Export] public TreeCollection Collection { get; set; }

    [ExportToolButton("Evolve Trees")]
    public Callable EvolveButton => Callable.From(EvolveTrees);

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

    private sealed class TreeJob
    {
        public Placement Placement;
        public TreeParameters Parameters;
        public string Word;
        public SolidTreeMesher.MeshArrays Data;
    }

    public override void _Ready()
    {
        // Cheap, it just instances the saved meshes. Generating only happens when I press the buttons.
        if (Collection != null)
            SpawnTrees();
    }

    // ------------------------------------------------------------------
    // Parameter helpers for each tree
    // ------------------------------------------------------------------

    // Iterations and thickness overrides (Generate only)
    private void ApplyTreeOverrides(TreeParameters p)
    {
        if (OverrideIterations)
            p.Iterations = IterationsOverride;

        if (OverrideRadius)
        {
            p.TrunkRadius = TrunkRadiusOverride;
            p.BranchRadiusTighteningFactor = BranchRadiusTighteningOverride;
            p.Taper = TaperOverride;
            p.MinimumBranchRadius = MinimumBranchRadiusOverride;
        }
    }

    // Yaw, lean direction and lean strength all come from the wind at the tree.
    // In the aligned frame +X is downwind so a LeanAzimuth of 0 leans downwind.
    private void AlignTreeToWind(TreeParameters p, Vector3 wind)
    {
        if (!AlignToWind || TreeEvolver.WindAlignedYaw(wind) is not float yaw)
            return;

        p.RotationAngle = yaw;
        p.LeanAzimuth = 0f;

        float speed = new Vector2(wind.X, wind.Z).Length();
        p.LeanStrength = Mathf.Clamp(speed * LeanPerWindSpeed, 0f, 0.5f);
    }

    // ------------------------------------------------------------------
    // Evolve: pick spots, run the GA and save the parameters (no meshing)
    // ------------------------------------------------------------------

    public void EvolveTrees()
    {
        if (!ValidateReferences(out Image density))
            return;

        var clock = System.Diagnostics.Stopwatch.StartNew();

        var rng = new Random(PlacementSeed);
        List<Placement> placements = PickPlacements(rng, density);

        if (placements.Count == 0)
        {
            GD.PushError("No valid tree locations found. Check the density texture and biome map.");
            return;
        }

        string folder = OutputFolder.TrimEnd('/');
        DirAccess.MakeDirRecursiveAbsolute(folder);

        GaCsvLogger gaLog = LogGaToCsv ? new GaCsvLogger(GaLogFolder) : null;
        var trees = new Godot.Collections.Array<TreeInstanceData>();

        try
        {
            for (int i = 0; i < placements.Count; i++)
            {
                Placement pl = placements[i];

                TreeParameters p = GetTemplate(pl.Biome).Duplicate() as TreeParameters;
                if (RandomizeTreeSeeds)
                    p.RandomSeed = rng.Next();

                // The evolver aligns it again (through Options.AlignToWind), but doing it here
                // keeps the yaw correct if I ever skip the evolver.
                AlignTreeToWind(p, pl.Wind);

                p = TreeEvolver.Evolve(pl.Wind, pl.Normal, p, MakeEvolveOptions(i, gaLog)) ?? p;

                // Stored unscaled, HeightScale gets applied when the meshes are generated
                trees.Add(new TreeInstanceData
                {
                    Position = pl.Position,
                    Normal = pl.Normal,
                    Wind = pl.Wind,
                    Biome = pl.Biome,
                    Parameters = p,
                    Genes = p.GetGenes()
                });
            }
        }
        finally
        {
            gaLog?.Dispose();
        }

        SaveEvolved(folder + "/EvolvedTrees.tres", trees);

        GD.Print($"Evolved {trees.Count} trees in {clock.ElapsedMilliseconds} ms. Press Generate Trees to build meshes.");
    }

    private TreeEvolver.Options MakeEvolveOptions(int treeId, GaCsvLogger log) => new()
    {
        LeanPerWindSpeed = LeanPerWindSpeed,
        PopulationSize = PopulationSize,
        Generations = Generations,
        EliteCount = EliteCount,
        TournamentSize = TournamentSize,
        MutationRate = MutationRate,
        MutationStrength = MutationStrength,
        Seed = unchecked(PlacementSeed * 7919 + treeId),
        HeightScale = HeightScale,
        AlignToWind = AlignToWind,
        Fitness = new TreeFitness.Settings
        {
            VolumeMode = VolumeMode,
            VolumeWeight = VolumeWeight,
            WindWeight = WindWeight,
            HeightWeight = HeightWeight,
            VolumeReference = VolumeReference,
            MomentReference = MomentReference,
            HeightReference = HeightReference
        },
        Logger = log,
        TreeId = treeId
    };

    private void SaveEvolved(string path, Godot.Collections.Array<TreeInstanceData> trees)
    {
        TreeCollection collection = EvolvedCollection;

        if (collection == null && ResourceLoader.Exists(path))
            collection = ResourceLoader.Load<TreeCollection>(path);

        bool isNew = collection == null;
        if (isNew)
            collection = new TreeCollection();

        collection.PlacementSeed = PlacementSeed;
        collection.Trees = trees;

        if (!isNew)
            collection.EmitChanged();

        // Keep the existing path if there is one (changing it in place keeps the references alive)
        string savePath = string.IsNullOrEmpty(collection.ResourcePath) ? path : collection.ResourcePath;

        Error err = ResourceSaver.Save(collection, savePath);
        if (err != Error.Ok)
        {
            GD.PushError($"Failed to save evolved trees to {savePath}: {err}");
            return;
        }

        if (collection.ResourcePath != savePath)
            collection.TakeOverPath(savePath);

        EvolvedCollection = collection;
    }

    // ------------------------------------------------------------------
    // Generate: build and save the meshes, then save the collection
    // ------------------------------------------------------------------

    private bool HasEvolvedTrees()
        => UseEvolvedTrees && EvolvedCollection != null && EvolvedCollection.Trees.Count > 0;

    public void GenerateTrees()
    {
        // Evolved trees carry their own positions so I don't need terrain, biome or density.
        Image density = null;
        if (!HasEvolvedTrees() && !ValidateReferences(out density))
            return;

        var clock = System.Diagnostics.Stopwatch.StartNew();

        TreeJob[] jobs = PrepareJobs(density);

        if (jobs.Length == 0)
        {
            GD.PushError("No valid tree locations found. Check the density texture and biome map.");
            return;
        }

        string folder = OutputFolder.TrimEnd('/');
        string meshFolder = folder + "/Meshes";
        DirAccess.MakeDirRecursiveAbsolute(meshFolder);
        DeleteOldMeshes(meshFolder);

        // ---- Phase 2 (worker threads): L-system to branches to voxel mesh data ----
        void Build(int i)
        {
            TreeJob job = jobs[i];
            try
            {
                job.Word = LSystemGenerator.Generate(job.Parameters);
                List<TreeGenerator.BranchSegment> branches = TreeGenerator.Interpret(job.Word);
                job.Data = SolidTreeMesher.BuildArrays(branches, job.Parameters);
            }
            catch (Exception e)
            {
                GD.PushError($"Tree {i} failed to generate: {e.Message}");
            }
        }

        if (ParallelGeneration && jobs.Length > 1)
        {
            // Each tree's mesher already uses Parallel.For inside, and each one holds a
            // voxel grid in memory, so I keep the number of trees running at once small.
            var options = new System.Threading.Tasks.ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, System.Environment.ProcessorCount / 2)
            };
            System.Threading.Tasks.Parallel.For(0, jobs.Length, options, Build);
        }
        else
        {
            for (int i = 0; i < jobs.Length; i++)
                Build(i);
        }

        long buildMs = clock.ElapsedMilliseconds;

        // ---- Phase 3 (main thread): create the meshes, save them, collect them ----
        var trees = new Godot.Collections.Array<TreeInstanceData>();

        for (int i = 0; i < jobs.Length; i++)
        {
            TreeJob job = jobs[i];

            if (job.Data == null)
            {
                GD.PushWarning($"Tree {i} produced an empty mesh, skipping.");
                continue;
            }

            ArrayMesh mesh = SolidTreeMesher.ToMesh(job.Data);

            string meshPath = $"{meshFolder}/tree_{i:000}.res";
            Error err = ResourceSaver.Save(mesh, meshPath);
            if (err != Error.Ok)
            {
                GD.PushError($"Failed to save {meshPath}: {err}");
                continue;
            }

            // This makes the saved file the mesh's identity so the collection stores a
            // reference to the .res instead of embedding the mesh.
            mesh.TakeOverPath(meshPath);

            trees.Add(new TreeInstanceData
            {
                Position = job.Placement.Position,
                Normal = job.Placement.Normal,
                Wind = job.Placement.Wind,
                Biome = job.Placement.Biome,
                Word = job.Word,
                Parameters = job.Parameters,
                Genes = job.Parameters.GetGenes(),
                TreeMesh = mesh
            });
        }

        SaveCollection(folder + "/TreeCollection.tres", trees);
        SpawnTrees();

        GD.Print($"Generated {trees.Count} trees: meshing {buildMs} ms, total {clock.ElapsedMilliseconds} ms.");
    }

    // The jobs come from the evolved file, or fresh from the templates (no GA)
    private TreeJob[] PrepareJobs(Image density)
    {
        var jobs = new List<TreeJob>();

        if (HasEvolvedTrees())
        {
            foreach (TreeInstanceData d in EvolvedCollection.Trees)
            {
                if (d?.Parameters == null)
                    continue;

                // Duplicate it, the changes below can't touch the evolved file
                TreeParameters p = d.Parameters.Duplicate() as TreeParameters;

                ApplyTreeOverrides(p);

                // Re-align from the stored wind so an old evolved file can't leave
                // a tree with the wrong yaw or lean
                AlignTreeToWind(p, d.Wind);

                if (OverrideResolution)
                {
                    p.VoxelSize = VoxelSize;
                    p.BlendRadius = BlendRadius;
                }

                // Applied last so it's always the final size multiplier
                p.TrunkLength *= HeightScale;

                jobs.Add(new TreeJob
                {
                    Placement = new Placement
                    {
                        Position = d.Position,
                        Normal = d.Normal,
                        Wind = d.Wind,
                        Biome = d.Biome
                    },
                    Parameters = p
                });
            }

            GD.Print($"Building meshes for {jobs.Count} evolved trees.");
            return jobs.ToArray();
        }

        if (UseEvolvedTrees)
            GD.Print("No evolved trees yet (press Evolve Trees). Placing fresh trees from the templates.");

        // New placement straight from the templates
        var rng = new Random(PlacementSeed);
        List<Placement> placements = PickPlacements(rng, density);

        foreach (Placement pl in placements)
        {
            TreeParameters p = GetTemplate(pl.Biome).Duplicate() as TreeParameters;
            if (RandomizeTreeSeeds)
                p.RandomSeed = rng.Next();

            ApplyTreeOverrides(p);
            AlignTreeToWind(p, pl.Wind);

            if (OverrideResolution)
            {
                p.VoxelSize = VoxelSize;
                p.BlendRadius = BlendRadius;
            }

            p.TrunkLength *= HeightScale;

            jobs.Add(new TreeJob { Placement = pl, Parameters = p });
        }

        return jobs.ToArray();
    }

    // Use the biome's template if there is one, otherwise the default Template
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

    // Accepts a TreeParameters, or an exported TreeInstanceData (it uses its Parameters)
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

        // Keep the existing path if there is one (changing it in place keeps the references alive)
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

        float minHeight = TerrainSettings.WaterLevel + TerrainSettings.BeachHeight; // anything above this isn't beach
        float minSpacingSq = MinSpacing * MinSpacing;

        for (int attempt = 0; attempt < MaxAttempts && result.Count < TreeCount; attempt++)
        {
            float u = (float)rng.NextDouble();
            float v = (float)rng.NextDouble();

            // 1. Use the noise texture as the distribution, accept a spot with probability equal to the density
            if (rng.NextDouble() >= SampleDensity(density, u, v))
                continue;

            float x = origin.X + u * size.X;
            float z = origin.Y + v * size.Y;

            // 2. Biome filter, no desert (and no open ocean)
            BiomeType biome = BiomeMap.SampleBiome(new Vector3(x, 0f, z));
            if (biome == BiomeType.Desert || biome == BiomeType.Ocean)
                continue;

            // 3. Beach filter, it has to be above the sand band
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

        // I don't give these an Owner on purpose, they get rebuilt from the collection,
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

            // Absolute transform so a rotated or scaled TreePlacer node can't add an offset.
            // Yaw is the wind aligned RotationAngle.
            float yaw = data.Parameters != null ? Mathf.DegToRad(data.Parameters.RotationAngle) : 0f;
            instance.GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), data.Position);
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