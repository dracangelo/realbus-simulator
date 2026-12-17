using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The streaks lights leave on a wet road (RealBus/WetReflection): street lamps
/// and the tail and brake lamps of traffic. One quad per lamp, set at the lamp's
/// foot with its Y scale the lamp's height; the shader lays it along the line
/// to the camera every frame and lights it from the road's wetness and puddles,
/// so nothing here runs per frame.
/// </summary>
public static class WetReflections
{
    public const string ShaderName = "RealBus/WetReflection";
    public const string ShaderResource = "Shaders/RealBusWetReflection";

    /// <summary>Reaches past the fade-out distance, so a streak is not culled when the lamp's foot is off screen.</summary>
    const float BoundsSize = 340f;

    static Shader shader;

    public static Shader Shader
    {
        get
        {
            if (shader == null) shader = Resources.Load<Shader>(ShaderResource);
            if (shader == null) shader = Shader.Find(ShaderName);
            return shader;
        }
    }

    /// <summary>
    /// Where on the ground a lamp's reflection lies, in metres from the lamp's
    /// foot toward the eye: a lamp at height H seen from height Hc at horizontal
    /// distance D reflects D·H/(H+Hc) out. The shader centres the streak here.
    /// </summary>
    public static float MirrorDistance(float lampHeight, float eyeHeight, float distance)
    {
        float h = Mathf.Max(0.2f, lampHeight), eye = Mathf.Max(0.3f, eyeHeight);
        return Mathf.Max(0.5f, distance) * h / (h + eye);
    }

    /// <summary>Whether the road shows reflections at all: wet, and not under snow.</summary>
    public static bool RoadShowsReflections(RoadConditions.RoadWeather road)
        => road.wetness > 0.05f && road.snowCover < 0.6f;

    /// <summary>A material for a group of lamps that share colour and brightness; instanced.</summary>
    public static Material NewMaterial(string label, Color colour, float intensity = 0f)
    {
        Shader s = Shader;
        if (s == null || !s.isSupported) return null;
        var material = new Material(s) { name = label, enableInstancing = true };
        material.SetColor("_Color", colour);
        material.SetFloat("_Intensity", intensity);
        return material;
    }

    /// <summary>
    /// A streak for a lamp whose foot is at <paramref name="localFoot"/> under
    /// <paramref name="parent"/>, <paramref name="localLampHeight"/> above the road
    /// in the parent's units. Starts disabled.
    /// </summary>
    public static MeshRenderer Create(Transform parent, Vector3 localFoot, float localLampHeight, Material material, string label)
    {
        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        if (quad == null || material == null) return null;
        var go = new GameObject(label);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localFoot;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = new Vector3(1f, Mathf.Max(0.05f, localLampHeight), 1f);
        go.AddComponent<MeshFilter>().sharedMesh = quad;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.allowOcclusionWhenDynamic = false;
        renderer.localBounds = new Bounds(Vector3.zero, new Vector3(BoundsSize, 2f, BoundsSize));
        renderer.enabled = false;
        return renderer;
    }
}
