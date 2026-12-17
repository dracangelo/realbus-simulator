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

    [Header("Headlamps")]
    [Tooltip("Spot intensity of the dipped beam at full darkness.")]
    public float headlampIntensity = 2.2f;
    public float headlampRange = 60f;
    public Color headlampColor = new Color(1f, 0.95f, 0.86f);
    Light headlampBeam;
    Material headlampLensMaterial;
    // The model's own headlamp materials, lit in place of generated lenses.
    readonly System.Collections.Generic.List<Material> modelLampMaterials = new System.Collections.Generic.List<Material>();
    float headlampLevel;
    bool headlampsBuilt;

    void Awake()
    {
        if (bus == null) bus = GetComponent<BusController>();
        if (exhaust == null) exhaust = CreateEffect("Exhaust", new Vector3(0f, 0.65f, -5.5f), new Color(0.25f, 0.25f, 0.25f, 0.35f));
        if (roadDust == null) roadDust = CreateEffect("Road Dust", new Vector3(0f, 0.35f, -3.2f), new Color(0.55f, 0.46f, 0.34f, 0.35f));
        if (rainSpray == null) rainSpray = CreateEffect("Rain Spray", new Vector3(0f, 0.25f, -3.2f), new Color(0.65f, 0.78f, 0.86f, 0.32f));
        BuildRearLamps();
        // The player's bus gets wipers; they build themselves the first time it rains.
        if (bus != null && GetComponent<BusWipers>() == null) gameObject.AddComponent<BusWipers>().bus = bus;
        // ...and rain on the windscreen for them to clear.
        if (bus != null && GetComponent<WindscreenRain>() == null) gameObject.AddComponent<WindscreenRain>().bus = bus;
    }

    void Update()
    {
        if (bus == null) return;
        SetRate(exhaust, Mathf.Lerp(2f, 22f, Mathf.Clamp01(bus.throttleInput)));
        RoadSurfaceDetector detector = bus.GetComponent<RoadSurfaceDetector>();
        bool dirt = detector != null && detector.perWheelRoadTypes != null && detector.perWheelRoadTypes.Length > 0 && detector.perWheelRoadTypes[0] == RoadSurfaceDetector.RoadType.Dirt;
        float movement = Mathf.InverseLerp(4f, 45f, bus.currentSpeedKmh);
        // Spray comes off the water on the road, not out of the sky: none on a dry
        // road under a grey sky, still some on a soaked road after the rain stops,
        // and a burst through a puddle.
        if (friction == null) friction = bus.GetComponent<RoadSurfaceFrictionController>();
        RoadConditions.RoadWeather road = friction != null ? friction.roadWeather : RoadConditions.Current;
        float puddle = friction != null ? friction.PuddleUnderWheels : 0f;
        float spray = SprayAmount(road.wetness, road.standingWater, puddle);
        SetRate(roadDust, dirt ? movement * 35f * (1f - Mathf.Clamp01(road.wetness)) : 0f);
        SetRate(rainSpray, movement * spray * 60f);

        bool braking = bus.brakeInput > 0.05f || bus.ParkingBrakeActive || bus.ServiceBrakeInterlock;
        bool reversing = bus.transmissionData != null && bus.transmissionData.currentGear < 0;
        float tail = TimeOfDaySystem.Instance != null ? TimeOfDaySystem.Instance.ArtificialLightFactor : 0f;
        SetRearLampState(braking, reversing, tail);
        UpdateHeadlamps(tail);
    }

    RoadSurfaceFrictionController friction;

    /// <summary>0..1 how much spray the tyres throw up from the water on the road.</summary>
    public static float SprayAmount(float wetness, float standingWater, float puddle)
        => Mathf.Clamp01(0.25f * Mathf.Clamp01(wetness) + 0.55f * Mathf.Clamp01(standingWater) + 0.6f * Mathf.Clamp01(puddle));

    /// <summary>
    /// How bright the headlamps are, 0..1: on from dusk to dawn, and on in the
    /// day when the weather closes in (fog, a downpour, a storm, snow), as a bus
    /// driver is required to.
    /// </summary>
    public static float HeadlampLevel(float artificialLightFactor, WeatherState weather)
        => Mathf.Max(Mathf.Clamp01(artificialLightFactor), IsPoorVisibility(weather) ? 1f : 0f);

    /// <summary>
    /// How much of the beam is worth drawing. In daylight bad weather the lamps
    /// are lit so the bus is seen, but a beam on a lit road is barely visible,
    /// so it runs at a fraction instead of paying for a full light.
    /// </summary>
    public static float HeadlampBeamLevel(float artificialLightFactor, WeatherState weather)
        => Mathf.Max(Mathf.Clamp01(artificialLightFactor), IsPoorVisibility(weather) ? 0.35f : 0f);

    public static bool IsPoorVisibility(WeatherState weather)
        => weather == WeatherState.Fog || weather == WeatherState.HeavyRain ||
           weather == WeatherState.Thunderstorm || weather == WeatherState.Snow ||
           weather == WeatherState.Blizzard;

    void UpdateHeadlamps(float artificialLightFactor)
    {
        WeatherState weather = WeatherSystem.Instance != null ? WeatherSystem.Instance.currentWeather : WeatherState.Clear;
        float target = HeadlampLevel(artificialLightFactor, weather);
        if (!headlampsBuilt)
        {
            if (target <= 0.005f) return;
            BuildHeadlamps();
        }
        // Lamps come up over a fraction of a second rather than snapping on.
        headlampLevel = Mathf.MoveTowards(headlampLevel, target, Time.deltaTime * 4f);
        float beam = Mathf.Min(headlampLevel, HeadlampBeamLevel(artificialLightFactor, weather));

        if (headlampBeam != null)
        {
            bool on = beam > 0.005f;
            if (headlampBeam.enabled != on) headlampBeam.enabled = on;
            float intensity = headlampIntensity * beam;
            if (Mathf.Abs(headlampBeam.intensity - intensity) > 0.01f) headlampBeam.intensity = intensity;
        }
        Color glow = headlampColor * headlampLevel * 2.5f;
        if (headlampLensMaterial != null && headlampLensMaterial.HasProperty("_EmissionColor"))
            headlampLensMaterial.SetColor("_EmissionColor", glow);
        for (int i = 0; i < modelLampMaterials.Count; i++)
            if (modelLampMaterials[i] != null) modelLampMaterials[i].SetColor("_EmissionColor", glow);
    }

    /// <summary>
    /// Gives the model's headlamp material slots their own emissive instances.
    /// Only the matched slots are instanced, so the rest of the bus keeps sharing.
    /// </summary>
    void LightModelHeadlamps(Bounds body)
    {
        var slots = VehicleBodyFrame.FindHeadlampSlots(transform, body);
        var byRenderer = new System.Collections.Generic.Dictionary<Renderer, Material[]>();
        foreach (var (renderer, slot) in slots)
        {
            if (!byRenderer.TryGetValue(renderer, out Material[] materials))
            {
                materials = renderer.sharedMaterials;
                byRenderer[renderer] = materials;
            }
            Material source = materials[slot];
            if (source == null || !source.HasProperty("_EmissionColor")) continue;
            var lit = new Material(source) { name = source.name + " (Headlamp)" };
            lit.EnableKeyword("_EMISSION");
            lit.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            lit.SetColor("_EmissionColor", Color.black);
            materials[slot] = lit;
            modelLampMaterials.Add(lit);
        }
        foreach (var pair in byRenderer) pair.Key.sharedMaterials = pair.Value;
    }

    /// <summary>
    /// Two lamp lenses at the front corners and one dipped beam between them. One
    /// light rather than two halves the per-pixel cost on a phone; at the front of
    /// a 2.5 m bus the two beams overlap into one anyway.
    /// </summary>
    void BuildHeadlamps()
    {
        headlampsBuilt = true;
        Bounds body = VehicleBodyFrame.LocalVisualBounds(transform);
        float front = VehicleBodyFrame.FrontFaceZ(transform, body);
        float width = Mathf.Max(2f, body.size.x);
        float lampY = body.min.y + Mathf.Clamp(body.size.y * 0.3f, 0.75f, 1.1f);

        // Light the model's own lamps when it has them; generated lenses would float
        // in front of them. Only a model with no recognisable headlamps gets lenses.
        LightModelHeadlamps(body);
        Shader shader = modelLampMaterials.Count > 0 ? null : Shader.Find("Standard");
        if (shader != null)
        {
            headlampLensMaterial = new Material(shader) { color = new Color(0.92f, 0.92f, 0.9f) };
            if (headlampLensMaterial.HasProperty("_EmissionColor"))
            {
                headlampLensMaterial.EnableKeyword("_EMISSION");
                headlampLensMaterial.SetColor("_EmissionColor", Color.black);
            }
        }

        for (int side = 0; side < 2 && modelLampMaterials.Count == 0; side++)
        {
            float x = body.center.x + (side == 0 ? -1f : 1f) * width * 0.38f;
            GameObject lens = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lens.name = "Headlamp_" + side;
            var collider = lens.GetComponent<Collider>();
            if (collider != null) Destroy(collider);
            lens.transform.SetParent(transform, false);
            lens.transform.localPosition = new Vector3(x, lampY, front + 0.01f);
            lens.transform.localScale = new Vector3(0.3f, 0.14f, 0.04f);
            var renderer = lens.GetComponent<Renderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (headlampLensMaterial != null) renderer.sharedMaterial = headlampLensMaterial;
        }

        var beamObject = new GameObject("Headlamp_Beam");
        beamObject.transform.SetParent(transform, false);
        beamObject.transform.localPosition = new Vector3(body.center.x, lampY, front + 0.2f);
        // Dipped: aimed a few degrees down so it lights the road, not the drivers ahead.
        beamObject.transform.localRotation = Quaternion.Euler(7f, 0f, 0f);
        headlampBeam = beamObject.AddComponent<Light>();
        headlampBeam.type = LightType.Spot;
        headlampBeam.color = headlampColor;
        headlampBeam.range = headlampRange;
        headlampBeam.spotAngle = 80f;
        headlampBeam.innerSpotAngle = 38f;
        headlampBeam.shadows = LightShadows.None;
        // The player's own beam is the one light a night drive cannot lose to the
        // quality tier's pixel-light budget.
        headlampBeam.renderMode = LightRenderMode.ForcePixel;
        headlampBeam.intensity = 0f;
        // In fog the beam shows in the air.
        AtmosphericFog.RegisterLight(headlampBeam);
        headlampBeam.enabled = false;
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
        if (headlampBeam != null) AtmosphericFog.UnregisterLight(headlampBeam);
        DestroyLampMaterials(brakeLampMaterials);
        DestroyLampMaterials(reverseLampMaterials);
        if (headlampLensMaterial != null) Destroy(headlampLensMaterial);
        foreach (Material lit in modelLampMaterials) if (lit != null) Destroy(lit);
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
