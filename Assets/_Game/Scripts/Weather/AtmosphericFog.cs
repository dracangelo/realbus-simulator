using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Fog that Unity's own fog cannot draw, as one pass on the camera after the
/// opaque scene (so the rain, the windscreen and the UI stay crisp on top):
///
///  • Ground fog: a shallow layer lying on the road, densest at the surface and
///    thinning within a couple of metres. Every pixel is fogged by the amount of
///    that layer its line of sight passes through, worked out exactly for an
///    exponential layer, so the road ahead and the foot of every building vanish
///    while rooftops and the sky above stay clear.
///  • Light in the fog: the headlamps and the nearest street lamps (registered
///    with <see cref="RegisterLight"/>) light up the fog they shine through, so
///    their beams show. A short march along each view ray sums the light the fog
///    scatters back toward the camera.
///
/// FogController feeds and enables it; it is off (costing nothing) in clear air.
/// Needs the depth texture, which the camera already renders.
/// </summary>
[RequireComponent(typeof(Camera))]
[DisallowMultipleComponent]
public class AtmosphericFog : MonoBehaviour
{
    public const string ShaderName = "Hidden/RealBus/AtmosphericFog";
    public const string ShaderResource = "Shaders/RealBusAtmosphericFog";
    const int MaxLights = 4;

    [Header("Fed by FogController")]
    [Range(0f, 1f)] public float groundFog;
    [Tooltip("Distance fog visibility, metres: the fog the beams shine through.")]
    public float visibility = 2000f;
    [Range(0f, 1f), Tooltip("How strongly lamps light the fog (night, low visibility).")]
    public float lightBeams;

    [Header("Ground fog")]
    [Tooltip("Height over which the layer thins to a third, metres.")]
    public float layerHeight = 1.8f;
    [Tooltip("Extinction at the road surface in the thickest ground fog, per metre.")]
    public float surfaceDensity = 0.11f;

    [Header("Beams")]
    public int beamSteps = 16;
    [Tooltip("How far along a view ray the beams are summed, metres.")]
    public float beamRange = 70f;
    public float beamStrength = 3f;

    static readonly List<Light> lights = new List<Light>();

    /// <summary>A lamp whose light should show in fog (headlamps, street lamps). Spot lights only.</summary>
    public static void RegisterLight(Light light)
    {
        if (light != null && !lights.Contains(light)) lights.Add(light);
    }

    public static void UnregisterLight(Light light) => lights.Remove(light);

    /// <summary>
    /// Optical depth of the ground layer along a ray: density <paramref name="surfaceDensity"/>
    /// at the ground falling by e every <paramref name="layerHeight"/> metres up, from an
    /// eye <paramref name="eyeHeight"/> above the ground, for <paramref name="length"/> metres
    /// in a direction rising by <paramref name="dirY"/> per metre. Same sum as the shader.
    /// </summary>
    public static float LayerOpticalDepth(float surfaceDensity, float layerHeight, float eyeHeight, float dirY, float length)
    {
        float h = Mathf.Max(0.05f, layerHeight);
        float atEye = surfaceDensity * Mathf.Exp(-Mathf.Max(0f, eyeHeight) / h);
        float k = dirY / h;
        if (Mathf.Abs(k) < 1e-4f) return atEye * length;
        return atEye * (1f - Mathf.Exp(-k * length)) / k;
    }

    Camera cam;
    Material material;
    float groundLevel;
    float nextGroundProbe;
    readonly RaycastHit[] hits = new RaycastHit[8];
    readonly Vector4[] lightPos = new Vector4[MaxLights], lightDir = new Vector4[MaxLights], lightColour = new Vector4[MaxLights];
    readonly Vector3[] corners = new Vector3[4];
    readonly List<(float distance, Light light)> nearest = new List<(float, Light)>();

    static readonly int FrustumRaysId = Shader.PropertyToID("_FrustumRays");
    static readonly int GroundId = Shader.PropertyToID("_Ground");
    static readonly int FogColourId = Shader.PropertyToID("_FogColour");
    static readonly int BeamId = Shader.PropertyToID("_Beam");
    static readonly int LightPosId = Shader.PropertyToID("_LightPos");
    static readonly int LightDirId = Shader.PropertyToID("_LightDir");
    static readonly int LightColourId = Shader.PropertyToID("_LightColour");
    static readonly int LightCountId = Shader.PropertyToID("_LightCount");

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        cam.depthTextureMode |= DepthTextureMode.Depth;
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }

    bool EnsureMaterial()
    {
        if (material != null) return true;
        Shader shader = Resources.Load<Shader>(ShaderResource);
        if (shader == null) shader = Shader.Find(ShaderName);
        if (shader == null || !shader.isSupported) return false;
        material = new Material(shader) { name = "Atmospheric Fog (runtime)", hideFlags = HideFlags.DontSave };
        return true;
    }

    void Update()
    {
        // The road under the camera, as the base of the layer. The lowest hit
        // below, so the bus floor under a cockpit camera is not taken for it.
        if (Time.unscaledTime < nextGroundProbe) return;
        nextGroundProbe = Time.unscaledTime + 0.25f;
        Vector3 eye = transform.position;
        int count = Physics.RaycastNonAlloc(eye + Vector3.up * 0.5f, Vector3.down, hits, 40f, ~0, QueryTriggerInteraction.Ignore);
        float lowest = float.PositiveInfinity;
        for (int i = 0; i < count; i++) lowest = Mathf.Min(lowest, hits[i].point.y);
        groundLevel = float.IsPositiveInfinity(lowest) ? eye.y - 2f : lowest;
    }

    [ImageEffectOpaque]
    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (!EnsureMaterial())
        {
            Graphics.Blit(source, destination);
            return;
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), cam.farClipPlane, Camera.MonoOrStereoscopicEye.Mono, corners);
        Transform t = cam.transform;
        var rays = Matrix4x4.zero;
        rays.SetRow(0, t.TransformVector(corners[0]));   // bottom left
        rays.SetRow(1, t.TransformVector(corners[3]));   // bottom right
        rays.SetRow(2, t.TransformVector(corners[1]));   // top left
        rays.SetRow(3, t.TransformVector(corners[2]));   // top right
        material.SetMatrix(FrustumRaysId, rays);

        material.SetVector(GroundId, new Vector4(groundLevel, Mathf.Max(0.1f, layerHeight), surfaceDensity * Mathf.Clamp01(groundFog), 0f));
        material.SetColor(FogColourId, RenderSettings.fogColor);

        bool lowQuality = QualitySettings.GetQualityLevel() == 0;
        int steps = lowQuality || lightBeams <= 0.005f ? 0 : Mathf.Clamp(beamSteps, 4, 48);
        int lightCount = steps > 0 ? GatherLights(t.position) : 0;
        // Extinction of the distance fog: visibility is where about 95% of the light is gone.
        float sigma = 3f / Mathf.Max(5f, visibility);
        material.SetVector(BeamId, new Vector4(steps, Mathf.Max(5f, beamRange), sigma, beamStrength * lightBeams));
        material.SetInt(LightCountId, lightCount);
        material.SetVectorArray(LightPosId, lightPos);
        material.SetVectorArray(LightDirId, lightDir);
        material.SetVectorArray(LightColourId, lightColour);

        Graphics.Blit(source, destination, material);
    }

    int GatherLights(Vector3 eye)
    {
        nearest.Clear();
        for (int i = lights.Count - 1; i >= 0; i--)
        {
            Light light = lights[i];
            if (light == null) { lights.RemoveAt(i); continue; }
            if (!light.isActiveAndEnabled || light.type != LightType.Spot || light.intensity <= 0.01f) continue;
            float distance = (light.transform.position - eye).sqrMagnitude;
            if (distance > (beamRange + light.range) * (beamRange + light.range)) continue;
            nearest.Add((distance, light));
        }
        nearest.Sort((a, b) => a.distance.CompareTo(b.distance));
        int count = Mathf.Min(MaxLights, nearest.Count);
        for (int i = 0; i < MaxLights; i++)
        {
            if (i >= count) { lightColour[i] = Vector4.zero; continue; }
            Light light = nearest[i].light;
            Transform lt = light.transform;
            float outer = Mathf.Cos(light.spotAngle * 0.5f * Mathf.Deg2Rad);
            float inner = Mathf.Cos(Mathf.Max(1f, light.innerSpotAngle) * 0.5f * Mathf.Deg2Rad);
            Color c = light.color.linear * light.intensity;
            lightPos[i] = new Vector4(lt.position.x, lt.position.y, lt.position.z, Mathf.Max(1f, light.range));
            lightDir[i] = new Vector4(lt.forward.x, lt.forward.y, lt.forward.z, outer);
            lightColour[i] = new Vector4(c.r, c.g, c.b, Mathf.Max(inner, outer + 0.001f));
        }
        return count;
    }
}
