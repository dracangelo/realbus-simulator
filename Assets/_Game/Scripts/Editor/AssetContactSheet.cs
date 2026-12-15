#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Batch-only check of the generated street furniture: renders every prefab in
/// Resources/StreetFurniture from local -Z into one labelled contact sheet. Every
/// sign must show its face (not its back or its edge) and every lamp must reach
/// to the right (+X); a pack swapped in the importer is checked the same way.
/// Run with <c>-executeMethod AssetContactSheet.RunBatch</c>; writes
/// furniture.png and furniture.txt under REALBUS_SHEET_DIR (default /tmp/realbus-sheets).
/// </summary>
public static class AssetContactSheet
{
    const int Cell = 192;

    public static void RunBatch()
    {
        string dir = System.Environment.GetEnvironmentVariable("REALBUS_SHEET_DIR");
        if (string.IsNullOrEmpty(dir)) dir = "/tmp/realbus-sheets";
        Directory.CreateDirectory(dir);
        try
        {
            var items = new List<(string, bool, int)>();
            foreach (string file in Directory.GetFiles("Assets/_Game/Resources/StreetFurniture", "*.prefab"))
                items.Add((file.Replace('\\', '/'), false, 0));
            items.Sort();
            Sheet(dir, "furniture", items.ToArray(), front: true);
        }
        finally
        {
            EditorApplication.Exit(0);
        }
    }

    static void Sheet(string dir, string name, (string path, bool children, int minTris)[] sources, bool front = false)
    {
        var shots = new List<(Texture2D, string)>();
        foreach (var (path, children, minTris) in sources)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null) { Debug.LogWarning($"SHEET missing {path}"); continue; }
            var root = Object.Instantiate(asset);
            root.transform.position = Vector3.zero;
            try
            {
                if (!children)
                {
                    shots.Add((Render(root, front), $"{Path.GetFileName(path)} {Describe(root)}"));
                    continue;
                }
                var kids = new List<Transform>();
                foreach (Transform child in root.transform) kids.Add(child);
                foreach (var kid in kids)
                {
                    if (shots.Count >= 70) break;
                    if (Triangles(kid.gameObject) < minTris || Triangles(kid.gameObject) == 0) continue;
                    foreach (var other in kids) other.gameObject.SetActive(other == kid);
                    shots.Add((Render(kid.gameObject, front), $"{Path.GetFileName(path)}/{kid.name} {Describe(kid.gameObject)}"));
                }
            }
            finally { Object.DestroyImmediate(root); }
        }
        if (shots.Count == 0) return;
        if (shots.Count > 70) shots.RemoveRange(70, shots.Count - 70);
        int columns = Mathf.Min(10, shots.Count);
        int rows = Mathf.CeilToInt(shots.Count / (float)columns);
        var sheet = new Texture2D(columns * Cell, rows * Cell, TextureFormat.RGB24, false);
        var index = new StringBuilder();
        for (int i = 0; i < shots.Count; i++)
        {
            int cx = i % columns, cy = rows - 1 - i / columns;
            sheet.SetPixels(cx * Cell, cy * Cell, Cell, Cell, shots[i].Item1.GetPixels());
            index.AppendLine($"{i} (row {i / columns}, col {i % columns}): {shots[i].Item2}");
            Object.DestroyImmediate(shots[i].Item1);
        }
        sheet.Apply();
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), sheet.EncodeToPNG());
        File.WriteAllText(Path.Combine(dir, name + ".txt"), index.ToString());
        Object.DestroyImmediate(sheet);
        Debug.Log($"SHEET wrote {name} ({shots.Count} cells)");
    }

    static string Describe(GameObject go)
    {
        if (!TryBounds(go, out var b)) return "(no renderers)";
        var mats = new HashSet<string>();
        foreach (var r in go.GetComponentsInChildren<Renderer>(false))
            foreach (var m in r.sharedMaterials) if (m != null) mats.Add(m.name + (m.mainTexture != null ? "[" + m.mainTexture.name + "]" : "[-]"));
        return $"size={b.size.x:0.00}x{b.size.y:0.00}x{b.size.z:0.00} center={b.center.x:0.0},{b.center.y:0.0},{b.center.z:0.0} tris={Triangles(go)} mats={string.Join(",", mats)}";
    }

    static int Triangles(GameObject go)
    {
        int t = 0;
        foreach (var f in go.GetComponentsInChildren<MeshFilter>(false)) if (f.sharedMesh != null) t += (int)(f.sharedMesh.triangles.Length / 3);
        foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>(false)) if (s.sharedMesh != null) t += s.sharedMesh.triangles.Length / 3;
        return t;
    }

    static bool TryBounds(GameObject go, out Bounds bounds)
    {
        bounds = default; bool has = false;
        foreach (var r in go.GetComponentsInChildren<Renderer>(false))
        {
            if (!has) { bounds = r.bounds; has = true; } else bounds.Encapsulate(r.bounds);
        }
        return has;
    }

    static Texture2D Render(GameObject go, bool front)
    {
        var camGo = new GameObject("SheetCamera");
        var lightGo = new GameObject("SheetLight");
        var rt = RenderTexture.GetTemporary(Cell, Cell, 24, RenderTextureFormat.ARGB32);
        var tex = new Texture2D(Cell, Cell, TextureFormat.RGB24, false);
        try
        {
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.55f, .55f, .58f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(.62f, .72f, .82f);
            cam.targetTexture = rt;
            if (!TryBounds(go, out var b)) b = new Bounds(go.transform.position, Vector3.one);
            float radius = Mathf.Max(.1f, b.extents.magnitude);
            cam.fieldOfView = 30f;
            cam.nearClipPlane = radius * .01f;
            cam.farClipPlane = radius * 10f;
            Vector3 dir = front ? new Vector3(.15f, .12f, -1f).normalized : new Vector3(-.8f, .55f, -1f).normalized;
            cam.transform.position = b.center + dir * radius / Mathf.Sin(cam.fieldOfView * .5f * Mathf.Deg2Rad);
            cam.transform.LookAt(b.center);
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, Cell, Cell), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            return tex;
        }
        finally
        {
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(lightGo);
        }
    }
}
#endif
