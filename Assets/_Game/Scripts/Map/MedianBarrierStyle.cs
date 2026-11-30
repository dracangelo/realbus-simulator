using UnityEngine;

/// <summary>
/// Measured, road-ready form of the imported concrete median barrier.
///
/// The source FBX (<c>Resources/BussimAssets/road_fbarrier1</c>) was authored with
/// its length along local X, its pivot through the middle of the block, and an
/// Autodesk Interactive material whose texture paths point outside the imported
/// folder. Instantiating it raw therefore sank half the barrier under the tarmac,
/// laid it across the road instead of along it, and rendered it flat grey. This
/// measures the prefab once and supplies the rotation, ground offset, continuous
/// piece spacing and concrete surface the road builder needs.
/// </summary>
public sealed class MedianBarrierStyle
{
    /// <summary>Material produced by <c>RoadBarrierImporter</c> from the pack's own concrete maps.</summary>
    public const string MaterialResourcePath = "BarriersGenerated/ConcreteBarrier";

    /// <summary>Length of one barrier segment along the road, in metres.</summary>
    public float length = 2.4f;

    /// <summary>Height of one barrier segment in metres.</summary>
    public float height = .9f;

    /// <summary>Distance from the prefab pivot down to the bottom of the block.</summary>
    public float bottomOffset = .44f;

    /// <summary>Yaw that turns the prefab's long axis onto the travel direction.</summary>
    public Quaternion axisRotation = Quaternion.Euler(0f, 90f, 0f);

    static Material sharedMaterial;
    static bool attemptedMaterial;

    /// <summary>
    /// Measures a barrier prefab. Costs one instantiate per road build; the result
    /// is cached by the road builder. Safe in EditMode and at runtime.
    /// </summary>
    public static MedianBarrierStyle Measure(GameObject prefab)
    {
        var style = new MedianBarrierStyle();
        if (prefab == null) return style;

        GameObject sample = Object.Instantiate(prefab);
        sample.name = "__MedianBarrierMeasure";
        sample.hideFlags = HideFlags.HideAndDontSave;
        sample.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        // Measuring must not flash a second barrier at the map origin for a frame.
        // Renderer bounds remain valid on an inactive hierarchy.
        sample.SetActive(false);
        try
        {
            Renderer[] renderers = sample.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds bounds = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;
                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!hasBounds) return style;

            Vector3 size = bounds.size;
            style.height = Mathf.Max(.1f, size.y);
            style.bottomOffset = Mathf.Max(0f, -bounds.min.y);
            // The pack exports the barrier running along local X. LookRotation puts
            // local +Z on the travel direction, so a quarter turn is required. A
            // later re-export along Z is detected instead of being turned sideways.
            if (size.x >= size.z)
            {
                style.axisRotation = Quaternion.Euler(0f, 90f, 0f);
                style.length = Mathf.Max(.4f, size.x);
            }
            else
            {
                style.axisRotation = Quaternion.identity;
                style.length = Mathf.Max(.4f, size.z);
            }
        }
        finally
        {
            DestroySafe(sample);
        }
        return style;
    }

    /// <summary>
    /// Distance between piece centres. The configured value is treated as a
    /// maximum: several metres between 2.4 m blocks left a picket-fence of gaps,
    /// so pieces are packed at their own length instead.
    /// </summary>
    public float EffectiveSpacing(float requestedSpacing)
    {
        float cap = length * .98f;
        if (requestedSpacing <= .05f) return cap;
        return Mathf.Clamp(requestedSpacing, .35f, cap);
    }

    /// <summary>
    /// Signed lateral offset from the OSM centreline. A two-way way is one ribbon
    /// carrying both directions, so its median is the centreline itself. A one-way
    /// way represents a single carriageway, so the barrier stands just beyond its
    /// outer edge where a safety barrier belongs.
    /// </summary>
    public static float LateralOffset(bool twoWay, bool drivesOnLeft, int directionSign, float roadWidth)
    {
        if (twoWay) return 0f;
        float medianSide = -TrafficLane.SideSign(drivesOnLeft) * (directionSign < 0 ? -1f : 1f);
        return medianSide * (Mathf.Max(0f, roadWidth) * .5f + .35f);
    }

    /// <summary>
    /// Replaces only those materials that have no albedo. An FBX that eventually
    /// ships its own concrete map keeps it; the current raw resource import (whose
    /// texture paths do not resolve under Resources) gets the pack material
    /// created by the editor importer, or a procedural concrete fallback.
    /// </summary>
    public void ApplyAppearance(GameObject instance)
    {
        if (instance == null) return;
        Material material = ResolveMaterial();
        if (material == null) return;

        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null) continue;
            Material[] materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0)
            {
                renderer.sharedMaterial = material;
                continue;
            }

            bool changed = false;
            for (int m = 0; m < materials.Length; m++)
            {
                if (materials[m] != null && materials[m].mainTexture != null) continue;
                materials[m] = material;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = materials;
        }
    }

    static Material ResolveMaterial()
    {
        if (attemptedMaterial) return sharedMaterial;
        attemptedMaterial = true;
        sharedMaterial = Resources.Load<Material>(MaterialResourcePath);
        if (sharedMaterial == null)
            sharedMaterial = BuildFallbackMaterial();
        return sharedMaterial;
    }

    /// <summary>
    /// Editor-free concrete surface. A player build made before the material asset
    /// exists still gets a textured block rather than the flat grey source material.
    /// </summary>
    static Material BuildFallbackMaterial()
    {
        Shader shader = BuiltInShaders.Lit;
        if (shader == null) return null;

        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "ConcreteBarrierSurface",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cloud = Mathf.PerlinNoise(x * .17f + 3.1f, y * .17f + 7.7f);
                float grain = Mathf.Repeat(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f, 1f);
                byte tone = (byte)Mathf.Clamp(152f + cloud * 52f + grain * 12f, 0f, 255f);
                pixels[y * size + x] = new Color32(tone, (byte)Mathf.Max(0, tone - 3), (byte)Mathf.Max(0, tone - 9), 255);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);

        var material = new Material(shader)
        {
            name = "Concrete Barrier (generated)",
            hideFlags = HideFlags.DontSave
        };
        material.mainTexture = texture;
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .16f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        return material;
    }

    static void DestroySafe(Object target)
    {
        if (target == null) return;
        if (Application.isPlaying) Object.Destroy(target);
        else Object.DestroyImmediate(target);
    }
}
