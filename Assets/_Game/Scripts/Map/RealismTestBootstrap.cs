using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Phase 5 fixture. Uses generated training service and bundled OSM roads.</summary>
public class RealismTestBootstrap : MonoBehaviour
{
    public GameplayTestBootstrap gameplay;
    public bool autoRunBenchmark;
    BusController bus;
    PassengerManager passengers;
    MaintenanceSystem maintenance;
    WeatherSystem weather;
    TimeOfDaySystem clock;
    TrafficManager traffic;
    ParticleSystem rainParticles;
    Transform wiper;
    Material trafficMaterial;
    readonly List<GameObject> templates = new List<GameObject>();
    bool ready, showCabin = true;
    string status = "Preparing Phase 5 realism...";

    IEnumerator Start()
    {
        if (GameState.Instance == null) new GameObject("Simulation state").AddComponent<GameState>();
        if (gameplay == null) gameplay = GetComponent<GameplayTestBootstrap>();
        while (gameplay != null && !gameplay.IsReady) yield return null;
        if (gameplay == null) yield break;
        bus = gameplay.map.Bus;
        if (bus.GetComponent<RoadUser>() == null) bus.gameObject.AddComponent<RoadUser>();
        maintenance = bus.gameObject.AddComponent<MaintenanceSystem>();
        passengers = PassengerManager.Instance;
        passengers.useAdvancedPassengerSimulation = true;
        passengers.useCapacityOverride = true; passengers.maxBusCapacity = passengers.doorOpenCapacityLimit = 80;
        passengers.seatedCapacity = 40;
        passengers.doorLocalPosition = new Vector3(1.3f, 1.1f, 3.5f);
        passengers.platformLocalPosition = new Vector3(2.2f, 0.85f, 3.5f);
        passengers.passengerSpawner = new GameObject("Passenger density").AddComponent<PassengerSpawner>();
        var visuals = FindAnyObjectByType<PassengerVisualPool>();
        if (visuals == null)
            visuals = new GameObject("Passenger visual pool").AddComponent<PassengerVisualPool>();
        visuals.passengers = passengers; visuals.bus = bus;
        // An open-top fixture exposes the agents; the body collider remains in place.
        if (bus.modelRoot != null) bus.modelRoot.GetComponent<Renderer>().enabled = false;
        BuildWeather();
        var bridge = new GameObject("Directed traffic roads").AddComponent<RoadTrafficBridge>();
        yield return bridge.Build(gameplay.map.Graph);
        BuildTraffic(bridge.Graph);
        BuildCrossing();
        var route = MissionManager.Instance.currentRoute;
        route.busStops[route.busStops.Length - 1].stopName = "Training depot";
        route.SyncLegacyStopsFromBusStops();
        // Let controller Start methods initialize before applying the requested state.
        yield return null;
        weather.ApplyWeather(WeatherState.LightRain, 0.5f, 22f);
        ready = true; status = "Phase 5 — passengers, traffic, weather, maintenance";
        if (autoRunBenchmark)
        {
            passengers.passengerSpawner.baselineSpawnMin = passengers.passengerSpawner.baselineSpawnMax = 20;
            gameplay.BeginTrainingMission();
            float deadline = Time.time + 15f;
            while (!MissionManager.Instance.routeActive && Time.time < deadline) yield return null;
            if (MissionManager.Instance.routeActive)
            {
                // Docking references need an Update after countdown departure.
                yield return null; passengers.RequestDoors();
            }
        }
    }

    void BuildWeather()
    {
        var root = new GameObject("Realism weather");
        var sky = root.AddComponent<SkyController>();
        foreach (var light in FindObjectsByType<Light>()) if (light.type == LightType.Directional) { sky.sunLight = light; break; }
        var rain = root.AddComponent<RainController>();
        var fog = root.AddComponent<FogController>();
        weather = root.AddComponent<WeatherSystem>();
        weather.forceWeather = true; weather.forcedWeatherState = WeatherState.LightRain;
        weather.rainController = rain; weather.fogController = fog; weather.skyController = sky;
        clock = root.AddComponent<TimeOfDaySystem>(); clock.skyController = sky; clock.directionalSun = sky.sunLight;
        var particles = new GameObject("Local rain");
        rainParticles = particles.AddComponent<ParticleSystem>(); rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = rainParticles.main; main.startLifetime = 1.4f; main.startSpeed = 16f; main.startSize = 0.04f;
        main.maxParticles = QualitySettings.GetQualityLevel() == 0 ? 300 : 1000; main.simulationSpace = ParticleSystemSimulationSpace.World;
        var shape = rainParticles.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(35f, 35f, 1f);
        particles.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        rain.rainParticles = rain.drizzleParticles = rain.thunderstormParticles = rainParticles;
        var particleMaterial = new Material(BuiltInShaders.Overlay);
        particleMaterial.color = new Color(0.65f, 0.8f, 0.9f, 0.55f);
        rainParticles.GetComponent<ParticleSystemRenderer>().sharedMaterial = particleMaterial;
        var roads = FindAnyObjectByType<RoadNetworkSurface>();
        if (roads != null) { rain.wetRoadRenderers = roads.GetComponentsInChildren<Renderer>(); roads.gameObject.AddComponent<RoadGeometryLod>().viewer = bus.transform; }
        wiper = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        wiper.name = "Wiper"; Destroy(wiper.GetComponent<Collider>()); wiper.SetParent(bus.transform, false);
        wiper.localPosition = new Vector3(0f, 2f, 6.05f); wiper.localScale = new Vector3(0.04f, 1.1f, 0.04f);
        clock.busHeadLights = new[] { Lamp("Bus headlight", bus.transform, new Vector3(0f, 1f, 6f), LightType.Spot) };
        clock.busInteriorLights = new[] { Lamp("Bus interior light", bus.transform, new Vector3(0f, 2.8f, 0f), LightType.Point) };
        var street = new List<Light>();
        foreach (var point in MissionManager.Instance.currentRoute.pathPoints)
        {
            if (street.Count > 0 && Vector3.Distance(street[street.Count - 1].transform.position, point) < 80f) continue;
            street.Add(Lamp("Street light", transform, point + new Vector3(4f, 5f, 0f), LightType.Point));
        }
        clock.streetLights = street.ToArray();
    }

    Light Lamp(string label, Transform parent, Vector3 local, LightType type)
    {
        var light = new GameObject(label).AddComponent<Light>(); light.transform.SetParent(parent, false);
        light.transform.localPosition = local; light.type = type; light.range = 22f; light.spotAngle = 65f;
        light.shadows = LightShadows.None; return light;
    }

    void BuildTraffic(AIRoadGraph graph)
    {
        trafficMaterial = new Material(BuiltInShaders.Lit); trafficMaterial.color = new Color(0.8f, 0.35f, 0.1f);
        var go = new GameObject("Traffic");
        go.SetActive(false);
        traffic = go.AddComponent<TrafficManager>();
        traffic.roadGraph = graph;
        traffic.quietVehicles = 30; traffic.peakVehicles = 50; traffic.poolSize = 56;
        traffic.models = new List<TrafficManager.Model>
        {
            Entry(VehicleTemplate("Car", new Vector3(1.8f, 1.4f, 4.2f)), VehicleClass.Car, 0.6f),
            Entry(VehicleTemplate("Truck", new Vector3(2.2f, 2.3f, 7f)), VehicleClass.Truck, 0.2f),
            Entry(VehicleTemplate("Motorcycle", new Vector3(0.6f, 1.2f, 2f)), VehicleClass.Motorcycle, 0.2f),
        };
        go.SetActive(true);
        var buses = new GameObject("Route buses").AddComponent<RouteBusService>();
        buses.roadGraph = graph;
        buses.busCount = 1;
    }

    GameObject VehicleTemplate(string label, Vector3 size)
    {
        var root = new GameObject(label + " template"); root.SetActive(false); root.transform.SetParent(transform, false);
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube); body.transform.SetParent(root.transform, false); body.transform.localPosition = Vector3.up * (size.y * 0.5f); body.transform.localScale = size;
        Destroy(body.GetComponent<Collider>());
        body.GetComponent<Renderer>().sharedMaterial = trafficMaterial;
        for (int i = 0; i < 4; i++)
        {
            var wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(wheel.GetComponent<Collider>()); wheel.transform.SetParent(root.transform, false);
            wheel.transform.localPosition = new Vector3((i % 2 == 0 ? -1f : 1f) * size.x * 0.5f, 0.45f, (i < 2 ? 1f : -1f) * size.z * 0.3f);
            wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f); wheel.transform.localScale = new Vector3(0.8f, 0.12f, 0.8f);
            wheel.GetComponent<Renderer>().sharedMaterial = trafficMaterial;
        }
        templates.Add(root); return root;
    }

    static TrafficManager.Model Entry(GameObject prefab, VehicleClass type, float weight)
        => new TrafficManager.Model { name = prefab.name, prefab = prefab, type = type, weight = weight };

    void BuildCrossing()
    {
        var signal = FindAnyObjectByType<TrafficLight>(); if (signal == null) return;
        var a = new GameObject("Crossing A").transform; var b = new GameObject("Crossing B").transform;
        a.SetParent(transform, false); b.SetParent(transform, false);
        a.position = signal.transform.position + signal.transform.right * 5f + signal.transform.forward * 5f + Vector3.up * 0.9f;
        b.position = a.position - signal.transform.right * 10f;
        var crossing = new GameObject("Pooled crossing pedestrians").AddComponent<PedestrianSpawner>();
        crossing.maxActivePedestrians = 8; crossing.logSpawnEvents = false;
        crossing.crossings = new[] { new PedestrianSpawner.ZebraCrossing { crossingId = "Training crossing", spawnA = a, spawnB = b, controllingTrafficLight = signal } };
    }

    void Update()
    {
        if (!ready) return;
        rainParticles.transform.position = bus.transform.position + Vector3.up * 14f;
        if (wiper != null) { wiper.gameObject.SetActive(weather.IsRaining()); wiper.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 5f) * 55f); }
    }
    void OnGUI()
    {
        GUI.Box(new Rect(680, 410, 550, 235), status);
        if (!ready) return;
        GUI.Label(new Rect(695, 438, 520, 25), $"Traffic {traffic.ActiveCount} ({traffic.PhysicalCount} physical) | {weather.CurrentCompositeWeatherLabel}");
        GUI.Label(new Rect(695, 462, 520, 25), $"Passengers {passengers.currentPassengers}/80 | Satisfaction {passengers.averageSatisfaction:P0} | Brake {maintenance.BrakeConditionPercent:F0}%");
        GUI.Label(new Rect(695, 486, 520, 25), $"Tyres {maintenance.GetAxleConditionPercent(0):F0}/{maintenance.GetAxleConditionPercent(1):F0}/{maintenance.GetAxleConditionPercent(2):F0}% | Engine {maintenance.EngineHours:F2}h");
        WeatherState[] states = { WeatherState.Clear, WeatherState.PartlyCloudy, WeatherState.Windy, WeatherState.Overcast, WeatherState.LightRain, WeatherState.HeavyRain, WeatherState.Fog };
        for (int i = 0; i < states.Length; i++) if (GUI.Button(new Rect(695 + i * 74, 515, 72, 28), states[i].ToString())) weather.TransitionWeather(states[i]);
        if (GUI.Button(new Rect(695, 550, 120, 28), "Day / night"))
        {
            clock.SetTimeOfDay(clock.IsNight ? 480f : 1200f);
            if (ScheduleManager.Instance != null) ScheduleManager.Instance.currentTimeMinutes = clock.currentTimeMinutes;
        }
        if (GUI.Button(new Rect(825, 550, 120, 28), "Cabin view")) { showCabin = !showCabin; if (bus.modelRoot != null) bus.modelRoot.GetComponent<Renderer>().enabled = !showCabin; }
        GUI.Label(new Rect(695, 588, 520, 45), "Weather transitions take 45–90 seconds. Start the mission in the Phase 4 panel.");
    }
    void OnDestroy()
    {
        if (rainParticles != null) Destroy(rainParticles.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        if (trafficMaterial != null) Destroy(trafficMaterial);
    }
}
