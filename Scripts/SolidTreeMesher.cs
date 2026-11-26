using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public static class SolidTreeMesher
{
    // false = (b-a)x(c-a) points OUTWARD (same winding as the original code).
    // Godot treats CLOCKWISE as front-facing; if the tree looks inside-out
    // with back-face culling enabled, set this to true.
    private const bool ClockwiseFrontFaces = false;

    private static readonly int[][] CubeCorners =
    {
        new[] { 0, 0, 0 },
        new[] { 1, 0, 0 },
        new[] { 1, 1, 0 },
        new[] { 0, 1, 0 },
        new[] { 0, 0, 1 },
        new[] { 1, 0, 1 },
        new[] { 1, 1, 1 },
        new[] { 0, 1, 1 }
    };

    // Six tetrahedra sharing the diagonal from cube corner 0 to corner 6.
    private static readonly int[][] Tetrahedra =
    {
        new[] { 0, 5, 1, 6 },
        new[] { 0, 1, 2, 6 },
        new[] { 0, 2, 3, 6 },
        new[] { 0, 3, 7, 6 },
        new[] { 0, 7, 4, 6 },
        new[] { 0, 4, 5, 6 }
    };

    // Local (0..3) vertex pairs of a tetrahedron.
    private static readonly int[][] TetraEdges =
    {
        new[] { 0, 1 },
        new[] { 0, 2 },
        new[] { 0, 3 },
        new[] { 1, 2 },
        new[] { 1, 3 },
        new[] { 2, 3 }
    };

    // [tetrahedron][insideMask] -> flat list of tet-local edge ids, 3 per triangle,
    // already wound correctly. Bit i of the mask = local vertex i is inside (value < 0).
    private static readonly int[][][] TetraTables = BuildTetraTables();

    private static int EdgeId(int a, int b)
    {
        for (int e = 0; e < TetraEdges.Length; e++)
        {
            int p = TetraEdges[e][0];
            int q = TetraEdges[e][1];
            if ((p == a && q == b) || (p == b && q == a))
                return e;
        }
        return -1;
    }

    private static Vector3 CornerPos(int cubeCorner)
    {
        int[] c = CubeCorners[cubeCorner];
        return new Vector3(c[0], c[1], c[2]);
    }

    private static int[][][] BuildTetraTables()
    {
        var tables = new int[Tetrahedra.Length][][];

        for (int t = 0; t < Tetrahedra.Length; t++)
        {
            int[] tet = Tetrahedra[t];
            tables[t] = new int[16][];

            for (int mask = 0; mask < 16; mask++)
            {
                var crossing = new List<int>();
                for (int e = 0; e < 6; e++)
                {
                    int a = TetraEdges[e][0];
                    int b = TetraEdges[e][1];
                    if (((mask >> a) & 1) != ((mask >> b) & 1))
                        crossing.Add(e);
                }

                if (crossing.Count == 0)
                {
                    tables[t][mask] = Array.Empty<int>();
                    continue;
                }

                var ins = new List<int>();
                var outs = new List<int>();
                Vector3 inCenter = Vector3.Zero;
                Vector3 outCenter = Vector3.Zero;

                for (int i = 0; i < 4; i++)
                {
                    if (((mask >> i) & 1) != 0)
                    {
                        ins.Add(i);
                        inCenter += CornerPos(tet[i]);
                    }
                    else
                    {
                        outs.Add(i);
                        outCenter += CornerPos(tet[i]);
                    }
                }

                inCenter /= ins.Count;
                outCenter /= outs.Count;
                Vector3 outward = outCenter - inCenter;

                int[] ordered;
                if (crossing.Count == 3)
                {
                    ordered = crossing.ToArray();
                }
                else
                {
                    // 2 inside / 2 outside: the four crossing edges form a cycle.
                    ordered = new[]
                    {
                        EdgeId(ins[0], outs[0]),
                        EdgeId(ins[0], outs[1]),
                        EdgeId(ins[1], outs[1]),
                        EdgeId(ins[1], outs[0])
                    };
                }

                var tris = new List<int[]>();
                tris.Add(new[] { ordered[0], ordered[1], ordered[2] });
                if (ordered.Length == 4)
                    tris.Add(new[] { ordered[0], ordered[2], ordered[3] });

                var flat = new List<int>();

                foreach (int[] tri in tris)
                {
                    // Edge midpoints are a nondegenerate stand-in for the real
                    // crossing points, so the winding decision is purely combinatorial.
                    Vector3 m0 = EdgeMid(tet, tri[0]);
                    Vector3 m1 = EdgeMid(tet, tri[1]);
                    Vector3 m2 = EdgeMid(tet, tri[2]);

                    Vector3 n = (m1 - m0).Cross(m2 - m0);

                    bool swap = n.Dot(outward) < 0.0f;
                    if (ClockwiseFrontFaces)
                        swap = !swap;

                    flat.Add(tri[0]);
                    flat.Add(swap ? tri[2] : tri[1]);
                    flat.Add(swap ? tri[1] : tri[2]);
                }

                tables[t][mask] = flat.ToArray();
            }
        }

        return tables;
    }

    private static Vector3 EdgeMid(int[] tet, int edge)
    {
        return (CornerPos(tet[TetraEdges[edge][0]]) +
                CornerPos(tet[TetraEdges[edge][1]])) * 0.5f;
    }

    public static ArrayMesh Generate(
        List<TreeGenerator.BranchSegment> branches,
        TreeParameters parameters)
    {
        if (branches.Count == 0)
            return new ArrayMesh();

        float voxel = Mathf.Max(parameters.VoxelSize, 0.005f);
        float blend = Mathf.Max(parameters.BlendRadius, 0.0f);
        int count = branches.Count;

        // ---- Per-branch precomputation (once, not per grid point) ----
        Vector3[] segStart = new Vector3[count];
        Vector3[] segDir = new Vector3[count];
        float[] invLenSq = new float[count];
        float[] radii = new float[count];

        Vector3 min = branches[0].Start;
        Vector3 max = branches[0].Start;
        float maxRadius = 0.0f;

        for (int i = 0; i < count; i++)
        {
            var b = branches[i];

            segStart[i] = b.Start;
            segDir[i] = b.End - b.Start;

            float lenSq = segDir[i].LengthSquared();
            invLenSq[i] = lenSq <= 0.000001f ? 0.0f : 1.0f / lenSq;

            float r = parameters.TrunkRadius *
                      Mathf.Pow(parameters.BranchRadiusTighteningFactor, b.Depth);
            r = Mathf.Max(r, parameters.MinimumBranchRadius);
            radii[i] = r;
            maxRadius = Mathf.Max(maxRadius, r);

            min = min.Min(b.Start).Min(b.End);
            max = max.Max(b.Start).Max(b.End);
        }

        float padding = maxRadius + blend + voxel * 8.0f;
        min -= Vector3.One * padding;
        max += Vector3.One * padding;

        int nx = Mathf.CeilToInt((max.X - min.X) / voxel);
        int ny = Mathf.CeilToInt((max.Y - min.Y) / voxel);
        int nz = Mathf.CeilToInt((max.Z - min.Z) / voxel);

        int sx = nx + 1;
        int sy = ny + 1;
        int sz = nz + 1;

        // ---- Per-branch grid bounding boxes ----
        // The surface lies within (radius + blend/4) of a branch; the extra voxels
        // keep the gradient stencil and surface cells inside the evaluated region.
        int[] bx0 = new int[count], bx1 = new int[count];
        int[] by0 = new int[count], by1 = new int[count];
        int[] bz0 = new int[count], bz1 = new int[count];

        for (int i = 0; i < count; i++)
        {
            Vector3 a = segStart[i];
            Vector3 b = segStart[i] + segDir[i];
            float reach = radii[i] + blend + voxel * 3.0f;

            Vector3 lo = (a.Min(b) - Vector3.One * reach - min) / voxel;
            Vector3 hi = (a.Max(b) + Vector3.One * reach - min) / voxel;

            bx0[i] = Math.Max(Mathf.FloorToInt(lo.X), 0);
            by0[i] = Math.Max(Mathf.FloorToInt(lo.Y), 0);
            bz0[i] = Math.Max(Mathf.FloorToInt(lo.Z), 0);
            bx1[i] = Math.Min(Mathf.CeilToInt(hi.X), sx - 1);
            by1[i] = Math.Min(Mathf.CeilToInt(hi.Y), sy - 1);
            bz1[i] = Math.Min(Mathf.CeilToInt(hi.Z), sz - 1);
        }

        // ---- Build the field: splat branches in original order, parallel over z ----
        float[] field = new float[sx * sy * sz];
        float farValue = voxel * 4.0f;
        Vector3 minCopy = min;

        Parallel.For(0, sz, z =>
        {
            int sliceStart = z * sy * sx;
            Array.Fill(field, float.PositiveInfinity, sliceStart, sy * sx);

            float pz = minCopy.Z + z * voxel;

            for (int b = 0; b < count; b++)
            {
                if (z < bz0[b] || z > bz1[b])
                    continue;

                Vector3 s = segStart[b];
                Vector3 dir = segDir[b];
                float inv = invLenSq[b];
                float r = radii[b];

                for (int y = by0[b]; y <= by1[b]; y++)
                {
                    float py = minCopy.Y + y * voxel;
                    int row = (z * sy + y) * sx;

                    for (int x = bx0[b]; x <= bx1[b]; x++)
                    {
                        Vector3 p = new Vector3(minCopy.X + x * voxel, py, pz);
                        Vector3 d = p - s;

                        float t = Mathf.Clamp(d.Dot(dir) * inv, 0.0f, 1.0f);
                        float dist = (d - dir * t).Length();

                        int idx = row + x;
                        field[idx] = SmoothMinimum(field[idx], dist - r, blend);
                    }
                }
            }

            // Anything no branch reached is far from the surface.
            for (int i = sliceStart; i < sliceStart + sy * sx; i++)
            {
                if (float.IsPositiveInfinity(field[i]))
                    field[i] = farValue;
            }
        });

        // ---- Marching tetrahedra with shared, indexed edge vertices ----
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        var edgeCache = new Dictionary<long, int>();

        int[] cornerOffset = new int[8];
        for (int i = 0; i < 8; i++)
        {
            cornerOffset[i] =
                (CubeCorners[i][2] * sy + CubeCorners[i][1]) * sx + CubeCorners[i][0];
        }

        float[] v = new float[8];
        int[] ids = new int[8];

        Vector3 Gradient(int gx, int gy, int gz)
        {
            int xm = Math.Max(gx - 1, 0), xp = Math.Min(gx + 1, sx - 1);
            int ym = Math.Max(gy - 1, 0), yp = Math.Min(gy + 1, sy - 1);
            int zm = Math.Max(gz - 1, 0), zp = Math.Min(gz + 1, sz - 1);

            return new Vector3(
                (field[(gz * sy + gy) * sx + xp] - field[(gz * sy + gy) * sx + xm]) / (xp - xm),
                (field[(gz * sy + yp) * sx + gx] - field[(gz * sy + ym) * sx + gx]) / (yp - ym),
                (field[(zp * sy + gy) * sx + gx] - field[(zm * sy + gy) * sx + gx]) / (zp - zm)
            );
        }

        int GetVertex(int la, int lb, int cx, int cy, int cz)
        {
            int ga = ids[la];
            int gb = ids[lb];

            // Canonical endpoint order => bit-identical vertex from every neighbour.
            if (ga > gb)
            {
                (ga, gb) = (gb, ga);
                (la, lb) = (lb, la);
            }

            long key = ((long)ga << 32) | (uint)gb;

            if (edgeCache.TryGetValue(key, out int found))
                return found;

            int ax = cx + CubeCorners[la][0];
            int ay = cy + CubeCorners[la][1];
            int az = cz + CubeCorners[la][2];
            int bxg = cx + CubeCorners[lb][0];
            int byg = cy + CubeCorners[lb][1];
            int bzg = cz + CubeCorners[lb][2];

            float va = v[la];
            float vb = v[lb];

            // va and vb have opposite sign classes, so va - vb != 0.
            float t = va / (va - vb);

            Vector3 pa = minCopy + new Vector3(ax * voxel, ay * voxel, az * voxel);
            Vector3 pb = minCopy + new Vector3(bxg * voxel, byg * voxel, bzg * voxel);

            Vector3 n = Gradient(ax, ay, az).Lerp(Gradient(bxg, byg, bzg), t);
            n = n.LengthSquared() > 1e-12f ? n.Normalized() : Vector3.Up;

            int index = vertices.Count;
            vertices.Add(pa + (pb - pa) * t);
            normals.Add(n);
            edgeCache[key] = index;
            return index;
        }

        for (int z = 0; z < nz; z++)
        {
            for (int y = 0; y < ny; y++)
            {
                int rowBase = (z * sy + y) * sx;

                for (int x = 0; x < nx; x++)
                {
                    int baseIdx = rowBase + x;
                    int cubeMask = 0;

                    for (int i = 0; i < 8; i++)
                    {
                        int id = baseIdx + cornerOffset[i];
                        ids[i] = id;
                        v[i] = field[id];
                        if (v[i] < 0.0f)
                            cubeMask |= 1 << i;
                    }

                    // Entire cube inside or outside: no surface.
                    if (cubeMask == 0 || cubeMask == 255)
                        continue;

                    for (int t = 0; t < 6; t++)
                    {
                        int[] tet = Tetrahedra[t];

                        int mask = 0;
                        for (int i = 0; i < 4; i++)
                        {
                            if (v[tet[i]] < 0.0f)
                                mask |= 1 << i;
                        }

                        int[] tris = TetraTables[t][mask];

                        for (int k = 0; k < tris.Length; k++)
                        {
                            int[] edge = TetraEdges[tris[k]];
                            indices.Add(GetVertex(tet[edge[0]], tet[edge[1]], x, y, z));
                        }
                    }
                }
            }
        }

        var mesh = new ArrayMesh();

        if (indices.Count == 0)
            return mesh;

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static float SmoothMinimum(float a, float b, float k)
    {
        if (float.IsPositiveInfinity(a))
            return b;

        if (k <= 0.0f)
            return Mathf.Min(a, b);

        float h = Mathf.Max(k - Mathf.Abs(a - b), 0.0f) / k;
        return Mathf.Min(a, b) - h * h * k * 0.25f;
    }
}