using UnityEngine;

/// <summary>
/// Water at ground level, where the rain meets the city:
///
///  • Rain landing: small crowns of splash wherever a drop hits the road, a roof
///    or a car near the camera, as many as the rain is heavy. Found with short
///    raycasts, so they sit on whatever is really there, hills and bridges
///    included, rather than on a flat plane.
///  • Tyre spray: a mist thrown up behind every moving car, bus and lorry near
///    the camera, from how much water is on the road (<see cref="VehiclePolishEffects.SprayAmount"/>),
///    so it keeps going on a soaked road after the rain has stopped.
///  • Puddle splashes: a sheet of droplets thrown out sideways when a wheel goes
///    through a puddle, for traffic and the player's bus alike. Puddles come
///    from <see cref="RoadPuddles"/>, the same map the road draws and the tyres feel.
///
/// Three shared world-space particle systems do all of it, fed by
/// <see cref="ParticleSystem.Emit(ParticleSystem.EmitParams, int)"/>, so a hundred cars cost
/// three draw calls. Added by <see cref="RainController"/>.
/// </summary>
[DisallowMultipleComponent]
public class RainSurfaceEffects : MonoBehaviour
{
    [Header("Rain landing")]
    [Tooltip("Splashes are drawn within this distance of the camera.")]
    public float splashRadius = 22f;
    [Tooltip("Splashes a second around the camera in the heaviest rain.")]
    public float splashesPerSecond = 1400f;
    [Tooltip("Raycasts a frame at most, which caps the splash count on a slow frame.")]
    public int maxSplashRaycastsPerFrame = 40;

    [Header("Tyre spray")]
    [Tooltip("Vehicles further than this from the camera throw no spray.")]
    public float sprayRange = 80f;
    [Tooltip("Spray puffs a second behind a vehicle at speed on a flooded road.")]
    public float sprayPerSecond = 60f;

    [Header("Puddle splashes")]
    [Tooltip("Droplets a second from a wheel going fast through a deep puddle.")]
    public float puddleDropletsPerSecond = 220f;

    [Header("Colour")]
    public Color dayColor = new Color(0.82f, 0.86f, 0.92f, 0.55f);
    public Color nightColor = new Color(0.3f, 0.34f, 0.42f, 0.42f);

    ParticleSystem splashes, spray, droplets;
    Material splashMaterial, sprayMaterial, dropletMaterial;
    Texture2D splashTexture, sprayTexture, dropletTexture;
    Color tint;
    BusController playerBus;
    RoadSurfaceFrictionController playerFriction;
    float nextBusSearch;

    // ── Rules (pure) ─────────────────────────────────────────────────────

    /// <summary>Splashes a second around the camera for the rainfall (0..1).</summary>
    public static float SplashesPerSecond(float rainfall01, float atFullRain)
        => Mathf.Max(0f, atFullRain) * Mathf.Clamp01(rainfall01);

    /// <summary>
    /// Spray puffs a second behind one vehicle: none crawling, the full amount
    /// from about 80 km/h, scaled by how much water is on the road.
    /// </summary>
    public static float SprayPerSecond(float speedKmh, float sprayAmount01, float atFull)
        => Mathf.Max(0f, atFull) * Mathf.Clamp01(sprayAmount01) * Mathf.InverseLerp(12f, 80f, Mathf.Abs(speedKmh));

    /// <summary>Droplets a second thrown out by one wheel in a puddle.</summary>
    public static float PuddleDropletsPerSecond(float speedKmh, float puddle01, float atFull)
    {
        if (puddle01 < 0.2f) return 0f;
        return Mathf.Max(0f, atFull) * Mathf.InverseLerp(0.2f, 1f, puddle01) * Mathf.InverseLerp(8f, 60f, Mathf.Abs(speedKmh));
    }

    /// <summary>A whole number of particles for a fractional count: the fraction becomes a chance.</summary>
    public static int StochasticRound(float count, float random01)
    {
        if (count <= 0f) return 0;
        int whole = Mathf.FloorToInt(count);
        return whole + (random01 < count - whole ? 1 : 0);
    }

    // ── Frame ────────────────────────────────────────────────────────────

    void Start() => Build();

    void Update()
    {
        Camera camera = Camera.main;
        if (camera == null || splashes == null) return;

        WeatherSystem weather = WeatherSystem.Instance;
        float rain = weather != null ? RoadConditions.RainfallRate(weather.currentWeather, weather.weatherIntensity) : 0f;
        RoadConditions.RoadWeather road = RoadConditions.Current;
        if (rain <= 0f && road.wetness < 0.05f && road.standingWater < 0.01f) return;

        UpdateTint();
        float dt = Time.deltaTime;
        float quality = QualitySettings.GetQualityLevel() == 0 ? 0.5f : 1f;
        Vector3 eye = camera.transform.position;

        if (rain > 0f) EmitLandingSplashes(camera.transform, rain, dt, quality);
        EmitTrafficWater(eye, road, dt, quality);
        EmitPlayerPuddles(dt, quality);
    }

    void UpdateTint()
    {
        TimeOfDaySystem clock = TimeOfDaySystem.Instance;
        float light = clock != null ? SkyEnvironmentController.SkyLightLevelFor(clock.SunElevationDegrees) : 1f;
        tint = RainController.TintForLight(dayColor, nightColor, light);
    }

    void EmitLandingSplashes(Transform eye, float rain, float dt, float quality)
    {
        int count = Mathf.Min(maxSplashRaycastsPerFrame,
            StochasticRound(SplashesPerSecond(rain, splashesPerSecond) * quality * dt, Random.value));
        float yaw = eye.eulerAngles.y;
        for (int i = 0; i < count; i++)
        {
            // Mostly in front of the camera, and denser close to it where they show.
            float angle = (Random.value < 0.8f ? yaw + Random.Range(-75f, 75f) : Random.Range(0f, 360f)) * Mathf.Deg2Rad;
            float distance = splashRadius * Random.value;
            Vector3 origin = eye.position + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * distance + Vector3.up * 25f;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore)) continue;
            if (hit.normal.y < 0.5f) continue;

            var emit = new ParticleSystem.EmitParams
            {
                position = hit.point + hit.normal * 0.02f,
                startSize = Random.Range(0.07f, 0.17f),
                startLifetime = Random.Range(0.16f, 0.26f),
                startColor = tint,
                velocity = Vector3.zero,
                applyShapeToPosition = false,
            };
            splashes.Emit(emit, 1);
        }
    }

    void EmitTrafficWater(Vector3 eye, RoadConditions.RoadWeather road, float dt, float quality)
    {
        var traffic = TrafficParticipant.Active;
        float rangeSq = sprayRange * sprayRange;
        bool puddles = road.standingWater > 0.001f;
        for (int i = 0; i < traffic.Count; i++)
        {
            TrafficParticipant vehicle = traffic[i];
            // The player's bus throws its own spray (VehiclePolishEffects) and its
            // puddle splashes come from its real wheels below.
            if (vehicle == null || vehicle.IsPlayerVehicle) continue;
            Transform t = vehicle.transform;
            if ((t.position - eye).sqrMagnitude > rangeSq) continue;
            float speed = vehicle.SpeedKmh;
            if (speed < 8f) continue;

            Vector3 forward = t.forward, right = t.right, up = t.up;
            float halfLength = vehicle.length * 0.5f, halfWidth = vehicle.width * 0.5f;
            Vector3 velocity = forward * (speed / 3.6f);

            float puddleLeft = 0f, puddleRight = 0f;
            if (puddles)
            {
                Vector3 front = t.position + forward * (halfLength * 0.7f);
                puddleLeft = RoadPuddles.PuddleAt(front - right * (halfWidth * 0.8f), road.standingWater);
                puddleRight = RoadPuddles.PuddleAt(front + right * (halfWidth * 0.8f), road.standingWater);
            }

            float amount = VehiclePolishEffects.SprayAmount(road.wetness, road.standingWater, Mathf.Max(puddleLeft, puddleRight));
            int puffs = StochasticRound(SprayPerSecond(speed, amount, sprayPerSecond) * quality * dt, Random.value);
            for (int p = 0; p < puffs; p++)
            {
                float side = Random.value < 0.5f ? -1f : 1f;
                Vector3 at = t.position - forward * (halfLength * 0.85f) + right * (side * halfWidth * 0.75f) + up * 0.3f;
                EmitSpray(at, velocity * 0.35f + right * side * Random.Range(0.2f, 1.2f) + Vector3.up * Random.Range(0.4f, 1.3f),
                    Random.Range(0.6f, 1.3f) * Mathf.Lerp(0.8f, 1.4f, Mathf.InverseLerp(30f, 90f, speed)));
            }

            if (puddleLeft > 0.2f || puddleRight > 0.2f)
            {
                Vector3 front = t.position + forward * (halfLength * 0.7f);
                EmitPuddleSplash(front - right * halfWidth, -right, velocity, speed, puddleLeft, dt, quality);
                EmitPuddleSplash(front + right * halfWidth, right, velocity, speed, puddleRight, dt, quality);
            }
        }
    }

    void EmitPlayerPuddles(float dt, float quality)
    {
        if (playerBus == null)
        {
            if (Time.unscaledTime < nextBusSearch) return;
            nextBusSearch = Time.unscaledTime + 2f;
            playerBus = FindAnyObjectByType<BusController>();
            if (playerBus == null) return;
            playerFriction = playerBus.GetComponent<RoadSurfaceFrictionController>();
        }
        if (playerFriction == null || playerFriction.perWheelPuddle == null || playerBus.allWheels == null) return;
        if (playerFriction.PuddleUnderWheels < 0.2f) return;

        Transform t = playerBus.transform;
        Rigidbody body = playerBus.Rigidbody;
        float speed = Mathf.Abs(playerBus.currentSpeedKmh);
        var wheels = playerBus.allWheels;
        for (int i = 0; i < wheels.Length && i < playerFriction.perWheelPuddle.Length; i++)
        {
            float puddle = playerFriction.perWheelPuddle[i];
            if (puddle < 0.2f || wheels[i] == null || !wheels[i].GetGroundHit(out WheelHit hit)) continue;
            float side = Mathf.Sign(Vector3.Dot(hit.point - t.position, t.right));
            Vector3 velocity = body != null ? body.GetPointVelocity(hit.point) : t.forward * (speed / 3.6f);
            EmitPuddleSplash(hit.point + t.right * (side * 0.15f) + Vector3.up * 0.1f, t.right * side, velocity, speed, puddle, dt, quality);
        }
    }

    void EmitPuddleSplash(Vector3 at, Vector3 outward, Vector3 vehicleVelocity, float speedKmh, float puddle, float dt, float quality)
    {
        int count = StochasticRound(PuddleDropletsPerSecond(speedKmh, puddle, puddleDropletsPerSecond) * quality * dt, Random.value);
        if (count == 0) return;
        float throwSpeed = Mathf.Lerp(1.5f, 5.5f, Mathf.InverseLerp(8f, 70f, speedKmh));
        for (int i = 0; i < count; i++)
        {
            Vector3 velocity = vehicleVelocity * Random.Range(0.15f, 0.45f)
                + outward * throwSpeed * Random.Range(0.6f, 1.2f)
                + Vector3.up * throwSpeed * Random.Range(0.4f, 0.9f);
            var emit = new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * 0.15f,
                velocity = velocity,
                startSize = Random.Range(0.03f, 0.08f),
                startLifetime = Random.Range(0.4f, 0.75f),
                startColor = tint,
                applyShapeToPosition = false,
            };
            droplets.Emit(emit, 1);
        }
        // A burst of mist with the droplets.
        if (Random.value < 0.5f) EmitSpray(at, vehicleVelocity * 0.3f + outward * 1.5f + Vector3.up, Random.Range(0.8f, 1.4f));
    }

    void EmitSpray(Vector3 at, Vector3 velocity, float size)
    {
        Color colour = tint;
        colour.a *= 0.55f;
        var emit = new ParticleSystem.EmitParams
        {
            position = at,
            velocity = velocity,
            startSize = size,
            startLifetime = Random.Range(0.7f, 1.1f),
            startColor = colour,
            rotation = Random.Range(0f, 360f),
            applyShapeToPosition = false,
        };
        spray.Emit(emit, 1);
    }

    // ── Building ─────────────────────────────────────────────────────────

    void Build()
    {
        Shader shader = BuiltInShaders.Overlay;
        if (shader == null)
        {
            enabled = false;
            return;
        }
        splashTexture = BuildSplashTexture();
        sprayTexture = BuildSoftTexture("RainSurface_Spray_Tex", 32, 2.2f);
        dropletTexture = BuildSoftTexture("RainSurface_Droplet_Tex", 8, 1.5f);
        splashMaterial = NewMaterial(shader, "RainSurface_Splash_Mat", splashTexture);
        sprayMaterial = NewMaterial(shader, "RainSurface_Spray_Mat", sprayTexture);
        dropletMaterial = NewMaterial(shader, "RainSurface_Droplet_Mat", dropletTexture);

        splashes = NewSystem("RainSurface_Splashes", splashMaterial, 2500, ParticleSystemRenderMode.VerticalBillboard,
            grow: new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(1f, 1.25f)), gravity: 0f);
        spray = NewSystem("RainSurface_Spray", sprayMaterial, 3000, ParticleSystemRenderMode.Billboard,
            grow: new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(1f, 2.3f)), gravity: 0.05f);
        droplets = NewSystem("RainSurface_PuddleDroplets", dropletMaterial, 3000, ParticleSystemRenderMode.Stretch,
            grow: AnimationCurve.Constant(0f, 1f, 1f), gravity: 1f);

        // Spray slows in the air rather than flying on at the car's speed.
        var limit = spray.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 0.5f;
        limit.dampen = 0.08f;
        var dropletRenderer = droplets.GetComponent<ParticleSystemRenderer>();
        dropletRenderer.velocityScale = 0.05f;
        dropletRenderer.lengthScale = 1f;
    }

    ParticleSystem NewSystem(string label, Material material, int maxParticles, ParticleSystemRenderMode mode,
        AnimationCurve grow, float gravity)
    {
        var go = new GameObject(label);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = maxParticles;
        main.startSpeed = 0f;
        main.gravityModifier = gravity;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;

        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, grow);

        var colour = ps.colorOverLifetime;
        colour.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
        colour.color = fade;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = mode;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingOrder = 1;

        ps.Play();
        return ps;
    }

    static Material NewMaterial(Shader shader, string label, Texture2D texture)
    {
        var material = new Material(shader) { name = label };
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        return material;
    }

    /// <summary>A round soft puff: Gaussian falloff, <paramref name="sharpness"/> higher for a tighter core.</summary>
    static Texture2D BuildSoftTexture(string label, int size, float sharpness)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = label, wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
            float a = Mathf.Exp(-(u * u + v * v) * sharpness * 2f) * Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a * 1.4f) * 255f));
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, false);
        return texture;
    }

    /// <summary>
    /// A splash crown seen side on: a low bright rim where the drop hit, with a
    /// few thin jets rising from it and a bead at each tip.
    /// </summary>
    static Texture2D BuildSplashTexture()
    {
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "RainSurface_Splash_Tex", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        float[] jetX = { -0.62f, -0.3f, 0.02f, 0.33f, 0.6f };
        float[] jetTop = { -0.15f, 0.2f, 0.42f, 0.16f, -0.2f };
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
            // Rim: a flat ring near the bottom.
            float ring = Mathf.Abs(Mathf.Sqrt(u * u + (v + 0.72f) * (v + 0.72f) * 9f) - 0.65f);
            float a = Mathf.Clamp01(1f - ring * 5f) * Mathf.Clamp01(1f - Mathf.Abs(v + 0.72f) * 3f);
            for (int j = 0; j < jetX.Length; j++)
            {
                float lean = jetX[j] * 0.35f * (v + 0.7f);
                float dx = Mathf.Abs(u - jetX[j] - lean);
                if (v > -0.75f && v < jetTop[j])
                    a = Mathf.Max(a, Mathf.Clamp01(1f - dx * 18f) * Mathf.InverseLerp(jetTop[j], -0.75f, v) * 0.85f);
                float bx = u - jetX[j] - jetX[j] * 0.35f * (jetTop[j] + 0.75f), by = v - jetTop[j] - 0.05f;
                a = Mathf.Max(a, Mathf.Clamp01(1f - Mathf.Sqrt(bx * bx + by * by) * 12f));
            }
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, false);
        return texture;
    }

    void OnDestroy()
    {
        if (splashMaterial != null) Destroy(splashMaterial);
        if (sprayMaterial != null) Destroy(sprayMaterial);
        if (dropletMaterial != null) Destroy(dropletMaterial);
        if (splashTexture != null) Destroy(splashTexture);
        if (sprayTexture != null) Destroy(sprayTexture);
        if (dropletTexture != null) Destroy(dropletTexture);
    }
}
