
using Godot;
using System;

// Makes an approximate wind field over the terrain from layered noise, then adjusts it for slope, ridges,
// valleys, the coast and wind shadows. It isn't a real flow solve, it just gives each tree its own wind speed and direction.
// The result gets saved into a WindFieldData resource.
[Tool]
public partial class WindFieldSolver : Node3D
{
    [ExportGroup("References")]
    [Export] public Node3D TerrainNode { get; set; }

    [ExportGroup("Output")]
    [Export] public string OutputPath = "res://Resources/WindFieldData.tres";

    [ExportToolButton("Generate Wind Field")]
    public Callable GenerateWindButton => Callable.From(GenerateAndSave);

    [ExportGroup("Grid")]
    [Export] public int Resolution = 128;
    [Export] public Vector2 MapOrigin = new Vector2(-500, -500);
    [Export] public Vector2 MapSize = new Vector2(1000, 1000);

    [ExportGroup("Wind")]
    [Export] public Vector2 WindDirection = new Vector2(1, 0);
    [Export] public float WindSpeed = 10.0f;
    [Export] public float HighElevationWindSpeed = 40.0f;

    [ExportGroup("Coastal Inflow")]
    [Export] public float CoastalInflowStrength = 0.7f;
    [Export] public float CoastalInflowDistance = 250.0f;

    [ExportGroup("Elevation")]
    [Export] public float SeaLevel = 0.0f;
    [Export] public float ElevationForMaximumWind = 500.0f;

    [ExportGroup("Noise")]
    [Export] public int RandomSeed = 12345;

    [Export] public float LargeScaleFrequency = 0.0035f;
    [Export] public float TurbulenceFrequency = 0.02f;
    [Export] public float SwirlFrequency = 0.007f;

    [Export] public float DirectionVariation = 0.95f;
    [Export] public float SpeedVariation = 0.6f;

    [Export] public float DirectionDetailInfluence = 0.35f;
    [Export] public float SpeedDetailInfluence = 0.35f;
    [Export] public float SwirlDetailInfluence = 0.45f;

    [Export] public float TurbulenceStrength = 4.0f;
    [Export] public float SwirlStrength = 10.0f;

    [ExportGroup("Terrain Influence")]
    [Export] public float TerrainDeflection = 2.5f;
    [Export] public float RidgeAcceleration = 1.8f;
    [Export] public float ValleyChanneling = 3.5f;
    [Export] public float VerticalWindScale = 0.6f;

    [ExportGroup("Wind Shadows")]
    [Export] public bool EnableWindShadows = true;
    [Export] public float WakeLength = 150.0f;
    [Export] public float WakeHeightScale = 40.0f;
    [Export] public float WindShadowStrength = 0.6f;
    [Export] public int WakeSamples = 8;


    [ExportGroup("Calm Regions")]
    [Export] public float CalmRegionFrequency = 0.003f;
    [Export] public float CalmRegionThreshold = -0.05f;
    [Export] public float CalmRegionTransition = 0.25f;
    private float[,] heightGrid;
    private float[,] slopeX;
    private float[,] slopeZ;

    private FastNoiseLite largeNoise;
    private FastNoiseLite directionDetailNoise;
    private FastNoiseLite calmNoise;
    private FastNoiseLite turbulenceX;
    private FastNoiseLite turbulenceZ;

    private FastNoiseLite swirlNoise;
    private FastNoiseLite swirlDetailNoise;

    private FastNoiseLite speedNoise;
    private FastNoiseLite speedDetailNoise;

    private GodotObject terrainData;

    private float dx;
    private float dz;

    private Vector2 windDirection;

    private bool generated;

    // ---------------------------------------------------------
    // GENERATION
    // ---------------------------------------------------------

    public void GenerateAndSave()
    {
        GenerateWind();

        if (!generated)
            return;

        WindFieldData generatedData = CreateWindResource();

        WindFieldData outputData =
            ResourceLoader.Load<WindFieldData>(OutputPath);

        if (outputData == null)
        {
            outputData = generatedData;
        }
        else
        {
            outputData.Resolution = generatedData.Resolution;
            outputData.MapOrigin = generatedData.MapOrigin;
            outputData.MapSize = generatedData.MapSize;

            outputData.WindX = generatedData.WindX;
            outputData.WindY = generatedData.WindY;
            outputData.WindZ = generatedData.WindZ;

            outputData.Heights = generatedData.Heights;

            outputData.EmitChanged();
        }

        Error error = ResourceSaver.Save(outputData, OutputPath);

        if (error != Error.Ok)
        {
            GD.PushError(
                $"Failed to save wind field to {OutputPath}: {error}"
            );
            return;
        }

        GD.Print(
            $"Wind field saved. Seed: {RandomSeed}, " +
            $"Resolution: {Resolution}, Path: {OutputPath}"
        );
    }

    public void GenerateWind()
    {
        generated = false;

        if (Resolution < 2)
        {
            GD.PushError("Resolution must be at least 2.");
            return;
        }

        if (MapSize.X <= 0 || MapSize.Y <= 0)
        {
            GD.PushError("MapSize must be positive.");
            return;
        }

        if (WindDirection.LengthSquared() < 0.0001f)
        {
            GD.PushError("WindDirection cannot be zero.");
            return;
        }

        if (CoastalInflowDistance <= 0.0f)
        {
            GD.PushError("CoastalInflowDistance must be positive.");
            return;
        }

        if (!InitializeTerrain())
            return;

        dx = MapSize.X / (Resolution - 1);
        dz = MapSize.Y / (Resolution - 1);

        windDirection = WindDirection.Normalized();

        InitializeNoise();
        SampleTerrain();
        CalculateTerrainGradients();

        generated = true;

        GD.Print($"Procedural wind field generated using seed {RandomSeed}.");
    }

    private bool InitializeTerrain()
    {
        if (TerrainNode == null)
        {
            GD.PushError("TerrainNode has not been assigned.");
            return false;
        }

        terrainData = TerrainNode.Get("data").AsGodotObject();

        if (terrainData == null)
        {
            GD.PushError("Could not access Terrain3D data.");
            return false;
        }

        return true;
    }

    // ---------------------------------------------------------
    // NOISE INITIALIZATION
    // ---------------------------------------------------------

    private void InitializeNoise()
    {
        largeNoise = new FastNoiseLite
        {
            Seed = RandomSeed,
            Frequency = LargeScaleFrequency
        };

        directionDetailNoise = new FastNoiseLite
        {
            Seed = RandomSeed + 101,
            Frequency = LargeScaleFrequency * 3.0f
        };

        turbulenceX = new FastNoiseLite
        {
            Seed = RandomSeed + 202,
            Frequency = TurbulenceFrequency
        };

        turbulenceZ = new FastNoiseLite
        {
            Seed = RandomSeed + 303,
            Frequency = TurbulenceFrequency
        };

        swirlNoise = new FastNoiseLite
        {
            Seed = RandomSeed + 404,
            Frequency = SwirlFrequency
        };

        swirlDetailNoise = new FastNoiseLite
        {
            Seed = RandomSeed + 505,
            Frequency = SwirlFrequency * 2.5f
        };

        speedNoise = new FastNoiseLite
        {
            Seed = RandomSeed + 606,
            Frequency = LargeScaleFrequency * 1.5f
        };

        speedDetailNoise = new FastNoiseLite
        {
            Seed = RandomSeed + 707,
            Frequency = LargeScaleFrequency * 4.0f
        };

        calmNoise = new FastNoiseLite
        {
            Seed = RandomSeed + 808,
            Frequency = CalmRegionFrequency
        };

        GD.Print($"Initialized noise generators with seed {RandomSeed}.");
    }

    // ---------------------------------------------------------
    // TERRAIN SAMPLING
    // ---------------------------------------------------------

    private void SampleTerrain()
    {
        heightGrid = new float[Resolution, Resolution];

        for (int x = 0; x < Resolution; x++)
        {
            for (int z = 0; z < Resolution; z++)
            {
                float worldX = MapOrigin.X + x * dx;
                float worldZ = MapOrigin.Y + z * dz;

                heightGrid[x, z] = terrainData.Call(
                    "get_height",
                    new Vector3(worldX, 0, worldZ)
                ).AsSingle();
            }
        }
    }

    private void CalculateTerrainGradients()
    {
        slopeX = new float[Resolution, Resolution];
        slopeZ = new float[Resolution, Resolution];

        for (int x = 0; x < Resolution; x++)
        {
            for (int z = 0; z < Resolution; z++)
            {
                int xm = Mathf.Max(x - 1, 0);
                int xp = Mathf.Min(x + 1, Resolution - 1);

                int zm = Mathf.Max(z - 1, 0);
                int zp = Mathf.Min(z + 1, Resolution - 1);

                slopeX[x, z] =
                    (heightGrid[xp, z] - heightGrid[xm, z]) /
                    ((xp - xm) * dx);

                slopeZ[x, z] =
                    (heightGrid[x, zp] - heightGrid[x, zm]) /
                    ((zp - zm) * dz);
            }
        }
    }

    // ---------------------------------------------------------
    // WIND RESOURCE
    // ---------------------------------------------------------

    private WindFieldData CreateWindResource()
    {
        int count = Resolution * Resolution;

        float[] windX = new float[count];
        float[] windY = new float[count];
        float[] windZ = new float[count];
        float[] heights = new float[count];

        for (int x = 0; x < Resolution; x++)
        {
            for (int z = 0; z < Resolution; z++)
            {
                int index = z * Resolution + x;

                float worldX = MapOrigin.X + x * dx;
                float worldZ = MapOrigin.Y + z * dz;

                float elevation = heightGrid[x, z];

                heights[index] = elevation;

                Vector3 wind = CalculateWindAt(
                    x, z, worldX, worldZ
                );

                windX[index] = wind.X;
                windY[index] = wind.Y;
                windZ[index] = wind.Z;
            }
        }

        return new WindFieldData
        {
            Resolution = Resolution,
            MapOrigin = MapOrigin,
            MapSize = MapSize,

            WindX = windX,
            WindY = windY,
            WindZ = windZ,

            Heights = heights
        };
    }

    // ---------------------------------------------------------
    // COASTAL INFLOW
    // ---------------------------------------------------------

    private Vector2 CalculateCoastalInflow(
        float worldX,
        float worldZ,
        float localSpeed)
    {
        Vector2 mapCenter = MapOrigin + MapSize * 0.5f;

        Vector2 position = new Vector2(worldX, worldZ);

        Vector2 inwardDirection = mapCenter - position;

        if (inwardDirection.LengthSquared() < 0.0001f)
            return Vector2.Zero;

        inwardDirection = inwardDirection.Normalized();

        float distanceToEdge = Mathf.Min(
            Mathf.Min(
                worldX - MapOrigin.X,
                MapOrigin.X + MapSize.X - worldX
            ),
            Mathf.Min(
                worldZ - MapOrigin.Y,
                MapOrigin.Y + MapSize.Y - worldZ
            )
        );

        distanceToEdge = Mathf.Max(distanceToEdge, 0.0f);

        float t = Mathf.Clamp(
            distanceToEdge / CoastalInflowDistance,
            0.0f,
            1.0f
        );

        float influence = 1.0f - Smooth01(t);

        float inflowSpeed =
            localSpeed * CoastalInflowStrength * influence;

        return inwardDirection * inflowSpeed;
    }

    private float Smooth01(float value)
    {
        return value * value * (3.0f - 2.0f * value);
    }

    // ---------------------------------------------------------
    // WIND CALCULATION
    // ---------------------------------------------------------

    private Vector3 CalculateWindAt(
        int x,
        int z,
        float worldX,
        float worldZ)
    {
        float elevation = heightGrid[x, z];

        // 1. Wind speed from elevation

        float elevationRange = Mathf.Max(
            ElevationForMaximumWind - SeaLevel,
            0.001f
        );

        float elevationFactor = Mathf.Clamp(
            (elevation - SeaLevel) / elevationRange,
            0.0f,
            1.0f
        );

        float baseSpeed = Mathf.Lerp(
            WindSpeed,
            HighElevationWindSpeed,
            elevationFactor
        );

        // 2. Layered variation in direction

        float broadDirection = largeNoise.GetNoise2D(
            worldX,
            worldZ
        );

        float detailedDirection = directionDetailNoise.GetNoise2D(
            worldX,
            worldZ
        );

        float directionNoise =
            broadDirection * (1.0f - DirectionDetailInfluence) +
            detailedDirection * DirectionDetailInfluence;

        float angle = directionNoise * DirectionVariation;

        Vector2 direction = windDirection.Rotated(angle);

        Vector2 localCrossWind = new Vector2(
            -direction.Y,
            direction.X
        );

        // 3. Layered variation in speed

        float broadSpeed = speedNoise.GetNoise2D(
            worldX,
            worldZ
        );

        float detailedSpeed = speedDetailNoise.GetNoise2D(
            worldX,
            worldZ
        );

        float speedNoiseValue =
            broadSpeed * (1.0f - SpeedDetailInfluence) +
            detailedSpeed * SpeedDetailInfluence;

        float localSpeedNoise = speedNoiseValue * SpeedVariation;

        float speed = baseSpeed * (1.0f + localSpeedNoise);

        // 4. Coastal inflow

        Vector2 coastalInflow = CalculateCoastalInflow(
            worldX,
            worldZ,
            speed
        );

        // 5. Background wind

        Vector2 horizontalWind =
            direction * speed +
            coastalInflow;

        // 6. Ocean, just the background wind

        if (elevation <= SeaLevel)
        {
            return new Vector3(
                horizontalWind.X,
                0.0f,
                horizontalWind.Y
            );
        }

        // 7. How the terrain slope changes the wind

        Vector2 gradient = new Vector2(
            slopeX[x, z],
            slopeZ[x, z]
        );

        float uphillSlope = gradient.Dot(direction);
        float crossSlope = gradient.Dot(localCrossWind);

        float originalSpeed = speed;

        float ridgeAcceleration =
            Mathf.Max(0, uphillSlope) * RidgeAcceleration;

        speed *= 1.0f + ridgeAcceleration;

        Vector2 terrainDeflection =
            localCrossWind * (-crossSlope * TerrainDeflection);

        Vector2 valleyFlow =
            -localCrossWind * crossSlope * ValleyChanneling;

        // 8. Layered swirling noise

        float sampleDistance = Mathf.Max(
            Mathf.Min(dx, dz) * 0.5f,
            0.1f
        );

        float potentialRight =
            swirlNoise.GetNoise2D(
                worldX + sampleDistance,
                worldZ
            ) * (1.0f - SwirlDetailInfluence) +
            swirlDetailNoise.GetNoise2D(
                worldX + sampleDistance,
                worldZ
            ) * SwirlDetailInfluence;

        float potentialLeft =
            swirlNoise.GetNoise2D(
                worldX - sampleDistance,
                worldZ
            ) * (1.0f - SwirlDetailInfluence) +
            swirlDetailNoise.GetNoise2D(
                worldX - sampleDistance,
                worldZ
            ) * SwirlDetailInfluence;

        float potentialForward =
            swirlNoise.GetNoise2D(
                worldX,
                worldZ + sampleDistance
            ) * (1.0f - SwirlDetailInfluence) +
            swirlDetailNoise.GetNoise2D(
                worldX,
                worldZ + sampleDistance
            ) * SwirlDetailInfluence;

        float potentialBack =
            swirlNoise.GetNoise2D(
                worldX,
                worldZ - sampleDistance
            ) * (1.0f - SwirlDetailInfluence) +
            swirlDetailNoise.GetNoise2D(
                worldX,
                worldZ - sampleDistance
            ) * SwirlDetailInfluence;

        float derivativeX =
            (potentialRight - potentialLeft) /
            (2.0f * sampleDistance);

        float derivativeZ =
            (potentialForward - potentialBack) /
            (2.0f * sampleDistance);

        Vector2 swirl = new Vector2(
            derivativeZ,
            -derivativeX
        );

        if (swirl.LengthSquared() > 0.0001f)
            swirl = swirl.Normalized() * SwirlStrength;

        // 9. Smaller turbulent variations

        Vector2 turbulence = new Vector2(
            turbulenceX.GetNoise2D(worldX, worldZ),
            turbulenceZ.GetNoise2D(worldX, worldZ)
        ) * TurbulenceStrength;

        // 10. Wind shadows

        float shadow = 0.0f;

        if (EnableWindShadows)
        {
            shadow = CalculateWindShadow(
                worldX,
                worldZ,
                elevation,
                direction
            );
        }

        float shadowMultiplier = 1.0f -
            shadow * WindShadowStrength;

        shadowMultiplier = Mathf.Clamp(
            shadowMultiplier,
            0.05f,
            1.0f
        );

        // 11. Combine everything into the horizontal wind

        horizontalWind +=
            direction * (speed - originalSpeed) +
            terrainDeflection +
            valleyFlow +
            swirl +
            turbulence;

        horizontalWind *= shadowMultiplier;

        // 12. Vertical wind driven by the terrain

        float verticalWind = Mathf.Clamp(
            uphillSlope * VerticalWindScale * speed,
            -speed * 0.5f,
            speed * 0.5f
        );

        verticalWind *= shadowMultiplier;

        float calmMultiplier = CalculateCalmMultiplier(
            worldX,
            worldZ
        );

        return new Vector3(
            horizontalWind.X * calmMultiplier,
            verticalWind * calmMultiplier,
            horizontalWind.Y * calmMultiplier
        );
    }

    // ---------------------------------------------------------
    // WIND SHADOWS
    // ---------------------------------------------------------

    private float CalculateWindShadow(
        float worldX,
        float worldZ,
        float currentElevation,
        Vector2 direction)
    {
        float maximumHeightDifference = 0.0f;

        int samples = Mathf.Max(WakeSamples, 1);

        for (int i = 1; i <= samples; i++)
        {
            float t = (float)i / samples;
            float distance = WakeLength * t;

            float upstreamX =
                worldX - direction.X * distance;

            float upstreamZ =
                worldZ - direction.Y * distance;

            if (!IsInsideMap(upstreamX, upstreamZ))
                continue;

            float upstreamHeight = SampleTerrainHeight(
                upstreamX,
                upstreamZ
            );

            float heightDifference =
                upstreamHeight - currentElevation;

            maximumHeightDifference = Mathf.Max(
                maximumHeightDifference,
                heightDifference
            );
        }

        float shadow = maximumHeightDifference /
            Mathf.Max(WakeHeightScale, 0.001f);

        return Mathf.Clamp(shadow, 0.0f, 1.0f);
    }

    private float CalculateCalmMultiplier(float worldX, float worldZ)
    {
        float value = calmNoise.GetNoise2D(worldX, worldZ);

        float t = Mathf.Clamp(
            (value - CalmRegionThreshold) /
            Mathf.Max(CalmRegionTransition, 0.001f),
            0.0f,
            1.0f
        );

        return Smooth01(t);
    }
    // ---------------------------------------------------------
    // TERRAIN LOOKUP
    // ---------------------------------------------------------

    private bool IsInsideMap(float worldX, float worldZ)
    {
        return worldX >= MapOrigin.X &&
               worldX <= MapOrigin.X + MapSize.X &&
               worldZ >= MapOrigin.Y &&
               worldZ <= MapOrigin.Y + MapSize.Y;
    }

    private float SampleTerrainHeight(float worldX, float worldZ)
    {
        float gx = (worldX - MapOrigin.X) / dx;
        float gz = (worldZ - MapOrigin.Y) / dz;

        gx = Mathf.Clamp(gx, 0, Resolution - 1);
        gz = Mathf.Clamp(gz, 0, Resolution - 1);

        int x0 = Mathf.FloorToInt(gx);
        int z0 = Mathf.FloorToInt(gz);

        int x1 = Mathf.Min(x0 + 1, Resolution - 1);
        int z1 = Mathf.Min(z0 + 1, Resolution - 1);

        float tx = gx - x0;
        float tz = gz - z0;

        float a = Mathf.Lerp(
            heightGrid[x0, z0],
            heightGrid[x1, z0],
            tx
        );

        float b = Mathf.Lerp(
            heightGrid[x0, z1],
            heightGrid[x1, z1],
            tx
        );

        return Mathf.Lerp(a, b, tz);
    }
}
