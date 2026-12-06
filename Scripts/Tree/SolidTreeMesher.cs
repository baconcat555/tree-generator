using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public static class SolidTreeMesher
{
    // Godot treats clockwise triangles as front facing. If the tree looks inside out I flip this.
    private const bool FlipWinding = false;

public sealed class MeshArrays
{
    public Vector3[] Vertices;
    public Vector3[] Normals;
    public int[] Indices;
}

// Builds and returns an ArrayMesh. Run this on the main thread.
public static ArrayMesh Generate(List<TreeGenerator.BranchSegment> branches, TreeParameters parameters)
    => ToMesh(BuildArrays(branches, parameters));

// Turns the computed arrays into an ArrayMesh. Run this on the main thread.
public static ArrayMesh ToMesh(MeshArrays data)
{
    ArrayMesh mesh = new();
    if (data == null)
        return mesh;

    var arrays = new Godot.Collections.Array();
    arrays.Resize((int)Mesh.ArrayType.Max);
    arrays[(int)Mesh.ArrayType.Vertex] = data.Vertices;
    arrays[(int)Mesh.ArrayType.Normal] = data.Normals;
    arrays[(int)Mesh.ArrayType.Index] = data.Indices;
    mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
    return mesh;
}

// All the heavy math lives here. It doesn't touch any Godot objects so it's safe to run on worker threads.
// Returns null if there's nothing to mesh.
public static MeshArrays BuildArrays(List<TreeGenerator.BranchSegment> branches, TreeParameters parameters)
{
    if (branches.Count == 0)
        return null;

        float voxel = Mathf.Max(parameters.VoxelSize, 0.005f);
        float blend = Mathf.Max(parameters.BlendRadius, 0f);
        float minRadius = voxel * 0.6f; // anything thinner than this can't be resolved by the grid
        int count = branches.Count;

        // ---------------- Per-segment data ----------------
        Vector3[] start = new Vector3[count];
        Vector3[] dir = new Vector3[count];
        float[] invLenSq = new float[count];
        float[] r0 = new float[count]; // radius at the start of the segment (from the L-system)
        float[] r1 = new float[count]; // radius at the end of the segment
        int[] chainOf = new int[count];
        List<List<int>> chains = new();

        Vector3 min = branches[0].Start;
        Vector3 max = min;
        float maxRadius = 0f;

        for (int i = 0; i < count; i++)
        {
            var b = branches[i];
            start[i] = b.Start;
            dir[i] = b.End - b.Start;

            float lenSq = dir[i].LengthSquared();
            invLenSq[i] = lenSq > 1e-6f ? 1f / lenSq : 0f;

            r0[i] = Mathf.Max(b.Radius, minRadius);
            r1[i] = r0[i];
            maxRadius = Mathf.Max(maxRadius, r0[i]);

            // Same depth as the parent means it's the same branch, since children are depth + 1.
            bool continues = b.ParentIndex >= 0 && branches[b.ParentIndex].Depth == b.Depth;
            if (continues)
            {
                chainOf[i] = chainOf[b.ParentIndex];
                r1[b.ParentIndex] = r0[i]; // taper into this segment
            }
            else
            {
                chainOf[i] = chains.Count;
                chains.Add(new List<int>());
            }
            chains[chainOf[i]].Add(i);

            min = min.Min(b.Start).Min(b.End);
            max = max.Max(b.Start).Max(b.End);
        }

        float pad = maxRadius + blend + voxel * 4f;
        min -= Vector3.One * pad;
        max += Vector3.One * pad;

        int nx = Mathf.CeilToInt((max.X - min.X) / voxel); // cells
        int ny = Mathf.CeilToInt((max.Y - min.Y) / voxel);
        int nz = Mathf.CeilToInt((max.Z - min.Z) / voxel);
        int sx = nx + 1, sy = ny + 1, sz = nz + 1;           // grid points

        // ---------------- Per-chain grid bounds ----------------
        int chainCount = chains.Count;
        int[][] chainSegs = new int[chainCount][];
        int[] lox = new int[chainCount], hix = new int[chainCount];
        int[] loy = new int[chainCount], hiy = new int[chainCount];
        int[] loz = new int[chainCount], hiz = new int[chainCount];

        for (int c = 0; c < chainCount; c++)
        {
            chainSegs[c] = chains[c].ToArray();
            Vector3 lo = start[chainSegs[c][0]];
            Vector3 hi = lo;
            float reach = 0f;

            foreach (int i in chainSegs[c])
            {
                Vector3 e = start[i] + dir[i];
                lo = lo.Min(start[i]).Min(e);
                hi = hi.Max(start[i]).Max(e);
                reach = Mathf.Max(reach, Mathf.Max(r0[i], r1[i]));
            }

            reach += blend + voxel * 3f;
            Vector3 glo = (lo - Vector3.One * reach - min) / voxel;
            Vector3 ghi = (hi + Vector3.One * reach - min) / voxel;

            lox[c] = Math.Max(Mathf.FloorToInt(glo.X), 0);
            loy[c] = Math.Max(Mathf.FloorToInt(glo.Y), 0);
            loz[c] = Math.Max(Mathf.FloorToInt(glo.Z), 0);
            hix[c] = Math.Min(Mathf.CeilToInt(ghi.X), sx - 1);
            hiy[c] = Math.Min(Mathf.CeilToInt(ghi.Y), sy - 1);
            hiz[c] = Math.Min(Mathf.CeilToInt(ghi.Z), sz - 1);
        }

        // ---------------- Distance field ----------------
        // Hard union inside one chain and a smooth blend between chains.
        float[] field = new float[sx * sy * sz];
        float farValue = voxel * 4f;
        Vector3 origin = min;

        Parallel.For(0, sz, z =>
        {
            int slice = z * sy * sx;
            Array.Fill(field, float.PositiveInfinity, slice, sy * sx);
            float pz = origin.Z + z * voxel;

            for (int c = 0; c < chainCount; c++)
            {
                if (z < loz[c] || z > hiz[c])
                    continue;

                int[] segs = chainSegs[c];

                for (int y = loy[c]; y <= hiy[c]; y++)
                {
                    float py = origin.Y + y * voxel;
                    int row = (z * sy + y) * sx;

                    for (int x = lox[c]; x <= hix[c]; x++)
                    {
                        Vector3 p = new(origin.X + x * voxel, py, pz);

                        float d = float.PositiveInfinity;
                        foreach (int s in segs)
                        {
                            Vector3 q = p - start[s];
                            float t = Mathf.Clamp(q.Dot(dir[s]) * invLenSq[s], 0f, 1f);
                            float sd = (q - dir[s] * t).Length() - Mathf.Lerp(r0[s], r1[s], t);
                            if (sd < d) d = sd;
                        }

                        field[row + x] = SmoothMin(field[row + x], d, blend);
                    }
                }
            }

            for (int i = slice; i < slice + sy * sx; i++)
                if (float.IsPositiveInfinity(field[i]))
                    field[i] = farValue;
        });

        // ---------------- Surface nets ----------------
        List<Vector3> vertices = new();
        List<Vector3> normals = new();
        List<int> indices = new();

        int[] cellVertex = new int[nx * ny * nz];
        Array.Fill(cellVertex, -1);

        Vector3 Gradient(int gx, int gy, int gz)
        {
            int xm = Math.Max(gx - 1, 0), xp = Math.Min(gx + 1, sx - 1);
            int ym = Math.Max(gy - 1, 0), yp = Math.Min(gy + 1, sy - 1);
            int zm = Math.Max(gz - 1, 0), zp = Math.Min(gz + 1, sz - 1);

            return new Vector3(
                (field[(gz * sy + gy) * sx + xp] - field[(gz * sy + gy) * sx + xm]) / (xp - xm),
                (field[(gz * sy + yp) * sx + gx] - field[(gz * sy + ym) * sx + gx]) / (yp - ym),
                (field[(zp * sy + gy) * sx + gx] - field[(zm * sy + gy) * sx + gx]) / (zp - zm));
        }

        float[] v = new float[8];

        for (int z = 0; z < nz; z++)
        for (int y = 0; y < ny; y++)
        for (int x = 0; x < nx; x++)
        {
            int mask = 0;
            for (int i = 0; i < 8; i++)
            {
                v[i] = field[((z + (i >> 2 & 1)) * sy + (y + (i >> 1 & 1))) * sx + (x + (i & 1))];
                if (v[i] < 0f) mask |= 1 << i;
            }

            if (mask == 0 || mask == 255)
                continue;

            // Take the average of the points where the 12 cube edges cross the surface.
            Vector3 sum = Vector3.Zero;
            int crossings = 0;

            for (int i = 0; i < 8; i++)
            for (int bit = 1; bit <= 4; bit <<= 1)
            {
                if ((i & bit) != 0) continue;
                int j = i | bit;
                if ((v[i] < 0f) == (v[j] < 0f)) continue;

                float t = v[i] / (v[i] - v[j]);
                Vector3 a = new(i & 1, i >> 1 & 1, i >> 2 & 1);
                Vector3 b = new(j & 1, j >> 1 & 1, j >> 2 & 1);
                sum += a + (b - a) * t;
                crossings++;
            }

            Vector3 local = sum / crossings; // position inside the cell (0..1)

            // The normal comes from the field gradient, trilinearly interpolated to the vertex.
            Vector3 n = Vector3.Zero;
            for (int i = 0; i < 8; i++)
            {
                float wx = (i & 1) != 0 ? local.X : 1f - local.X;
                float wy = (i >> 1 & 1) != 0 ? local.Y : 1f - local.Y;
                float wz = (i >> 2 & 1) != 0 ? local.Z : 1f - local.Z;
                n += Gradient(x + (i & 1), y + (i >> 1 & 1), z + (i >> 2 & 1)) * (wx * wy * wz);
            }

            cellVertex[(z * ny + y) * nx + x] = vertices.Count;
            vertices.Add(origin + (new Vector3(x, y, z) + local) * voxel);
            normals.Add(n.LengthSquared() > 1e-12f ? n.Normalized() : Vector3.Up);
        }

        // One quad for every grid edge that crosses the surface, joining the 4 cells around it.
        int[] pos = new int[3];
        int[] dims = { nx, ny, nz };
        int[] stride = { 1, sx, sx * sy };

        for (int z = 0; z < sz; z++)
        for (int y = 0; y < sy; y++)
        for (int x = 0; x < sx; x++)
        {
            pos[0] = x; pos[1] = y; pos[2] = z;
            int idx = (z * sy + y) * sx + x;
            bool inside = field[idx] < 0f;

            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, w = (axis + 2) % 3;

                if (pos[axis] >= dims[axis] ||
                    pos[u] < 1 || pos[u] >= dims[u] ||
                    pos[w] < 1 || pos[w] >= dims[w])
                    continue;

                if (inside == (field[idx + stride[axis]] < 0f))
                    continue;

                // The cells around the edge, counter-clockwise about +axis.
                int q0 = Cell(pos, u, w, -1, -1, nx, ny, cellVertex);
                int q1 = Cell(pos, u, w, 0, -1, nx, ny, cellVertex);
                int q2 = Cell(pos, u, w, 0, 0, nx, ny, cellVertex);
                int q3 = Cell(pos, u, w, -1, 0, nx, ny, cellVertex);

                if (q0 < 0 || q1 < 0 || q2 < 0 || q3 < 0)
                    continue;

                // Going inside to outside along +axis the ring faces outward counter-clockwise.
                // Godot wants clockwise so I reverse it in that case.
                bool reverse = inside ^ FlipWinding;

                if (reverse)
                {
                    indices.Add(q0); indices.Add(q2); indices.Add(q1);
                    indices.Add(q0); indices.Add(q3); indices.Add(q2);
                }
                else
                {
                    indices.Add(q0); indices.Add(q1); indices.Add(q2);
                    indices.Add(q0); indices.Add(q2); indices.Add(q3);
                }
            }
        }

        if (indices.Count == 0)
            return null;

        return new MeshArrays
        {
            Vertices = vertices.ToArray(),
            Normals = normals.ToArray(),
            Indices = indices.ToArray()
        };
    }

    // Gets the vertex index of the cell offset by (du, dw) from a grid point in the (u, w) plane.
    private static int Cell(int[] pos, int u, int w, int du, int dw, int nx, int ny, int[] cellVertex)
    {
        int x = pos[0], y = pos[1], z = pos[2];
        if (u == 0) x += du; else if (u == 1) y += du; else z += du;
        if (w == 0) x += dw; else if (w == 1) y += dw; else z += dw;
        return cellVertex[(z * ny + y) * nx + x];
    }

    private static float SmoothMin(float a, float b, float k)
    {
        if (float.IsPositiveInfinity(a)) return b;
        if (k <= 0f) return Mathf.Min(a, b);

        float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
        return Mathf.Min(a, b) - h * h * k * 0.25f;
    }
}