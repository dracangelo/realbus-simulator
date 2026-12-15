#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Item = StreetFurnitureCatalog.Item;

/// <summary>
/// Builds <see cref="StreetFurnitureCatalog"/> from the street-light, road-sign,
/// modular-kit and road packs under <c>Assets/unity models</c>:
///
/// <list type="bullet">
/// <item>street-lights/streetlightpoles: single- and double-arm poles with their
///   PBR and emission maps (main streets and medians).</item>
/// <item>Resources/StreetLights (STREET+LIGHT+1): the tall single and double
///   highway masts, dressed in the pack's bare-metal texture.</item>
/// <item>citymodel Component_3_1: the crossbar double lamp (tertiary streets).</item>
/// <item>road/modular-kit: the regulatory and warning sign set, cones, jersey
///   blocks and bollards.</item>
/// <item>road signs (already generated): 40 and 50 limits, keep-left, parking.</item>
/// <item>road/Cinematic roads pack: the crash-barrier steel for guardrails.</item>
/// </list>
///
/// Every prefab gets its own baked mesh under Resources/StreetFurniture/Meshes:
/// the source FBXs are git-ignored, so a prefab that pointed into one would be
/// empty on a fresh clone. Baking also normalises each model: foot at the
/// origin, lamp arm along +X, sign face toward -Z, real-world height.
/// </summary>
public static class StreetFurnitureImporter
{
    const string Output = "Assets/_Game/Resources/StreetFurniture";
    const string MeshOutput = Output + "/Meshes";
    const string MaterialOutput = Output + "/Materials";
    const string CatalogPath = "Assets/_Game/Resources/StreetFurnitureCatalog.asset";
    const string ReportPath = "Assets/_Game/Generated/STREET_FURNITURE.md";

    const string PolesFbx = "Assets/unity models/street-lights/streetlightpoles/StreetLightPoles.fbx";
    const string PoleTextures = "Assets/unity models/street-lights/streetlightpoles/Textures";
    const string HighwayFbx = "Assets/Resources/StreetLights/StreetLight.fbx";
    const string HighwayTexture = "Assets/unity models/street-lights/streetlight/TexturesCom_MetalBare0174_1_S.jpg";
    const string CityLampPrefab = "Assets/_Game/Resources/CityPackGenerated/Props/Component_3_1.prefab";
    const string KitFbx = "Assets/unity models/road/modular-kit-city-builder-starter-kit/modular kit city build v2.fbx";
    const string KitAtlas = "Assets/unity models/road/modular-kit-city-builder-starter-kit/modularkit.png";
    const string SignPrefabs = "Assets/_Game/Resources/RoadSignsGenerated";
    const string RailAlbedo = "Assets/unity models/road/Cinematic roads pack/Curve road/Textures/TexturesCom_Metal_SteelBattered_1K_albedo.tif";
    const string RailNormal = "Assets/unity models/road/Cinematic roads pack/Curve road/Textures/TexturesCom_Metal_SteelBattered_1K_normal.tif";

    // Modular kit pieces, identified from a rendered contact sheet of the kit.
    static readonly (string child, Item item, float height)[] KitPieces =
    {
        ("modular kit36", Item.SignStop, 2.7f),
        ("modular kit37", Item.SignSpeed30, 2.7f),
        ("modular kit39", Item.SignNoOvertaking, 2.7f),
        ("modular kit41", Item.SignTurnRight, 2.7f),
        ("modular kit47", Item.SignNoRightTurn, 2.7f),
        ("modular kit48", Item.SignTurnLeft, 2.7f),
        ("modular kit49", Item.SignNoLeftTurn, 2.7f),
        ("modular kit50", Item.SignTrafficSignalsAhead, 2.7f),
        ("modular kit52", Item.SignMerge, 2.7f),
        ("modular kit53", Item.SignTwoWay, 2.7f),
        ("modular kit54", Item.SignAnimals, 2.7f),
        ("modular kit55", Item.SignBendRight, 2.7f),
        ("modular kit56", Item.SignSlippery, 2.7f),
        ("modular kit57", Item.SignUnevenRoad, 2.7f),
        ("modular kit58", Item.SignHump, 2.7f),
        ("modular kit59", Item.SignRoadWorks, 2.7f),
        ("modular kit60", Item.SignGiveWay, 2.7f),
        ("modular kit61", Item.SignRoundabout, 2.7f),
        ("modular kit62", Item.Cone, .72f),
        ("modular kit26", Item.JerseyBarrier, .82f),
        ("modular kit19", Item.Bollard, .95f),
    };

    // The older sign set already has normalised prefabs (face toward -Z).
    static readonly (string prefab, Item item)[] PackSigns =
    {
        ("traffic_sign5", Item.SignSpeed40),
        ("traffic_sign8", Item.SignSpeed50),
        ("traffic_sign4", Item.SignKeepLeft),
        ("traffic_sign7", Item.SignNoParking),
        ("traffic_sign2", Item.SignParking),
    };

    [InitializeOnLoadMethod]
    static void QueueInitialBuild()
    {
        EditorApplication.delayCall += () =>
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (AssetDatabase.LoadAssetAtPath<StreetFurnitureCatalog>(CatalogPath) == null && File.Exists(PolesFbx)) Build();
        };
    }

    [MenuItem("Tools/RealBus/Setup/Build Street Furniture")]
    public static void Build()
    {
        EnsureFolder(Output);
        EnsureFolder(MeshOutput);
        EnsureFolder(MaterialOutput);
        CapTextures();

        var report = new StringBuilder("# Street furniture\n\n");
        report.AppendLine("Generated by `Tools > RealBus > Setup > Build Street Furniture` (`StreetFurnitureImporter`). Placement is `StreetFurnitureLayout`; streaming and night lighting are `StreetFurnitureStreamer`.\n");
        report.AppendLine("| Item | Source | Height | Triangles | Lamp heads |\n|---|---|---:|---:|---:|");

        var glass = LampGlassMaterial();
        var entries = new List<StreetFurnitureCatalog.Entry>();

        // ── Lamps ────────────────────────────────────────────────────────────
        var poles = AssetDatabase.LoadAssetAtPath<GameObject>(PolesFbx);
        if (poles != null)
        {
            AddLamp(entries, report, glass, Item.LampSingleArm, poles, "Single_arm", PoleMaterial("Single-arm street light pole", "single_arm"), 8f, false);
            AddLamp(entries, report, glass, Item.LampDoubleArm, poles, "Double_arm", PoleMaterial("Double-arm street light pole", "double-arm"), 9f, true);
        }
        var highway = AssetDatabase.LoadAssetAtPath<GameObject>(HighwayFbx);
        if (highway != null)
        {
            var steel = GalvanisedMaterial();
            AddLamp(entries, report, glass, Item.LampHighwaySingle, highway, "Cylinder.007", steel, 11f, false);
            AddLamp(entries, report, glass, Item.LampHighwayDouble, highway, "Cylinder", steel, 12f, true);
        }
        var cityLamp = AssetDatabase.LoadAssetAtPath<GameObject>(CityLampPrefab);
        if (cityLamp != null) AddLamp(entries, report, glass, Item.LampCityDouble, cityLamp, null, null, 9.2f, true);

        // ── Signs and roadside props ─────────────────────────────────────────
        var kit = AssetDatabase.LoadAssetAtPath<GameObject>(KitFbx);
        if (kit != null)
        {
            var atlas = KitMaterial();
            foreach (var (child, item, height) in KitPieces)
                AddProp(entries, report, item, kit, child, atlas, height, kitSign: StreetFurnitureCatalog.IsSign(item));
        }
        foreach (var (prefab, item) in PackSigns)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{SignPrefabs}/{prefab}.prefab");
            // Scaled to the kit's 2.7 m post, so a 50 board and a STOP board
            // on the same street stand at the same height.
            if (source != null) AddProp(entries, report, item, source, null, null, 2.8f, kitSign: false);
        }

        var catalog = AssetDatabase.LoadAssetAtPath<StreetFurnitureCatalog>(CatalogPath);
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<StreetFurnitureCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
        }
        catalog.entries = entries.ToArray();
        catalog.guardrailMaterial = GuardrailMaterial();
        catalog.lampGlassMaterial = glass;
        catalog.lightPoolMaterial = LightPoolMaterial();
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();

        report.AppendLine();
        report.AppendLine("Not used, and why:\n");
        report.AppendLine("- `road/mainroad/Road.fbx` — a fixed 390 × 420 m demo town (1.56 M triangles) whose roads cannot follow OSM streets; its billboard textures are film posters, which the game must not ship as advertising.");
        report.AppendLine("- `road/Cinematic roads pack` meshes — three fixed 110 m road pieces. Their crash-barrier steel is used for the procedural guardrail, which bends with the road; the 15 400-triangle barrier mesh itself cannot.");
        report.AppendLine("- `road signs/road signs/ROAD+SIGNS.fbx` — a 1.06 M-triangle sign showroom (10 600 triangles per bolt); the kit and the light sign set cover the same signs.");
        report.AppendLine("- `road/PBR Texture/1.FBX` — a 172 MB scene; its worn city-street asphalt and forest-ground textures are used as road surfaces.");
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report.ToString());
        AssetDatabase.ImportAsset(ReportPath);
        Debug.Log($"[StreetFurniture] Built {entries.Count} items into {CatalogPath}");
    }

    // ── Lamps ────────────────────────────────────────────────────────────────

    static void AddLamp(List<StreetFurnitureCatalog.Entry> entries, StringBuilder report, Material glass, Item item,
        GameObject source, string child, Material material, float targetHeight, bool twoHeads)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(source) ?? Object.Instantiate(source);
        try
        {
            instance.transform.position = Vector3.zero;
            GameObject piece = Isolate(instance, child);
            if (piece == null) { Debug.LogWarning($"[StreetFurniture] {item}: '{child}' not found"); return; }

            var vertices = WorldVertices(piece);
            if (vertices.Count == 0) return;
            if (!StreetFurnitureCatalog.MeasureLamp(vertices, twoHeads, out Vector3 foot, out Vector3 arm, out List<Vector3> heads, out float height)) return;

            float scale = targetHeight / height;
            Quaternion turn = Quaternion.FromToRotation(arm, Vector3.right);
            Matrix4x4 normalise = Matrix4x4.Scale(Vector3.one * scale) * Matrix4x4.Rotate(turn) * Matrix4x4.Translate(-foot);
            for (int i = 0; i < heads.Count; i++) heads[i] = normalise.MultiplyPoint3x4(heads[i]);

            var root = new GameObject(item.ToString());
            try
            {
                int triangles = Bake(piece, normalise, material, root.transform, item.ToString());
                for (int i = 0; i < heads.Count; i++) AddGlass(root.transform, heads[i], glass, i);
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Output}/{item}.prefab");
                entries.Add(new StreetFurnitureCatalog.Entry { item = item, prefab = prefab, lampHeads = heads.ToArray(), height = targetHeight, triangles = triangles });
                report.AppendLine($"| {item} | `{Path.GetFileName(AssetDatabase.GetAssetPath(source))}`{(child != null ? $" / {child}" : "")} | {targetHeight:0.0} m | {triangles} | {heads.Count} |");
            }
            finally { Object.DestroyImmediate(root); }
        }
        finally { Object.DestroyImmediate(instance); }
    }

    static void AddGlass(Transform root, Vector3 head, Material glass, int index)
    {
        var lens = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        lens.name = $"LampGlass{index}";
        Object.DestroyImmediate(lens.GetComponent<Collider>());
        lens.transform.SetParent(root, false);
        lens.transform.localPosition = head + Vector3.down * .04f;
        lens.transform.localScale = new Vector3(.62f, .1f, .34f);
        var renderer = lens.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = glass;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    // ── Props and signs ──────────────────────────────────────────────────────

    static void AddProp(List<StreetFurnitureCatalog.Entry> entries, StringBuilder report, Item item, GameObject source,
        string child, Material material, float targetHeight, bool kitSign)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(source) ?? Object.Instantiate(source);
        try
        {
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            GameObject piece = Isolate(instance, child);
            if (piece == null) { Debug.LogWarning($"[StreetFurniture] {item}: '{child}' not found"); return; }
            var vertices = WorldVertices(piece);
            if (vertices.Count == 0) return;
            Bounds bounds = new Bounds(vertices[0], Vector3.zero);
            foreach (var v in vertices) bounds.Encapsulate(v);

            float scale = targetHeight > 0f ? targetHeight / Mathf.Max(.01f, bounds.size.y) : 1f;
            // The catalog convention is a face toward -Z. The kit's plates face
            // -X after import and the older sign set's face +X (both checked on
            // rendered contact sheets), so each is turned a quarter the other way.
            Quaternion turn = kitSign ? Quaternion.Euler(0f, -90f, 0f)
                : StreetFurnitureCatalog.IsSign(item) ? Quaternion.Euler(0f, 90f, 0f)
                : Quaternion.identity;
            if (!kitSign && item == Item.JerseyBarrier)
                turn = bounds.size.x > bounds.size.z ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            Vector3 foot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            Matrix4x4 normalise = Matrix4x4.Scale(Vector3.one * scale) * Matrix4x4.Rotate(turn) * Matrix4x4.Translate(-foot);

            var root = new GameObject(item.ToString());
            try
            {
                int triangles = Bake(piece, normalise, material, root.transform, item.ToString());
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Output}/{item}.prefab");
                float height = bounds.size.y * scale;
                entries.Add(new StreetFurnitureCatalog.Entry { item = item, prefab = prefab, height = height, triangles = triangles });
                report.AppendLine($"| {item} | `{Path.GetFileName(AssetDatabase.GetAssetPath(source))}`{(child != null ? $" / {child}" : "")} | {height:0.0} m | {triangles} | — |");
            }
            finally { Object.DestroyImmediate(root); }
        }
        finally { Object.DestroyImmediate(instance); }
    }

    // ── Mesh baking ──────────────────────────────────────────────────────────

    /// <summary>Keeps only <paramref name="child"/> (or the whole model) active and returns it.</summary>
    static GameObject Isolate(GameObject instance, string child)
    {
        if (string.IsNullOrEmpty(child)) return instance;
        Transform found = FindDeep(instance.transform, child);
        if (found == null) return null;
        foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            if (!renderer.transform.IsChildOf(found)) renderer.enabled = false;
        return found.gameObject;
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            var hit = FindDeep(child, name);
            if (hit != null) return hit;
        }
        return null;
    }

    static List<Vector3> WorldVertices(GameObject piece)
    {
        var list = new List<Vector3>();
        foreach (var filter in piece.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            if (filter.sharedMesh == null || renderer == null || !renderer.enabled) continue;
            Matrix4x4 m = filter.transform.localToWorldMatrix;
            foreach (var v in filter.sharedMesh.vertices) list.Add(m.MultiplyPoint3x4(v));
        }
        return list;
    }

    /// <summary>
    /// Bakes every enabled renderer under <paramref name="piece"/> into one mesh
    /// asset (one submesh per material), transformed by <paramref name="normalise"/>,
    /// and attaches it to <paramref name="root"/>. Returns the triangle count.
    /// </summary>
    static int Bake(GameObject piece, Matrix4x4 normalise, Material overrideMaterial, Transform root, string name)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var byMaterial = new Dictionary<Material, List<int>>();
        var order = new List<Material>();

        foreach (var filter in piece.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            Mesh mesh = filter.sharedMesh;
            if (mesh == null || renderer == null || !renderer.enabled) continue;
            Matrix4x4 m = normalise * filter.transform.localToWorldMatrix;
            Matrix4x4 n = m.inverse.transpose;
            bool flip = m.determinant < 0f;
            int baseIndex = vertices.Count;
            var srcV = mesh.vertices; var srcN = mesh.normals; var srcUv = mesh.uv;
            for (int i = 0; i < srcV.Length; i++)
            {
                vertices.Add(m.MultiplyPoint3x4(srcV[i]));
                normals.Add(srcN.Length == srcV.Length ? n.MultiplyVector(srcN[i]).normalized : Vector3.up);
                uvs.Add(srcUv.Length == srcV.Length ? srcUv[i] : Vector2.zero);
            }
            var materials = renderer.sharedMaterials;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                Material material = overrideMaterial != null ? overrideMaterial
                    : materials.Length > 0 ? materials[Mathf.Min(s, materials.Length - 1)] : null;
                if (material == null) material = GalvanisedMaterial();
                if (!byMaterial.TryGetValue(material, out var list)) { list = new List<int>(); byMaterial[material] = list; order.Add(material); }
                var tris = mesh.GetTriangles(s);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    list.Add(baseIndex + tris[t]);
                    list.Add(baseIndex + tris[flip ? t + 2 : t + 1]);
                    list.Add(baseIndex + tris[flip ? t + 1 : t + 2]);
                }
            }
        }

        var baked = new Mesh { name = name, indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        baked.SetVertices(vertices);
        baked.SetNormals(normals);
        baked.SetUVs(0, uvs);
        baked.subMeshCount = order.Count;
        int triangles = 0;
        for (int s = 0; s < order.Count; s++) { baked.SetTriangles(byMaterial[order[s]], s); triangles += byMaterial[order[s]].Count / 3; }
        baked.RecalculateBounds();
        baked.RecalculateTangents();
        baked.Optimize();

        string meshPath = $"{MeshOutput}/{name}.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        if (existing != null) { EditorUtility.CopySerialized(baked, existing); Object.DestroyImmediate(baked); baked = existing; }
        else AssetDatabase.CreateAsset(baked, meshPath);

        var body = new GameObject("Body");
        body.transform.SetParent(root, false);
        body.AddComponent<MeshFilter>().sharedMesh = baked;
        var bodyRenderer = body.AddComponent<MeshRenderer>();
        bodyRenderer.sharedMaterials = order.ToArray();
        bodyRenderer.shadowCastingMode = ShadowCastingMode.On;
        return triangles;
    }

    // ── Materials ────────────────────────────────────────────────────────────

    static Material PoleMaterial(string folder, string prefix)
    {
        string dir = $"{PoleTextures}/{folder}";
        EnsureNormalMap($"{dir}/{prefix}_Normal.jpg");
        var material = SaveMaterial($"Lamp_{prefix.Replace("-", "_")}", BuiltInShaders.Lit);
        material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{prefix}_BaseColor.jpg"));
        material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{prefix}_Normal.jpg"));
        material.EnableKeyword("_NORMALMAP");
        material.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{prefix}_Emission.jpg"));
        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        // Off by day; StreetFurnitureStreamer raises it on runtime copies at dusk.
        material.SetColor("_EmissionColor", Color.black);
        material.SetFloat("_Metallic", .55f);
        material.SetFloat("_Glossiness", .42f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material GalvanisedMaterial()
    {
        var material = SaveMaterial("Lamp_Galvanised", BuiltInShaders.Lit);
        material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(HighwayTexture));
        material.SetColor("_Color", new Color(.78f, .8f, .82f));
        material.SetFloat("_Metallic", .6f);
        material.SetFloat("_Glossiness", .48f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material KitMaterial()
    {
        var material = SaveMaterial("Kit_Atlas", BuiltInShaders.Lit);
        material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(KitAtlas));
        material.SetFloat("_Metallic", .1f);
        material.SetFloat("_Glossiness", .35f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material GuardrailMaterial()
    {
        EnsureNormalMap(RailNormal);
        var material = SaveMaterial("Guardrail_Steel", BuiltInShaders.Lit);
        material.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(RailAlbedo));
        material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(RailNormal));
        material.EnableKeyword("_NORMALMAP");
        material.SetColor("_Color", new Color(.86f, .88f, .9f));
        material.SetFloat("_Metallic", .7f);
        material.SetFloat("_Glossiness", .5f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material LampGlassMaterial()
    {
        var material = SaveMaterial("Lamp_Glass", BuiltInShaders.Lit);
        material.SetColor("_Color", new Color(.92f, .9f, .84f));
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Glossiness", .85f);
        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        material.SetColor("_EmissionColor", Color.black);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material LightPoolMaterial()
    {
        var shader = Shader.Find("RealBus/LightPool");
        if (shader == null) return null;
        var material = SaveMaterial("Lamp_LightPool", shader);
        material.SetColor("_Color", new Color(1f, .84f, .62f));
        material.SetFloat("_Intensity", 0f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SaveMaterial(string name, Shader shader)
    {
        string path = $"{MaterialOutput}/{name}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        else if (material.shader != shader) material.shader = shader;
        return material;
    }

    // ── Import settings ──────────────────────────────────────────────────────

    /// <summary>The pole maps are 4096²; streets read them at a few hundred pixels.</summary>
    static void CapTextures()
    {
        var paths = new List<string> { KitAtlas, HighwayTexture, RailAlbedo, RailNormal };
        if (Directory.Exists(PoleTextures))
            paths.AddRange(Directory.GetFiles(PoleTextures, "*.jpg", SearchOption.AllDirectories).Select(p => p.Replace('\\', '/')));
        foreach (string path in paths)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;
            int cap = path == KitAtlas ? 2048 : 1024;
            if (importer.maxTextureSize <= cap) continue;
            importer.maxTextureSize = cap;
            importer.SaveAndReimport();
        }
    }

    static void EnsureNormalMap(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null || importer.textureType == TextureImporterType.NormalMap) return;
        importer.textureType = TextureImporterType.NormalMap;
        importer.SaveAndReimport();
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    /// <summary>Batch entry point: builds the catalog and exits.</summary>
    public static void BuildBatch()
    {
        try { Build(); EditorApplication.Exit(0); }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }
}
#endif
