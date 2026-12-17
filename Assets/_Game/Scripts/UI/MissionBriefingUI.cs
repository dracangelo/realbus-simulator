using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

public class MissionBriefingUI : MonoBehaviour
{
    public static MissionBriefingUI Instance { get; private set; }

    [Header("Panel")]
    public CanvasGroup briefingCanvasGroup;
    public GameObject briefingPanel;
    public Image backgroundOverlay;

    [Header("Header")]
    public TextMeshProUGUI cityNameText;
    public TextMeshProUGUI routeNameText;
    public RouteMapGraphic routeMap;
    public Image accentLine;

    [Header("Route Stats")]
    public TextMeshProUGUI stopsCountText;
    public TextMeshProUGUI fareText;
    public TextMeshProUGUI departureText;
    public TextMeshProUGUI durationText;
    public TextMeshProUGUI difficultyText;
    StarRatingGraphic difficultyStars;

    /// <summary>The difficulty stars, drawn over the difficulty label's left edge.</summary>
    StarRatingGraphic DifficultyStars()
    {
        if (difficultyStars != null) return difficultyStars;
        var go = new GameObject("DifficultyStars", typeof(RectTransform), typeof(StarRatingGraphic));
        go.transform.SetParent(difficultyText.transform, false);
        var rect = (RectTransform)go.transform;
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, .5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(Mathf.Max(60f, difficultyText.fontSize * 1.15f * 5f), 0f);
        difficultyStars = go.GetComponent<StarRatingGraphic>();
        difficultyStars.litColor = UITheme.TertiaryDim;
        difficultyStars.raycastTarget = false;
        return difficultyStars;
    }
    public TextMeshProUGUI targetText;

    [Header("Stops List")]
    public TextMeshProUGUI stopsListText;

    [Header("Buttons")]
    public Button startButton;
    public TextMeshProUGUI startButtonText;
    public Button cancelButton;
    public TextMeshProUGUI cancelButtonText;

    [Header("Mission Data — fallback if GameState empty")]
    public MissionData missionData;

    private BusRoute activeRoute;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void Start()
    {
        Debug.Log($"BriefingUI Start — MissionManager: {MissionManager.Instance != null}");
        Debug.Log($"BriefingUI Start — MapSystem active: {GameObject.Find("MapSystem") != null}");
    
        ApplyTheme();
        SetupButtons();

        // Get route from GameState or fallback to MissionData
        if (GameState.Instance?.selectedRoute != null)
            activeRoute = GameState.Instance.selectedRoute;
        else if (missionData?.route != null)
            activeRoute = missionData.route;

        ShowBriefing();
    }

    void ApplyTheme()
    {
        if (backgroundOverlay)
            backgroundOverlay.color = UITheme.WithAlpha(UITheme.Background, 0.95f);

        if (accentLine)
            accentLine.color = UITheme.Accent;

        // Start button
        if (startButton)
        {
            var img = startButton.GetComponent<Image>();
            if (img) img.color = UITheme.Accent;
            var cols = startButton.colors;
            cols.normalColor = UITheme.Accent;
            cols.highlightedColor = UITheme.AccentDim;
            cols.pressedColor = UITheme.WithAlpha(UITheme.Accent, 0.7f);
            startButton.colors = cols;
        }

        if (startButtonText)
        {
            startButtonText.text = "START MISSION";
            startButtonText.color = UITheme.Background;
            startButtonText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
            startButtonText.characterSpacing = 3f;
        }

        // Cancel button
        if (cancelButton)
        {
            var img = cancelButton.GetComponent<Image>();
            if (img) img.color = UITheme.SurfaceContainer;
            var cols = cancelButton.colors;
            cols.normalColor = UITheme.SurfaceContainer;
            cols.highlightedColor = UITheme.SurfaceHigh;
            cancelButton.colors = cols;
        }

        if (cancelButtonText)
        {
            cancelButtonText.text = "CANCEL";
            cancelButtonText.color = UITheme.TextSecondary;
            cancelButtonText.font = UITheme.GetFont(UITheme.FontWeight.Medium);
            cancelButtonText.characterSpacing = 2f;
        }

        // Stat labels color
        ApplyStatTheme(stopsCountText, "— stops");
        ApplyStatTheme(fareText, $"{Money.Active.prefix.Trim()} —");
        ApplyStatTheme(departureText, "——:——");
        ApplyStatTheme(durationText, "— min");
    }

    void ApplyStatTheme(TextMeshProUGUI tmp, string placeholder)
    {
        if (tmp == null) return;
        tmp.text = placeholder;
        tmp.color = UITheme.TextPrimary;
        tmp.font = UITheme.GetFont(UITheme.FontWeight.Bold);
    }

    void SetupButtons()
    {
        startButton?.onClick.AddListener(OnStartMission);
        cancelButton?.onClick.AddListener(OnCancel);
    }

    public void ShowBriefing()
    {
        if (briefingPanel) briefingPanel.SetActive(true);
        if (briefingCanvasGroup)
            StartCoroutine(UIAnimator.FadeIn(briefingCanvasGroup, 0.3f));

        if (activeRoute == null)
        {
            if (routeNameText) routeNameText.text = "No route selected";
            return;
        }

        if (routeMap != null) routeMap.SetRoute(activeRoute);

        float scheduledDeparture = missionData != null ? missionData.scheduledDepartureTime : 480f;
        float scheduledDuration = missionData != null
            ? missionData.targetDurationMinutes
            : Mathf.Max(5f, activeRoute.estimatedTimeMinutes);
        if (DispatcherManager.Instance != null &&
            DispatcherManager.Instance.TryGetAssignment(activeRoute, out DispatchAssignment dispatch))
        {
            scheduledDeparture = dispatch.departureTimeMinutes;
            scheduledDuration = dispatch.targetDurationMinutes;
        }

        // City name
        var city = GameState.Instance?.selectedCity ?? CityManager.Instance?.activeCity;
        if (cityNameText)
        {
            cityNameText.text = city != null
                ? $"{city.cityName}, {city.country}".ToUpper()
                : "UNKNOWN CITY";
            cityNameText.color = UITheme.TextSecondary;
            cityNameText.font = UITheme.GetFont(UITheme.FontWeight.Medium);
            cityNameText.characterSpacing = 3f;
        }

        // Route name
        if (routeNameText)
        {
            routeNameText.text = missionData != null && !string.IsNullOrWhiteSpace(missionData.missionName)
                ? missionData.missionName
                : activeRoute.routeName;
            routeNameText.color = UITheme.TextPrimary;
            routeNameText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        // Stats
        if (stopsCountText)
        {
            stopsCountText.text = $"{activeRoute.stops.Length}";
            stopsCountText.color = UITheme.Accent;
            stopsCountText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        if (fareText)
        {
            float fare = DispatcherManager.Instance != null
                ? DispatcherManager.Instance.GetFareForRoute(activeRoute)
                : activeRoute.baseFare;
            fareText.text = Money.Format(fare);
            fareText.color = UITheme.Success;
            fareText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        // A dispatch assignment overrides the mission template for this service.
        if (departureText)
        {
            departureText.text = FormatClockTime(scheduledDeparture);

            departureText.color = UITheme.TextPrimary;
            departureText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        if (durationText)
        {
            durationText.text = $"{scheduledDuration:F0} min";
            durationText.color = UITheme.TextPrimary;
            durationText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        if (difficultyText)
        {
            int difficulty = missionData != null ? Mathf.Clamp(missionData.starRating, 1, 5) : Mathf.Clamp(activeRoute.difficulty, 1, 5);
            // Drawn as shapes: neither UI font has a star glyph, so text stars were boxes.
            difficultyText.text = string.Empty;
            DifficultyStars().SetLitStars(difficulty);
        }

        if (targetText)
        {
            targetText.text = missionData != null
                ? $"{missionData.GetMissionTypeLabel()} • {missionData.GetScenarioObjectiveText()}" +
                  (missionData.scenarioBonusXP > 0 ? $" • +{missionData.scenarioBonusXP} XP bonus" : string.Empty)
                : $"Target {Mathf.Max(12, activeRoute.GetStopCount() * 4)}+ pax";
            targetText.color = UITheme.TextSecondary;
            targetText.font = UITheme.GetFont(UITheme.FontWeight.Medium);
        }

        // Stops list
        if (stopsListText)
        {
            string pressureSummary = missionData != null ? missionData.GetOperationalPressureText() : string.Empty;
            string stops = "";
            float interval = activeRoute.stops.Length > 1
                ? scheduledDuration / (activeRoute.stops.Length - 1)
                : 0f;
            var arrivals = new float[activeRoute.stops.Length];
            for (int i = 0; i < activeRoute.stops.Length; i++)
            {
                bool isFirst = i == 0;
                bool isLast = i == activeRoute.stops.Length - 1;
                string prefix = isFirst ? "◉  " : isLast ? "◉  " : "○  ";
                float arrival = scheduledDeparture + interval * i;
                arrivals[i] = arrival;
                stops += $"{prefix}{activeRoute.stops[i].stopName}  ·  {FormatClockTime(arrival)}\n";
            }

            string header = pressureSummary;
            var clock = TimeOfDaySystem.Instance;
            if (clock != null && clock.RealSunActive)
            {
                // The sky runs on the world clock, which is faster than the timetable:
                // predict each stop on that clock from now, assuming the run keeps time.
                var skyArrivals = new float[arrivals.Length];
                float skyRate = clock.WorldMinutesPerRealMinute;
                for (int i = 0; i < arrivals.Length; i++)
                    skyArrivals[i] = clock.currentTimeMinutes + (arrivals[i] - scheduledDeparture) * skyRate;
                string daylight = DaylightSummary(clock.CalendarDate, clock.SunDay, skyArrivals);
                header = string.IsNullOrWhiteSpace(header) ? daylight : $"{daylight}\n{header}";
            }
            stopsListText.text = string.IsNullOrWhiteSpace(header)
                ? stops.TrimEnd()
                : $"{header}\n\n{stops.TrimEnd()}";
            stopsListText.color = UITheme.TextSecondary;
            stopsListText.font = UITheme.GetFont(UITheme.FontWeight.Regular);
        }
    }

    /// <summary>
    /// One line on the light the run will be driven in: the date, the city's own
    /// sunrise and sunset, and the stop at which the street turns dark (or light).
    /// A December run in Hamburg and a December run in Nairobi read differently here,
    /// which is the point: headlights, glare and passengers' visibility follow it.
    /// </summary>
    public static string DaylightSummary(System.DateTime date, SolarCalculator.Day day, float[] stopArrivalMinutes)
    {
        string dateText = date.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture);
        switch (day.kind)
        {
            case SolarCalculator.DayKind.PolarDay:
                return $"{dateText}  ·  Midnight sun: daylight all run";
            case SolarCalculator.DayKind.PolarNight:
                return $"{dateText}  ·  Polar night: no sunrise today, headlights all run";
        }

        float sunrise = (float)day.sunriseMinutes;
        float sunset = (float)day.sunsetMinutes;
        string line = $"{dateText}  ·  Sunrise {FormatClockTime(sunrise)}  ·  Sunset {FormatClockTime(sunset)}";
        if (stopArrivalMinutes == null || stopArrivalMinutes.Length == 0) return line;

        bool Light(float minutes)
        {
            float m = Mathf.Repeat(minutes, 1440f);
            return m >= sunrise && m < sunset;
        }

        bool startsLight = Light(stopArrivalMinutes[0]);
        for (int i = 1; i < stopArrivalMinutes.Length; i++)
        {
            if (Light(stopArrivalMinutes[i]) == startsLight) continue;
            return startsLight
                ? $"{line}  ·  Dark from stop {i + 1}: headlights on"
                : $"{line}  ·  Light from stop {i + 1}";
        }
        return startsLight ? $"{line}  ·  All in daylight" : $"{line}  ·  Night run: headlights on";
    }

    static string FormatClockTime(float minutes)
    {
        int hour24 = Mathf.FloorToInt(minutes / 60f) % 24;
        int minute = Mathf.FloorToInt(minutes % 60f);
        int hour12 = hour24 % 12;
        if (hour12 == 0) hour12 = 12;
        return $"{hour12:00}:{minute:00} {(hour24 >= 12 ? "PM" : "AM")}";
    }

    void OnStartMission()
    {
        if (briefingPanel) briefingPanel.SetActive(false);
        LaunchMission();
    }

    IEnumerator StartAfterFade()
    {
        if (startButton) startButton.interactable = false;
        yield return StartCoroutine(UIAnimator.FadeOut(briefingCanvasGroup, 0.3f));
        LaunchMission();
    }

    void LaunchMission()
    {
        var route = activeRoute ?? missionData?.route;
        if (route == null)
        {
            Debug.LogError("MissionBriefingUI: No route to launch!");
            return;
        }

        var mm = MissionManager.Instance;
        if (mm == null)
        {
            Debug.LogError("MissionBriefingUI: MissionManager is null!");
            return;
        }

        mm.StartRoute(route);
        Debug.Log($"Mission started: {route.routeName}");
    }

    void OnCancel()
    {
        StartCoroutine(CancelAndGoBack());
    }

    IEnumerator CancelAndGoBack()
    {
        if (briefingCanvasGroup)
            yield return StartCoroutine(UIAnimator.FadeOut(briefingCanvasGroup, 0.25f));

        if (briefingPanel) briefingPanel.SetActive(false);
        SceneLoader.Instance?.LoadRouteSelect();
    }
}
