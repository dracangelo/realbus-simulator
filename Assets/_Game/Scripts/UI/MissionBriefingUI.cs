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
        ApplyStatTheme(fareText, "KES —");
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
            fareText.text = $"KES {fare:F0}";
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
            for (int i = 0; i < activeRoute.stops.Length; i++)
            {
                bool isFirst = i == 0;
                bool isLast = i == activeRoute.stops.Length - 1;
                string prefix = isFirst ? "◉  " : isLast ? "◉  " : "○  ";
                float arrival = scheduledDeparture + interval * i;
                stops += $"{prefix}{activeRoute.stops[i].stopName}  ·  {FormatClockTime(arrival)}\n";
            }
            stopsListText.text = string.IsNullOrWhiteSpace(pressureSummary)
                ? stops.TrimEnd()
                : $"{pressureSummary}\n\n{stops.TrimEnd()}";
            stopsListText.color = UITheme.TextSecondary;
            stopsListText.font = UITheme.GetFont(UITheme.FontWeight.Regular);
        }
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
