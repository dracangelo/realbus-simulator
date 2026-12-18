using UnityEngine;
using UnityEngine.Rendering;

/// <summary>What a vehicle's lamps show: brake lights, indicators and hazards.</summary>
public interface ITrafficLampSource
{
    bool IsBraking { get; }
    /// <summary>-1 indicating left, +1 right, 0 not indicating.</summary>
    int TurnSignal { get; }
    bool Hazards { get; }
}

/// <summary>Small emissive rear lamps make slowing and night traffic legible without adding realtime lights.</summary>
[DisallowMultipleComponent]
public class TrafficVehicleLamps : MonoBehaviour
{
    static readonly Color LensColor = new Color(0.22f, 0.012f, 0.008f);
    static readonly Color BrakeEmission = new Color(1f, 0.025f, 0.01f);
    static readonly Color IndicatorColor = new Color(1f, 0.55f, 0.05f);
    static Material sharedMaterial;
    static Material indicatorMaterial;
    static Material reflectionMaterial;
    static readonly Color ReflectionColor = new Color(1f, 0.07f, 0.035f);

    ITrafficLampSource source;
    MeshRenderer lampRenderer;
    MaterialPropertyBlock propertyBlock;
    // Amber corner lenses, one renderer per side, switched on only for the lit
    // half of each flash: a car that is not signalling costs nothing extra.
    MeshRenderer leftIndicator, rightIndicator;
    float blinkOffset;
    // Red streaks the rear lamps leave on a wet road, one per lamp.
    MeshRenderer leftReflection, rightReflection;
    MaterialPropertyBlock reflectionBlock;
    float shownReflection = -1f;
    // Where the rear lenses are, in the vehicle's local space, for the streaks.
    float lampSideOffset, lampLocalY, lampRearZ, bodyBottomY;

    void Awake()
    {
        source = GetComponent<ITrafficLampSource>();
    }

    /// <summary>Builds two rear lenses from the measured dimensions of the traffic model.</summary>
    public void Configure(float widthMeters, float lengthMeters)
    {
        if (lampRenderer == null)
        {
            var lamps = new GameObject("Traffic Rear Lamps");
            lamps.transform.SetParent(transform, false);
            var filter = lamps.AddComponent<MeshFilter>();
            lampRenderer = lamps.AddComponent<MeshRenderer>();
            filter.sharedMesh = BuildLensMesh(widthMeters, lengthMeters);
            lampRenderer.sharedMaterial = GetSharedMaterial();
            lampRenderer.shadowCastingMode = ShadowCastingMode.Off;
            lampRenderer.receiveShadows = false;
            propertyBlock = new MaterialPropertyBlock();
        }

        lampRenderer.enabled = true;
        SetBrightness(0f);

        if (leftReflection == null && lampSideOffset > 0f)
        {
            if (reflectionMaterial == null) reflectionMaterial = WetReflections.NewMaterial("Traffic Lamp Reflection", ReflectionColor);
            float lampHeight = Mathf.Max(0.3f, lampLocalY - bodyBottomY);
            leftReflection = WetReflections.Create(transform, new Vector3(-lampSideOffset, bodyBottomY + 0.05f, lampRearZ), lampHeight, reflectionMaterial, "Traffic Lamp Reflection L");
            rightReflection = WetReflections.Create(transform, new Vector3(lampSideOffset, bodyBottomY + 0.05f, lampRearZ), lampHeight, reflectionMaterial, "Traffic Lamp Reflection R");
            reflectionBlock = new MaterialPropertyBlock();
        }
        shownReflection = -1f;

        if (leftIndicator == null)
        {
            leftIndicator = BuildIndicator("Traffic Indicator L", -1f, widthMeters, lengthMeters);
            rightIndicator = BuildIndicator("Traffic Indicator R", 1f, widthMeters, lengthMeters);
            blinkOffset = Random.Range(0f, .6f);
        }
        leftIndicator.enabled = false;
        rightIndicator.enabled = false;
    }

    MeshRenderer BuildIndicator(string name, float side, float widthMeters, float lengthMeters)
    {
        var lenses = new GameObject(name);
        lenses.transform.SetParent(transform, false);
        lenses.AddComponent<MeshFilter>().sharedMesh = BuildIndicatorMesh(side, widthMeters, lengthMeters);
        var renderer = lenses.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = GetIndicatorMaterial();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        return renderer;
    }

    /// <summary>Lit lenses for a signal state and flash phase: (left, right).</summary>
    public static (bool left, bool right) IndicatorLamps(int signal, bool hazards, bool phaseOn)
        => (phaseOn && (hazards || signal < 0), phaseOn && (hazards || signal > 0));

    void Update()
    {
        if (lampRenderer == null) return;

        if (source == null) source = GetComponent<ITrafficLampSource>();
        bool active = source is Behaviour behaviour ? behaviour != null && behaviour.enabled : source != null;
        bool braking = active && source.IsBraking;
        float night = TimeOfDaySystem.Instance != null
            ? TimeOfDaySystem.Instance.ArtificialLightFactor : 0f;
        SetBrightness(Mathf.Max(Mathf.Clamp01(night) * 0.12f, braking ? 1f : 0f));
        UpdateReflections(night, braking);

        if (leftIndicator == null) return;
        int signal = 0;
        bool hazards = false;
        if (active) { signal = source.TurnSignal; hazards = source.Hazards; }
        var (left, right) = IndicatorLamps(signal, hazards,
            (signal != 0 || hazards) && LightSystem.BlinkPhase(Time.time + blinkOffset));
        if (leftIndicator.enabled != left) leftIndicator.enabled = left;
        if (rightIndicator.enabled != right) rightIndicator.enabled = right;
    }

    /// <summary>
    /// Brightness of a rear lamp's streak on a wet road: the tail lamps' glow at
    /// night, much brighter under braking, day or night.
    /// </summary>
    public static float ReflectionIntensity(float night01, bool braking)
        => braking ? 1.6f : 0.55f * Mathf.Clamp01(night01);

    void UpdateReflections(float night, bool braking)
    {
        if (leftReflection == null || rightReflection == null) return;
        float intensity = WetReflections.RoadShowsReflections(RoadConditions.Current) ? ReflectionIntensity(night, braking) : 0f;
        bool show = intensity > 0.02f;
        if (leftReflection.enabled != show) { leftReflection.enabled = show; rightReflection.enabled = show; }
        if (!show || Mathf.Abs(intensity - shownReflection) < 0.02f) return;
        shownReflection = intensity;
        reflectionBlock.SetFloat("_Intensity", intensity);
        leftReflection.SetPropertyBlock(reflectionBlock);
        rightReflection.SetPropertyBlock(reflectionBlock);
    }

    void SetBrightness(float brightness)
    {
        if (lampRenderer == null) return;
        if (propertyBlock == null) propertyBlock = new MaterialPropertyBlock();
        propertyBlock.Clear();
        if (sharedMaterial != null && sharedMaterial.HasProperty("_EmissionColor"))
            propertyBlock.SetColor("_EmissionColor", BrakeEmission * brightness * 2f);
        if (sharedMaterial != null && !sharedMaterial.HasProperty("_EmissionColor"))
            propertyBlock.SetColor("_Color", Color.Lerp(LensColor, BrakeEmission, brightness));
        lampRenderer.SetPropertyBlock(propertyBlock);
    }

    void OnDestroy()
    {
        // Only the generated lens meshes are ours to destroy; the reflection
        // streaks use Unity's built-in quad.
        foreach (var renderer in new[] { lampRenderer, leftIndicator, rightIndicator })
        {
            if (renderer == null) continue;
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
        }
    }

    /// <summary>A front and a rear amber lens at one side's corners.</summary>
    Mesh BuildIndicatorMesh(float side, float widthMeters, float lengthMeters)
    {
        MeasureBody(out Vector3 center, out float height);
        float lensW = Mathf.Clamp(widthMeters * 0.07f, 0.08f, 0.16f);
        float lensH = Mathf.Clamp(height * 0.06f, 0.05f, 0.09f);
        float x = side * Mathf.Max(lensW, widthMeters * 0.43f);
        float rearY = center.y - Mathf.Max(0.05f, height * 0.13f) + lensH * 1.2f;
        float frontY = center.y - Mathf.Max(0.05f, height * 0.12f);
        float half = Mathf.Max(0.8f, lengthMeters * 0.47f);
        float rearZ = center.z - half - 0.03f;
        float frontZ = center.z + half + 0.03f;
        float w = lensW * .5f, h = lensH * .5f;

        var mesh = new Mesh { name = "Traffic Indicator Lenses" };
        mesh.vertices = new[]
        {
            new Vector3(x - w, rearY - h, rearZ), new Vector3(x - w, rearY + h, rearZ),
            new Vector3(x + w, rearY + h, rearZ), new Vector3(x + w, rearY - h, rearZ),
            new Vector3(x - w, frontY - h, frontZ), new Vector3(x - w, frontY + h, frontZ),
            new Vector3(x + w, frontY + h, frontZ), new Vector3(x + w, frontY - h, frontZ),
        };
        mesh.normals = new[]
        {
            Vector3.back, Vector3.back, Vector3.back, Vector3.back,
            Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
        };
        // The rear lens faces backward (clockwise seen from behind); the front one
        // is wound the other way so it faces forward.
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6 }, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    void MeasureBody(out Vector3 center, out float height)
    {
        Bounds bounds = default;
        bool hasBounds = false;
        foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
        {
            if (candidate == null || candidate == lampRenderer || candidate == leftIndicator || candidate == rightIndicator ||
                candidate == leftReflection || candidate == rightReflection) continue;
            if (!hasBounds) { bounds = candidate.bounds; hasBounds = true; }
            else bounds.Encapsulate(candidate.bounds);
        }
        center = hasBounds ? transform.InverseTransformPoint(bounds.center) : Vector3.zero;
        height = hasBounds ? bounds.size.y : 1.4f;
    }

    static Material GetIndicatorMaterial()
    {
        if (indicatorMaterial != null) return indicatorMaterial;
        Shader shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) return null;
        indicatorMaterial = new Material(shader) { name = "Traffic Indicator Material", color = IndicatorColor };
        if (indicatorMaterial.HasProperty("_EmissionColor"))
        {
            indicatorMaterial.EnableKeyword("_EMISSION");
            indicatorMaterial.SetColor("_EmissionColor", IndicatorColor * 2.4f);
        }
        return indicatorMaterial;
    }

    Mesh BuildLensMesh(float widthMeters, float lengthMeters)
    {
        Bounds bounds = default;
        bool hasBounds = false;
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer candidate = renderers[i];
            if (candidate == null || candidate.gameObject == lampRenderer.gameObject ||
                candidate == leftReflection || candidate == rightReflection) continue;
            if (!hasBounds) { bounds = candidate.bounds; hasBounds = true; }
            else bounds.Encapsulate(candidate.bounds);
        }

        Vector3 center = hasBounds ? transform.InverseTransformPoint(bounds.center) : Vector3.zero;
        float height = hasBounds ? bounds.size.y : 1.4f;
        float lampY = center.y - Mathf.Max(0.05f, height * 0.13f);
        float lampWidth = Mathf.Clamp(widthMeters * 0.10f, 0.10f, 0.24f);
        float lampHeight = Mathf.Clamp(height * 0.075f, 0.055f, 0.11f);
        float sideOffset = Mathf.Max(lampWidth * 1.1f, widthMeters * 0.31f);
        float rearZ = center.z - Mathf.Max(0.8f, lengthMeters * 0.47f) - 0.025f;
        lampSideOffset = sideOffset;
        lampLocalY = lampY;
        lampRearZ = rearZ;
        bodyBottomY = center.y - height * 0.5f;

        var mesh = new Mesh { name = "Traffic Rear Lamp Lenses" };
        mesh.vertices = new[]
        {
            new Vector3(-sideOffset - lampWidth * .5f, lampY - lampHeight * .5f, rearZ),
            new Vector3(-sideOffset - lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3(-sideOffset + lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3(-sideOffset + lampWidth * .5f, lampY - lampHeight * .5f, rearZ),
            new Vector3( sideOffset - lampWidth * .5f, lampY - lampHeight * .5f, rearZ),
            new Vector3( sideOffset - lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3( sideOffset + lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3( sideOffset + lampWidth * .5f, lampY - lampHeight * .5f, rearZ)
        };
        mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                          Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        mesh.subMeshCount = 1;
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 }, 0);
        mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back,
                               Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        mesh.RecalculateBounds();
        return mesh;
    }

    static Material GetSharedMaterial()
    {
        if (sharedMaterial != null) return sharedMaterial;
        Shader shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) return null;

        sharedMaterial = new Material(shader) { name = "Traffic Rear Lamp Material" };
        if (sharedMaterial.HasProperty("_Color")) sharedMaterial.SetColor("_Color", LensColor);
        if (sharedMaterial.HasProperty("_EmissionColor"))
        {
            sharedMaterial.EnableKeyword("_EMISSION");
            sharedMaterial.SetColor("_EmissionColor", Color.black);
        }
        return sharedMaterial;
    }
}
