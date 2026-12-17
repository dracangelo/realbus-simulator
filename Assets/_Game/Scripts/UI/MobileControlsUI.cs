using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using TMPro;

// Submit touch state before BusController combines it with keyboard input.
[DefaultExecutionOrder(-100)]
public class MobileControlsUI : MonoBehaviour
{
    public enum ControlScheme { Buttons, SteeringWheel, Tilt }
    public BusController busController;
    public Button accelerateButton, brakeButton, steerLeftButton, steerRightButton;
    public Button retarderButton, hornButton, shiftUpButton, shiftDownButton;
    public Button doorButton;
    public Button indicatorLeftButton, indicatorRightButton, hazardButton;
    public SteeringWheelControl steeringWheel;
    RectTransform controlDock;
    BusControls controls;
    readonly System.Collections.Generic.Dictionary<Button, float> pressedAt = new System.Collections.Generic.Dictionary<Button, float>();
    static readonly Color IndicatorGreen = new Color(0.3f, 1f, 0.42f, 1f);
    static readonly Color HazardRed = new Color(1f, 0.32f, 0.22f, 1f);
    static readonly Color IdleOutline = new Color(1f, 1f, 1f, .48f);
    public ControlScheme controlScheme;
    public float tiltSensitivity = 2f;
    [Range(0.25f, 1.5f)] public float steeringSensitivity = 1f;
    [Range(0f, 0.3f)] public float steeringDeadZone = 0.06f;
    [Tooltip("Seconds a held steer button takes to wind the wheel from centre to full lock (at 100% sensitivity).")]
    [Range(0.15f, 1.5f)] public float buttonSteerRampSeconds = 0.5f;
    [Tooltip("Seconds the wheel takes to return to centre from full lock once the button is released.")]
    [Range(0.1f, 1f)] public float buttonSteerCentreSeconds = 0.3f;
    bool accelerating, braking, left, right;
    float buttonSteer;

    void Start()
    {
        RebindBusController();
        ApplyCinematicLayout();
        SetupHoldButton(accelerateButton, () => accelerating = true, () => accelerating = false);
        SetupHoldButton(brakeButton, () => braking = true, () => braking = false);
        // A thumb rolls while it holds a button. Releasing on PointerExit dropped the
        // steering every time it slid off the edge; PointerUp still reaches the
        // pressed button wherever the finger lifts, so the exit release is not needed.
        SetupHoldButton(steerLeftButton, () => left = true, () => left = false, releaseOnExit: false);
        SetupHoldButton(steerRightButton, () => right = true, () => right = false, releaseOnExit: false);
        if (shiftUpButton != null) shiftUpButton.onClick.AddListener(SelectDriveOrShiftUp);
        if (shiftDownButton != null) shiftDownButton.onClick.AddListener(ShiftDownOrSelectReverse);
        // Every secondary button goes through the same hub as the dashboard and keys.
        Wire(retarderButton, BusControl.Retarder);
        Wire(hornButton, BusControl.Horn);
        Wire(doorButton, BusControl.Doors);
        Wire(indicatorLeftButton, BusControl.IndicatorLeft);
        Wire(hazardButton, BusControl.Hazard);
        Wire(indicatorRightButton, BusControl.IndicatorRight);
        SelectControlScheme(PlayerPrefs.GetInt("RealBus.ControlScheme", (int)controlScheme));
        ApplyControlPreferences(SettingsManager.EnsureExists().Current);
    }

    void ApplyCinematicLayout()
    {
        // Primary driving controls keep the two corners a thumb expects: steering
        // on the left, pedals on the right.
        StyleControl(accelerateButton,  "ACCEL", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-138f, 24f), new Vector2(112f, 224f), 18f, UITheme.BusAmber, new Color(.11f, .085f, .045f, .95f));
        StyleControl(brakeButton,       "BRAKE", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-262f, 24f), new Vector2(116f, 188f), 17f, new Color(1f, .45f, .4f, .85f), new Color(.10f, .05f, .05f, .95f));
        StyleControl(steerLeftButton,   "‹",     Vector2.zero,         Vector2.zero,         new Vector2(34f,  30f),  new Vector2(168f, 168f), 72f);
        StyleControl(steerRightButton,  "›",     Vector2.zero,         Vector2.zero,         new Vector2(218f, 30f),  new Vector2(168f, 168f), 72f);

        // Secondary actions live in a compact dock along the bottom centre. The old
        // right-hand column stacked up to y=642, which climbed into the HUD (and the
        // camera/pause buttons) on wide, short screens. Signals sit together on the
        // left of the dock, then gears, retarder, horn and doors.
        EnsureControlDock();
        Vector2 dockAnchor = new Vector2(.5f, 0f);
        Vector2 small = new Vector2(70f, 62f);
        indicatorLeftButton = EnsureGlyphButton(indicatorLeftButton, "IndicatorLeftButton", ControlGlyphGraphic.Glyph.ArrowLeft);
        hazardButton = EnsureGlyphButton(hazardButton, "HazardButton", ControlGlyphGraphic.Glyph.Hazard);
        indicatorRightButton = EnsureGlyphButton(indicatorRightButton, "IndicatorRightButton", ControlGlyphGraphic.Glyph.ArrowRight);
        StyleControl(indicatorLeftButton,  "", dockAnchor, dockAnchor, new Vector2(-286f, 18f), small, 12f);
        StyleControl(hazardButton,         "", dockAnchor, dockAnchor, new Vector2(-208f, 18f), small, 12f);
        StyleControl(indicatorRightButton, "", dockAnchor, dockAnchor, new Vector2(-130f, 18f), small, 12f);
        StyleControl(shiftUpButton,     "▲",     dockAnchor, dockAnchor, new Vector2(-38f, 18f), small, 24f);
        StyleControl(shiftDownButton,   "▼",     dockAnchor, dockAnchor, new Vector2(40f,  18f), small, 24f);
        StyleControl(retarderButton,    "R",     dockAnchor, dockAnchor, new Vector2(118f, 18f), small, 22f, UITheme.Accent);
        StyleControl(hornButton,        "HORN",  dockAnchor, dockAnchor, new Vector2(196f, 18f), small, 13f);
        doorButton = EnsureActionButton(doorButton, "DoorButton", "DOORS");
        StyleControl(doorButton,        "DOORS", dockAnchor, dockAnchor, new Vector2(280f, 18f), new Vector2(82f, 62f), 12f);

        AddPedalGrooves(accelerateButton, 5);
        AddPedalGrooves(brakeButton, 4);
        AddPedalCap(accelerateButton, UITheme.BusAmber);
        AddPedalCap(brakeButton, new Color(1f, .45f, .4f, .85f));
        EnsureSteeringWheel();
    }

    void EnsureControlDock()
    {
        if (controlDock != null) return;
        GameObject dock = new GameObject("ControlDock", typeof(RectTransform), typeof(Image));
        dock.transform.SetParent(transform, false);
        controlDock = dock.GetComponent<RectTransform>();
        controlDock.anchorMin = controlDock.anchorMax = controlDock.pivot = new Vector2(.5f, 0f);
        controlDock.anchoredPosition = new Vector2(0f, 10f);
        controlDock.sizeDelta = new Vector2(672f, 82f);
        Image image = dock.GetComponent<Image>();
        image.color = new Color(.03f, .045f, .055f, .88f);
        image.raycastTarget = false;
        RuntimeUiShapes.Rounded(image);
        RuntimeUiShapes.SoftShadow(image, .55f, 8f);
        Outline outline = dock.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 1f, 1f, .14f);
        outline.effectDistance = new Vector2(2f, -2f);
        dock.transform.SetAsFirstSibling();
    }

    Button EnsureActionButton(Button button, string objectName, string label)
    {
        if (button != null) return button;
        GameObject root = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        root.transform.SetParent(transform, false);
        TextMeshProUGUI text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.transform.SetParent(root.transform, false);
        RectTransform labelRect = text.rectTransform;
        labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
        text.text = label; text.raycastTarget = false;
        return root.GetComponent<Button>();
    }

    Button EnsureGlyphButton(Button button, string objectName, ControlGlyphGraphic.Glyph glyph)
    {
        if (button != null) return button;
        GameObject root = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        root.transform.SetParent(transform, false);
        var icon = new GameObject("Glyph", typeof(RectTransform), typeof(CanvasRenderer), typeof(ControlGlyphGraphic)).GetComponent<ControlGlyphGraphic>();
        icon.transform.SetParent(root.transform, false);
        icon.SetGlyph(glyph);
        icon.raycastTarget = false;
        icon.color = UITheme.TextPrimary;
        RectTransform rect = icon.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.sizeDelta = new Vector2(34f, 30f);
        return root.GetComponent<Button>();
    }

    void Wire(Button button, BusControl control)
    {
        if (button == null) return;
        button.onClick.AddListener(() =>
        {
            pressedAt[button] = Time.unscaledTime;
            Controls()?.Activate(control, ControlSource.Hud);
        });
    }

    BusControls Controls()
    {
        if (busController == null) return null;
        if (controls == null || controls.bus != busController) controls = BusControls.For(busController);
        return controls;
    }

    void EnsureSteeringWheel()
    {
        if (steeringWheel != null) return;
        GameObject wheel = new GameObject("SteeringWheel", typeof(RectTransform), typeof(Image), typeof(SteeringWheelControl));
        wheel.transform.SetParent(transform, false);
        RectTransform rect = wheel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(34f, 30f);
        rect.sizeDelta = new Vector2(270f, 270f);
        Image image = wheel.GetComponent<Image>(); image.color = UITheme.Outline;
        RuntimeUiShapes.Circle(image); RuntimeUiShapes.SoftShadow(image, .5f, 10f);
        Outline outline = wheel.AddComponent<Outline>(); outline.effectColor = new Color(1f, 1f, 1f, .55f); outline.effectDistance = new Vector2(3f, -3f);
        steeringWheel = wheel.GetComponent<SteeringWheelControl>();
        Image wheelFace = new GameObject("WheelFace", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        wheelFace.transform.SetParent(wheel.transform, false); wheelFace.color = new Color(.025f, .03f, .032f, 1f); wheelFace.raycastTarget = false; RuntimeUiShapes.Circle(wheelFace);
        RectTransform faceRect = wheelFace.rectTransform; faceRect.anchorMin = faceRect.anchorMax = new Vector2(.5f, .5f); faceRect.sizeDelta = new Vector2(226f, 226f);
        CreateWheelSpoke(wheel.transform, new Vector2(12f, 155f), 58f);
        CreateWheelSpoke(wheel.transform, new Vector2(208f, 155f), -58f);
        CreateWheelSpoke(wheel.transform, new Vector2(110f, 38f), 0f);
        Image hub = new GameObject("Hub", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        hub.transform.SetParent(wheel.transform, false); hub.color = UITheme.SurfaceBright; hub.raycastTarget = false;
        RectTransform hubRect = hub.rectTransform; hubRect.anchorMin = hubRect.anchorMax = new Vector2(.5f, .5f); hubRect.sizeDelta = new Vector2(74f, 74f);
    }

    static void CreateWheelSpoke(Transform parent, Vector2 position, float angle)
    {
        Image spoke = new GameObject("Spoke", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        spoke.transform.SetParent(parent, false); spoke.color = UITheme.SurfaceBright; spoke.raycastTarget = false;
        RectTransform rect = spoke.rectTransform; rect.anchorMin = rect.anchorMax = Vector2.zero; rect.pivot = new Vector2(0f, .5f); rect.anchoredPosition = position; rect.sizeDelta = new Vector2(105f, 22f); rect.localEulerAngles = new Vector3(0f, 0f, angle);
    }

    static void StyleControl(Button button, string label, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size, float fontSize, Color? accent = null, Color? fill = null)
    {
        if (!button) return;
        RectTransform rect = button.transform as RectTransform;
        rect.anchorMin = rect.anchorMax = anchor; rect.pivot = pivot; rect.anchoredPosition = position; rect.sizeDelta = size; rect.localScale = Vector3.one;
        Color accentColor = accent ?? new Color(1f, 1f, 1f, .48f);
        Image image = button.GetComponent<Image>();
        if (image)
        {
            image.color = fill ?? new Color(.035f, .04f, .042f, .92f);
            image.raycastTarget = true;
            bool circular = Mathf.Abs(size.x - size.y) < 18f && Mathf.Max(size.x, size.y) <= 190f;
            if (circular) RuntimeUiShapes.Circle(image); else RuntimeUiShapes.Rounded(image);
            RuntimeUiShapes.SoftShadow(image, .42f, 7f);
        }
        Outline outline = button.GetComponent<Outline>(); if (!outline) outline = button.gameObject.AddComponent<Outline>();
        outline.effectColor = accentColor; outline.effectDistance = new Vector2(3f, -3f);
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
        colors.pressedColor = new Color(.82f, .82f, .82f, 1f);
        colors.selectedColor = Color.white;
        colors.disabledColor = new Color(.5f, .5f, .5f, .5f);
        colors.fadeDuration = .08f;
        button.colors = colors;
        TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (text)
        {
            text.text = label; text.fontSize = fontSize; text.font = UITheme.GetFont(UITheme.FontWeight.Bold);
            text.color = accent ?? UITheme.TextPrimary; text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap; text.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    static void AddPedalCap(Button button, Color color)
    {
        if (button == null || button.transform.Find("PedalCap") != null) return;
        Image cap = new GameObject("PedalCap", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        cap.transform.SetParent(button.transform, false);
        cap.color = new Color(color.r, color.g, color.b, .85f);
        cap.raycastTarget = false;
        RuntimeUiShapes.Rounded(cap);
        RectTransform rect = cap.rectTransform;
        rect.anchorMin = new Vector2(.16f, 1f); rect.anchorMax = new Vector2(.84f, 1f); rect.pivot = new Vector2(.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -6f); rect.sizeDelta = new Vector2(0f, 6f);
        cap.transform.SetAsFirstSibling();
    }

    static void AddPedalGrooves(Button button, int count)
    {
        if (button == null || button.transform.Find("PedalGrooves") != null) return;
        GameObject grooves = new GameObject("PedalGrooves", typeof(RectTransform)); grooves.transform.SetParent(button.transform, false);
        RectTransform root = grooves.GetComponent<RectTransform>(); root.anchorMin = new Vector2(.18f, .14f); root.anchorMax = new Vector2(.82f, .72f); root.offsetMin = root.offsetMax = Vector2.zero;
        for (int i = 0; i < count; i++)
        {
            Image groove = new GameObject("Groove", typeof(RectTransform), typeof(Image)).GetComponent<Image>(); groove.transform.SetParent(root, false);
            groove.color = new Color(0f, 0f, 0f, .42f); groove.raycastTarget = false; RuntimeUiShapes.Rounded(groove);
            RectTransform r = groove.rectTransform; r.anchorMin = new Vector2(0f, (i + .2f) / count); r.anchorMax = new Vector2(1f, (i + .2f) / count); r.sizeDelta = new Vector2(0f, 10f);
        }
        grooves.transform.SetAsFirstSibling();
    }

    public void SelectControlScheme(int scheme)
    {
        ResetInput();
        controlScheme = (ControlScheme)Mathf.Clamp(scheme, 0, 2);
        PlayerPrefs.SetInt("RealBus.ControlScheme", (int)controlScheme);
        if (steerLeftButton != null) steerLeftButton.gameObject.SetActive(controlScheme == ControlScheme.Buttons);
        if (steerRightButton != null) steerRightButton.gameObject.SetActive(controlScheme == ControlScheme.Buttons);
        if (steeringWheel != null) steeringWheel.gameObject.SetActive(controlScheme == ControlScheme.SteeringWheel);
        if (controlScheme == ControlScheme.Tilt && Accelerometer.current != null)
            InputSystem.EnableDevice(Accelerometer.current);
    }

    void Update()
    {
        if (busController == null || !busController.isActiveAndEnabled)
        {
            RebindBusController();
            if (busController == null) return;
        }
        float steering = 0f;
        buttonSteer = StepButtonSteering(buttonSteer, left, right, Time.unscaledDeltaTime,
            buttonSteerRampSeconds / Mathf.Clamp(steeringSensitivity, 0.25f, 1.5f), buttonSteerCentreSeconds);
        if (controlScheme == ControlScheme.SteeringWheel) steering = steeringWheel != null ? steeringWheel.Value : 0f;
        if (controlScheme == ControlScheme.Tilt)
        {
            Vector3 gravity = Accelerometer.current != null ? Accelerometer.current.acceleration.ReadValue() : Vector3.zero;
            float axis = Screen.orientation == ScreenOrientation.LandscapeLeft ? -gravity.y :
                Screen.orientation == ScreenOrientation.LandscapeRight ? gravity.y : gravity.x;
            steering = Mathf.Clamp(axis * tiltSensitivity, -1f, 1f);
        }
        // Buttons are already shaped by their ramp: a tap is a small correction and
        // a hold reaches full lock. The analogue curve is for the wheel and tilt.
        steering = controlScheme == ControlScheme.Buttons
            ? buttonSteer
            : ApplySteeringCurve(steering, steeringDeadZone, steeringSensitivity);
        busController.SetMobileInput(accelerating ? 1f : 0f, braking ? 1f : 0f, steering);
        UpdateControlLamps();
    }

    /// <summary>
    /// Lamps read the shared state, so a switch thrown on the dashboard or a key
    /// lights the HUD button too: indicators flash green, hazards red, the
    /// retarder shows its stage, and doors name a queued lock.
    /// </summary>
    void UpdateControlLamps()
    {
        BusControls hub = Controls();
        if (hub == null) return;
        Lamp(indicatorLeftButton, hub.IsLit(BusControl.IndicatorLeft) && hub.Lights.Indicator < 0, IndicatorGreen, null);
        Lamp(indicatorRightButton, hub.IsLit(BusControl.IndicatorRight) && hub.Lights.Indicator > 0, IndicatorGreen, null);
        Lamp(hazardButton, hub.IsLit(BusControl.Hazard), HazardRed, null);
        Lamp(hornButton, hub.IsLit(BusControl.Horn), UITheme.BusAmber, null);
        int stage = hub.Brakes.RetarderLevel;
        Lamp(retarderButton, stage > 0, UITheme.Accent, stage > 0 ? $"R{stage}" : "R", UITheme.Accent);

        var passengers = PassengerManager.Instance;
        bool open = passengers != null && passengers.doorsOpen;
        // The lock request is queued while someone is still in the doorway, so the
        // button names that state instead of silently doing nothing.
        bool pending = passengers != null && passengers.DoorLockPending;
        Lamp(doorButton, open || pending, pending ? UITheme.TertiaryDim : UITheme.Accent, pending ? "LOCKING" : open ? "LOCK" : "DOORS");

        PunchPressed();
    }

    static void Lamp(Button button, bool lit, Color litColor, string label, Color? idleLabel = null)
    {
        if (button == null) return;
        var outline = button.GetComponent<Outline>();
        if (outline != null) outline.effectColor = lit ? litColor : IdleOutline;
        var glyph = button.GetComponentInChildren<ControlGlyphGraphic>();
        if (glyph != null) glyph.color = lit ? litColor : UITheme.TextPrimary;
        var text = button.GetComponentInChildren<TextMeshProUGUI>();
        if (text != null)
        {
            if (label != null && text.text != label) text.text = label;
            text.color = lit ? litColor : idleLabel ?? UITheme.TextPrimary;
        }
    }

    /// <summary>A short scale punch on the pressed button's face (the button's own scale belongs to the layout editor).</summary>
    void PunchPressed()
    {
        float now = Time.unscaledTime;
        foreach (var entry in pressedAt)
        {
            if (entry.Key == null) continue;
            float scale = PressPunchScale(now - entry.Value);
            foreach (RectTransform child in entry.Key.transform)
                child.localScale = new Vector3(scale, scale, 1f);
        }
    }

    /// <summary>Face scale after a press: dips to 0.86, springs past 1, settles by 0.3 s.</summary>
    public static float PressPunchScale(float secondsSincePress)
    {
        if (secondsSincePress < 0f || secondsSincePress >= 0.3f) return 1f;
        if (secondsSincePress < 0.06f) return Mathf.Lerp(1f, 0.86f, secondsSincePress / 0.06f);
        float t = (secondsSincePress - 0.06f) / 0.24f;
        return 1f + (0.86f - 1f) * Mathf.Cos(t * Mathf.PI * 1.5f) * (1f - t);
    }

    void RebindBusController()
    {
        if (busController != null && busController.isActiveAndEnabled) return;
        busController = FindAnyObjectByType<BusController>();
    }

    void SelectDriveOrShiftUp()
    {
        if (busController == null || busController.transmissionData == null) return;
        if (busController.currentSpeedKmh < 1f) busController.SelectReverse(false);
        else if (busController.transmissionData.currentGear < 0) return;
        else busController.transmissionData.ShiftUp();
    }

    void ShiftDownOrSelectReverse()
    {
        if (busController == null || busController.transmissionData == null || busController.currentSpeedKmh >= 1f) return;
        if (busController.transmissionData.currentGear == 0) busController.SelectReverse(true);
        else busController.transmissionData.ShiftDown();
    }

    public void ApplyControlPreferences(RealBusSettings settings)
    {
        if (settings == null) return;
        steeringSensitivity = settings.steeringSensitivity;
        steeringDeadZone = settings.steeringDeadZone;
        tiltSensitivity = Mathf.Lerp(1f, 3f, Mathf.InverseLerp(0.25f, 1.5f, steeringSensitivity));
        SelectControlScheme(settings.controlScheme);
        MobileControlLayoutEditor editor = GetComponent<MobileControlLayoutEditor>();
        if (editor == null) editor = gameObject.AddComponent<MobileControlLayoutEditor>();
        editor.Bind(this);
        editor.ApplyProfile(settings.touchControlScale, settings.leftHandedControls);
    }

    /// <summary>
    /// Steering from the two touch buttons. Holding one winds the wheel toward full
    /// lock over <paramref name="rampSeconds"/>; releasing it, or pressing the other
    /// way, brings it back through centre over <paramref name="centreSeconds"/>.
    /// The buttons used to send a fixed half lock, which the analogue curve cut to
    /// about 43%, so a held button never asked for enough lock to take a corner.
    /// </summary>
    public static float StepButtonSteering(float current, bool left, bool right, float deltaTime,
        float rampSeconds, float centreSeconds)
    {
        float target = (right ? 1f : 0f) - (left ? 1f : 0f);
        bool returning = Mathf.Approximately(target, 0f) || current * target < 0f;
        float seconds = Mathf.Max(0.05f, returning ? centreSeconds : rampSeconds);
        return Mathf.MoveTowards(Mathf.Clamp(current, -1f, 1f), target, Mathf.Max(0f, deltaTime) / seconds);
    }

    public static float ApplySteeringCurve(float value, float deadZone, float sensitivity)
    {
        float magnitude = Mathf.Abs(value);
        if (magnitude <= Mathf.Clamp01(deadZone)) return 0f;
        float normalized = Mathf.InverseLerp(Mathf.Clamp01(deadZone), 1f, magnitude);
        float curved = Mathf.Pow(normalized, Mathf.Lerp(1.8f, 0.65f, Mathf.InverseLerp(0.25f, 1.5f, sensitivity)));
        return Mathf.Sign(value) * Mathf.Clamp01(curved * Mathf.Clamp(sensitivity, 0.25f, 1.5f));
    }

    public RectTransform[] GetEditableControls()
    {
        var list = new System.Collections.Generic.List<RectTransform>();
        Add(accelerateButton, list); Add(brakeButton, list); Add(steerLeftButton, list); Add(steerRightButton, list);
        Add(retarderButton, list); Add(hornButton, list); Add(shiftUpButton, list); Add(shiftDownButton, list);
        Add(doorButton, list);
        if (controlDock != null) list.Add(controlDock);
        if (steeringWheel != null) list.Add(steeringWheel.GetComponent<RectTransform>());
        // Appended: saved layouts are keyed by index, so new controls go last.
        Add(indicatorLeftButton, list); Add(hazardButton, list); Add(indicatorRightButton, list);
        return list.ToArray();
    }

    static void Add(Button button, System.Collections.Generic.List<RectTransform> list)
    {
        if (button != null && button.transform is RectTransform) list.Add((RectTransform)button.transform);
    }

    void ResetInput()
    {
        accelerating = braking = left = right = false;
        buttonSteer = 0f;
        if (steeringWheel != null) steeringWheel.ResetInput();
        if (busController != null) busController.SetMobileInput(0f, 0f, 0f);
    }
    void OnDisable() { ResetInput(); }
    void OnApplicationFocus(bool focused) { if (!focused) ResetInput(); }
    void OnApplicationPause(bool paused) { if (paused) ResetInput(); }

    void SetupHoldButton(Button button, System.Action press, System.Action release, bool releaseOnExit = true)
    {
        if (button == null) return;
        var trigger = button.GetComponent<EventTrigger>() ?? button.gameObject.AddComponent<EventTrigger>();
        AddEvent(trigger, EventTriggerType.PointerDown, press);
        AddEvent(trigger, EventTriggerType.PointerUp, release);
        if (releaseOnExit) AddEvent(trigger, EventTriggerType.PointerExit, release);
    }
    void AddEvent(EventTrigger trigger, EventTriggerType type, System.Action action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }
}
