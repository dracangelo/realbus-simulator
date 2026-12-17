using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Audio;

public class RealBusAudioManager : MonoBehaviour
{
    public static RealBusAudioManager Instance { get; private set; }
    [Header("Optional production clips / FMOD event bridges")]
    public MonoBehaviour fmodEventBridge;
    public AudioClip engineIdle, engineLoad, tyreRoll, tyreSqueal, brakeSqueal, airHiss;
    public AudioClip passengerChatter, airConditioning, cityAmbience, uiClick, dockingChime, missionFanfare, rankJingle, collisionHit;
    public AudioProductionProfile productionProfile;
    [Header("Recorded sounds (Resources/Sounds, see SoundLibrary)")]
    public AudioClip engineStart, engineStop, doorOpen, doorClose, reverseBeeper, stationAmbience;
    public AudioClip streetPeople, nightInsects, dogBark, passengerSneeze, heavyVehiclePass;

    AudioSource idleSource, loadSource, tyreSource, interiorSource, ambienceSource, oneShotSource, uiSource, passengerVoiceSource;
    AudioSource reverseSource, streetSource, insectSource, dogSource, passBySource;
    BusController bus;
    /// <summary>True when the engine loops are the recordings, which are pitched by real engine speed.</summary>
    bool recordedEngine;
    /// <summary>Engine loops fade in from this time, after the starter has turned the engine over.</summary>
    float engineRunningFrom;
    /// <summary>Set when the engine was switched off at the end of a run; the next throttle starts it again.</summary>
    bool engineOff;
    float lastStarter = -10f;
    float nextDogBark, nextSneeze, nextPassByScan, passByCooldownUntil;
    Transform passByVehicle;
    XPSystem hookedXP;
    readonly HashSet<Button> hookedButtons = new HashSet<Button>();
    float nextButtonScan;
    float nextTyreSqueal;
    float nextBusBind;
    bool braking;

    /// <summary>
    /// True once the engine, tyre, interior and ambience loops are attached to the
    /// player's bus. The loading gate waits for this, so the first thing the player
    /// hears is a running engine rather than silence that fills in later.
    /// </summary>
    public bool IsBound => bus != null;

    /// <summary>
    /// Re-attaches the scene loops to whichever bus is current. Called by
    /// SceneBootstrap after it swaps in the player's drivable prefab, because the
    /// loops that were attached to the scene bus die with it.
    /// </summary>
    public void RebindScene() => BindScene();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap() { EnsureExists(); }

    public static RealBusAudioManager EnsureExists()
    {
        if (Instance != null) return Instance;
        RealBusAudioManager existing = FindAnyObjectByType<RealBusAudioManager>();
        return existing != null ? existing : new GameObject("RealBusAudioManager").AddComponent<RealBusAudioManager>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this; DontDestroyOnLoad(gameObject); SceneManager.sceneLoaded += OnSceneLoaded;
        if (productionProfile == null) productionProfile = Resources.Load<AudioProductionProfile>("AudioProductionProfile");
        ApplyProductionProfile(); ApplyRecordedSounds(); CreateFallbackClips();
        oneShotSource = AddSource(gameObject, false, 0f);
        uiSource = AddSource(gameObject, false, 0f); passengerVoiceSource = AddSource(gameObject, false, 0.35f);
        streetSource = EnsureLoop(gameObject, streetPeople, "Street People", 0f, false);
        insectSource = EnsureLoop(gameObject, nightInsects, "Night Insects", 0f, false);
        dogSource = AddWorldSource("Dog", 90f);
        passBySource = AddWorldSource("Heavy Vehicle Pass", 120f);
        nextDogBark = Random.Range(20f, 60f);
        nextSneeze = Random.Range(40f, 90f);
        if (productionProfile != null)
        {
            oneShotSource.outputAudioMixerGroup = productionProfile.effectsGroup; uiSource.outputAudioMixerGroup = productionProfile.uiGroup; passengerVoiceSource.outputAudioMixerGroup = productionProfile.cabinGroup;
            streetSource.outputAudioMixerGroup = productionProfile.ambienceGroup; insectSource.outputAudioMixerGroup = productionProfile.ambienceGroup;
            dogSource.outputAudioMixerGroup = productionProfile.ambienceGroup; passBySource.outputAudioMixerGroup = productionProfile.effectsGroup;
        }
    }

    AudioSource AddWorldSource(string label, float maxDistance)
    {
        GameObject child = new GameObject(label); child.transform.SetParent(transform, false);
        AudioSource source = AddSource(child, false, 1f);
        source.maxDistance = maxDistance; source.dopplerLevel = 0.6f;
        return source;
    }

    void Start() { BindScene(); }
    void OnDestroy() { if (Instance == this) SceneManager.sceneLoaded -= OnSceneLoaded; if (hookedXP != null) hookedXP.RankUpTriggered -= OnRankUp; }
    void OnSceneLoaded(Scene scene, LoadSceneMode mode) { hookedButtons.Clear(); BindScene(); }

    void BindScene()
    {
        BusController found = FindAnyObjectByType<BusController>();
        bool newBus = found != null && found != bus;
        bus = found;
        if (bus != null)
        {
            if (newBus) StartEngine();
            reverseSource = EnsureLoop(bus.gameObject, reverseBeeper, "Reverse Beeper", 0f);
            reverseSource.transform.localPosition = new Vector3(0f, 1.2f, -bus.vehicleLength * 0.48f);
            reverseSource.spatialBlend = 1f; reverseSource.maxDistance = 60f;
            idleSource = EnsureLoop(bus.gameObject, engineIdle, "Engine Idle", 0.9f);
            loadSource = EnsureLoop(bus.gameObject, engineLoad, "Engine Load", 0.9f);
            tyreSource = EnsureLoop(bus.gameObject, tyreRoll, "Tyre Roll", 0.75f);
            interiorSource = EnsureLoop(bus.gameObject, passengerChatter != null ? passengerChatter : airConditioning, "Interior", 0.2f);
            if (productionProfile != null) { idleSource.outputAudioMixerGroup = productionProfile.vehicleGroup; loadSource.outputAudioMixerGroup = productionProfile.vehicleGroup; tyreSource.outputAudioMixerGroup = productionProfile.vehicleGroup; reverseSource.outputAudioMixerGroup = productionProfile.vehicleGroup; interiorSource.outputAudioMixerGroup = productionProfile.cabinGroup; }
            if (bus.hornAudio != null)
            {
                bus.hornAudio.spatialBlend = 1f; bus.hornAudio.maxDistance = 120f;
                if (bus.hornAudio.GetComponent<AudioReverbFilter>() == null)
                {
                    AudioReverbFilter reverb = bus.hornAudio.gameObject.AddComponent<AudioReverbFilter>();
                    reverb.reverbPreset = AudioReverbPreset.City;
                }
            }
        }
        if (ambienceSource == null) ambienceSource = EnsureLoop(gameObject, cityAmbience, "City Ambience", 0.18f, false);
        if (productionProfile != null && ambienceSource != null) ambienceSource.outputAudioMixerGroup = productionProfile.ambienceGroup;
        if (hookedXP != XPSystem.Instance)
        {
            if (hookedXP != null) hookedXP.RankUpTriggered -= OnRankUp;
            hookedXP = XPSystem.Instance;
            if (hookedXP != null) hookedXP.RankUpTriggered += OnRankUp;
        }
    }

    void Update()
    {
        if (Time.unscaledTime >= nextButtonScan) { nextButtonScan = Time.unscaledTime + 2f; HookButtons(); }
        if (bus == null)
        {
            // SceneBootstrap can replace the scene bus with the player's drivable
            // prefab after sceneLoaded, which destroyed the body these loops were
            // attached to. Re-bind on a slow timer instead of going silent for the
            // rest of the drive.
            if (Time.unscaledTime >= nextBusBind)
            {
                nextBusBind = Time.unscaledTime + 1f;
                BindScene();
            }
            return;
        }
        float rpm = Mathf.InverseLerp(650f, 2600f, bus.currentRPM);
        float load = Mathf.Clamp01(Mathf.Max(bus.throttleInput, rpm * 0.45f));
        float effects = SettingsManager.EnsureExists().Current.effectsVolume;
        bool cabinView = MobileCameraController.Instance != null && (MobileCameraController.Instance.CurrentPreset == BusCameraPreset.Cockpit || MobileCameraController.Instance.CurrentPreset == BusCameraPreset.DoorView);
        if (engineOff && bus.throttleInput > 0.1f) StartEngine();
        float running = engineOff ? 0f : Mathf.Clamp01((Time.time - engineRunningFrom) / 0.8f);
        float enginePerspective = (cabinView ? 0.62f : 1f) * running;
        if (recordedEngine)
        {
            // The recordings are pitched by how fast the engine really turns. The idle
            // loop hands over to the load loop as the revs rise, so neither is pushed
            // far from the speed it was recorded at.
            float idleFade = 1f - 0.8f * Mathf.InverseLerp(800f, 1500f, bus.currentRPM);
            Configure(idleSource, Mathf.Lerp(0.42f, 0.12f, load) * idleFade * effects * enginePerspective,
                SoundLibrary.EnginePitch(bus.currentRPM, SoundLibrary.EngineIdleRpm, 0.85f, 1.6f));
            Configure(loadSource, Mathf.Lerp(0.02f, 0.72f, load) * effects * enginePerspective,
                SoundLibrary.EnginePitch(bus.currentRPM, SoundLibrary.EngineLoadRpm, 0.5f, 1.2f));
        }
        else
        {
            Configure(idleSource, Mathf.Lerp(0.35f, 0.08f, load) * effects * enginePerspective, Mathf.Lerp(0.78f, 1.15f, rpm));
            Configure(loadSource, Mathf.Lerp(0.03f, 0.78f, load) * effects * enginePerspective, Mathf.Lerp(0.75f, 1.35f, rpm));
        }
        bool reversing = bus.transmissionData != null && bus.transmissionData.currentGear < 0 && !engineOff;
        if (reversing) Configure(reverseSource, 0.5f * effects, 1f);
        else if (reverseSource != null && reverseSource.isPlaying) reverseSource.Stop();
        float wet = WeatherSystem.Instance != null ? WeatherSystem.Instance.weatherIntensity : 0f;
        float surfaceVolume = 1f; RoadSurfaceDetector road = bus.GetComponent<RoadSurfaceDetector>();
        if (road != null && road.perWheelRoadTypes != null && road.perWheelRoadTypes.Length > 0) surfaceVolume = road.perWheelRoadTypes[0] == RoadSurfaceDetector.RoadType.Dirt ? 1.35f : road.perWheelRoadTypes[0] == RoadSurfaceDetector.RoadType.Cobblestone ? 1.18f : 1f;
        Configure(tyreSource, Mathf.InverseLerp(5f, 70f, bus.currentSpeedKmh) * Mathf.Lerp(0.45f, 0.8f, wet) * effects * surfaceVolume, Mathf.Lerp(0.8f, 1.25f, bus.currentSpeedKmh / 100f));
        int pax = PassengerManager.Instance != null ? PassengerManager.Instance.currentPassengers : 0;
        // An empty bus is quiet: only the air conditioning hums when that is the loop.
        float emptyCabin = interiorSource != null && interiorSource.clip == airConditioning ? 0.05f : 0f;
        Configure(interiorSource, (pax > 0 ? Mathf.Lerp(0.08f, 0.32f, pax / 70f) : emptyCabin) * effects * (cabinView ? 1f : 0.35f), 1f);
        bool doorsOpen = PassengerManager.Instance != null && PassengerManager.Instance.doorsOpen;
        if (ambienceSource != null) ambienceSource.volume = 0.18f * SettingsManager.EnsureExists().Current.musicVolume * (doorsOpen ? 1.55f : 1f);
        UpdateWorldAmbience(doorsOpen, cabinView, pax, effects);
        if (Mathf.Abs(bus.steerInput) > 0.72f && bus.currentSpeedKmh > 32f && Time.time >= nextTyreSqueal)
        {
            nextTyreSqueal = Time.time + 0.8f; PlayOneShot(tyreSqueal, 0.3f);
        }
        bool nowBraking = bus.brakeInput > 0.55f && bus.currentSpeedKmh > 5f;
        if (nowBraking && !braking) PlayOneShot(brakeSqueal, 0.45f);
        if (!nowBraking && braking) PlayOneShot(airHiss, 0.55f);
        braking = nowBraking;
    }

    void HookButtons()
    {
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
        for (int i = 0; i < buttons.Length; i++)
            if (hookedButtons.Add(buttons[i])) buttons[i].onClick.AddListener(PlayUIClick);
    }

    public void PlayUIClick() { PlayOneShotOn(uiSource, uiClick, 0.45f); ForwardEvent("ui.click"); }
    public void PlayDocking() { PlayOneShot(dockingChime, 0.7f); ForwardEvent("bus.docked"); }
    public void PlayDoorOperated(bool locking)
    {
        AudioClip door = locking ? doorClose : doorOpen;
        if (door != null)
        {
            PlayOneShot(door, 0.7f);
            // Doors opening at a served stop let the waiting crowd in.
            if (!locking && stationAmbience != null && MissionManager.Instance != null && MissionManager.Instance.routeActive)
                PlayOneShot(stationAmbience, 0.4f);
        }
        else if (airHiss != null)
            PlayOneShot(airHiss, locking ? 0.65f : 0.5f);
        else if (dockingChime != null)
            PlayOneShot(dockingChime, 0.5f);
        ForwardEvent(locking ? "bus.doors_locked" : "bus.doors_opened");
    }
    public void PlayCollision(float severity = 1f) { PlayOneShot(collisionHit, Mathf.Clamp01(0.35f + severity * 0.2f)); ForwardEvent("bus.collision"); }
    public void PlayMissionComplete()
    {
        PlayOneShot(missionFanfare, 0.9f);
        // The driver switches off at the end of the run; the next press of the
        // throttle starts the engine again.
        if (bus != null && bus.currentSpeedKmh < 2f && engineStop != null && !engineOff)
        {
            engineOff = true;
            PlayOneShot(engineStop, 0.8f);
        }
        ForwardEvent("mission.complete");
    }

    /// <summary>Turns the engine over and fades the running loops in behind the starter.</summary>
    void StartEngine()
    {
        engineOff = false;
        // SceneBootstrap swaps the scene bus for the player's a moment after load:
        // that is the same start, not a second one.
        if (engineStart != null && Time.time - lastStarter > 4f)
        {
            lastStarter = Time.time;
            PlayOneShot(engineStart, 0.85f);
            engineRunningFrom = Time.time + 1.4f;
        }
        else if (engineStart == null) engineRunningFrom = Time.time;
    }

    /// <summary>
    /// The world outside the bus: people on the street by day, insects at night, a
    /// dog now and then after dark, passengers sneezing, and heavy vehicles roaring
    /// past. Rain drowns the first two out.
    /// </summary>
    void UpdateWorldAmbience(bool doorsOpen, bool cabinView, int pax, float effects)
    {
        float ambience = SettingsManager.EnsureExists().Current.musicVolume;
        float daylight = TimeOfDaySystem.Instance != null ? TimeOfDaySystem.Instance.GetDaylightFactor() : 1f;
        bool night = TimeOfDaySystem.Instance != null && TimeOfDaySystem.Instance.IsNight;
        float wet = WeatherSystem.Instance != null ? WeatherSystem.Instance.weatherIntensity : 0f;
        float dry = 1f - 0.75f * wet;
        float town = Mathf.InverseLerp(25f, 0f, bus.currentSpeedKmh) * 0.5f + 0.5f;
        float outside = (doorsOpen ? 1.7f : 1f) * (cabinView && !doorsOpen ? 0.55f : 1f);
        Configure(streetSource, 0.16f * daylight * dry * town * outside * ambience, 1f);
        Configure(insectSource, 0.12f * (1f - daylight) * (1f - 0.9f * wet) * outside * ambience, 1f);

        if (night && wet < 0.3f && dogBark != null && Time.time >= nextDogBark)
        {
            nextDogBark = Time.time + Random.Range(45f, 150f);
            Vector2 around = Random.insideUnitCircle.normalized * Random.Range(25f, 60f);
            dogSource.transform.position = bus.transform.position + new Vector3(around.x, 1f, around.y);
            dogSource.pitch = Random.Range(0.9f, 1.1f);
            dogSource.PlayOneShot(dogBark, 0.7f * ambience);
        }

        if (pax > 0 && passengerSneeze != null && Time.time >= nextSneeze)
        {
            // About one sneeze every three minutes on a full bus, rarer when it is quiet.
            nextSneeze = Time.time + Random.Range(90f, 240f) * Mathf.Lerp(3f, 0.8f, pax / 60f);
            PlayOneShotOn(passengerVoiceSource, passengerSneeze, cabinView ? 0.55f : 0.2f);
        }

        UpdatePassBy(effects);
    }

    /// <summary>
    /// Starts the pass-by recording so its loudest moment lands when a bus or lorry
    /// is alongside, and keeps the sound on that vehicle while it plays.
    /// </summary>
    void UpdatePassBy(float effects)
    {
        if (passBySource.isPlaying)
        {
            if (passByVehicle != null) passBySource.transform.position = passByVehicle.position + Vector3.up;
            return;
        }
        passByVehicle = null;
        if (heavyVehiclePass == null || Time.time < passByCooldownUntil || Time.time < nextPassByScan) return;
        nextPassByScan = Time.time + 0.25f;

        Vector3 busPos = bus.transform.position;
        Vector3 busVel = bus.Rigidbody != null ? bus.Rigidbody.linearVelocity : Vector3.zero;
        IReadOnlyList<TrafficParticipant> traffic = TrafficParticipant.Active;
        for (int i = 0; i < traffic.Count; i++)
        {
            TrafficParticipant other = traffic[i];
            if (other == null || other.IsPlayerVehicle || other.length < 6.5f) continue;
            Vector3 rel = other.transform.position - busPos;
            if (rel.sqrMagnitude > 80f * 80f) continue;
            Vector3 vel = other.transform.forward * (other.SpeedKmh / 3.6f) - busVel;
            if (vel.sqrMagnitude < 6f * 6f) continue;
            float t = SoundLibrary.TimeToClosest(rel, vel, out float miss);
            if (t < 1.2f || t > 2.2f || miss > 8f) continue;

            passByVehicle = other.transform;
            passBySource.transform.position = other.transform.position + Vector3.up;
            passBySource.clip = heavyVehiclePass;
            passBySource.volume = 0.75f * effects;
            passBySource.Play();
            passBySource.time = Mathf.Clamp(SoundLibrary.PassByPeakSeconds - t, 0f, heavyVehiclePass.length - 0.1f);
            passByCooldownUntil = Time.time + 7f;
            return;
        }
    }
    public void PlayRankUp() { PlayOneShot(rankJingle, 0.9f); ForwardEvent("rank.up"); }
    public void PlayPassengerVoice(AudioClip clip) { PlayOneShotOn(passengerVoiceSource, clip, 0.85f); ForwardEvent("passenger.voice"); }
    void OnRankUp(RankUpEventData data) { PlayRankUp(); }

    void PlayOneShot(AudioClip clip, float volume)
    {
        PlayOneShotOn(oneShotSource, clip, volume);
    }

    void PlayOneShotOn(AudioSource source, AudioClip clip, float volume)
    {
        if (clip != null && source != null && source.isActiveAndEnabled && source.gameObject.activeInHierarchy)
            source.PlayOneShot(clip, volume * SettingsManager.EnsureExists().Current.effectsVolume);
    }

    /// <summary>
    /// Fills every slot the production profile left empty with the recordings in
    /// Resources/Sounds. Slots still empty after this get synthesised clips.
    /// </summary>
    void ApplyRecordedSounds()
    {
        AudioClip idle = SoundLibrary.Get(SoundLibrary.EngineIdle), load = SoundLibrary.Get(SoundLibrary.EngineLoad);
        if (engineIdle == null && engineLoad == null && idle != null && load != null)
        {
            engineIdle = idle; engineLoad = load; recordedEngine = true;
        }
        if (airHiss == null) airHiss = SoundLibrary.Get(SoundLibrary.AirBrake);
        if (passengerChatter == null) passengerChatter = SoundLibrary.Get(SoundLibrary.CabinPassengers);
        if (cityAmbience == null) cityAmbience = SoundLibrary.Get(SoundLibrary.CityTraffic);
        if (engineStart == null) engineStart = SoundLibrary.Get(SoundLibrary.EngineStart);
        if (engineStop == null) engineStop = SoundLibrary.Get(SoundLibrary.EngineStop);
        if (doorOpen == null) doorOpen = SoundLibrary.Get(SoundLibrary.DoorOpen);
        if (doorClose == null) doorClose = SoundLibrary.Get(SoundLibrary.DoorClose);
        if (reverseBeeper == null) reverseBeeper = SoundLibrary.Get(SoundLibrary.ReverseBeeper);
        if (stationAmbience == null) stationAmbience = SoundLibrary.Get(SoundLibrary.StationAmbience);
        if (streetPeople == null) streetPeople = SoundLibrary.Get(SoundLibrary.StreetPeople);
        if (nightInsects == null) nightInsects = SoundLibrary.Get(SoundLibrary.NightInsects);
        if (dogBark == null) dogBark = SoundLibrary.Get(SoundLibrary.DogBark);
        if (passengerSneeze == null) passengerSneeze = SoundLibrary.Get(SoundLibrary.PassengerSneeze);
        if (heavyVehiclePass == null) heavyVehiclePass = SoundLibrary.Get(SoundLibrary.HeavyVehiclePass);
    }

    void ApplyProductionProfile()
    {
        if (productionProfile == null) return;
        engineIdle = productionProfile.engineIdle != null ? productionProfile.engineIdle : engineIdle;
        engineLoad = productionProfile.engineLoad != null ? productionProfile.engineLoad : engineLoad;
        tyreRoll = productionProfile.tyreRoll != null ? productionProfile.tyreRoll : tyreRoll;
        tyreSqueal = productionProfile.tyreSqueal != null ? productionProfile.tyreSqueal : tyreSqueal;
        brakeSqueal = productionProfile.brakeSqueal != null ? productionProfile.brakeSqueal : brakeSqueal;
        airHiss = productionProfile.airHiss != null ? productionProfile.airHiss : airHiss;
        collisionHit = productionProfile.collisionHit != null ? productionProfile.collisionHit : collisionHit;
        passengerChatter = productionProfile.passengerChatter != null ? productionProfile.passengerChatter : passengerChatter;
        airConditioning = productionProfile.airConditioning != null ? productionProfile.airConditioning : airConditioning;
        cityAmbience = productionProfile.cityAmbience != null ? productionProfile.cityAmbience : cityAmbience;
        uiClick = productionProfile.uiClick != null ? productionProfile.uiClick : uiClick;
        dockingChime = productionProfile.dockingChime != null ? productionProfile.dockingChime : dockingChime;
        missionFanfare = productionProfile.missionFanfare != null ? productionProfile.missionFanfare : missionFanfare;
        rankJingle = productionProfile.rankJingle != null ? productionProfile.rankJingle : rankJingle;
    }

    /// <summary>
    /// Hands an audio event to the optional bridge. The bridge is preferred through
    /// <see cref="IRealBusAudioEventSink"/> because the old name-based
    /// <c>SendMessage</c> silently did nothing when the method was missing or renamed,
    /// which made a broken bridge indistinguishable from an absent one.
    /// </summary>
    void ForwardEvent(string eventName)
    {
        if (fmodEventBridge == null) return;

        if (fmodEventBridge is IRealBusAudioEventSink sink)
        {
            sink.PlayRealBusEvent(eventName);
            return;
        }

        // Legacy hook for a bridge that has not adopted the interface yet.
        fmodEventBridge.SendMessage("PlayRealBusEvent", eventName, SendMessageOptions.DontRequireReceiver);
    }

    AudioSource EnsureLoop(GameObject owner, AudioClip clip, string label, float volume, bool spatial = true)
    {
        GameObject child = new GameObject(label); child.transform.SetParent(owner.transform, false);
        AudioSource source = AddSource(child, true, spatial ? 0.82f : 0f); source.clip = clip; source.volume = volume;
        if (clip != null && source.isActiveAndEnabled && source.gameObject.activeInHierarchy) source.Play(); return source;
    }

    static AudioSource AddSource(GameObject owner, bool loop, float spatialBlend)
    {
        AudioSource source = owner.AddComponent<AudioSource>(); source.playOnAwake = false; source.loop = loop; source.spatialBlend = spatialBlend; source.rolloffMode = AudioRolloffMode.Logarithmic; source.maxDistance = 80f; return source;
    }

    static void Configure(AudioSource source, float volume, float pitch)
    {
        if (source == null || !source.isActiveAndEnabled || !source.gameObject.activeInHierarchy) return;
        source.volume = volume; source.pitch = pitch;
        if (source.clip != null && !source.isPlaying) source.Play();
    }

    /// <summary>
    /// Builds every clip the game needs when no production audio is installed. The
    /// buffers come from <see cref="ProceduralAudio" /> so that the looping engine and
    /// tyre samples are genuinely periodic - the earlier generators faded every clip
    /// in and out, which made a one-second loop pulse once per second.
    /// </summary>
    void CreateFallbackClips()
    {
        ProceduralAudio.ClipSpec[] library = ProceduralAudio.BuildFallbackLibrary();
        for (int i = 0; i < library.Length; i++)
        {
            ProceduralAudio.ClipSpec spec = library[i];
            AudioClip clip = ProceduralAudio.ToClip(spec.name, spec.samples, spec.loop);
            switch (spec.key)
            {
                case "engineIdle":     if (engineIdle == null) engineIdle = clip; break;
                case "engineLoad":     if (engineLoad == null) engineLoad = clip; break;
                case "tyreRoll":       if (tyreRoll == null) tyreRoll = clip; break;
                case "tyreSqueal":     if (tyreSqueal == null) tyreSqueal = clip; break;
                case "brakeSqueal":    if (brakeSqueal == null) brakeSqueal = clip; break;
                case "airHiss":        if (airHiss == null) airHiss = clip; break;
                case "uiClick":        if (uiClick == null) uiClick = clip; break;
                case "dockingChime":   if (dockingChime == null) dockingChime = clip; break;
                case "missionFanfare": if (missionFanfare == null) missionFanfare = clip; break;
                case "rankJingle":     if (rankJingle == null) rankJingle = clip; break;
                case "collisionHit":   if (collisionHit == null) collisionHit = clip; break;
                case "cityAmbience":   if (cityAmbience == null) cityAmbience = clip; break;
                case "airConditioning": if (passengerChatter == null && airConditioning == null) airConditioning = clip; break;
            }
        }
    }
}
