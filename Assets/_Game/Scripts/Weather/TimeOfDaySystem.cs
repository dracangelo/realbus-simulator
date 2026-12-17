using System;
using UnityEngine;

public class TimeOfDaySystem : MonoBehaviour
{
    /// <summary>Which calendar day the sun is computed for.</summary>
    public enum CalendarSource
    {
        /// <summary>Today's real date, so a city looks the way it does outside right now.</summary>
        Today,
        /// <summary>A chosen month and day, to drive a December evening in Hamburg in July.</summary>
        FixedDate
    }

    public static TimeOfDaySystem Instance { get; private set; }

    [Header("References")]
    public Light directionalSun;
    public SkyController skyController;

    [Header("Clock")]
    [Tooltip("Follow the mission timetable. When off, the world clock keeps its own compressed day cycle: the timetable is a running sheet for stops and punctuality, not a lighting timer.")]
    public bool followScheduleManager = false;
    [Tooltip("Advance the world clock. Turning this off pins the sky to currentTimeMinutes without touching the mission schedule.")]
    public bool advanceTimeAutomatically = true;
    [Tooltip("Real minutes for one full 24-hour world day when not following the mission schedule. 0 falls back to secondsPerGameMinute.")]
    public float dayLengthRealMinutes = 120f;
    public float startTimeMinutes = 480f;
    public float currentTimeMinutes = 480f;
    [Tooltip("Legacy 1 game minute = N real seconds rate. Only used when dayLengthRealMinutes is 0.")]
    public float secondsPerGameMinute = 60f;

    [Header("Real Sun")]
    [Tooltip("Put the sun where it really is for the active city: its own sunrise, sunset, noon height and direction for the calendar date, on the city's local clock. Without an active city the fallback sun below is used.")]
    public bool useRealSun = true;
    public CalendarSource calendar = CalendarSource.Today;
    [Tooltip("Month for a fixed calendar date.")]
    [Range(1, 12)] public int fixedMonth = 6;
    [Tooltip("Day of the month for a fixed calendar date; clamped to the month's length.")]
    [Range(1, 31)] public int fixedDay = 21;

    [Header("Fallback Sun")]
    [Tooltip("Used when the real sun is off or there is no city to place it over.")]
    public float sunriseMinutes = 360f;
    public float sunsetMinutes = 1080f;
    [Tooltip("Sun elevation at solar noon, in degrees above the horizon.")]
    public float noonSunElevation = 68f;
    [Tooltip("How far below the horizon the sun travels at solar midnight. A real arc keeps sunrise and the star fade continuous.")]
    public float midnightSunElevation = -34f;
    public float sunriseAzimuth = 85f;
    public float sunsetAzimuth = 275f;

    [Header("Sun Colour")]
    [Tooltip("The sun on the horizon: deep orange, the light that makes golden hour read as gold.")]
    public Color horizonSunColor = new Color(1.00f, 0.46f, 0.20f, 1f);
    [Tooltip("A few degrees up: still warm, already bright.")]
    public Color lowSunColor = new Color(1.00f, 0.80f, 0.58f, 1f);
    [Tooltip("Overhead: nearly neutral, so noon is not tinted.")]
    public Color noonSunColor = new Color(1.00f, 0.985f, 0.960f, 1f);

    [Header("Lighting")]
    public Gradient skyTintByDayPhase;
    public AnimationCurve ambientIntensityByDayPhase = AnimationCurve.EaseInOut(0f, 0.18f, 1f, 1f);
    public AnimationCurve sunIntensityByDayPhase = AnimationCurve.EaseInOut(0f, 0.05f, 1f, 1f);
    // Keep the clear-sky shadow in the brief's 0.8–0.9 band all day. The old
    // curve fell to 0.7 at sunset, which made a clear late afternoon look hazier
    // than the weather actually was. Cloud still multiplies this down.
    public AnimationCurve shadowStrengthByDayPhase = AnimationCurve.EaseInOut(0f, 0.92f, 1f, 0.82f);

    [Header("Night Lights")]
    public Light[] streetLights;
    public Light[] busHeadLights;
    public Light[] busInteriorLights;
    public GameObject[] streetLightObjects;
    public GameObject[] busHeadLightObjects;
    public GameObject[] busInteriorLightObjects;
    public float nightStreetLightIntensity = 1.15f;
    public float nightHeadlightIntensity = 1.25f;
    public float nightInteriorIntensity = 0.65f;

    BusController _interiorLightBus;

    public bool IsNight { get; private set; }
    /// <summary>Artificial light demand, fading in below the horizon and out at dawn.</summary>
    public float ArtificialLightFactor { get; private set; }
    public float DayPhase01 { get; private set; }
    /// <summary>How much of the day's shadow survives the cloud (1 clear, 0.12 overcast).</summary>
    public float WeatherShadowScale { get; private set; } = 1f;
    /// <summary>Sun height above the horizon in degrees; negative when it has set.</summary>
    public float SunElevationDegrees { get; private set; }
    /// <summary>Compass bearing of the sun in degrees, sweeping east to west across the day.</summary>
    public float SunAzimuthDegrees { get; private set; }

    /// <summary>True when the sun follows a real place and date rather than the fallback arc.</summary>
    public bool RealSunActive { get; private set; }
    /// <summary>Sunrise on the local clock, in minutes: the real one when the real sun is active.</summary>
    public float SunriseMinutes => RealSunActive ? _realSunrise : sunriseMinutes;
    /// <summary>Sunset on the local clock, in minutes: the real one when the real sun is active.</summary>
    public float SunsetMinutes => RealSunActive ? _realSunset : sunsetMinutes;
    /// <summary>Today's sun for the active place (valid when <see cref="RealSunActive"/>).</summary>
    public SolarCalculator.Day SunDay => _sunDay;
    /// <summary>Local UTC offset for the calendar date, daylight saving included.</summary>
    public double UtcOffsetHours => _utcOffsetHours;
    /// <summary>The place the real sun is computed for, or null.</summary>
    public string SunPlaceName => _hasLocation ? _placeName : null;

    /// <summary>
    /// The world's calendar day. It starts at today's date (or the fixed date) and
    /// turns over each time the world clock passes midnight, so a long session sees
    /// the days lengthen or shorten.
    /// </summary>
    public DateTime CalendarDate
    {
        get
        {
            if (!_calendarReady) ResetCalendar();
            return _calendarDate;
        }
    }

    /// <summary>The world's date: the running clock's when there is one, else today's.</summary>
    public static DateTime CurrentDate() => Instance != null ? Instance.CalendarDate : DateTime.Now.Date;

    bool _calendarReady;
    DateTime _calendarDate;
    bool _hasLocation;
    bool _manualLocation;
    double _latitude;
    double _longitude;
    CityTimeZone.Zone _zone;
    string _placeName;
    CityDefinition _boundCity;
    bool _dayValid;
    DateTime _dayDate;
    SolarCalculator.Day _sunDay;
    double _utcOffsetHours;
    float _realSunrise = 360f;
    float _realSunset = 1080f;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        EnsureDefaultGradient();
    }

    void Start()
    {
        if (directionalSun == null && skyController != null)
            directionalSun = skyController.sunLight;
        if (skyController == null)
            skyController = FindAnyObjectByType<SkyController>();

        AutoBindLights();
        // Start the world at the timetable's opening hour, then let the compressed
        // day cycle take over. The two clocks answer different questions: one is the
        // running board, the other is how high the sun is.
        currentTimeMinutes = Mathf.Repeat(
            ScheduleManager.Instance != null ? ScheduleManager.Instance.currentTimeMinutes : startTimeMinutes,
            1440f);
        ApplyTimeOfDayImmediate();
    }

    void Update()
    {
        float before = currentTimeMinutes;
        if (followScheduleManager && ScheduleManager.Instance != null)
        {
            currentTimeMinutes = ScheduleManager.Instance.currentTimeMinutes;
        }
        else if (advanceTimeAutomatically)
        {
            currentTimeMinutes = AdvanceMinutes(
                currentTimeMinutes, Time.deltaTime, dayLengthRealMinutes, secondsPerGameMinute);
        }

        if (CrossedMidnight(before, currentTimeMinutes)) AdvanceCalendarDays(1);
        ApplyTimeOfDayImmediate();
    }

    /// <summary>
    /// True when a clock step went forward through midnight: the reading fell by more
    /// than half a day. A schedule clock that is set back an hour is not a new day.
    /// </summary>
    public static bool CrossedMidnight(float beforeMinutes, float afterMinutes)
        => Mathf.Repeat(afterMinutes, 1440f) < Mathf.Repeat(beforeMinutes, 1440f) - 720f;

    // ── Calendar and place ───────────────────────────────────────────

    /// <summary>Restarts the calendar from today's date or the fixed date.</summary>
    public void ResetCalendar()
    {
        DateTime today = DateTime.Now.Date;
        _calendarDate = calendar == CalendarSource.FixedDate
            ? FixedDateIn(today.Year, fixedMonth, fixedDay)
            : today;
        _calendarReady = true;
        _dayValid = false;
    }

    /// <summary>A month and day in a year, with the day clamped to the month (31 February is the 28th or 29th).</summary>
    public static DateTime FixedDateIn(int year, int month, int day)
    {
        int m = Mathf.Clamp(month, 1, 12);
        return new DateTime(year, m, Mathf.Clamp(day, 1, DateTime.DaysInMonth(year, m)));
    }

    /// <summary>Sets the world's calendar day and recomputes the sun for it.</summary>
    public void SetCalendarDate(DateTime date, bool applyImmediately = true)
    {
        _calendarDate = date.Date;
        _calendarReady = true;
        _dayValid = false;
        if (applyImmediately) ApplyTimeOfDayImmediate();
    }

    public void AdvanceCalendarDays(int days)
        => SetCalendarDate(CalendarDate.AddDays(days), applyImmediately: false);

    /// <summary>
    /// Places the sun over a location explicitly, instead of over the active city.
    /// For scenes with no city, tools and tests.
    /// </summary>
    public void SetLocation(string placeName, double latitude, double longitude, CityTimeZone.Zone zone, bool applyImmediately = true)
    {
        _placeName = placeName;
        _latitude = latitude;
        _longitude = longitude;
        _zone = zone;
        _hasLocation = true;
        _manualLocation = true;
        _boundCity = null;
        _dayValid = false;
        if (applyImmediately) ApplyTimeOfDayImmediate();
    }

    /// <summary>Forgets an explicit location; the active city (if any) takes over again.</summary>
    public void ClearLocation()
    {
        _manualLocation = false;
        _hasLocation = false;
        _boundCity = null;
        _dayValid = false;
    }

    /// <summary>Follows the active city, re-placing the sun when the player changes city.</summary>
    void RefreshLocationFromCity()
    {
        if (_manualLocation) return;
        CityDefinition city = CityManager.Instance != null ? CityManager.Instance.activeCity : null;
        if (city == _boundCity) return;

        _boundCity = city;
        _dayValid = false;
        if (city == null)
        {
            _hasLocation = false;
            return;
        }

        string countryCode = RoadSpawnResolver.ResolveCountry()?.countryCode;
        _placeName = city.cityName;
        _latitude = city.centreLat;
        _longitude = city.centreLon;
        _zone = CityTimeZone.Resolve(city.cityName, countryCode, city.centreLon);
        _hasLocation = true;
    }

    /// <summary>
    /// Real sun for the clock reading: today's sunrise and sunset (recomputed once a
    /// day), and the sun's actual elevation and bearing for this minute.
    /// </summary>
    void ApplyRealSun(float wrappedMinutes)
    {
        DateTime date = CalendarDate;
        if (!_dayValid || _dayDate != date)
        {
            _utcOffsetHours = _zone.OffsetOn(date);
            _sunDay = SolarCalculator.DayFor(_latitude, _longitude, date, _utcOffsetHours);
            _realSunrise = Mathf.Clamp((float)_sunDay.sunriseMinutes, 0f, 1440f);
            _realSunset = Mathf.Clamp((float)_sunDay.sunsetMinutes, _realSunrise, 1440f);
            _dayDate = date;
            _dayValid = true;
        }

        SolarCalculator.Position sun = SolarCalculator.PositionAtLocal(
            _latitude, _longitude, date, wrappedMinutes, _utcOffsetHours);
        SunElevationDegrees = (float)sun.elevation;
        SunAzimuthDegrees = (float)sun.azimuth;
    }

    /// <summary>
    /// The time of day the player sees: the sky clock when there is one, else the
    /// timetable clock, else midday. Everything that should look busier at rush
    /// hour and quieter after dark (traffic, passengers, pedestrians) reads this,
    /// so a dark sky never comes with a rush-hour crowd.
    /// </summary>
    public static float WorldMinutes(float fallbackMinutes = 720f)
    {
        if (Instance != null) return Instance.currentTimeMinutes;
        if (ScheduleManager.Instance != null) return ScheduleManager.Instance.currentTimeMinutes;
        return fallbackMinutes;
    }

    /// <summary>
    /// Real seconds per game minute for a configured day length. A 120 minute day
    /// runs 5 seconds per game minute; falling back to 0 keeps the old explicit
    /// rate for scenes and tests that authored one.
    /// </summary>
    public static float SecondsPerGameMinuteFor(float dayLengthRealMinutes, float fallbackSecondsPerGameMinute)
    {
        if (dayLengthRealMinutes > 0f)
            return Mathf.Max(0.01f, dayLengthRealMinutes * 60f / 1440f);
        return Mathf.Max(0.01f, fallbackSecondsPerGameMinute);
    }

    /// <summary>
    /// Advances and wraps the clock. Pure, so the visible day cycle can be checked
    /// without starting a frame.
    /// </summary>
    public static float AdvanceMinutes(float currentMinutes, float realSeconds,
        float dayLengthRealMinutes, float fallbackSecondsPerGameMinute)
    {
        float rate = SecondsPerGameMinuteFor(dayLengthRealMinutes, fallbackSecondsPerGameMinute);
        return Mathf.Repeat(currentMinutes + Mathf.Max(0f, realSeconds) / rate, 1440f);
    }

    /// <summary>
    /// World-clock minutes that pass per real minute: 12 for the default two-hour
    /// day, 1 when the sky follows the (real-time) mission timetable, 0 when the
    /// clock is pinned. Lets a briefing say when along a route the sky will turn.
    /// </summary>
    public float WorldMinutesPerRealMinute
    {
        get
        {
            if (followScheduleManager && ScheduleManager.Instance != null) return 1f;
            if (!advanceTimeAutomatically) return 0f;
            return 60f / SecondsPerGameMinuteFor(dayLengthRealMinutes, secondsPerGameMinute);
        }
    }

    /// <summary>Pins the world clock to an hour and updates the sky immediately.</summary>
    public void SetTimeOfDay(float minutes, bool applyImmediately = true)
    {
        currentTimeMinutes = Mathf.Repeat(minutes, 1440f);
        if (applyImmediately) ApplyTimeOfDayImmediate();
    }

    /// <summary>Shifts the world clock by a number of game minutes.</summary>
    public void ShiftTimeOfDay(float minutes)
        => SetTimeOfDay(currentTimeMinutes + minutes);

    public float GetSunIntensityMultiplier()
    {
        return sunIntensityByDayPhase != null ? Mathf.Max(0f, sunIntensityByDayPhase.Evaluate(RealismRules.Daylight(currentTimeMinutes, SunriseMinutes, SunsetMinutes))) : 1f;
    }

    public float GetAmbientIntensityMultiplier()
    {
        return ambientIntensityByDayPhase != null ? Mathf.Max(0f, ambientIntensityByDayPhase.Evaluate(RealismRules.Daylight(currentTimeMinutes, SunriseMinutes, SunsetMinutes))) : 1f;
    }

    public float GetShadowStrength()
    {
        return shadowStrengthByDayPhase != null ? Mathf.Clamp01(shadowStrengthByDayPhase.Evaluate(DayPhase01)) : 0.8f;
    }

    public Color GetSkyTint()
    {
        return skyTintByDayPhase != null ? skyTintByDayPhase.Evaluate(DayPhase01) : Color.white;
    }

    /// <summary>
    /// Daylight strength (0 at night, 1 at noon). Shares <see cref="RealismRules.Daylight"/>
    /// with the sky and fog so a time of day cannot mean two different brightnesses.
    /// </summary>
    public float GetDaylightFactor()
        => RealismRules.Daylight(currentTimeMinutes, SunriseMinutes, SunsetMinutes);

    /// <summary>
    /// How warm the sunlight is at the current sun height. Weather sets the colour
    /// of the light (grey under cloud, blue in snow); the sun's height sets its
    /// temperature, and without this every state was equally white at dawn and at
    /// noon - the single biggest reason a low sun read as a dimmer noon.
    /// </summary>
    public Color GetSunTint()
        => SunTintFor(SunElevationDegrees, horizonSunColor, lowSunColor, noonSunColor);

    /// <summary>
    /// Sunlight colour for a solar elevation: deep orange on the horizon, gold a few
    /// degrees up, neutral by mid-morning. Pure, because this is the rule that makes
    /// sunrise look like sunrise.
    /// </summary>
    public static Color SunTintFor(float elevationDegrees, Color horizon, Color low, Color noon)
    {
        if (elevationDegrees <= 0f) return horizon;
        if (elevationDegrees < 8f) return Color.Lerp(horizon, low, elevationDegrees / 8f);
        if (elevationDegrees < 25f) return Color.Lerp(low, noon, (elevationDegrees - 8f) / 17f);
        return noon;
    }

    /// <summary>
    /// How much of the direct sun reaches the ground, from its elevation. A sun that
    /// is already below the horizon still had a full-strength directional light in
    /// the scene, which lit rooftops from underneath at night; this fades it out over
    /// the same few degrees where the real thing disappears into the horizon haze.
    /// </summary>
    public float GetSunVisibilityFactor() => SunVisibilityFor(SunElevationDegrees);

    public static float SunVisibilityFor(float elevationDegrees)
        => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-6f, 2f, elevationDegrees));

    /// <summary>
    /// Unit vector from the world toward the sun, derived from the arc rather than
    /// from the light's transform, so the sky, the moon and anything else asking can
    /// agree on where the sun is even when no directional light exists.
    /// </summary>
    public Vector3 GetSunDirection()
    {
        float elevation = SunElevationDegrees * Mathf.Deg2Rad;
        float azimuth = SunAzimuthDegrees * Mathf.Deg2Rad;
        return new Vector3(
            Mathf.Cos(elevation) * Mathf.Sin(azimuth),
            Mathf.Sin(elevation),
            Mathf.Cos(elevation) * Mathf.Cos(azimuth));
    }

    /// <summary>
    /// Sun elevation for a clock reading, as a continuous arc: half a sine above the
    /// horizon between sunrise and sunset, and half a trough below it through the
    /// night. The old step between a noon pose and a midnight pose made dawn and
    /// dusk jump, which the clouds and stars then followed.
    /// </summary>
    public static float SunElevationAt(float minutes, float sunrise, float sunset, float noonElevation, float midnightElevation)
    {
        float wrapped = Mathf.Repeat(minutes, 1440f);
        float daySpan = Mathf.Max(1f, sunset - sunrise);
        float nightSpan = Mathf.Max(1f, 1440f - daySpan);

        if (wrapped >= sunrise && wrapped < sunset)
            return noonElevation * Mathf.Sin((wrapped - sunrise) / daySpan * Mathf.PI);

        float intoNight = wrapped >= sunset ? wrapped - sunset : wrapped + 1440f - sunset;
        return midnightElevation * Mathf.Sin(intoNight / nightSpan * Mathf.PI);
    }

    void ApplyTimeOfDayImmediate()
    {
        float wrappedMinutes = Mathf.Repeat(currentTimeMinutes, 1440f);

        RefreshLocationFromCity();
        RealSunActive = useRealSun && _hasLocation;
        if (RealSunActive) ApplyRealSun(wrappedMinutes);

        float sunrise = SunriseMinutes;
        float sunset = SunsetMinutes;
        float daylightSpan = Mathf.Max(1f, sunset - sunrise);
        DayPhase01 = Mathf.Clamp01((wrappedMinutes - sunrise) / daylightSpan);
        IsNight = wrappedMinutes < sunrise || wrappedMinutes >= sunset;

        if (!RealSunActive)
        {
            SunElevationDegrees = SunElevationAt(wrappedMinutes, sunrise, sunset, noonSunElevation, midnightSunElevation);

            // Azimuth keeps travelling after sunset instead of snapping back east, so the
            // moon (which sits opposite the sun) crosses the sky in one sweep too.
            float nightSpan = Mathf.Max(1f, 1440f - daylightSpan);
            float nightProgress = wrappedMinutes >= sunset
                ? (wrappedMinutes - sunset) / nightSpan
                : (wrappedMinutes + 1440f - sunset) / nightSpan;
            SunAzimuthDegrees = IsNight
                ? Mathf.Lerp(sunsetAzimuth, sunriseAzimuth + 360f, Mathf.Clamp01(nightProgress))
                : Mathf.Lerp(sunriseAzimuth, sunsetAzimuth, Mathf.Clamp01((wrappedMinutes - sunrise) / daylightSpan));
        }
        ArtificialLightFactor = ArtificialLightFactorFor(SunElevationDegrees);

        if (directionalSun != null)
        {
            // A directional light shines along its forward axis, so x = 90 is level
            // with the horizon and x = 0 points straight down: this is the elevation.
            directionalSun.transform.rotation = Quaternion.Euler(90f - SunElevationDegrees, SunAzimuthDegrees, 0f);
            if (directionalSun.shadows == LightShadows.None) directionalSun.shadows = LightShadows.Soft;
            directionalSun.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
            // The clock says how long the shadows should be; the weather says whether
            // they should be there at all.
            WeatherShadowScale = SkyEnvironmentController.Instance != null
                ? WeatherLighting.ShadowStrengthScale(SkyEnvironmentController.Instance.cloudCoverage)
                : 1f;
            directionalSun.shadowStrength = GetShadowStrength() * WeatherShadowScale;
        }

        ApplyManagedLights(streetLights, ArtificialLightFactor, nightStreetLightIntensity);
        ApplyManagedLights(busHeadLights, ArtificialLightFactor, nightHeadlightIntensity);
        ApplyManagedLights(busInteriorLights, InteriorLightFactor(ArtificialLightFactor, InteriorLightOverride), nightInteriorIntensity);
        ApplyManagedObjects(streetLightObjects, IsNight);
        ApplyManagedObjects(busHeadLightObjects, IsNight);
        ApplyManagedObjects(busInteriorLightObjects, InteriorLightOverride == 1 || (InteriorLightOverride < 0 && IsNight));
    }

    /// <summary>The saloon light switch: -1 automatic (after dark), 0 off, 1 on.</summary>
    public static int InteriorLightOverride = -1;

    /// <summary>Saloon light level: the dusk factor on automatic, otherwise what the switch says.</summary>
    public static float InteriorLightFactor(float artificialFactor, int switchOverride)
        => switchOverride < 0 ? artificialFactor : switchOverride == 0 ? 0f : 1f;

    public static float ArtificialLightFactorFor(float sunElevationDegrees)
        => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-6f, 6f, sunElevationDegrees));

    void ApplyManagedLights(Light[] lights, float factor, float targetIntensity)
    {
        if (lights == null)
            return;

        for (int i = 0; i < lights.Length; i++)
        {
            var lightRef = lights[i];
            if (lightRef == null)
                continue;

            bool active = factor > 0.005f;
            if (lightRef.enabled != active) lightRef.enabled = active;
            float intensity = targetIntensity * factor;
            if (Mathf.Abs(lightRef.intensity - intensity) > 0.01f) lightRef.intensity = intensity;
        }
    }

    void AutoBindLights()
    {
        if (streetLights == null || streetLights.Length == 0)
            streetLights = FindLightsByName("street", "lamp");
        if (busHeadLights == null || busHeadLights.Length == 0)
            busHeadLights = FindLightsByName("head", "front");
        // GameObject arrays are explicit visual-only assignments. Guessing them
        // by name disabled FrontLeft/FrontRight WheelColliders during daylight.
        // Automatic discovery must only ever bind actual Light components.
    }

    /// <summary>
    /// Binds the actual player bus cabin lights. Imported bus models often provide
    /// emissive lamp meshes without Light components, so add a pair of low-cost,
    /// shadowless cabin fills when no authored lights are present.
    /// </summary>
    public void BindBusInteriorLighting(BusController bus)
    {
        if (bus == null || _interiorLightBus == bus)
            return;

        _interiorLightBus = bus;
        var authoredLights = new System.Collections.Generic.List<Light>();
        foreach (Light lightRef in bus.GetComponentsInChildren<Light>(true))
        {
            if (lightRef == null || lightRef == directionalSun)
                continue;

            string lowerName = lightRef.name.ToLowerInvariant();
            if (lowerName.Contains("interior") || lowerName.Contains("cabin") || lowerName.Contains("saloon"))
                authoredLights.Add(lightRef);
        }

        if (authoredLights.Count == 0)
        {
            authoredLights.Add(CreateCabinFillLight(bus.transform, "Cabin Interior Fill Front", new Vector3(0f, 2.65f, 2.1f)));
            authoredLights.Add(CreateCabinFillLight(bus.transform, "Cabin Interior Fill Rear", new Vector3(0f, 2.65f, -2.1f)));
        }

        busInteriorLights = authoredLights.ToArray();
        // The scene may already be past Start when the selected bus is replaced.
        // Apply the current phase immediately so it never flashes on in daylight.
        ApplyManagedLights(busInteriorLights, InteriorLightFactor(ArtificialLightFactor, InteriorLightOverride), nightInteriorIntensity);
    }

    Light CreateCabinFillLight(Transform busRoot, string lightName, Vector3 localPosition)
    {
        var lightObject = new GameObject(lightName);
        lightObject.transform.SetParent(busRoot, false);
        lightObject.transform.localPosition = localPosition;

        Light lightRef = lightObject.AddComponent<Light>();
        lightRef.type = LightType.Point;
        lightRef.color = new Color(1f, 0.82f, 0.62f);
        lightRef.intensity = nightInteriorIntensity;
        lightRef.range = 5.5f;
        lightRef.shadows = LightShadows.None;
        lightRef.enabled = ArtificialLightFactor > 0.005f;
        lightRef.intensity = nightInteriorIntensity * ArtificialLightFactor;
        return lightRef;
    }

    Light[] FindLightsByName(params string[] nameTokens)
    {
        var allLights = FindObjectsByType<Light>(FindObjectsInactive.Include);
        var matches = new System.Collections.Generic.List<Light>();

        for (int i = 0; i < allLights.Length; i++)
        {
            var lightRef = allLights[i];
            if (lightRef == null || lightRef == directionalSun)
                continue;

            // StreetFurnitureStreamer owns generated road lamps and limits active lights
            // to the camera radius. Do not capture their LampHead children here.
            bool generatedStreetLight = false;
            for (Transform ancestor = lightRef.transform; ancestor != null; ancestor = ancestor.parent)
            {
                if (ancestor.name.StartsWith("StreetLight_", System.StringComparison.Ordinal))
                {
                    generatedStreetLight = true;
                    break;
                }
            }
            if (generatedStreetLight) continue;

            string lower = lightRef.name.ToLowerInvariant();
            for (int tokenIndex = 0; tokenIndex < nameTokens.Length; tokenIndex++)
            {
                if (lower.Contains(nameTokens[tokenIndex]))
                {
                    matches.Add(lightRef);
                    break;
                }
            }
        }

        return matches.ToArray();
    }

    void ApplyManagedObjects(GameObject[] objects, bool active)
    {
        if (objects == null)
            return;

        for (int i = 0; i < objects.Length; i++)
        {
            var target = objects[i];
            if (target == null)
                continue;

            // Protect stale serialized assignments too. A lighting toggle must
            // never deactivate vehicle physics, a camera, or their ancestors.
            if (target.GetComponentInChildren<Collider>(true) != null ||
                target.GetComponentInChildren<Rigidbody>(true) != null ||
                target.GetComponentInChildren<Camera>(true) != null)
                continue;

            target.SetActive(active);
        }
    }

    /// <summary>
    /// True when the gradient was actually authored. A component that was added at
    /// run time arrives with Unity's built-in two-key white gradient rather than a
    /// null one, so a length check alone would keep a colourless sky.
    /// </summary>
    public bool HasAuthoredSkyGradient() => IsAuthoredSkyGradient(skyTintByDayPhase);

    public static bool IsAuthoredSkyGradient(Gradient gradient)
    {
        if (gradient == null) return false;
        GradientColorKey[] keys = gradient.colorKeys;
        if (keys == null || keys.Length < 3) return false;

        for (int i = 0; i < keys.Length; i++)
        {
            Color color = keys[i].color;
            if (Mathf.Abs(color.r - 1f) + Mathf.Abs(color.g - 1f) + Mathf.Abs(color.b - 1f) > 0.15f)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Warmth is confined to the hour around sunrise and sunset. The old keys held
    /// orange through the first fifth of the day, so the sky at 08:00 - a 34 degree
    /// sun - was a brown-purple that no real morning has.
    /// </summary>
    public static Gradient CreateDefaultSkyGradient()
    {
        // Unity's Gradient takes at most eight colour keys; nine are rejected whole,
        // leaving the built-in white gradient in place and a colourless sky.
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.05f, 0.07f, 0.16f), 0f),
                new GradientColorKey(new Color(0.85f, 0.42f, 0.24f), 0.035f),
                new GradientColorKey(new Color(0.98f, 0.68f, 0.42f), 0.09f),
                new GradientColorKey(new Color(0.60f, 0.76f, 0.96f), 0.14f),
                new GradientColorKey(new Color(0.50f, 0.72f, 0.98f), 0.5f),
                new GradientColorKey(new Color(0.60f, 0.74f, 0.94f), 0.78f),
                new GradientColorKey(new Color(0.98f, 0.60f, 0.32f), 0.92f),
                new GradientColorKey(new Color(0.06f, 0.08f, 0.18f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        return gradient;
    }

    void EnsureDefaultGradient()
    {
        if (HasAuthoredSkyGradient()) return;
        skyTintByDayPhase = CreateDefaultSkyGradient();
    }
}
