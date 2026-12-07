using UnityEngine;

[DisallowMultipleComponent]
public class VehiclePolishEffects : MonoBehaviour
{
    public BusController bus;
    public ParticleSystem exhaust, roadDust, rainSpray;
    Light[] brakeLights;
    Light[] reverseLights;
    Material[] brakeLampMaterials;
    Material[] reverseLampMaterials;

    void Awake()
    {
        if (bus == null) bus = GetComponent<BusController>();
        if (exhaust == null) exhaust = CreateEffect("Exhaust", new Vector3(0f, 0.65f, -5.5f), new Color(0.25f, 0.25f, 0.25f, 0.35f));
        if (roadDust == null) roadDust = CreateEffect("Road Dust", new Vector3(0f, 0.35f, -3.2f), new Color(0.55f, 0.46f, 0.34f, 0.35f));
        if (rainSpray == null) rainSpray = CreateEffect("Rain Spray", new Vector3(0f, 0.25f, -3.2f), new Color(0.65f, 0.78f, 0.86f, 0.32f));
        BuildRearLamps();
    }

    void Update()
    {
        if (bus == null) return;
        SetRate(exhaust, Mathf.Lerp(2f, 22f, Mathf.Clamp01(bus.throttleInput)));
        RoadSurfaceDetector detector = bus.GetComponent<RoadSurfaceDetector>();
        bool dirt = detector != null && detector.perWheelRoadTypes != null && detector.perWheelRoadTypes.Length > 0 && detector.perWheelRoadTypes[0] == RoadSurfaceDetector.RoadType.Dirt;
        float movement = Mathf.InverseLerp(4f, 45f, bus.currentSpeedKmh);
        float rain = WeatherSystem.Instance != null ? WeatherSystem.Instance.weatherIntensity : 0f;
        SetRate(roadDust, dirt ? movement * 35f * (1f - rain) : 0f);
        SetRate(rainSpray, movement * rain * 48f);

        bool braking = bus.brakeInput > 0.05f || bus.ParkingBrakeActive || bus.ServiceBrakeInterlock;
        bool reversing = bus.transmissionData != null && bus.transmissionData.currentGear < 0;
        float tail = TimeOfDaySystem.Instance != null ? TimeOfDaySystem.Instance.ArtificialLightFactor : 0f;
        SetRearLampState(braking, reversing, tail);
    }

    void BuildRearLamps()
    {
        float halfWidth = Mathf.Max(0.65f, bus != null ? bus.vehicleWidth * 0.37f : 0.95f);
        float rearZ = -(bus != null ? bus.vehicleLength * 0.44f : 5.3f);
        float lampY = 1.55f;
        brakeLights = new Light[2];
        brakeLampMaterials = new Material[2];
        reverseLights = new Light[2];
        reverseLampMaterials = new Material[2];

        for (int side = 0; side < 2; side++)
        {
            float x = side == 0 ? -halfWidth : halfWidth;
            CreateLamp("BrakeTailLamp_" + side, new Vector3(x, lampY, rearZ),
                new Color(1f, 0.025f, 0.01f), 7f, out brakeLights[side], out brakeLampMaterials[side]);
            float reverseX = x * 0.48f;
            CreateLamp("ReverseLamp_" + side, new Vector3(reverseX, lampY - 0.015f, rearZ + 0.025f),
                new Color(0.78f, 0.9f, 1f), 5f, out reverseLights[side], out reverseLampMaterials[side]);
        }
    }

    void CreateLamp(string label, Vector3 localPosition, Color color, float range,
        out Light lamp, out Material material)
    {
        GameObject lens = GameObject.CreatePrimitive(PrimitiveType.Cube);
        lens.name = label;
        lens.transform.SetParent(transform, false);
        lens.transform.localPosition = localPosition;
        lens.transform.localScale = new Vector3(0.2f, 0.11f, 0.055f);
        var collider = lens.GetComponent<Collider>();
        if (collider != null) Destroy(collider);

        var renderer = lens.GetComponent<Renderer>();
        Shader shader = Shader.Find("Standard");
        material = shader != null ? new Material(shader) : null;
        if (material != null)
        {
            material.color = color;
            if (material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.black);
            }
            renderer.sharedMaterial = material;
        }

        lamp = lens.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.color = color;
        lamp.range = range;
        lamp.intensity = 0f;
        lamp.shadows = LightShadows.None;
        lamp.enabled = false;
    }

    void SetRearLampState(bool braking, bool reversing, float tailFactor)
    {
        float brakeGlow = braking ? 1f : Mathf.Clamp01(tailFactor) * 0.12f;
        SetLampPair(brakeLights, brakeLampMaterials, new Color(1f, 0.025f, 0.01f), brakeGlow);
        SetLampPair(reverseLights, reverseLampMaterials, new Color(0.78f, 0.9f, 1f), reversing ? 0.8f : 0f);
    }

    static void SetLampPair(Light[] lights, Material[] materials, Color color, float brightness)
    {
        if (lights == null) return;
        bool active = brightness > 0.005f;
        for (int i = 0; i < lights.Length; i++)
        {
            Light lamp = lights[i];
            if (lamp != null)
            {
                if (lamp.enabled != active) lamp.enabled = active;
                float intensity = brightness * (color.r > color.b ? 1.1f : 0.7f);
                if (Mathf.Abs(lamp.intensity - intensity) > 0.01f) lamp.intensity = intensity;
            }
            if (materials != null && i < materials.Length && materials[i] != null && materials[i].HasProperty("_EmissionColor"))
                materials[i].SetColor("_EmissionColor", color * brightness * 2f);
        }
    }

    void OnDestroy()
    {
        DestroyLampMaterials(brakeLampMaterials);
        DestroyLampMaterials(reverseLampMaterials);
    }

    static void DestroyLampMaterials(Material[] materials)
    {
        if (materials == null) return;
        for (int i = 0; i < materials.Length; i++)
            if (materials[i] != null) Destroy(materials[i]);
    }

    ParticleSystem CreateEffect(string label, Vector3 localPosition, Color tint)
    {
        GameObject o = new GameObject(label); o.transform.SetParent(transform, false); o.transform.localPosition = localPosition;
        ParticleSystem p = o.AddComponent<ParticleSystem>();
        var main = p.main; main.startLifetime = 0.8f; main.startSpeed = 1.5f; main.startSize = 0.18f; main.startColor = tint; main.maxParticles = 80; main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = p.emission; emission.rateOverTime = 0f;
        var shape = p.shape; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 18f; shape.radius = 0.3f;
        return p;
    }

    static void SetRate(ParticleSystem p, float rate) { if (p == null) return; var emission = p.emission; emission.rateOverTime = rate; }
}
