using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

public class MissionResultUI : MonoBehaviour
{
    public static MissionResultUI Instance { get; private set; }

    [Header("Panel")]
    public CanvasGroup resultCanvasGroup;
    public GameObject resultPanel;
    public Image backgroundOverlay;

    [Header("Header")]
    public TextMeshProUGUI cityRouteText;
    public TextMeshProUGUI totalScoreText;
    public TextMeshProUGUI starRatingText;
    [Tooltip("Drawn stars. Used in place of starRatingText: the fonts have no star glyphs.")]
    public StarRatingGraphic starRatingGraphic;
    public Image accentLine;

    [Header("Score Breakdown")]
    public TextMeshProUGUI punctualityText;
    public TextMeshProUGUI satisfactionText;
    public TextMeshProUGUI safetyText;
    public TextMeshProUGUI efficiencyText;

    [Header("Trip Summary")]
    public TextMeshProUGUI passengersText;
    public TextMeshProUGUI fareText;
    public TextMeshProUGUI distanceText;
    public TextMeshProUGUI xpText;
    public Image xpFillImage;
    [Tooltip("Fares, minus the depot refuel and the service, equals what the player keeps.")]
    public TextMeshProUGUI earningsBreakdownText;

    [Header("Shift")]
    [Tooltip("Trip-by-trip table on the shift summary; the break prompt between trips.")]
    public TextMeshProUGUI shiftDetailText;
    public Button breakButton;
    public TextMeshProUGUI breakButtonText;
    public TextMeshProUGUI passengersCaption;
    public TextMeshProUGUI fareCaption;
    public TextMeshProUGUI distanceCaption;

    [Header("Buttons")]
    public Button playAgainButton;
    public TextMeshProUGUI playAgainButtonText;
    public Button mainMenuButton;
    public TextMeshProUGUI mainMenuButtonText;

    Coroutine revealRoutine;
    XPBar runtimeXpBar;
    RankUpSequence rankUpSequence;

    /// <summary>
    /// The results screen. No scene has ever carried one, so finishing a route
    /// only hid the HUD; this builds the panel at run time when none exists.
    /// </summary>
    public static MissionResultUI EnsureExists()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<MissionResultUI>();
        if (existing != null) return existing;
        return BuildRuntimePanel();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        // Hide on start
        if (resultPanel) resultPanel.SetActive(false);
    }

    void Start()
    {
        ApplyTheme();
        SetupButtons();
    }

    void ApplyTheme()
    {
        if (backgroundOverlay)
            backgroundOverlay.color = UITheme.WithAlpha(UITheme.Background, 0.97f);

        if (accentLine)
            accentLine.color = UITheme.Accent;

        // Play Again button
        if (playAgainButton)
        {
            var img = playAgainButton.GetComponent<Image>();
            if (img) img.color = UITheme.Accent;
            var cols = playAgainButton.colors;
            cols.normalColor = UITheme.Accent;
            cols.highlightedColor = UITheme.AccentDim;
            playAgainButton.colors = cols;
        }
        if (playAgainButtonText)
        {
            // ShowResult may already have labelled it ("NEXT TRIP") before Start runs.
            if (string.IsNullOrEmpty(playAgainButtonText.text)) playAgainButtonText.text = "PLAY AGAIN";
            playAgainButtonText.color = UITheme.Background;
            playAgainButtonText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
            playAgainButtonText.characterSpacing = 3f;
        }

        // Main Menu button
        if (mainMenuButton)
        {
            var img = mainMenuButton.GetComponent<Image>();
            if (img) img.color = UITheme.SurfaceContainer;
            var cols = mainMenuButton.colors;
            cols.normalColor = UITheme.SurfaceContainer;
            cols.highlightedColor = UITheme.SurfaceHigh;
            mainMenuButton.colors = cols;
        }
        if (mainMenuButtonText)
        {
            mainMenuButtonText.text = "MAIN MENU";
            mainMenuButtonText.color = UITheme.TextSecondary;
            mainMenuButtonText.font = UITheme.GetFont(UITheme.FontWeight.Medium);
            mainMenuButtonText.characterSpacing = 2f;
        }
    }

    void SetupButtons()
    {
        playAgainButton?.onClick.AddListener(OnPlayAgain);
        mainMenuButton?.onClick.AddListener(OnMainMenu);
        breakButton?.onClick.AddListener(OnTakeBreak);
    }

    void OnTakeBreak()
    {
        var shift = DriverShiftSystem.Instance;
        if (shift == null || !shift.TakeScheduledBreak()) return;
        RefreshShiftPanel(null);
        SubtitleManager.EnsureExists().Show("Control", $"Enjoy your break. Trip {shift.CurrentTripNumber} is yours when you are back.", 4f);
    }

    /// <summary>
    /// Between trips: what comes next and, when it is due, the break. The break
    /// is the driver's choice; driving on without it is a drivers' hours breach.
    /// </summary>
    void RefreshShiftPanel(MissionResult result)
    {
        LayoutButtons(false);
        var shift = DriverShiftSystem.Instance;
        bool midShift = shift != null && shift.shiftActive && (result == null || !result.isShiftSummary);
        if (result != null && result.isShiftSummary)
        {
            if (shiftDetailText) shiftDetailText.text = ShiftTripTable(result);
            if (breakButton) breakButton.gameObject.SetActive(false);
            return;
        }
        if (!midShift)
        {
            if (shiftDetailText) shiftDetailText.text = ViolationLog(result, 3);
            if (breakButton) breakButton.gameObject.SetActive(false);
            return;
        }

        if (shiftDetailText)
        {
            string next = BetweenTripsLine(shift.scheduledBreakDue, shift.breaksTaken > 0 && !shift.scheduledBreakDue && shift.routesCompleted >= shift.breakAfterTrip,
                shift.CurrentTripNumber, shift.plannedRouteCount, shift.breakAfterTrip);
            string log = ViolationLog(result, 2);
            shiftDetailText.text = string.IsNullOrEmpty(log) ? next : next + "\n" + log;
        }
        if (breakButton)
        {
            bool showButton = shift.scheduledBreakDue || shift.routesCompleted == shift.breakAfterTrip;
            breakButton.gameObject.SetActive(showButton);
            LayoutButtons(showButton);
            breakButton.interactable = shift.scheduledBreakDue;
            if (breakButtonText)
            {
                breakButtonText.text = shift.scheduledBreakDue ? $"TAKE {DriverShiftSystem.BreakMinutes:0} MIN BREAK" : "BREAK TAKEN";
                breakButtonText.color = shift.scheduledBreakDue ? UITheme.Background : UITheme.TextMuted;
            }
        }
    }

    /// <summary>
    /// The trip's violations for the debrief, one line per kind, worst first:
    /// "Speeding ×2   58 km/h in a 50 zone, over by 8   −9 pts". Kinds past
    /// <paramref name="maxLines"/> are folded into a last "+N more" line. A clean
    /// trip says so.
    /// </summary>
    public static string ViolationLog(MissionResult result, int maxLines)
    {
        if (result == null || maxLines <= 0) return string.Empty;
        if (result.violationLog == null || result.violationLog.Count == 0)
            return result.totalViolations > 0 ? result.violationSummary : "Clean drive: no traffic violations.";

        var groups = new System.Collections.Generic.List<(string label, int count, float points, ViolationLogEntry worst)>();
        foreach (var entry in result.violationLog)
        {
            if (entry == null) continue;
            int at = groups.FindIndex(g => g.label == entry.label);
            if (at < 0) { groups.Add((entry.label, 1, entry.penalty, entry)); continue; }
            var group = groups[at];
            groups[at] = (group.label, group.count + 1, group.points + entry.penalty,
                entry.penalty > group.worst.penalty ? entry : group.worst);
        }
        groups.Sort((a, b) => b.points.CompareTo(a.points));

        var lines = new System.Text.StringBuilder();
        int shown = groups.Count > maxLines ? maxLines - 1 : groups.Count;
        for (int i = 0; i < shown; i++)
        {
            var group = groups[i];
            if (i > 0) lines.Append('\n');
            string detail = group.worst.description ?? string.Empty;
            if (detail.Length > 58) detail = detail.Substring(0, 57) + "...";
            lines.Append($"{group.label} ×{group.count}<pos=24%>{detail}<pos=86%>−{group.points:0} pts");
        }
        if (shown < groups.Count)
        {
            int more = 0; float points = 0f;
            for (int i = shown; i < groups.Count; i++) { more += groups[i].count; points += groups[i].points; }
            if (lines.Length > 0) lines.Append('\n');
            lines.Append($"+{more} more<pos=86%>−{points:0} pts");
        }
        return lines.ToString();
    }

    /// <summary>Two buttons side by side, or three in a row when the break button shows.</summary>
    void LayoutButtons(bool threeAcross)
    {
        float spread = threeAcross ? 310f : 170f;
        Vector2 size = new Vector2(threeAcross ? 280f : 300f, 64f);
        if (playAgainButton) { var r = playAgainButton.GetComponent<RectTransform>(); r.anchoredPosition = new Vector2(-spread, r.anchoredPosition.y); r.sizeDelta = size; }
        if (mainMenuButton) { var r = mainMenuButton.GetComponent<RectTransform>(); r.anchoredPosition = new Vector2(spread, r.anchoredPosition.y); r.sizeDelta = size; }
    }

    /// <summary>The line between trips: the break, or what is next.</summary>
    public static string BetweenTripsLine(bool breakDue, bool breakTaken, int nextTrip, int plannedTrips, int breakAfterTrip)
    {
        if (breakDue)
            return $"Break due before trip {nextTrip}: {DriverShiftSystem.BreakMinutes:0} minutes off the bus. Driving on without it is a drivers' hours breach.";
        if (breakTaken)
            return $"Break taken. Trip {nextTrip} of {plannedTrips} next.";
        return nextTrip <= breakAfterTrip
            ? $"Trip {nextTrip} of {plannedTrips} next. Your break comes after trip {breakAfterTrip}."
            : $"Trip {nextTrip} of {plannedTrips} next.";
    }

    /// <summary>"Trips KES 9,800  +  Shift allowance KES 1,300  =  KES 11,100", in the local currency (<see cref="Money"/>).</summary>
    public static string ShiftPayLine(MissionResult result)
    {
        if (result == null) return string.Empty;
        int allowance = Mathf.Max(0, result.shiftAllowanceKES);
        int trips = result.netEarningsKES - allowance;
        return allowance > 0
            ? $"Trips {Money.Format(trips)}  +  Shift allowance {Money.Format(allowance)}  =  {Money.Format(result.netEarningsKES)}"
            : $"Trips {Money.Format(trips)}  •  no shift allowance (a missed trip or break forfeits it)";
    }

    /// <summary>"Incidents 1  •  Breaks 1/1  •  Bay: reversed in  •  Duty 1:22 of 1:15".</summary>
    public static string ShiftStatusLine(MissionResult result)
    {
        if (result == null) return string.Empty;
        int owed = result.shiftBreaksTaken + result.shiftMissedBreaks;
        string breaks = owed == 0 ? "no break due" : $"Breaks {result.shiftBreaksTaken}/{owed}";
        string bay = result.shiftBayOutcome == nameof(BayReturnOutcome.ReversedIn) ? "reversed in"
            : result.shiftBayOutcome == nameof(BayReturnOutcome.NoseIn) ? "nose in"
            : result.shiftBayOutcome == nameof(BayReturnOutcome.Missed) ? "MISSED"
            : "not assessed";
        float over = result.totalTimeMinutes - result.shiftDurationMinutes;
        string duty = $"Duty {Hm(result.totalTimeMinutes)} of {Hm(result.shiftDurationMinutes)}" + (over >= 1f ? $" (+{over:0} min overtime)" : string.Empty);
        return $"Incidents {result.shiftIncidentCount}  •  {breaks}  •  Bay: {bay}  •  {duty}";
    }

    static string Hm(float minutes)
    {
        int total = Mathf.Max(0, Mathf.RoundToInt(minutes));
        return $"{total / 60}:{total % 60:00}";
    }

    /// <summary>One line per trip: route, punctuality, satisfaction, incidents, fuel, take-home.</summary>
    public static string ShiftTripTable(MissionResult result)
    {
        if (result == null || result.shiftTrips == null || result.shiftTrips.Count == 0) return string.Empty;
        var lines = new System.Text.StringBuilder();
        for (int i = 0; i < result.shiftTrips.Count; i++)
        {
            var trip = result.shiftTrips[i];
            if (i > 0) lines.Append('\n');
            string name = string.IsNullOrWhiteSpace(trip.routeName) ? "Trip" : trip.routeName;
            if (name.Length > 26) name = name.Substring(0, 25) + "...";
            lines.Append($"{i + 1}  {name}<pos=40%>{trip.punctuality:0}% on time<pos=56%>{trip.satisfaction:0}% happy<pos=70%>{trip.incidents} inc<pos=79%>{trip.fuelLitres:0.0} L<pos=88%>{Money.Format(trip.netKES)}");
        }
        return lines.ToString();
    }

    /// <summary>Litres per 100 km, or 0 when no distance was driven.</summary>
    public static float LitresPer100Km(float litres, float km) => km > 0.05f ? litres / km * 100f : 0f;

    public void ShowResult(MissionResult result, XPAwardResult awardResult = null)
    {
        if (resultPanel) resultPanel.SetActive(true);
        if (resultCanvasGroup)
            StartCoroutine(UIAnimator.FadeIn(resultCanvasGroup, 0.5f));

        // Header
        if (cityRouteText)
        {
            var city = GameState.Instance?.selectedCity ?? CityManager.Instance?.activeCity;
            cityRouteText.text = result.isShiftSummary
                ? $"SHIFT SUMMARY — {result.routeName}"
                : city != null
                    ? $"{city.cityName.ToUpper()} — {result.routeName} • {result.missionTypeLabel.ToUpper()}"
                    : $"{result.routeName} • {result.missionTypeLabel.ToUpper()}";
            if (!result.isShiftSummary && !string.IsNullOrWhiteSpace(result.assignedDriverName))
                cityRouteText.text += $" • DRIVER {result.assignedDriverName.ToUpperInvariant()}";
            cityRouteText.color = UITheme.TextSecondary;
            cityRouteText.font = UITheme.GetFont(UITheme.FontWeight.Medium);
        }

        // Total score — large
        if (totalScoreText)
        {
            totalScoreText.text = "0%";
            totalScoreText.color = GetScoreColor(result.totalScore);
            totalScoreText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        // Star rating
        SetStars(0);
        if (starRatingText && starRatingGraphic == null)
        {
            starRatingText.color = UITheme.TertiaryDim;
            starRatingText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        // Score breakdown
        SetBreakdown(punctualityText, "PUNCTUALITY",
            result.punctualityScore, UITheme.Accent);
        SetBreakdown(satisfactionText, "SATISFACTION",
            result.satisfactionScore, UITheme.Secondary);
        SetBreakdown(safetyText, "SAFETY",
            result.safetyScore, UITheme.Success);
        SetBreakdown(efficiencyText, "EFFICIENCY",
            result.efficiencyScore, UITheme.Tertiary);

        // Captions follow the view: a shift summary counts trips, pay and fuel.
        if (passengersCaption) passengersCaption.text = result.isShiftSummary ? "TRIPS" : "PASSENGERS";
        if (fareCaption) fareCaption.text = result.isShiftSummary ? "SHIFT PAY" : "TAKE-HOME";
        if (distanceCaption) distanceCaption.text = result.isShiftSummary ? "FUEL" : "TRIP";
        var liveShift = DriverShiftSystem.Instance;
        bool betweenTrips = !result.isShiftSummary && liveShift != null && liveShift.shiftActive;
        if (cityRouteText && betweenTrips)
            cityRouteText.text += $" • DUTY {liveShift.dutyNumber} TRIP {liveShift.routesCompleted}/{liveShift.plannedRouteCount}";
        if (playAgainButtonText)
            playAgainButtonText.text = betweenTrips ? "NEXT TRIP" : "PLAY AGAIN";
        RefreshShiftPanel(result);

        // Trip summary
        if (passengersText)
        {
            passengersText.text = result.isShiftSummary
                ? $"{result.shiftRoutesCompleted}/{result.shiftPlannedRoutes}"
                : $"{result.totalPassengers}";
            passengersText.color = UITheme.TextPrimary;
            passengersText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }
        if (fareText)
        {
            fareText.text = Money.Format(result.netEarningsKES);
            fareText.color = UITheme.Success;
            fareText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }
        if (distanceText)
        {
            distanceText.text = result.isShiftSummary
                ? $"{result.shiftFuelConsumedLitres:F1} L  •  {LitresPer100Km(result.shiftFuelConsumedLitres, result.totalDistanceKm):0} L/100 km"
                : $"{result.totalDistanceKm:F1} km • {result.totalTimeMinutes:F1} min • V{result.totalViolations} • E{result.dynamicEventsTriggered}";
            distanceText.color = UITheme.TextPrimary;
            distanceText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }
        if (earningsBreakdownText)
        {
            earningsBreakdownText.text = result.isShiftSummary ? ShiftPayLine(result) : EarningsBreakdown(result);
            earningsBreakdownText.color = UITheme.TextSecondary;
            earningsBreakdownText.font = UITheme.GetFont(UITheme.FontWeight.Medium);
        }
        if (xpText)
        {
            xpText.text = result.isShiftSummary
                ? ShiftStatusLine(result)
                : $"{(result.scenarioObjectivePassed ? "OBJ OK" : "OBJ MISSED")}  •  {result.scenarioObjectiveStatus}  •  +{result.xpEarned} XP" +
                  (result.violationXpDeducted > 0 ? $" (−{result.violationXpDeducted} for violations)" : string.Empty) +
                  $"  •  Rep {result.driverReputationRating:F0}" +
                  (result.violationReputationCost > 0.05f ? $" (−{result.violationReputationCost:0.#})" : string.Empty);
            xpText.color = UITheme.TertiaryDim;
            xpText.font = UITheme.GetFont(UITheme.FontWeight.Bold);
        }

        EnsureProgressUi();
        if (runtimeXpBar != null)
        {
            if (awardResult != null)
                runtimeXpBar.AnimateAward(awardResult);
            else
                runtimeXpBar.RefreshCurrent();
        }

        if (revealRoutine != null)
            StopCoroutine(revealRoutine);
        revealRoutine = StartCoroutine(AnimateReveal(result));

        if (awardResult != null && awardResult.RankedUp && rankUpSequence != null)
            StartCoroutine(rankUpSequence.PlaySequence(awardResult.rankUps));
    }

    void SetStars(int lit)
    {
        if (starRatingGraphic != null) { starRatingGraphic.SetLitStars(lit); return; }
        if (starRatingText != null)
            starRatingText.text = new string('★', lit) + new string('☆', Mathf.Max(0, 5 - lit));
    }

    /// <summary>
    /// "Fares KES 5,400 − Fuel KES 2,160 − Service KES 610 = KES 2,630". Fares are
    /// recovered from the settlement (net plus both costs), so the line always adds up.
    /// </summary>
    public static string EarningsBreakdown(MissionResult result)
    {
        if (result == null) return string.Empty;
        int fuel = Mathf.Max(0, result.fuelRefuelCostKES);
        int service = Mathf.Max(0, result.maintenanceCostKES);
        int fares = result.netEarningsKES + fuel + service;
        string refuel = fuel > 0 ? $"  −  Depot refuel {Money.Format(fuel)}" : string.Empty;
        return $"Fares {Money.Format(fares)}{refuel}  −  Service {Money.Format(service)}  =  {Money.Format(result.netEarningsKES)}";
    }

    void EnsureProgressUi()
    {
        if (resultPanel == null || runtimeXpBar != null)
            return;

        var root = new GameObject("XPProgressRoot", typeof(RectTransform));
        root.transform.SetParent(resultPanel.transform, false);
        var rootRect = root.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0.08f, 0.02f);
        rootRect.anchorMax = new Vector2(0.92f, 0.16f);
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        runtimeXpBar = XPBar.CreateRuntimeBar(root.transform, "MissionResultXPBar");
        var xpRect = runtimeXpBar.GetComponent<RectTransform>();
        xpRect.anchorMin = Vector2.zero;
        xpRect.anchorMax = Vector2.one;
        xpRect.offsetMin = Vector2.zero;
        xpRect.offsetMax = Vector2.zero;

        rankUpSequence = gameObject.GetComponent<RankUpSequence>();
        if (rankUpSequence == null)
            rankUpSequence = gameObject.AddComponent<RankUpSequence>();
    }

    void SetBreakdown(TextMeshProUGUI tmp, string label,
        float score, Color color)
    {
        if (tmp == null) return;
        tmp.text = $"{label}\n<size=24><color=#{ColorUtility.ToHtmlStringRGB(color)}>" +
                   $"{score:F0}%</color></size>";
        tmp.color = UITheme.TextSecondary;
        tmp.font = UITheme.GetFont(UITheme.FontWeight.Regular);
    }

    Color GetScoreColor(float score)
    {
        if (score >= 80f) return UITheme.Success;
        if (score >= 60f) return UITheme.Accent;
        return UITheme.Error;
    }

    const float StarPopSeconds = 0.22f;
    const float StarPopPeak = 1.35f;

    /// <summary>Scale of the star row <paramref name="sincePop"/> seconds after a star lit: peak, then ease back to 1.</summary>
    public static float StarPopScale(float sincePop)
    {
        float t = Mathf.Clamp01(sincePop / StarPopSeconds);
        return Mathf.Lerp(StarPopPeak, 1f, 1f - (1f - t) * (1f - t));
    }

    IEnumerator AnimateReveal(MissionResult result)
    {
        float duration = 1.1f;
        float elapsed = 0f;
        int lastStarsShown = 0;
        float starPopElapsed = StarPopSeconds;
        Transform starTransform = starRatingGraphic != null ? starRatingGraphic.transform
            : starRatingText != null ? starRatingText.transform : null;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - Mathf.Pow(1f - t, 3f);

            if (totalScoreText != null)
                totalScoreText.text = $"{Mathf.RoundToInt(Mathf.Lerp(0f, result.totalScore, eased))}%";

            if (xpFillImage != null)
                xpFillImage.fillAmount = eased;

            if (starTransform != null)
            {
                int starsVisible = Mathf.Clamp(Mathf.FloorToInt(eased * (result.starRating + 0.25f)), 0, result.starRating);
                SetStars(starsVisible);

                // Star pop-in: each newly lit star punches the row's scale, then settles.
                if (starsVisible > lastStarsShown)
                {
                    lastStarsShown = starsVisible;
                    starPopElapsed = 0f;
                }
                starPopElapsed += Time.unscaledDeltaTime;
                starTransform.localScale = Vector3.one * StarPopScale(starPopElapsed);
            }

            yield return null;
        }

        if (starTransform != null)
            starTransform.localScale = Vector3.one;

        if (totalScoreText != null)
            totalScoreText.text = $"{result.totalScore:F0}%";
        SetStars(result.starRating);
        if (xpFillImage != null)
            xpFillImage.fillAmount = 1f;

        revealRoutine = null;
    }

    // ── Runtime panel ────────────────────────────────────────────────────

    static MissionResultUI BuildRuntimePanel()
    {
        var canvasObject = new GameObject("MissionResultCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        EnsureEventSystem();

        // Awake runs as soon as the component is added, before the fields below are
        // set, so the panel is built inactive and switched off again afterwards.
        var ui = canvasObject.AddComponent<MissionResultUI>();

        var panel = new GameObject("ResultPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        panel.transform.SetParent(canvasObject.transform, false);
        Stretch(panel.GetComponent<RectTransform>());
        ui.resultPanel = panel;
        ui.resultCanvasGroup = panel.GetComponent<CanvasGroup>();
        ui.backgroundOverlay = panel.GetComponent<Image>();

        var card = new GameObject("Card", typeof(RectTransform), typeof(Image));
        card.transform.SetParent(panel.transform, false);
        var cardRect = card.GetComponent<RectTransform>();
        cardRect.anchorMin = cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.sizeDelta = new Vector2(980f, 720f);
        cardRect.anchoredPosition = new Vector2(0f, 40f);
        card.GetComponent<Image>().color = UITheme.SurfaceContainer;
        Transform c = card.transform;

        ui.cityRouteText = Label(c, "CityRoute", 20f, -44f, 900f, 30f);
        ui.totalScoreText = Label(c, "TotalScore", 76f, -120f, 400f, 90f);
        var stars = new GameObject("Stars", typeof(RectTransform), typeof(StarRatingGraphic));
        stars.transform.SetParent(c, false);
        Place(stars.GetComponent<RectTransform>(), -200f, 300f, 54f);
        ui.starRatingGraphic = stars.GetComponent<StarRatingGraphic>();
        ui.starRatingGraphic.raycastTarget = false;
        var accent = new GameObject("AccentLine", typeof(RectTransform), typeof(Image));
        accent.transform.SetParent(c, false);
        Place(accent.GetComponent<RectTransform>(), -246f, 820f, 3f);
        ui.accentLine = accent.GetComponent<Image>();

        float[] columns = { -330f, -110f, 110f, 330f };
        ui.punctualityText = Label(c, "Punctuality", 16f, -310f, 210f, 70f, columns[0]);
        ui.satisfactionText = Label(c, "Satisfaction", 16f, -310f, 210f, 70f, columns[1]);
        ui.safetyText = Label(c, "Safety", 16f, -310f, 210f, 70f, columns[2]);
        ui.efficiencyText = Label(c, "Efficiency", 16f, -310f, 210f, 70f, columns[3]);

        ui.passengersCaption = Label(c, "PassengersCaption", 13f, -390f, 280f, 20f, -280f);
        ui.passengersCaption.text = "PASSENGERS";
        ui.fareCaption = Label(c, "EarningsCaption", 13f, -390f, 280f, 20f, 0f);
        ui.fareCaption.text = "TAKE-HOME";
        ui.distanceCaption = Label(c, "DistanceCaption", 13f, -390f, 280f, 20f, 280f);
        ui.distanceCaption.text = "TRIP";
        ui.passengersText = Label(c, "Passengers", 26f, -422f, 280f, 36f, -280f);
        ui.fareText = Label(c, "Fare", 26f, -422f, 280f, 36f, 0f);
        ui.distanceText = Label(c, "Distance", 16f, -422f, 300f, 36f, 280f);
        ui.earningsBreakdownText = Label(c, "EarningsBreakdown", 17f, -478f, 900f, 28f);
        ui.xpText = Label(c, "XP", 14f, -522f, 900f, 26f);
        foreach (var caption in new[] { "PassengersCaption", "EarningsCaption", "DistanceCaption" })
        {
            var text = c.Find(caption).GetComponent<TextMeshProUGUI>();
            text.color = UITheme.TextMuted;
            text.font = UITheme.GetFont(UITheme.FontWeight.Bold);
            text.characterSpacing = 2f;
        }

        // Shift: the trip table on a summary, the break prompt between trips.
        ui.shiftDetailText = Label(c, "ShiftDetail", 14f, -572f, 900f, 84f);
        ui.shiftDetailText.textWrappingMode = TextWrappingModes.Normal;
        ui.shiftDetailText.overflowMode = TextOverflowModes.Truncate;
        ui.shiftDetailText.color = UITheme.TextSecondary;
        ui.shiftDetailText.lineSpacing = -8f;

        ui.playAgainButton = ButtonAt(c, "PlayAgain", -170f, out ui.playAgainButtonText);
        ui.mainMenuButton = ButtonAt(c, "MainMenu", 170f, out ui.mainMenuButtonText);

        // Between the two main buttons, which spread out when it shows.
        ui.breakButton = ButtonAt(c, "TakeBreak", 0f, out ui.breakButtonText);
        ui.breakButton.GetComponent<RectTransform>().sizeDelta = new Vector2(280f, 64f);
        ui.breakButton.GetComponent<Image>().color = Color.white;
        var breakColors = ui.breakButton.colors;
        breakColors.normalColor = UITheme.Tertiary;
        breakColors.highlightedColor = UITheme.TertiaryDim;
        breakColors.disabledColor = UITheme.SurfaceHigh;
        ui.breakButton.colors = breakColors;
        ui.breakButtonText.fontSize = 17f;
        ui.breakButton.gameObject.SetActive(false);

        panel.SetActive(false);
        return ui;
    }

    static void EnsureEventSystem()
    {
        if (UnityEngine.EventSystems.EventSystem.current != null) return;
        if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
            typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
    }

    static TextMeshProUGUI Label(Transform parent, string name, float size, float y, float width, float height, float x = 0f)
    {
        var o = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        o.transform.SetParent(parent, false);
        Place(o.GetComponent<RectTransform>(), y, width, height, x);
        var t = o.GetComponent<TextMeshProUGUI>();
        t.fontSize = size;
        t.alignment = TextAlignmentOptions.Center;
        t.color = UITheme.TextPrimary;
        t.font = UITheme.GetFont(UITheme.FontWeight.Medium);
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        return t;
    }

    static Button ButtonAt(Transform parent, string name, float x, out TextMeshProUGUI label)
    {
        var o = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        o.transform.SetParent(parent, false);
        Place(o.GetComponent<RectTransform>(), -652f, 300f, 64f, x);
        label = Label(o.transform, "Label", 18f, 0f, 300f, 64f);
        var rect = label.rectTransform;
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = rect.offsetMax = Vector2.zero; rect.anchoredPosition = Vector2.zero;
        return o.GetComponent<Button>();
    }

    /// <summary>Top-centre anchored placement inside the card.</summary>
    static void Place(RectTransform rect, float y, float width, float height, float x = 0f)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, y);
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    void OnPlayAgain()
    {
        StartCoroutine(TransitionToRouteSelect());
    }

    void OnMainMenu()
    {
        StartCoroutine(TransitionToMainMenu());
    }

    IEnumerator TransitionToMainMenu()
    {
        if (resultCanvasGroup)
            yield return StartCoroutine(UIAnimator.FadeOut(resultCanvasGroup, 0.3f));

        if (resultPanel) resultPanel.SetActive(false);

        SceneLoader.Instance?.LoadMainMenu();
    }

    IEnumerator TransitionToRouteSelect()
    {
        if (resultCanvasGroup)
            yield return StartCoroutine(UIAnimator.FadeOut(resultCanvasGroup, 0.3f));

        if (resultPanel) resultPanel.SetActive(false);

        SceneLoader.Instance?.LoadRouteSelect();
    }
}
