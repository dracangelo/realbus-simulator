using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Steel W-beam guardrail along motorways, motorway slip roads and bridges,
/// generated to follow the road (the pack's barrier is a fixed 114 m straight
/// piece and cannot bend). The beam and its posts are one mesh per way, in the
/// pack's battered-steel material.
///
/// The rail opens wherever another road's surface comes within reach, so slip
/// roads and junctions are never walled off. It is visual only: the road
/// builder's kerb colliders already stop the bus at the edge.
/// </summary>
public static class GuardrailBuilder
{
    /// <summary>Distance of the rail face beyond the asphalt edge.</summary>
    public const float Setback = 0.5f;
    public const float SampleSpacing = 3f;
    public const float PostSpacing = 4f;
    public const float MinimumRun = 8f;
    /// <summary>How close another road may come before the rail opens for it.</summary>
    public const float JunctionClearance = 1.5f;

    // W-beam cross-section: (offset away from the road, height). Two ridges toward traffic.
    static readonly Vector2[] Front =
    {
        new(0.05f, 0.80f), new(0f, 0.74f), new(0.06f, 0.64f), new(0f, 0.54f), new(0.05f, 0.48f)
    };
    const float BackOffset = 0.08f;

    public static bool Wants(OSMWay way)
    {
        if (way == null || !way.IsRoad()) return false;
        string highway = way.GetRoadType();
        if (highway == "motorway" || highway == "motorway_link") return true;
        if (way.tags != null && way.tags.TryGetValue("bridge", out var bridge) && bridge != "no")
            return StreetFurnitureLayout.Rank(highway) >= 1;
        return false;
    }

    /// <summary>Builds the rail for one way under <paramref name="parent"/>. Returns null when nothing is built.</summary>
    public static GameObject Build(Transform parent, IList<Vector3> points, OSMWay way, float roadWidth,
        RoadSurfaceIndex surface, Material material)
    {
        if (!Wants(way) || points == null || points.Count < 2 || material == null) return null;
        Mesh mesh = BuildMesh(points, roadWidth, way.id, surface);
        if (mesh == null) return null;

        var go = new GameObject("Guardrail");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.On;
        renderer.receiveShadows = true;
        return go;
    }

    /// <summary>The rail mesh for both sides of a way, in the points' space. Pure apart from the surface lookup.</summary>
    public static Mesh BuildMesh(IList<Vector3> points, float roadWidth, long wayId, RoadSurfaceIndex surface)
    {
        var samples = Resample(points, SampleSpacing);
        if (samples.Count < 2) return null;

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        float offset = roadWidth * 0.5f + Setback;

        for (int side = -1; side <= 1; side += 2)
        {
            // Rail line and the outward unit vector at each sample.
            var rail = new List<Vector3>(samples.Count);
            var outward = new List<Vector3>(samples.Count);
            var open = new List<bool>(samples.Count);
            for (int i = 0; i < samples.Count; i++)
            {
                Vector3 join = OSMRoadMeshBuilder.RoadJoinOffset(samples, i, offset) * side;
                Vector3 p = samples[i] + join;
                rail.Add(p);
                outward.Add(join.normalized);
                open.Add(surface != null && surface.Contains(p, JunctionClearance, wayId));
            }

            // Continuous closed runs, each long enough to read as a barrier.
            int start = -1;
            for (int i = 0; i <= rail.Count; i++)
            {
                bool closed = i < rail.Count && !open[i];
                if (closed && start < 0) start = i;
                if (closed || start < 0) continue;
                int end = i - 1;
                if (end > start && RunLength(rail, start, end) >= MinimumRun)
                    AddRun(rail, outward, start, end, side, vertices, normals, uvs, triangles);
                start = -1;
            }
        }

        if (vertices.Count == 0) return null;
        var mesh = new Mesh { name = $"Guardrail_{wayId}" };
        if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    /// <summary>The polyline with extra points so no step is longer than <paramref name="spacing"/>.</summary>
    public static List<Vector3> Resample(IList<Vector3> points, float spacing)
    {
        var result = new List<Vector3>();
        if (points == null || points.Count == 0) return result;
        result.Add(points[0]);
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 a = points[i - 1], b = points[i];
            Vector3 flat = b - a; flat.y = 0f;
            float length = flat.magnitude;
            if (length < 0.05f) continue;
            int steps = Mathf.Max(1, Mathf.CeilToInt(length / spacing));
            for (int s = 1; s <= steps; s++) result.Add(Vector3.Lerp(a, b, s / (float)steps));
        }
        return result;
    }

    static float RunLength(List<Vector3> rail, int start, int end)
    {
        float length = 0f;
        for (int i = start + 1; i <= end; i++) length += Vector3.Distance(rail[i - 1], rail[i]);
        return length;
    }

    static void AddRun(List<Vector3> rail, List<Vector3> outward, int start, int end, int side,
        List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs, List<int> triangles)
    {
        // Beam faces: four front strips (the W), the flat back, and the top lip.
        float along = 0f;
        var distance = new float[end - start + 1];
        for (int i = start + 1; i <= end; i++) distance[i - start] = distance[i - start - 1] + Vector3.Distance(rail[i - 1], rail[i]);

        for (int strip = 0; strip < Front.Length - 1; strip++)
            AddStrip(rail, outward, start, end, distance, Front[strip], Front[strip + 1], side, towardRoad: true,
                0.1f + strip * 0.1f, vertices, normals, uvs, triangles);
        AddStrip(rail, outward, start, end, distance, new Vector2(BackOffset, 0.48f), new Vector2(BackOffset, 0.80f), side,
            towardRoad: false, 0.55f, vertices, normals, uvs, triangles);
        AddStrip(rail, outward, start, end, distance, new Vector2(BackOffset, 0.80f), Front[0], side,
            towardRoad: false, 0.9f, vertices, normals, uvs, triangles);

        // Posts behind the beam.
        float total = distance[distance.Length - 1];
        for (along = 1f; along <= total - 0.5f; along += PostSpacing)
        {
            int i = start;
            while (i < end - 1 && distance[i + 1 - start] < along) i++;
            float segment = Mathf.Max(1e-4f, distance[i + 1 - start] - distance[i - start]);
            float t = Mathf.Clamp01((along - distance[i - start]) / segment);
            Vector3 foot = Vector3.Lerp(rail[i], rail[i + 1], t);
            Vector3 dir = rail[i + 1] - rail[i]; dir.y = 0f; dir.Normalize();
            Vector3 outDir = Vector3.Lerp(outward[i], outward[i + 1], t).normalized;
            AddPost(foot + outDir * (BackOffset + 0.08f), dir, outDir, vertices, normals, uvs, triangles);
        }
    }

    static void AddStrip(List<Vector3> rail, List<Vector3> outward, int start, int end, float[] distance,
        Vector2 a, Vector2 b, int side, bool towardRoad, float v, List<Vector3> vertices, List<Vector3> normals,
        List<Vector2> uvs, List<int> triangles)
    {
        // Normal of the profile edge in (outward, up) space: toward the road for the
        // W face, away from it for the back, straight up for the top lip.
        Vector2 e = b - a;
        Vector2 n2 = Mathf.Abs(e.y) < 1e-4f ? Vector2.up : new Vector2(e.y, -e.x).normalized;
        if (Mathf.Abs(e.y) >= 1e-4f && (towardRoad ? n2.x > 0f : n2.x < 0f)) n2 = -n2;

        int first = vertices.Count;
        for (int i = start; i <= end; i++)
        {
            Vector3 o = outward[i];
            Vector3 pa = rail[i] + o * a.x + Vector3.up * a.y;
            Vector3 pb = rail[i] + o * b.x + Vector3.up * b.y;
            Vector3 normal = (o * n2.x + Vector3.up * n2.y).normalized;
            vertices.Add(pa); vertices.Add(pb);
            normals.Add(normal); normals.Add(normal);
            float u = distance[i - start] / 2f;
            uvs.Add(new Vector2(u, v)); uvs.Add(new Vector2(u, v + 0.08f));
        }

        for (int i = 0; i < end - start; i++)
        {
            int p0 = first + i * 2, p1 = p0 + 1, p2 = p0 + 2, p3 = p0 + 3;
            // Wind each quad so its front matches the normal chosen above.
            Vector3 n = normals[p0];
            Vector3 cross = Vector3.Cross(vertices[p1] - vertices[p0], vertices[p2] - vertices[p0]);
            if (Vector3.Dot(cross, n) >= 0f) { triangles.Add(p0); triangles.Add(p1); triangles.Add(p2); triangles.Add(p2); triangles.Add(p1); triangles.Add(p3); }
            else { triangles.Add(p0); triangles.Add(p2); triangles.Add(p1); triangles.Add(p2); triangles.Add(p3); triangles.Add(p1); }
        }
    }

    static void AddPost(Vector3 foot, Vector3 along, Vector3 outward, List<Vector3> vertices, List<Vector3> normals,
        List<Vector2> uvs, List<int> triangles)
    {
        Vector3 x = along * 0.05f, z = outward * 0.075f, top = Vector3.up * 0.74f, low = Vector3.down * 0.1f;
        void Face(Vector3 centre, Vector3 u, Vector3 w, Vector3 normal)
        {
            int first = vertices.Count;
            vertices.Add(centre - u - w); vertices.Add(centre + u - w); vertices.Add(centre + u + w); vertices.Add(centre - u + w);
            for (int k = 0; k < 4; k++) normals.Add(normal);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0.05f, 0f)); uvs.Add(new Vector2(0.05f, 0.4f)); uvs.Add(new Vector2(0f, 0.4f));
            Vector3 cross = Vector3.Cross(vertices[first + 1] - vertices[first], vertices[first + 2] - vertices[first]);
            if (Vector3.Dot(cross, normal) >= 0f) { triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2); triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3); }
            else { triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 1); triangles.Add(first); triangles.Add(first + 3); triangles.Add(first + 2); }
        }
        Vector3 mid = foot + (top + low) * 0.5f;
        Vector3 half = (top - low) * 0.5f;
        Face(mid - z, x, half, -outward);
        Face(mid + z, x, half, outward);
        Face(mid - x, z, half, -along);
        Face(mid + x, z, half, along);
        Face(foot + top, x, z, Vector3.up);
    }
}
