using Godot;
using System;

// Builds the island terrain (biomes, mountains, erosion, beach and ocean) and writes it into the Terrain3D node.
// It also saves the biome map so TreePlacer knows which biome is where.
[Tool]
public partial class TerrainGenerator : Node3D
{
    [Export] public int Width = 16;           // chunks per side (the ChunkMap width from my old project)
    [Export] public float SideLength = 8f;    // my old sideLengths
    [Export] public int Seed = 12345;
    [Export] public int RegionSize = 256;     // 64, 128, 256, 512, 1024 or 2048

    [ExportGroup("Detail")]
    [Export] public float DetailFrequency = 0.01f;
    [Export] public float PlainsRoughness = 8f;
    [Export] public float OtherRoughness = 12f;

    [ExportGroup("Biomes")]
    [Export] public float BorderWarp = 60f;       // how wiggly the biome borders are
    [Export] public float ColorBlendWidth = 40f;  // distance the biome colors blend over (heights use BlendWidth)
    [Export] public float BlendWidth = 200f;      // distance neighbouring biomes blend over
    [Export] public float BorderFloor = 0.25f;    // lowest height multiplier at biome borders (0 makes the borders flat)
    [Export] public float SwampFloor = -20f;      // lowest the swamp gets (the water plane is at -15)

    [ExportGroup("Island")]
    [Export] public float IslandRadius = 0.85f;       // fraction of half the map size
    [Export] public float CoastWarp = 0.25f;          // how irregular the coastline is (as a fraction of the radius)
    [Export] public float CoastFalloffStart = 0.55f;  // fraction of the radius where the land starts sloping down to the sea
    [Export] public float OceanFloor = -40f;
    [Export] public float WaterLevel = -15f;
    [Export] public float BeachHeight = 5f;           // height above the water that gets colored as beach
    [Export] public bool CreateWater = true;

    [ExportGroup("Sea")]
    [Export] public float WaterExtent = 20000f;      // size of the water and far sea floor planes (so the ocean looks infinite)
    [Export] public Color SeaEdgeColor = new Color(0.10f, 0.28f, 0.52f); // flat color at the terrain edge and past it
    [Export] public float SeaDarkening = 0.35f;      // how bright the sea floor is far from the island (1 means no darkening)
    [Export] public float SeaBlueStart = 0.7f;       // 0..1 along the fade, where the sea floor starts turning blue

    [ExportGroup("Save Mesh")]
    [Export] public string MeshSavePath = "res://island_mesh.res"; // .res or .tres
    [Export] public int MeshLod = 1;                 // 0 is full detail (huge), 1 is half resolution, 2 is quarter and so on

    [ExportGroup("Save Biome Map")]
    [Export] public string BiomeMapSavePath = "res://Resources/BiomeMapData.tres";
    [Export] public int BiomeMapResolution = 256;    // grid cells on each side of the saved map
    [Export] public bool AutoSaveBiomeMap = true;    // saves right after Generate (editor only)

    [ExportGroup("Mountains")]
    [Export] public float MountainFalloff = 1.5f;      // how fast mountains shrink toward the biome edge (higher means they're only tall near the center)
    [Export] public float MountainDetail = 4f;         // small scale noise on the mountains
    [Export] public float MountainRidgeHeight = 40f;   // height of the Voronoi ridges
    [Export] public float MountainCellSize = 220f;     // size of the biggest ridge cells
    [Export] public int MountainOctaves = 2;           // each octave halves cell size and height
    [Export] public float MountainSharpness = 1.5f;    // higher gives thinner, sharper ridges

    [ExportGroup("Erosion")]
    [Export] public int ErosionIterations = 25;   // 0 turns erosion off
    [Export] public float Talus = 2f;             // biggest height difference between cells before material slides
    [Export] public int HeightSmoothing = 2;      // blur radius on the heights after erosion (0 is off)
    [Export] public float ErosionRate = 0.5f;     // 0..1, how much of the excess moves each iteration

    [ExportGroup("Colors")]
    [Export] public bool ShowBiomeColors = true;
    [Export] public float ColorVariation = 0.1f;  // brightness variation that comes from the detail noise
    [Export] public Color DesertColor = new Color(0.99f, 0.93f, 0.73f);
    [Export] public Color PlainsColor = new Color(0.28f, 0.40f, 0.27f);
    [Export] public Color MountainColor = new Color(0.28f, 0.28f, 0.28f);
    [Export] public Color SwampColor = new Color(0.25f, 0.30f, 0.12f);
    [Export] public Color SandColor = new Color(0.95f, 0.93f, 0.55f); // swamp lake beds
    [Export] public float SandBlendRange = 6f;    // height range the sand fades into swamp over
    [Export] public int ColorBlurRadius = 2;      // smooths out jagged color edges (0 is off)

    // The biomes the generator uses (the four that get placed on the map)
    enum Biome { Desert, Plains, Mountain, Swamp }

    const int HeightPointsNear = 10;   // my old `voronoi`
    const int HeightPointsAll = 40;    // my old `voronoi2`
    const int BlendCount = 3;          // how many nearby biomes are blended

    Node3D _terrain;

    // Biome info for each pixel, captured during GenerateMaps (SaveBiomeMap uses it)
    byte[] _biomeIds;       // imgSize * imgSize, values are BiomeType
    byte[] _biomeWeights;   // imgSize * imgSize * 4 (Desert, Plains, Mountain, Swamp)
    int _biomeImgSize;

    // Buttons that show up in the Inspector (Godot 4.4+)
    [ExportToolButton("Generate Terrain")]
    public Callable GenerateButton => Callable.From(Generate);

    [ExportToolButton("Random Seed")]
    public Callable RandomSeedButton => Callable.From(RandomizeSeed);

    [ExportToolButton("Clear Terrain")]
    public Callable ClearButton => Callable.From(ClearTerrain);

    [ExportToolButton("Save Mesh")]
    public Callable SaveMeshButton => Callable.From(SaveMesh);

    [ExportToolButton("Save Biome Map")]
    public Callable SaveBiomeMapButton => Callable.From(SaveBiomeMap);

    // ---------------------------------------------------------
    // LIFECYCLE
    // ---------------------------------------------------------

    public override void _Ready()
    {
        // In the editor it only generates when I press the button
        if (Engine.IsEditorHint()) return;

        Generate();

        // Put the player above the middle of the map
        var player = GetNodeOrNull<Node3D>("Player");
        if (player != null)
        {
            float ground = Mathf.Max(GetHeightAt(0f, 0f), WaterLevel);
            player.Position = new Vector3(0f, ground + 20f, 0f);
        }
    }

    public void RandomizeSeed()
    {
        Seed = (int)GD.Randi();
        Generate();
    }

    public void Generate()
    {
        ClearTerrain();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _terrain = CreateTerrain();
        GD.Print($"Terrain generated in {sw.ElapsedMilliseconds} ms");

        // I only write to res:// from the editor
        if (AutoSaveBiomeMap && Engine.IsEditorHint())
            SaveBiomeMap();
    }

    public void ClearTerrain()
    {
        // Get rid of any existing terrain (including one left over from an earlier run)
        foreach (Node child in GetChildren())
        {
            if (child.Name == "Terrain3D" || child.Name == "Water" || child.Name == "SeaFloor")
            {
                RemoveChild(child);
                child.Free();
            }
        }
        _terrain = null;
    }

    // ---------------------------------------------------------
    // SAVING
    // ---------------------------------------------------------

    public void SaveMesh()
    {
        if (_terrain == null)
        {
            GD.PushWarning("Generate the terrain first, then save the mesh.");
            return;
        }

        // Terrain3D bakes its heightmap into a regular mesh at the LOD I give it
        var mesh = _terrain.Call("bake_mesh", MeshLod).As<Mesh>();
        if (mesh == null)
        {
            GD.PushError("bake_mesh did not return a mesh (check your Terrain3D version).");
            return;
        }

        Error err = ResourceSaver.Save(mesh, MeshSavePath);
        if (err == Error.Ok) GD.Print($"Saved mesh to {MeshSavePath}");
        else GD.PushError($"Failed to save mesh: {err}");
    }

    public void SaveBiomeMap()
    {
        if (_biomeIds == null || _biomeImgSize < 2)
        {
            GD.PushWarning("Generate the terrain first, then save the biome map.");
            return;
        }

        int res = Mathf.Max(BiomeMapResolution, 2);
        int imgSize = _biomeImgSize;

        // This is the same area the terrain image was imported over (pixel i sits at world imgOrigin + i)
        Vector2 origin = new Vector2(-imgSize / 2f, -imgSize / 2f);
        Vector2 size = new Vector2(imgSize - 1, imgSize - 1);

        var biomes = new byte[res * res];
        var weights = new byte[res * res * 4];

        for (int z = 0; z < res; z++)
        {
            int pz = Mathf.Clamp(Mathf.RoundToInt(z * (imgSize - 1f) / (res - 1f)), 0, imgSize - 1);

            for (int x = 0; x < res; x++)
            {
                int px = Mathf.Clamp(Mathf.RoundToInt(x * (imgSize - 1f) / (res - 1f)), 0, imgSize - 1);

                int src = pz * imgSize + px;
                int dst = z * res + x;

                biomes[dst] = _biomeIds[src];
                for (int c = 0; c < 4; c++)
                    weights[dst * 4 + c] = _biomeWeights[src * 4 + c];
            }
        }

        BiomeMapData data = null;
        if (ResourceLoader.Exists(BiomeMapSavePath))
            data = ResourceLoader.Load<BiomeMapData>(BiomeMapSavePath);

        bool isNew = data == null;
        if (isNew)
            data = new BiomeMapData();

        data.Resolution = res;
        data.MapOrigin = origin;
        data.MapSize = size;
        data.Biomes = biomes;
        data.Weights = weights;

        if (!isNew)
            data.EmitChanged();

        Error err = ResourceSaver.Save(data, BiomeMapSavePath);
        if (err == Error.Ok)
            GD.Print($"Biome map saved. Seed: {Seed}, Resolution: {res}, Path: {BiomeMapSavePath}");
        else
            GD.PushError($"Failed to save biome map to {BiomeMapSavePath}: {err}");
    }

    // ---------------------------------------------------------
    // TERRAIN CREATION
    // ---------------------------------------------------------

    Node3D CreateTerrain()
    {
        var terrain = GetNode<Node3D>("Terrain3D_store");
        terrain.Set("region_size", RegionSize);

        float mapSize = Width * 7f * SideLength;
        // The image covers the island plus an ocean margin, in an even number of whole regions
        // so centering it on the origin lines up with the region grid
        int imgSize = 2 * RegionSize * Mathf.CeilToInt(mapSize * 1.1f / (2f * RegionSize));

        GenerateMaps(imgSize, mapSize, out Image heightImg, out Image colorImg);

        // [height, control, color]
        var images = new Godot.Collections.Array<Image> { heightImg, null, colorImg };
        var data = terrain.Get("data").AsGodotObject();
        // (images, global_position, height_offset, height_scale)
        data.Call("import_images", images, new Vector3(-imgSize / 2f, 0f, -imgSize / 2f), 0.0f, 1.0f);

        // With no texture assets I just show the color map directly
        if (ShowBiomeColors)
        {
            terrain.Get("material").AsGodotObject().Set("show_colormap", true);
        }

        // No flat background past the terrain edge, the ocean planes below take over
        terrain.Get("material").AsGodotObject().Set("world_background", 0); // Terrain3DMaterial.NONE

        if (CreateWater)
        {
            var water = new MeshInstance3D
            {
                Name = "Water",
                Mesh = new PlaneMesh { Size = new Vector2(WaterExtent, WaterExtent) },
                Position = new Vector3(0f, WaterLevel, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.24f, 0.49f, 0.85f, 0.85f),
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    Roughness = 0.15f
                }
            };
            AddChild(water, true);

            // Flat, unshaded floor in the edge color, just under the terrain's sea bed,
            // so the sea past the terrain edge is one flat blue
            var seaFloor = new MeshInstance3D
            {
                Name = "SeaFloor",
                Mesh = new PlaneMesh { Size = new Vector2(WaterExtent, WaterExtent) },
                Position = new Vector3(0f, OceanFloor - 0.5f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = SeaEdgeColor,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
                }
            };
            AddChild(seaFloor, true);
        }

        return terrain;
    }

    // ---------------------------------------------------------
    // BIOME HELPERS
    // ---------------------------------------------------------

    // How much height one biome type adds, before the border multiplier
    float BiomeHeight(Biome b, float near10, float near40, float ridges)
    {
        switch (b)
        {
            case Biome.Mountain: return near10 / 3f + ridges;
            case Biome.Desert:   return near40 / 16f;
            case Biome.Swamp:    return Mathf.Max(-0.5f * near40 + 10f, SwampFloor);
            default:             return 0f; // plains
        }
    }

    float BiomeRoughness(Biome b, float m)
    {
        switch (b)
        {
            case Biome.Plains:   return PlainsRoughness;
            case Biome.Mountain: return MountainDetail * (0.3f + m);
            default:             return OtherRoughness * (0.3f + m);
        }
    }

    Color BiomeColor(Biome b, float heightHere)
    {
        switch (b)
        {
            case Biome.Desert:   return DesertColor;
            case Biome.Mountain: return MountainColor;
            case Biome.Swamp:
                // Smooth fade from sand (at -10 and below) into swamp green
                float t = Mathf.SmoothStep(-10f, -10f + SandBlendRange, heightHere);
                return SandColor.Lerp(SwampColor, t);
            default:             return PlainsColor;
        }
    }

    // ---------------------------------------------------------
    // NOISE HELPERS
    // ---------------------------------------------------------

    // Hashes a grid cell into a float in [0,1)
    static float Hash01(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 1442695041u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFFu) / 16777216f;
        }
    }

    // Worley noise, gives the distances to the nearest and second nearest jittered cell points (in cell units)
    static void Worley(Vector2 p, float cell, int seed, out float f1, out float f2)
    {
        float gx = p.X / cell, gy = p.Y / cell;
        int ix = Mathf.FloorToInt(gx), iy = Mathf.FloorToInt(gy);
        float d1 = float.MaxValue, d2 = float.MaxValue;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = ix + dx, cy = iy + dy;
                float fx = cx + Hash01(cx, cy, seed) - gx;
                float fy = cy + Hash01(cx, cy, seed + 7919) - gy;
                float d = fx * fx + fy * fy;
                if (d < d1) { d2 = d1; d1 = d; }
                else if (d < d2) { d2 = d; }
            }
        }
        f1 = Mathf.Sqrt(d1);
        f2 = Mathf.Sqrt(d2);
    }

    // Ridged Voronoi, tall along the cell borders and low in the cell centers, added up over the octaves
    float MountainRidges(Vector2 p)
    {
        float sum = 0f, amp = 1f, cell = MountainCellSize;
        for (int o = 0; o < MountainOctaves; o++)
        {
            Worley(p, cell, Seed + o * 101, out float f1, out float f2);
            // f2 - f1 is 0 on the borders and grows toward the cell centers
            float r = 1f - Mathf.SmoothStep(0f, 0.6f, f2 - f1);
            r = Mathf.Pow(r, MountainSharpness);
            sum += amp * r;
            amp *= 0.5f;
            cell *= 0.5f;
        }
        return sum * MountainRidgeHeight;
    }

    // ---------------------------------------------------------
    // MAP GENERATION
    // ---------------------------------------------------------

    void GenerateMaps(int imgSize, float mapSize, out Image heightImg, out Image colorImg)
    {
        var rng = new Random(Seed);
        // The feature points go in the central mapSize area of the (larger) image
        float margin = (imgSize - mapSize) / 2f;

        // --- Biome Voronoi points (my old PopulateBiomes) ---
        int biomeCount = Math.Max(BlendCount, Width / 2);
        var biomePts = new Vector2[biomeCount];
        var biomeTypes = new Biome[biomeCount];
        for (int i = 0; i < biomeCount; i++)
        {
            biomePts[i] = new Vector2(margin + (float)rng.NextDouble() * mapSize,
                                      margin + (float)rng.NextDouble() * mapSize);
            biomeTypes[i] = (Biome)rng.Next(4);
        }

        // --- Height Voronoi points (my old PopulateHeights) ---
        var heightPts = new Vector2[HeightPointsAll];
        for (int i = 0; i < HeightPointsAll; i++)
        {
            heightPts[i] = new Vector2(margin + (float)rng.NextDouble() * mapSize,
                                       margin + (float)rng.NextDouble() * mapSize);
        }

        // Fractal detail noise
        var detail = new FastNoiseLite
        {
            Seed = Seed + 1,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth,
            Frequency = DetailFrequency,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm,
            FractalOctaves = 5
        };

        // Low frequency noise I use to warp the biome borders
        var warp = new FastNoiseLite { Seed = Seed + 2, Frequency = 0.004f };

        // Noise that makes the coastline irregular
        var coast = new FastNoiseLite
        {
            Seed = Seed + 3,
            Frequency = 0.008f,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm,
            FractalOctaves = 3
        };
        var center = new Vector2(imgSize / 2f, imgSize / 2f);
        float islandR = mapSize * 0.5f * IslandRadius;

        var heights = new float[imgSize * imgSize];
        var colorBytes = new byte[imgSize * imgSize * 4]; // RGBA8
        var nd = new float[BlendCount]; // distances to the nearest biome points
        var ni = new int[BlendCount];   // indices of the nearest biome points
        var w = new float[BlendCount];  // height blend weights
        var wc = new float[BlendCount]; // color blend weights

        // Biome map capture
        var bw = new float[4];          // weight of each biome type for the current pixel
        _biomeImgSize = imgSize;
        _biomeIds = new byte[imgSize * imgSize];
        _biomeWeights = new byte[imgSize * imgSize * 4];

        for (int z = 0; z < imgSize; z++)
        {
            for (int x = 0; x < imgSize; x++)
            {
                // Warped sample position
                var p = new Vector2(
                    x + warp.GetNoise2D(x, z) * BorderWarp,
                    z + warp.GetNoise2D(x + 1000, z + 1000) * BorderWarp);

                // The three nearest biome points, kept sorted
                for (int k = 0; k < BlendCount; k++) { nd[k] = float.MaxValue; ni[k] = 0; }
                for (int i = 0; i < biomeCount; i++)
                {
                    float d = p.DistanceSquaredTo(biomePts[i]);
                    if (d < nd[0])
                    {
                        nd[2] = nd[1]; ni[2] = ni[1];
                        nd[1] = nd[0]; ni[1] = ni[0];
                        nd[0] = d; ni[0] = i;
                    }
                    else if (d < nd[1])
                    {
                        nd[2] = nd[1]; ni[2] = ni[1];
                        nd[1] = d; ni[1] = i;
                    }
                    else if (d < nd[2])
                    {
                        nd[2] = d; ni[2] = i;
                    }
                }
                for (int k = 0; k < BlendCount; k++) nd[k] = Mathf.Sqrt(nd[k]);

                // 0 on the biome borders and about 1 near a biome center, then softened
                float rawMult = nd[1] > 0f ? (nd[1] - nd[0]) / nd[1] : 1f;
                float multiplier = Mathf.Lerp(BorderFloor, 1f, Mathf.SmoothStep(0f, 0.6f, rawMult));

                // Mountains use the unsoftened value like my C++ version, 0 at the biome edge and about 1 at the center
                float mountainFactor = Mathf.Pow(rawMult, MountainFalloff);

                // Nearest height points (the first 10, and all 40)
                float near10 = float.MaxValue, near40 = float.MaxValue;
                for (int i = 0; i < HeightPointsAll; i++)
                {
                    float d = p.DistanceSquaredTo(heightPts[i]);
                    if (i < HeightPointsNear && d < near10) near10 = d;
                    if (d < near40) near40 = d;
                }
                near10 = Mathf.Sqrt(near10);
                near40 = Mathf.Sqrt(near40);

                // Blend the nearby biomes. The nearest one has weight 1 and the others fade out
                // as they get farther than the nearest one by BlendWidth
                float wSum = 0f, wcSum = 0f;
                for (int k = 0; k < BlendCount; k++)
                {
                    float lin = Mathf.Max(0f, 1f - (nd[k] - nd[0]) / BlendWidth);
                    w[k] = lin * lin * (3f - 2f * lin);

                    float linC = Mathf.Max(0f, 1f - (nd[k] - nd[0]) / ColorBlendWidth);
                    wc[k] = linC * linC * (3f - 2f * linC);
                    wcSum += wc[k];
                    wSum += w[k];
                }

                // Only compute the ridges (more expensive) if a mountain is part of the blend
                float ridges = 0f;
                for (int k = 0; k < BlendCount; k++)
                {
                    if (w[k] > 0f && biomeTypes[ni[k]] == Biome.Mountain)
                    {
                        ridges = MountainRidges(p);
                        break;
                    }
                }

                Array.Clear(bw, 0, 4);

                float h = 0f, roughness = 0f;
                float cr = 0f, cg = 0f, cb = 0f;
                for (int k = 0; k < BlendCount; k++)
                {
                    float wn = w[k] / wSum;
                    Biome b = biomeTypes[ni[k]];
                    bw[(int)b] += wn;

                    float hk = BiomeHeight(b, near10, near40, ridges)
                               * (b == Biome.Mountain ? mountainFactor : multiplier);
                    h += wn * hk;
                    roughness += wn * BiomeRoughness(b, multiplier);

                    Color c = BiomeColor(b, hk);
                    float wcn = wc[k] / wcSum;
                    cr += wcn * c.R;
                    cg += wcn * c.G;
                    cb += wcn * c.B;
                }

                float dn = detail.GetNoise2D(x, z);
                h += dn * roughness;

                // Island mask, land in the middle that slopes down to the ocean floor
                float dist = new Vector2(x, z).DistanceTo(center);
                dist += coast.GetNoise2D(x, z) * islandR * CoastWarp;
                float mask = 1f - Mathf.SmoothStep(CoastFalloffStart, 1f, dist / islandR);
                h = Mathf.Lerp(OceanFloor, h, mask);

                int pixel = z * imgSize + x;
                heights[pixel] = h;

                // Record the biome info. Open sea (low and outside the island) counts as Ocean.
                int bestBiome = 0;
                for (int i = 1; i < 4; i++)
                    if (bw[i] > bw[bestBiome]) bestBiome = i;

                bool isOcean = mask < 0.5f && h < WaterLevel;
                _biomeIds[pixel] = (byte)(isOcean ? (int)BiomeType.Ocean : bestBiome);

                for (int i = 0; i < 4; i++)
                {
                    _biomeWeights[pixel * 4 + i] = isOcean
                        ? (byte)0
                        : (byte)Mathf.Clamp(Mathf.RoundToInt(bw[i] * 255f), 0, 255);
                }

                // Beach, fade to sand near and below the waterline
                float beach = 1f - Mathf.SmoothStep(WaterLevel, WaterLevel + BeachHeight, h);
                cr = Mathf.Lerp(cr, SandColor.R, beach);
                cg = Mathf.Lerp(cg, SandColor.G, beach);
                cb = Mathf.Lerp(cb, SandColor.B, beach);

                // A little brightness variation so flat areas aren't one solid color
                float shade = 1f + dn * ColorVariation;
                float fr = cr * shade, fg = cg * shade, fb = cb * shade;

                // Sea floor, darken it with distance from the island then fade to a flat blue at the terrain edge
                float rdist = new Vector2(x, z).DistanceTo(center);
                float u = Mathf.Clamp((rdist - islandR) / (imgSize * 0.5f - islandR), 0f, 1f);
                float under = 1f - Mathf.SmoothStep(WaterLevel - 4f, WaterLevel + 2f, h); // 1 underwater, 0 on land
                float darken = Mathf.Lerp(1f, SeaDarkening, Mathf.SmoothStep(0f, 1f, u));
                float blueT = Mathf.SmoothStep(SeaBlueStart, 1f, u);
                fr = Mathf.Lerp(fr, Mathf.Lerp(fr * darken, SeaEdgeColor.R, blueT), under);
                fg = Mathf.Lerp(fg, Mathf.Lerp(fg * darken, SeaEdgeColor.G, blueT), under);
                fb = Mathf.Lerp(fb, Mathf.Lerp(fb * darken, SeaEdgeColor.B, blueT), under);

                colorBytes[pixel * 4 + 0] = (byte)Mathf.Clamp(fr * 255f, 0f, 255f);
                colorBytes[pixel * 4 + 1] = (byte)Mathf.Clamp(fg * 255f, 0f, 255f);
                colorBytes[pixel * 4 + 2] = (byte)Mathf.Clamp(fb * 255f, 0f, 255f);
                colorBytes[pixel * 4 + 3] = 255;
            }
        }

        Erode(heights, imgSize);
        SmoothHeights(heights, imgSize, HeightSmoothing);

        // Pack the floats into a single channel 32 bit float image
        var bytes = new byte[heights.Length * sizeof(float)];
        Buffer.BlockCopy(heights, 0, bytes, 0, bytes.Length);
        heightImg = Image.CreateFromData(imgSize, imgSize, false, Image.Format.Rf, bytes);

        // Smooth out the hard color edges, then build the color map (same size as the height image)
        BlurColors(colorBytes, imgSize, ColorBlurRadius);
        colorImg = Image.CreateFromData(imgSize, imgSize, false, Image.Format.Rgba8, colorBytes);
    }

    // ---------------------------------------------------------
    // POST PROCESSING
    // ---------------------------------------------------------

    // Box blur on the RGBA8 color buffer (alpha is left alone), horizontal then vertical
    static void BlurColors(byte[] c, int size, int radius)
    {
        if (radius <= 0) return;
        var tmp = new byte[c.Length];
        int taps = radius * 2 + 1;

        for (int pass = 0; pass < 2; pass++)
        {
            byte[] src = pass == 0 ? c : tmp;
            byte[] dst = pass == 0 ? tmp : c;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int o = (y * size + x) * 4;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int sum = 0;
                        for (int t = -radius; t <= radius; t++)
                        {
                            int sx = pass == 0 ? Math.Clamp(x + t, 0, size - 1) : x;
                            int sy = pass == 0 ? y : Math.Clamp(y + t, 0, size - 1);
                            sum += src[(sy * size + sx) * 4 + ch];
                        }
                        dst[o + ch] = (byte)(sum / taps);
                    }
                    dst[o + 3] = 255;
                }
            }
        }
    }

    // Separable box blur on the heights, it removes sharp steps and one pixel notches
    static void SmoothHeights(float[] h, int size, int radius)
    {
        if (radius <= 0) return;
        var tmp = new float[h.Length];
        float inv = 1f / (radius * 2 + 1);

        for (int pass = 0; pass < 2; pass++)
        {
            float[] src = pass == 0 ? h : tmp;
            float[] dst = pass == 0 ? tmp : h;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float sum = 0f;
                    for (int t = -radius; t <= radius; t++)
                    {
                        int sx = pass == 0 ? Math.Clamp(x + t, 0, size - 1) : x;
                        int sy = pass == 0 ? y : Math.Clamp(y + t, 0, size - 1);
                        sum += src[sy * size + sx];
                    }
                    dst[y * size + x] = sum * inv;
                }
            }
        }
    }

    // Thermal erosion, cells steeper than Talus shed material onto their lower neighbours
    void Erode(float[] h, int size)
    {
        if (ErosionIterations <= 0) return;

        var delta = new float[h.Length];
        int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
        int[] dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
        float[] dist = { 1f, 1f, 1f, 1f, 1.414f, 1.414f, 1.414f, 1.414f };

        for (int iter = 0; iter < ErosionIterations; iter++)
        {
            Array.Clear(delta, 0, delta.Length);

            for (int z = 1; z < size - 1; z++)
            {
                for (int x = 1; x < size - 1; x++)
                {
                    int idx = z * size + x;
                    float hc = h[idx];

                    float total = 0f, maxDiff = 0f;
                    for (int n = 0; n < 8; n++)
                    {
                        float diff = hc - h[(z + dz[n]) * size + (x + dx[n])];
                        // The slope threshold scales with how far away the neighbour is
                        float excess = diff - Talus * dist[n];
                        if (excess > 0f)
                        {
                            total += excess;
                            if (excess > maxDiff) maxDiff = excess;
                        }
                    }
                    if (total <= 0f) continue;

                    // Move a fraction of the largest excess, split up by how steep each neighbour is
                    float moving = ErosionRate * maxDiff * 0.2f;
                    for (int n = 0; n < 8; n++)
                    {
                        int nIdx = (z + dz[n]) * size + (x + dx[n]);
                        float excess = hc - h[nIdx] - Talus * dist[n];
                        if (excess > 0f)
                        {
                            float amount = moving * excess / total;
                            delta[idx] -= amount;
                            delta[nIdx] += amount;
                        }
                    }
                }
            }

            for (int i = 0; i < h.Length; i++) h[i] += delta[i];
        }
    }

    // ---------------------------------------------------------
    // QUERIES
    // ---------------------------------------------------------

    // This replaces ChunkMap::getHeight from my old project
    public float GetHeightAt(float x, float z)
    {
        var data = _terrain.Get("data").AsGodotObject();
        return data.Call("get_height", new Vector3(x, 0, z)).AsSingle();
    }
}