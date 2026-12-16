using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// End of a duty: the bus "runs in" to the depot (a short fade brings it to the
/// yard entrance) and the driver parks it in Bay 1. Reversing in, nose out and
/// ready for the next pull-out, earns the reverse-park bonus; nose first is
/// accepted; leaving it at the gate, or running out of time, misses the bay.
/// </summary>
public class ShiftBayReturn : MonoBehaviour
{
    public const float TimeLimitSeconds = 240f;
    public const float SettleSeconds = 1.5f;
    public const float LateralTolerance = 1.1f;
    public const float LengthTolerance = 2.2f;
    public const float AngleTolerance = 12f;

    public static ShiftBayReturn Active { get; private set; }

    BusController bus;
    BusDepotManager depot;
    Action<BayReturnOutcome> onDone;
    Vector3 bayPosition;
    Vector3 bayForward;
    float elapsed;
    float settled;
    bool finished;
    bool driving;

    GameObject canvasObject;
    Image fade;
    TextMeshProUGUI titleText;
    TextMeshProUGUI detailText;
    GameObject bayMarker;
    Material bayMaterial;

    /// <summary>
    /// Starts the return when there is a yard to return to. Returns false (and
    /// changes nothing) when there is none, so the caller can go straight to the
    /// summary.
    /// </summary>
    public static bool TryBegin(BusController bus, Action<BayReturnOutcome> onDone)
    {
        var depot = BusDepotManager.Instance;
        if (bus == null || depot == null || depot.currentDepot == null) return false;
        var roads = depot.CurrentDepotRoads;
        if (roads == null || roads.Count == 0 || roads[0] == null || roads[0].Length < 2) return false;

        if (Active != null) Destroy(Active.gameObject);
        var controller = new GameObject("ShiftBayReturn").AddComponent<ShiftBayReturn>();
        controller.Begin(bus, depot, roads[0], onDone);
        return true;
    }

    /// <summary>
    /// Whether a bus at <paramref name="busPosition"/> facing <paramref name="busForward"/>
    /// sits in a bay. The bay's forward points out of the bay, so a bus facing
    /// the same way reversed in.
    /// </summary>
    public static BayReturnOutcome EvaluateBayPark(Vector3 busPosition, Vector3 busForward, Vector3 bayCentre, Vector3 bayOutward,
        float lateralTolerance = LateralTolerance, float lengthTolerance = LengthTolerance, float angleTolerance = AngleTolerance)
    {
        busForward.y = 0f; bayOutward.y = 0f;
        if (busForward.sqrMagnitude < 1e-4f || bayOutward.sqrMagnitude < 1e-4f) return BayReturnOutcome.Pending;
        busForward.Normalize(); bayOutward.Normalize();

        Vector3 offset = busPosition - bayCentre; offset.y = 0f;
        Vector3 across = Vector3.Cross(Vector3.up, bayOutward);
        if (Mathf.Abs(Vector3.Dot(offset, across)) > lateralTolerance) return BayReturnOutcome.Pending;
        if (Mathf.Abs(Vector3.Dot(offset, bayOutward)) > lengthTolerance) return BayReturnOutcome.Pending;

        float angle = Vector3.Angle(busForward, bayOutward);
        if (angle <= angleTolerance) return BayReturnOutcome.ReversedIn;
        if (angle >= 180f - angleTolerance) return BayReturnOutcome.NoseIn;
        return BayReturnOutcome.Pending;
    }

    /// <summary>Where the bus arrives: a little way into the yard along its entry lane, facing in.</summary>
    public static void EntryPose(Vector3[] entryLane, out Vector3 position, out Vector3 forward)
    {
        Vector3 start = entryLane[0];
        Vector3 next = entryLane[1];
        forward = next - start; forward.y = 0f;
        float length = forward.magnitude;
        forward = length > 0.01f ? forward / length : Vector3.forward;
        position = start + forward * Mathf.Min(10f, length * 0.45f);
    }

    void Begin(BusController targetBus, BusDepotManager targetDepot, Vector3[] entryLane, Action<BayReturnOutcome> callback)
    {
        Active = this;
        bus = targetBus;
        depot = targetDepot;
        onDone = callback;
        bayPosition = depot.currentBay1Position;
        bayForward = depot.currentBay1Rotation * Vector3.forward;
        BuildUi();
        StartCoroutine(RunIn(entryLane));
    }

    IEnumerator RunIn(Vector3[] entryLane)
    {
        titleText.text = "RUNNING IN TO THE DEPOT";
        detailText.text = "Duty complete. Hand the bus back in Bay 1.";
        yield return FadeTo(1f, 0.45f);

        EntryPose(entryLane, out Vector3 position, out Vector3 forward);
        position.y = Mathf.Max(position.y, bayPosition.y);
        bus.ServiceBrakeInterlock = false;
        bus.brakeInput = 0f;
        bus.throttleInput = 0f;
        bus.Teleport(position, Quaternion.LookRotation(forward, Vector3.up));
        bus.SetParkingBrake(true);
        if (MobileCameraController.Instance != null)
            MobileCameraController.Instance.SetPreset(MobileCameraController.Instance.CurrentPreset);
        BuildBayMarker();

        yield return new WaitForSecondsRealtime(0.35f);
        SubtitleManager.EnsureExists().Show("Depot",
            "Welcome back. Reverse into Bay 1, nose out, ready for the next pull-out. Nose first is accepted.", 5f);
        yield return FadeTo(0f, 0.45f);
        elapsed = 0f;
        driving = true;
    }

    void Update()
    {
        if (finished || !driving || bus == null) return;

        elapsed += Time.deltaTime;
        float remaining = Mathf.Max(0f, TimeLimitSeconds - elapsed);
        BayReturnOutcome fit = EvaluateBayPark(bus.transform.position, bus.transform.forward, bayPosition, bayForward);
        bool stopped = Mathf.Abs(bus.currentSpeedKmh) < 1f;

        titleText.text = $"PARK IN BAY 1  •  {Mathf.FloorToInt(remaining / 60f)}:{Mathf.FloorToInt(remaining % 60f):00}";
        detailText.text = fit == BayReturnOutcome.ReversedIn ? (stopped ? "Reversed in. Hold it there..." : "In the bay, nose out. Stop the bus.")
            : fit == BayReturnOutcome.NoseIn ? (stopped ? "Nose in. Hold it there..." : "In the bay nose first. Stop the bus.")
            : $"Bay 1 is {HorizontalDistance(bus.transform.position, bayPosition):0} m away. Reverse in for the bonus.";
        if (bayMaterial != null)
        {
            Color tint = fit == BayReturnOutcome.Pending ? new Color(1f, 0.72f, 0.11f) : new Color(0.2f, 0.85f, 0.45f);
            tint.a = 0.28f + 0.12f * Mathf.Sin(Time.unscaledTime * 4f);
            bayMaterial.color = tint;
        }

        settled = fit != BayReturnOutcome.Pending && stopped ? settled + Time.deltaTime : 0f;
        if (settled >= SettleSeconds) Finish(fit);
        else if (remaining <= 0f) Finish(BayReturnOutcome.Missed);
    }

    static float HorizontalDistance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

    /// <summary>Hands the keys in at the gate: the bay is missed.</summary>
    public void HandInAtGate() => Finish(BayReturnOutcome.Missed);

    void Finish(BayReturnOutcome outcome)
    {
        if (finished) return;
        finished = true;
        if (bus != null)
        {
            bus.ServiceBrakeInterlock = true;
            bus.SetParkingBrake(true);
            bus.throttleInput = 0f;
        }
        string line = outcome == BayReturnOutcome.ReversedIn ? "Reversed into Bay 1. Ready for the morning pull-out."
            : outcome == BayReturnOutcome.NoseIn ? "Parked in Bay 1, nose first."
            : "Bus left at the gate. The yard crew will bay it; that is logged.";
        SubtitleManager.EnsureExists().Show("Depot", line, 4f);
        var callback = onDone;
        onDone = null;
        Destroy(gameObject);
        callback?.Invoke(outcome);
    }

    void OnDestroy()
    {
        if (Active == this) Active = null;
        if (canvasObject != null) Destroy(canvasObject);
        if (bayMarker != null) Destroy(bayMarker);
        if (bayMaterial != null) Destroy(bayMaterial);
    }

    IEnumerator FadeTo(float alpha, float seconds)
    {
        float from = fade.color.a;
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            SetFade(Mathf.Lerp(from, alpha, t / seconds));
            yield return null;
        }
        SetFade(alpha);
    }

    void SetFade(float alpha)
    {
        Color c = UITheme.Background; c.a = alpha;
        fade.color = c;
        fade.raycastTarget = alpha > 0.01f;
    }

    void BuildBayMarker()
    {
        bayMarker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bayMarker.name = "ShiftReturn_BayMarker";
        Destroy(bayMarker.GetComponent<Collider>());
        Transform yard = depot.currentDepot.transform;
        // Just above the yard paint, at the bay's centre.
        Vector3 local = yard.InverseTransformPoint(bayPosition);
        local.y = 0.01f;
        bayMarker.transform.SetPositionAndRotation(yard.TransformPoint(local), depot.currentBay1Rotation);
        bayMarker.transform.localScale = new Vector3(depot.bayWidth * 0.9f, 0.02f, depot.bayLength * 0.95f);
        var shader = Shader.Find("Sprites/Default");
        if (shader != null)
        {
            bayMaterial = new Material(shader) { color = new Color(1f, 0.72f, 0.11f, 0.35f) };
            bayMarker.GetComponent<Renderer>().sharedMaterial = bayMaterial;
        }
        var renderer = bayMarker.GetComponent<Renderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void BuildUi()
    {
        canvasObject = new GameObject("ShiftBayReturnCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 350;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        ShiftUi.EnsureEventSystem();

        // Banner, top centre, under the destination sign and the guidance banner.
        var banner = ShiftUi.Box("Banner", canvasObject.transform, UITheme.WithAlpha(UITheme.TransitPanel, 0.94f));
        var bannerRect = banner.rectTransform;
        bannerRect.anchorMin = bannerRect.anchorMax = bannerRect.pivot = new Vector2(0.5f, 1f);
        bannerRect.sizeDelta = new Vector2(720f, 92f);
        bannerRect.anchoredPosition = new Vector2(0f, -244f);
        var stripe = ShiftUi.Box("Stripe", banner.transform, UITheme.BusAmber);
        stripe.rectTransform.anchorMin = new Vector2(0f, 1f); stripe.rectTransform.anchorMax = Vector2.one;
        stripe.rectTransform.pivot = new Vector2(0.5f, 1f); stripe.rectTransform.sizeDelta = new Vector2(0f, 4f);
        stripe.rectTransform.anchoredPosition = Vector2.zero;

        titleText = ShiftUi.Text("Title", banner.transform, "", 24f, UITheme.FontWeight.Bold, UITheme.BusAmber, TextAlignmentOptions.Left);
        ShiftUi.Inset(titleText.rectTransform, new Vector2(24f, 44f), new Vector2(-220f, -10f));
        detailText = ShiftUi.Text("Detail", banner.transform, "", 16f, UITheme.FontWeight.Medium, UITheme.TextSecondary, TextAlignmentOptions.Left);
        ShiftUi.Inset(detailText.rectTransform, new Vector2(24f, 10f), new Vector2(-220f, -50f));

        var gate = ShiftUi.Button("HandIn", banner.transform, "HAND IN AT GATE", UITheme.SurfaceHigh, UITheme.TextPrimary, HandInAtGate);
        var gateRect = gate.GetComponent<RectTransform>();
        gateRect.anchorMin = gateRect.anchorMax = gateRect.pivot = new Vector2(1f, 0.5f);
        gateRect.sizeDelta = new Vector2(184f, 56f);
        gateRect.anchoredPosition = new Vector2(-18f, -2f);

        fade = ShiftUi.Box("Fade", canvasObject.transform, UITheme.Background);
        fade.rectTransform.anchorMin = Vector2.zero; fade.rectTransform.anchorMax = Vector2.one;
        fade.rectTransform.offsetMin = fade.rectTransform.offsetMax = Vector2.zero;
        SetFade(0f);
    }
}

/// <summary>Small runtime UI builders shared by the shift screens.</summary>
public static class ShiftUi
{
    public static void EnsureEventSystem()
    {
        if (UnityEngine.EventSystems.EventSystem.current != null) return;
        if (UnityEngine.Object.FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() != null) return;
        new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
            typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
    }

    public static Image Box(string name, Transform parent, Color color)
    {
        var o = new GameObject(name, typeof(RectTransform), typeof(Image));
        o.transform.SetParent(parent, false);
        var image = o.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    public static TextMeshProUGUI Text(string name, Transform parent, string text, float size, UITheme.FontWeight weight, Color color, TextAlignmentOptions alignment)
    {
        var o = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        o.transform.SetParent(parent, false);
        var t = o.GetComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.font = UITheme.GetFont(weight);
        t.color = color;
        t.alignment = alignment;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>Stretches to the parent with the given lower-left and upper-right insets.</summary>
    public static void Inset(RectTransform rect, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = offsetMin; rect.offsetMax = offsetMax;
    }

    public static Button Button(string name, Transform parent, string label, Color background, Color textColor, UnityEngine.Events.UnityAction onClick)
    {
        var image = Box(name, parent, Color.white);
        image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>();
        var colors = button.colors;
        colors.normalColor = background;
        colors.highlightedColor = Color.Lerp(background, Color.white, 0.12f);
        colors.pressedColor = Color.Lerp(background, Color.black, 0.2f);
        colors.disabledColor = UITheme.WithAlpha(UITheme.SurfaceHigh, 0.6f);
        button.colors = colors;
        if (onClick != null) button.onClick.AddListener(onClick);
        var text = Text("Label", image.transform, label, 16f, UITheme.FontWeight.Bold, textColor, TextAlignmentOptions.Center);
        Inset(text.rectTransform, Vector2.zero, Vector2.zero);
        text.characterSpacing = 2f;
        return button;
    }
}
