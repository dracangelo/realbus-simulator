using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Quadric-error edge-collapse mesh simplification (Garland and Heckbert, in the
/// fast iterative form popularised by Sven Forstmann's simplifier), used to bake
/// the far levels of detail of the imported models from the models themselves.
///
/// The far levels are the real model with fewer triangles: the same silhouette,
/// materials, texture coordinates and shading, so a building, prop or signal keeps
/// looking like itself all the way to the horizon instead of turning into a box.
///
/// Positions are welded before simplifying so the mesh is one connected surface;
/// texture coordinates and normals are kept per triangle corner and carried along
/// each collapse, so UV seams and hard edges survive. Open borders are never
/// collapsed, which keeps window cut-outs and card-like leaves intact.
/// </summary>
public static class MeshSimplifier
{
    struct Quadric
    {
        public double m0, m1, m2, m3, m4, m5, m6, m7, m8, m9;

        public Quadric(double a, double b, double c, double d)
        {
            m0 = a * a; m1 = a * b; m2 = a * c; m3 = a * d;
            m4 = b * b; m5 = b * c; m6 = b * d;
            m7 = c * c; m8 = c * d;
            m9 = d * d;
        }

        public static Quadric operator +(Quadric x, Quadric y) => new Quadric
        {
            m0 = x.m0 + y.m0, m1 = x.m1 + y.m1, m2 = x.m2 + y.m2, m3 = x.m3 + y.m3, m4 = x.m4 + y.m4,
            m5 = x.m5 + y.m5, m6 = x.m6 + y.m6, m7 = x.m7 + y.m7, m8 = x.m8 + y.m8, m9 = x.m9 + y.m9,
        };

        double M(int i)
        {
            switch (i)
            {
                case 0: return m0; case 1: return m1; case 2: return m2; case 3: return m3; case 4: return m4;
                case 5: return m5; case 6: return m6; case 7: return m7; case 8: return m8; default: return m9;
            }
        }

        public double Det(int a11, int a12, int a13, int a21, int a22, int a23, int a31, int a32, int a33) =>
            M(a11) * M(a22) * M(a33) + M(a13) * M(a21) * M(a32) + M(a12) * M(a23) * M(a31)
            - M(a13) * M(a22) * M(a31) - M(a11) * M(a23) * M(a32) - M(a12) * M(a21) * M(a33);

        public double Error(Vector3d v) =>
            m0 * v.x * v.x + 2 * m1 * v.x * v.y + 2 * m2 * v.x * v.z + 2 * m3 * v.x
            + m4 * v.y * v.y + 2 * m5 * v.y * v.z + 2 * m6 * v.y
            + m7 * v.z * v.z + 2 * m8 * v.z + m9;
    }

    struct Vector3d
    {
        public double x, y, z;
        public Vector3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public Vector3d(Vector3 v) { x = v.x; y = v.y; z = v.z; }
        public static Vector3d operator +(Vector3d a, Vector3d b) => new Vector3d(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3d operator -(Vector3d a, Vector3d b) => new Vector3d(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3d operator *(Vector3d a, double s) => new Vector3d(a.x * s, a.y * s, a.z * s);
        public static double Dot(Vector3d a, Vector3d b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3d Cross(Vector3d a, Vector3d b) =>
            new Vector3d(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public double Length => Math.Sqrt(x * x + y * y + z * z);
        public Vector3d Normalized { get { double l = Length; return l > 1e-12 ? this * (1.0 / l) : this; } }
        public Vector3 ToVector3() => new Vector3((float)x, (float)y, (float)z);
    }

    class Triangle
    {
        public readonly int[] v = new int[3];
        public readonly double[] err = new double[4];
        public bool deleted, dirty;
        public Vector3d n;
        public int submesh;
        public readonly Vector2[] uv = new Vector2[3];
        public readonly Vector3[] normal = new Vector3[3];
    }

    struct Vertex
    {
        public Vector3d p;
        public int tstart, tcount;
        public Quadric q;
        public bool border;
    }

    struct Ref { public int tid, tvertex; }

    /// <summary>
    /// A copy of <paramref name="source"/> with about <paramref name="quality"/> of its
    /// triangles (0..1), keeping its submeshes, UVs and normals. Returns null when the
    /// mesh cannot be read (not Read/Write enabled in a player build) or is empty.
    /// </summary>
    public static Mesh Simplify(Mesh source, float quality)
    {
        if (source == null || (!source.isReadable && !Application.isEditor)) return null;
        Vector3[] positions = source.vertices;
        if (positions.Length == 0) return null;
        Vector2[] uvs = source.uv;
        Vector3[] normals = source.normals;
        bool hasUv = uvs != null && uvs.Length == positions.Length;
        bool hasNormals = normals != null && normals.Length == positions.Length;

        // Weld by position so the simplifier sees one surface across UV seams and hard edges.
        var weld = new Dictionary<Vector3Int, int>();
        var remap = new int[positions.Length];
        var vertices = new List<Vertex>(positions.Length);
        float cell = Mathf.Max(1e-5f, source.bounds.size.magnitude * 1e-6f);
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 p = positions[i];
            var key = new Vector3Int(Mathf.RoundToInt(p.x / cell), Mathf.RoundToInt(p.y / cell), Mathf.RoundToInt(p.z / cell));
            if (!weld.TryGetValue(key, out int index))
            {
                index = vertices.Count;
                weld.Add(key, index);
                vertices.Add(new Vertex { p = new Vector3d(p) });
            }
            remap[i] = index;
        }

        var triangles = new List<Triangle>();
        for (int s = 0; s < source.subMeshCount; s++)
        {
            if (source.GetTopology(s) != MeshTopology.Triangles) continue;
            int[] indices = source.GetTriangles(s);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                var t = new Triangle { submesh = s };
                for (int j = 0; j < 3; j++)
                {
                    int original = indices[i + j];
                    t.v[j] = remap[original];
                    t.uv[j] = hasUv ? uvs[original] : Vector2.zero;
                    t.normal[j] = hasNormals ? normals[original] : Vector3.up;
                }
                if (t.v[0] == t.v[1] || t.v[1] == t.v[2] || t.v[0] == t.v[2]) continue; // degenerate after welding
                triangles.Add(t);
            }
        }
        if (triangles.Count == 0) return null;

        int target = Mathf.Max(4, Mathf.RoundToInt(triangles.Count * Mathf.Clamp01(quality)));
        Run(vertices, triangles, target);
        return Build(source, vertices, triangles, hasUv, hasNormals);
    }

    static void Run(List<Vertex> vertices, List<Triangle> triangles, int target)
    {
        var refs = new List<Ref>(triangles.Count * 3);
        var deleted0 = new List<bool>();
        var deleted1 = new List<bool>();
        int deletedTriangles = 0;
        int startCount = triangles.Count;
        const double aggressiveness = 7.0;

        for (int iteration = 0; iteration < 100; iteration++)
        {
            if (startCount - deletedTriangles <= target) break;
            if (iteration % 5 == 0)
            {
                UpdateMesh(iteration, vertices, triangles, refs);
                startCount = triangles.Count;
                deletedTriangles = 0;
            }
            for (int i = 0; i < triangles.Count; i++) triangles[i].dirty = false;

            // Collapses cheaper than this threshold go first; it rises every pass.
            double threshold = 0.000000001 * Math.Pow(iteration + 3, aggressiveness);

            for (int i = 0; i < triangles.Count; i++)
            {
                Triangle t = triangles[i];
                if (t.err[3] > threshold || t.deleted || t.dirty) continue;

                for (int j = 0; j < 3; j++)
                {
                    if (t.err[j] >= threshold) continue;
                    int i0 = t.v[j];
                    int i1 = t.v[(j + 1) % 3];
                    Vertex v0 = vertices[i0], v1 = vertices[i1];
                    if (v0.border != v1.border) continue;

                    CalculateError(vertices, i0, i1, out Vector3d p);
                    Resize(deleted0, v0.tcount);
                    Resize(deleted1, v1.tcount);
                    if (Flipped(vertices, triangles, refs, p, i1, v0, deleted0)) continue;
                    if (Flipped(vertices, triangles, refs, p, i0, v1, deleted1)) continue;

                    UpdateCorners(vertices, triangles, refs, v0, p, deleted0);
                    UpdateCorners(vertices, triangles, refs, v1, p, deleted1);

                    v0.p = p;
                    v0.q = v0.q + v1.q;
                    vertices[i0] = v0;

                    int tstart = refs.Count;
                    UpdateTriangles(vertices, triangles, refs, i0, v0, deleted0, ref deletedTriangles);
                    UpdateTriangles(vertices, triangles, refs, i0, v1, deleted1, ref deletedTriangles);
                    int tcount = refs.Count - tstart;
                    if (tcount <= v0.tcount)
                    {
                        for (int k = 0; k < tcount; k++) refs[v0.tstart + k] = refs[tstart + k];
                    }
                    else
                    {
                        v0.tstart = tstart;
                    }
                    v0.tcount = tcount;
                    vertices[i0] = v0;
                    break;
                }
                if (startCount - deletedTriangles <= target) break;
            }
        }
        triangles.RemoveAll(t => t.deleted);
    }

    static void Resize(List<bool> list, int count)
    {
        list.Clear();
        for (int i = 0; i < count; i++) list.Add(false);
    }

    static void UpdateMesh(int iteration, List<Vertex> vertices, List<Triangle> triangles, List<Ref> refs)
    {
        if (iteration > 0) triangles.RemoveAll(t => t.deleted);

        for (int i = 0; i < vertices.Count; i++) { Vertex v = vertices[i]; v.tstart = 0; v.tcount = 0; vertices[i] = v; }
        foreach (var t in triangles)
            for (int j = 0; j < 3; j++) { Vertex v = vertices[t.v[j]]; v.tcount++; vertices[t.v[j]] = v; }
        int tstart = 0;
        for (int i = 0; i < vertices.Count; i++)
        {
            Vertex v = vertices[i];
            v.tstart = tstart;
            tstart += v.tcount;
            v.tcount = 0;
            vertices[i] = v;
        }
        refs.Clear();
        for (int i = 0; i < tstart; i++) refs.Add(default);
        for (int i = 0; i < triangles.Count; i++)
        {
            Triangle t = triangles[i];
            for (int j = 0; j < 3; j++)
            {
                Vertex v = vertices[t.v[j]];
                refs[v.tstart + v.tcount] = new Ref { tid = i, tvertex = j };
                v.tcount++;
                vertices[t.v[j]] = v;
            }
        }

        if (iteration != 0) return;

        // Border vertices: an edge used by only one triangle is an open border.
        var vcount = new List<int>();
        var vids = new List<int>();
        for (int i = 0; i < vertices.Count; i++)
        {
            Vertex v = vertices[i];
            vcount.Clear();
            vids.Clear();
            for (int k = 0; k < v.tcount; k++)
            {
                Triangle t = triangles[refs[v.tstart + k].tid];
                for (int j = 0; j < 3; j++)
                {
                    int id = t.v[j];
                    int ofs = vids.IndexOf(id);
                    if (ofs < 0) { vcount.Add(1); vids.Add(id); }
                    else vcount[ofs]++;
                }
            }
            for (int j = 0; j < vcount.Count; j++)
            {
                if (vcount[j] != 1) continue;
                Vertex b = vertices[vids[j]];
                b.border = true;
                vertices[vids[j]] = b;
            }
        }

        for (int i = 0; i < vertices.Count; i++) { Vertex v = vertices[i]; v.q = default; vertices[i] = v; }
        foreach (var t in triangles)
        {
            Vector3d p0 = vertices[t.v[0]].p, p1 = vertices[t.v[1]].p, p2 = vertices[t.v[2]].p;
            Vector3d n = Vector3d.Cross(p1 - p0, p2 - p0).Normalized;
            t.n = n;
            var plane = new Quadric(n.x, n.y, n.z, -Vector3d.Dot(n, p0));
            for (int j = 0; j < 3; j++) { Vertex v = vertices[t.v[j]]; v.q = v.q + plane; vertices[t.v[j]] = v; }
        }
        foreach (var t in triangles) RefreshErrors(vertices, t);
    }

    static void RefreshErrors(List<Vertex> vertices, Triangle t)
    {
        for (int j = 0; j < 3; j++) t.err[j] = CalculateError(vertices, t.v[j], t.v[(j + 1) % 3], out _);
        t.err[3] = Math.Min(t.err[0], Math.Min(t.err[1], t.err[2]));
    }

    static double CalculateError(List<Vertex> vertices, int a, int b, out Vector3d result)
    {
        Quadric q = vertices[a].q + vertices[b].q;
        bool border = vertices[a].border && vertices[b].border;
        double det = q.Det(0, 1, 2, 1, 4, 5, 2, 5, 7);
        if (Math.Abs(det) > 1e-15 && !border)
        {
            result = new Vector3d(
                -1.0 / det * q.Det(1, 2, 3, 4, 5, 6, 5, 7, 8),
                1.0 / det * q.Det(0, 2, 3, 1, 5, 6, 2, 7, 8),
                -1.0 / det * q.Det(0, 1, 3, 1, 4, 6, 2, 5, 8));
            return q.Error(result);
        }
        Vector3d p1 = vertices[a].p, p2 = vertices[b].p, p3 = (p1 + p2) * .5;
        double e1 = q.Error(p1), e2 = q.Error(p2), e3 = q.Error(p3);
        double error = Math.Min(e1, Math.Min(e2, e3));
        result = error == e1 ? p1 : error == e2 ? p2 : p3;
        return error;
    }

    /// <summary>Whether moving a vertex to <paramref name="p"/> would fold one of its triangles over.</summary>
    static bool Flipped(List<Vertex> vertices, List<Triangle> triangles, List<Ref> refs, Vector3d p, int other, Vertex v, List<bool> deleted)
    {
        for (int k = 0; k < v.tcount; k++)
        {
            Ref r = refs[v.tstart + k];
            Triangle t = triangles[r.tid];
            if (t.deleted) continue;
            int id1 = t.v[(r.tvertex + 1) % 3];
            int id2 = t.v[(r.tvertex + 2) % 3];
            if (id1 == other || id2 == other) { deleted[k] = true; continue; }
            Vector3d d1 = (vertices[id1].p - p).Normalized;
            Vector3d d2 = (vertices[id2].p - p).Normalized;
            if (Math.Abs(Vector3d.Dot(d1, d2)) > 0.999) return true;
            Vector3d n = Vector3d.Cross(d1, d2).Normalized;
            deleted[k] = false;
            if (Vector3d.Dot(n, t.n) < 0.2) return true;
        }
        return false;
    }

    /// <summary>Re-interpolates the moved corner's UV and normal at its new position, inside each triangle.</summary>
    static void UpdateCorners(List<Vertex> vertices, List<Triangle> triangles, List<Ref> refs, Vertex v, Vector3d p, List<bool> deleted)
    {
        for (int k = 0; k < v.tcount; k++)
        {
            Ref r = refs[v.tstart + k];
            Triangle t = triangles[r.tid];
            if (t.deleted || deleted[k]) continue;
            Vector3 a = vertices[t.v[0]].p.ToVector3(), b = vertices[t.v[1]].p.ToVector3(), c = vertices[t.v[2]].p.ToVector3();
            Vector3 w = Barycentric(p.ToVector3(), a, b, c);
            t.uv[r.tvertex] = t.uv[0] * w.x + t.uv[1] * w.y + t.uv[2] * w.z;
            Vector3 n = t.normal[0] * w.x + t.normal[1] * w.y + t.normal[2] * w.z;
            if (n.sqrMagnitude > 1e-8f) t.normal[r.tvertex] = n.normalized;
        }
    }

    static Vector3 Barycentric(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 v0 = b - a, v1 = c - a, v2 = p - a;
        float d00 = Vector3.Dot(v0, v0), d01 = Vector3.Dot(v0, v1), d11 = Vector3.Dot(v1, v1);
        float d20 = Vector3.Dot(v2, v0), d21 = Vector3.Dot(v2, v1);
        float denom = d00 * d11 - d01 * d01;
        if (Mathf.Abs(denom) < 1e-12f) return new Vector3(1f, 0f, 0f);
        float v = (d11 * d20 - d01 * d21) / denom;
        float w = (d00 * d21 - d01 * d20) / denom;
        // A collapse target can sit a little outside the triangle; keep the blend inside it.
        float u = 1f - v - w;
        u = Mathf.Clamp01(u); v = Mathf.Clamp01(v); w = Mathf.Clamp01(w);
        float sum = u + v + w;
        return sum > 1e-6f ? new Vector3(u, v, w) / sum : new Vector3(1f, 0f, 0f);
    }

    static void UpdateTriangles(List<Vertex> vertices, List<Triangle> triangles, List<Ref> refs, int i0, Vertex v, List<bool> deleted, ref int deletedTriangles)
    {
        for (int k = 0; k < v.tcount; k++)
        {
            Ref r = refs[v.tstart + k];
            Triangle t = triangles[r.tid];
            if (t.deleted) continue;
            if (deleted[k])
            {
                t.deleted = true;
                deletedTriangles++;
                continue;
            }
            t.v[r.tvertex] = i0;
            t.dirty = true;
            RefreshErrors(vertices, t);
            refs.Add(r);
        }
    }

    struct CornerKey : IEquatable<CornerKey>
    {
        public int vertex;
        public int u, v, nx, ny, nz;
        public bool Equals(CornerKey o) => vertex == o.vertex && u == o.u && v == o.v && nx == o.nx && ny == o.ny && nz == o.nz;
        public override bool Equals(object obj) => obj is CornerKey o && Equals(o);
        public override int GetHashCode()
        {
            unchecked
            {
                int h = vertex;
                h = h * 397 ^ u; h = h * 397 ^ v; h = h * 397 ^ nx; h = h * 397 ^ ny; h = h * 397 ^ nz;
                return h;
            }
        }
    }

    static Mesh Build(Mesh source, List<Vertex> vertices, List<Triangle> triangles, bool hasUv, bool hasNormals)
    {
        var corners = new Dictionary<CornerKey, int>();
        var outPositions = new List<Vector3>();
        var outUv = new List<Vector2>();
        var outNormals = new List<Vector3>();
        var perSubmesh = new List<int>[source.subMeshCount];
        for (int s = 0; s < perSubmesh.Length; s++) perSubmesh[s] = new List<int>();

        foreach (var t in triangles)
        {
            for (int j = 0; j < 3; j++)
            {
                Vector2 uv = t.uv[j];
                Vector3 n = t.normal[j];
                var key = new CornerKey
                {
                    vertex = t.v[j],
                    u = Mathf.RoundToInt(uv.x * 8192f), v = Mathf.RoundToInt(uv.y * 8192f),
                    nx = Mathf.RoundToInt(n.x * 64f), ny = Mathf.RoundToInt(n.y * 64f), nz = Mathf.RoundToInt(n.z * 64f),
                };
                if (!corners.TryGetValue(key, out int index))
                {
                    index = outPositions.Count;
                    corners.Add(key, index);
                    outPositions.Add(vertices[t.v[j]].p.ToVector3());
                    outUv.Add(uv);
                    outNormals.Add(n);
                }
                perSubmesh[t.submesh].Add(index);
            }
        }

        var mesh = new Mesh { name = source.name + "_Simplified" };
        if (outPositions.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(outPositions);
        if (hasUv) mesh.SetUVs(0, outUv);
        mesh.subMeshCount = perSubmesh.Length;
        for (int s = 0; s < perSubmesh.Length; s++) mesh.SetTriangles(perSubmesh[s], s, false);
        if (hasNormals) mesh.SetNormals(outNormals);
        else mesh.RecalculateNormals();
        if (hasUv) mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Triangles in a mesh, without allocating index arrays.</summary>
    public static int TriangleCount(Mesh mesh)
    {
        if (mesh == null) return 0;
        long total = 0;
        for (int i = 0; i < mesh.subMeshCount; i++) total += mesh.GetIndexCount(i) / 3;
        return (int)total;
    }
}
