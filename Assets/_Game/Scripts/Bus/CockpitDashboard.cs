using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// The physical switch panel in the cab: the secondary controls as rocker
/// switches, push buttons and rotary knobs, each with an LED and a label. A tap
/// in cockpit view operates the switch through <see cref="BusControls"/>, the
/// same call the HUD makes; the switch then animates, its LED follows the
/// shared state, and the view nudges toward it. Operating a control from the
/// HUD or keyboard moves the physical switch too.
/// </summary>
public class CockpitDashboard : MonoBehaviour
{
    public enum Kind { Rocker, Push, Rotary }

    public struct Slot
    {
        public BusControl control;
        public string label;
        public Kind kind;
        public Color led;
        public Slot(BusControl control, string label, Kind kind, Color led) { this.control = control; this.label = label; this.kind = kind; this.led = led; }
    }

    /// <summary>The panel, left to right.</summary>
    public static readonly Slot[] Layout =
    {
        new Slot(BusControl.Hazard, "HAZARD", Kind.Push, new Color(1f, 0.25f, 0.15f)),
        new Slot(BusControl.InteriorLights, "SALOON", Kind.Rocker, new Color(1f, 0.85f, 0.55f)),
        new Slot(BusControl.Kneel, "KNEEL", Kind.Rocker, new Color(0.3f, 0.65f, 1f)),
        new Slot(BusControl.ParkingBrake, "PARK", Kind.Rocker, new Color(1f, 0.15f, 0.1f)),
        new Slot(BusControl.Retarder, "RETARDER", Kind.Rotary, new Color(1f, 0.6f, 0.1f)),
        new Slot(BusControl.Wipers, "WIPERS", Kind.Rotary, new Color(0.3f, 0.9f, 1f)),
        new Slot(BusControl.AirCon, "A/C", Kind.Rocker, new Color(0.3f, 0.75f, 1f)),
        new Slot(BusControl.TicketMachine, "TICKETS", Kind.Push, new Color(0.25f, 0.95f, 0.45f)),
    };

    public const float Pitch = 0.064f;
    /// <summary>
    /// Panel centre from the driver's eye: down and ahead, in the eye's frame. High
    /// enough that the HUD dock along the bottom of the screen never covers it,
    /// since a tap on the dock goes to the dock.
    /// </summary>
    public static readonly Vector3 EyeOffset = new Vector3(0f, -0.18f, 0.6f);
    const float PressSeconds = 0.16f;
    const float HighlightSeconds = 0.6f;
    static readonly Vector3 HitCentre = new Vector3(0f, -0.006f, -0.008f);
    static readonly Vector3 HitSize = new Vector3(0.062f, 0.095f, 0.04f);

    class Switch
    {
        public Slot slot;
        public Transform root, actuator;
        public Material ledMaterial, highlightMaterial;
        public TextMeshPro text;
        public string shownText;
        public float pressedAt = -10f, highlightAt = -10f;
        public float angle;
    }

    BusController bus;
    BusControls controls;
    Transform panel;
    readonly List<Switch> switches = new List<Switch>();
    readonly List<Material> materials = new List<Material>();
    Vector3 builtEye = new Vector3(999f, 999f, 999f);
    TextMeshPro lcd;
    string lcdShown;

    public int SwitchCount => switches.Count;
    public Transform PanelTransform => panel;

    void Awake()
    {
        bus = GetComponent<BusController>();
        controls = BusControls.For(bus);
        if (controls != null) controls.Used += OnControlUsed;
    }

    void OnDestroy()
    {
        if (controls != null) controls.Used -= OnControlUsed;
        foreach (var material in materials) if (material != null) Destroy(material);
    }

    void OnControlUsed(BusControl control, ControlSource source, bool changed)
    {
        foreach (var s in switches)
            if (s.slot.control == control) s.pressedAt = Time.unscaledTime;
    }

    void Update()
    {
        var rig = MobileCameraController.Instance;
        if (rig == null || rig.BoundBus != bus) return;
        if (rig.TryGetCockpitEye(out Vector3 eye, out Quaternion eyeRotation) && (eye - builtEye).sqrMagnitude > 0.0025f)
            Build(eye, eyeRotation);
        if (panel == null) return;

        AnimateSwitches();
        UpdateLcd();
        if (rig.CurrentPreset == BusCameraPreset.Cockpit) HandlePointer(rig);
    }

    // ── Input ────────────────────────────────────────────────────────────

    void HandlePointer(MobileCameraController rig)
    {
        if (!TryGetPress(out Vector2 screen, out int pointerId)) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(pointerId)) return;
        Camera camera = Camera.main;
        if (camera == null) return;
        Switch hit = Pick(camera.ScreenPointToRay(screen));
        if (hit == null) return;
        hit.highlightAt = Time.unscaledTime;
        controls.Activate(hit.slot.control, ControlSource.Dashboard);
        rig.NudgeToward(hit.root.position);
    }

    static bool TryGetPress(out Vector2 position, out int pointerId)
    {
        position = Vector2.zero; pointerId = -1;
        var touch = Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.wasPressedThisFrame)
        {
            position = touch.primaryTouch.position.ReadValue();
            pointerId = touch.primaryTouch.touchId.ReadValue();
            return true;
        }
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            position = mouse.position.ReadValue();
            return true;
        }
        return false;
    }

    /// <summary>The nearest switch a ray passes through (generous boxes: small targets on a phone).</summary>
    Switch Pick(Ray ray)
    {
        Switch best = null;
        float bestDistance = float.MaxValue;
        foreach (var s in switches)
        {
            Vector3 origin = s.root.InverseTransformPoint(ray.origin);
            Vector3 direction = s.root.InverseTransformDirection(ray.direction);
            if (RayHitsBox(origin, direction, HitCentre, HitSize, out float distance) && distance < bestDistance)
            {
                bestDistance = distance;
                best = s;
            }
        }
        return best;
    }

    /// <summary>Slab test of a ray against an axis-aligned box.</summary>
    public static bool RayHitsBox(Vector3 origin, Vector3 direction, Vector3 centre, Vector3 size, out float distance)
    {
        distance = 0f;
        Vector3 min = centre - size * 0.5f, max = centre + size * 0.5f;
        float near = float.NegativeInfinity, far = float.PositiveInfinity;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = direction[axis];
            if (Mathf.Abs(d) < 1e-6f)
            {
                if (o < min[axis] || o > max[axis]) return false;
                continue;
            }
            float t1 = (min[axis] - o) / d, t2 = (max[axis] - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            near = Mathf.Max(near, t1);
            far = Mathf.Min(far, t2);
            if (near > far) return false;
        }
        if (far < 0f) return false;
        distance = Mathf.Max(0f, near);
        return true;
    }

    // ── Animation and lamps ──────────────────────────────────────────────

    /// <summary>Knob angle for a rotary control's state, degrees about the knob axis.</summary>
    public static float RotaryAngle(BusControl control, int retarderLevel, WiperMode wiperMode)
    {
        if (control == BusControl.Retarder) return 60f - Mathf.Clamp(retarderLevel, 0, 3) * 40f;
        int position = wiperMode switch { WiperMode.Off => 0, WiperMode.Auto => 1, WiperMode.Intermittent => 2, WiperMode.Low => 3, _ => 4 };
        return 60f - position * 30f;
    }

    void AnimateSwitches()
    {
        float now = Time.unscaledTime;
        float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
        foreach (var s in switches)
        {
            bool lit = controls.IsLit(s.slot.control);
            float sincePress = now - s.pressedAt;
            float press = sincePress < PressSeconds ? Mathf.Sin(Mathf.PI * sincePress / PressSeconds) : 0f;

            switch (s.slot.kind)
            {
                case Kind.Rocker:
                {
                    bool on = s.slot.control == BusControl.InteriorLights ? controls.Lights.Interior != InteriorLightMode.Off : lit;
                    float target = on ? -11f : 11f;
                    s.angle = Mathf.MoveTowards(s.angle, target, dt * 260f);
                    s.actuator.localRotation = Quaternion.Euler(s.angle, 0f, 0f);
                    break;
                }
                case Kind.Push:
                    s.actuator.localPosition = new Vector3(0f, 0f, -0.009f + press * 0.0045f);
                    break;
                case Kind.Rotary:
                {
                    float target = RotaryAngle(s.slot.control, controls.Brakes.RetarderLevel, controls.Wipers.Mode);
                    s.angle = Mathf.MoveTowards(s.angle, target, dt * 420f);
                    s.actuator.localRotation = Quaternion.Euler(-90f, 0f, 0f) * Quaternion.Euler(0f, s.angle, 0f);
                    break;
                }
            }

            if (s.ledMaterial != null)
                s.ledMaterial.SetColor("_EmissionColor", lit ? s.slot.led * 2.5f : s.slot.led * 0.04f);
            if (s.highlightMaterial != null)
            {
                float sinceTap = now - s.highlightAt;
                float glow = sinceTap < HighlightSeconds ? 1f - sinceTap / HighlightSeconds : 0f;
                s.highlightMaterial.color = new Color(1f, 0.72f, 0.11f, 0.85f * glow);
            }

            string label = $"{s.slot.label}\n<size=78%><color=#{(lit ? "FFD27A" : "8A9099")}>{controls.StateLabel(s.slot.control)}</color></size>";
            if (label != s.shownText) { s.shownText = label; s.text.text = label; }
        }
    }

    /// <summary>The panel's LCD line: body condition (the old cockpit bar's readout).</summary>
    public static string LcdText(float bodyDamage) =>
        bodyDamage > 0.01f ? $"BODY {Mathf.Clamp01(bodyDamage) * 100f:0}%" : "BODY OK";

    void UpdateLcd()
    {
        if (lcd == null) return;
        var damage = bus != null ? bus.GetComponent<CosmeticDamageSystem>() : null;
        string text = LcdText(damage != null ? damage.damageAmount : 0f);
        if (text == lcdShown) return;
        lcdShown = text;
        lcd.text = text;
        lcd.color = text == "BODY OK" ? new Color(0.45f, 1f, 0.6f) : new Color(1f, 0.62f, 0.2f);
    }

    // ── Construction ─────────────────────────────────────────────────────

    void Build(Vector3 eye, Quaternion eyeRotation)
    {
        if (panel != null) Destroy(panel.gameObject);
        switches.Clear();
        builtEye = eye;

        Vector3 centre = eye + eyeRotation * EyeOffset;
        Vector3 facing = centre - eye;
        panel = new GameObject("Dash_Panel").transform;
        panel.SetParent(transform, false);
        panel.localPosition = centre;
        panel.localRotation = Quaternion.LookRotation(facing.normalized, eyeRotation * Vector3.up);

        float width = Layout.Length * Pitch + 0.03f;
        Box("Dash_Body", panel, new Vector3(0f, 0f, 0f), new Vector3(width, 0.135f, 0.025f), new Color(0.07f, 0.08f, 0.09f));
        Box("Dash_Trim", panel, new Vector3(0f, 0.0675f, -0.0005f), new Vector3(width, 0.005f, 0.026f), UITheme.BusAmber, emission: 0.6f);

        Box("Dash_LcdWindow", panel, new Vector3(-width * 0.5f + 0.06f, 0.083f, -0.002f), new Vector3(0.1f, 0.022f, 0.02f), new Color(0.02f, 0.05f, 0.03f), emission: 0.3f);
        lcd = new GameObject("Dash_Lcd", typeof(RectTransform)).AddComponent<TextMeshPro>();
        lcd.transform.SetParent(panel, false);
        var lcdFont = UITheme.GetFont(UITheme.FontWeight.Medium);
        if (lcdFont != null) lcd.font = lcdFont;
        lcd.fontSize = 0.11f;
        lcd.alignment = TextAlignmentOptions.Center;
        lcd.textWrappingMode = TextWrappingModes.NoWrap;
        lcd.rectTransform.sizeDelta = new Vector2(0.095f, 0.02f);
        lcd.rectTransform.localPosition = new Vector3(-width * 0.5f + 0.06f, 0.083f, -0.0125f);
        lcdShown = null;

        for (int i = 0; i < Layout.Length; i++)
        {
            float x = (i - (Layout.Length - 1) * 0.5f) * Pitch;
            switches.Add(BuildSwitch(Layout[i], new Vector3(x, 0.012f, -0.0135f)));
        }
    }

    Switch BuildSwitch(Slot slot, Vector3 position)
    {
        var s = new Switch { slot = slot };
        s.root = new GameObject("Dash_Switch_" + slot.control).transform;
        s.root.SetParent(panel, false);
        s.root.localPosition = position;

        var highlight = Box("Dash_Highlight", s.root, new Vector3(0f, -0.006f, 0.0008f), new Vector3(0.062f, 0.098f, 0.001f), Color.clear, transparent: true);
        s.highlightMaterial = highlight;
        Box("Dash_Plate", s.root, new Vector3(0f, 0f, -0.001f), new Vector3(0.052f, 0.066f, 0.003f), new Color(0.035f, 0.04f, 0.045f));

        Color actuatorColor = slot.control == BusControl.Hazard ? new Color(0.75f, 0.1f, 0.08f)
            : slot.control == BusControl.TicketMachine ? new Color(0.15f, 0.45f, 0.25f)
            : new Color(0.16f, 0.17f, 0.19f);
        if (slot.kind == Kind.Rocker)
        {
            s.actuator = new GameObject("Dash_Rocker").transform;
            s.actuator.SetParent(s.root, false);
            s.actuator.localPosition = new Vector3(0f, 0f, -0.006f);
            Box("Dash_RockerCap", s.actuator, new Vector3(0f, 0f, -0.004f), new Vector3(0.03f, 0.046f, 0.01f), actuatorColor);
            Box("Dash_RockerMark", s.actuator, new Vector3(0f, 0.014f, -0.0092f), new Vector3(0.018f, 0.004f, 0.001f), new Color(0.85f, 0.85f, 0.85f));
        }
        else
        {
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = slot.kind == Kind.Push ? "Dash_Button" : "Dash_Knob";
            Destroy(cap.GetComponent<Collider>());
            cap.transform.SetParent(s.root, false);
            s.actuator = cap.transform;
            float diameter = slot.kind == Kind.Push ? 0.034f : 0.036f;
            cap.transform.localScale = new Vector3(diameter, 0.006f, diameter);
            cap.transform.localPosition = new Vector3(0f, 0f, -0.009f);
            cap.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            cap.GetComponent<Renderer>().sharedMaterial = Material(actuatorColor, 0f, false);
            if (slot.kind == Kind.Rotary)
            {
                // Pointer line on the knob face; rotates with it.
                Box("Dash_KnobPointer", cap.transform, new Vector3(0f, 1.05f, 0.3f), new Vector3(0.12f, 0.2f, 0.55f), new Color(0.95f, 0.95f, 0.95f));
            }
            else if (slot.control == BusControl.Hazard)
            {
                Box("Dash_HazardMark", cap.transform, new Vector3(0f, 1.05f, 0f), new Vector3(0.45f, 0.2f, 0.45f), new Color(1f, 0.9f, 0.85f));
            }
        }

        s.ledMaterial = Box("Dash_Led", s.root, new Vector3(0f, 0.029f, -0.004f), new Vector3(0.014f, 0.005f, 0.004f), slot.led * 0.3f, emission: 0.04f);

        var textObject = new GameObject("Dash_Label", typeof(RectTransform));
        textObject.transform.SetParent(s.root, false);
        s.text = textObject.AddComponent<TextMeshPro>();
        var font = UITheme.GetFont(UITheme.FontWeight.Bold);
        if (font != null) s.text.font = font;
        s.text.fontSize = 0.095f;
        s.text.alignment = TextAlignmentOptions.Center;
        s.text.color = new Color(0.86f, 0.88f, 0.9f);
        s.text.textWrappingMode = TextWrappingModes.NoWrap;
        s.text.rectTransform.sizeDelta = new Vector2(0.062f, 0.026f);
        s.text.rectTransform.localPosition = new Vector3(0f, -0.046f, -0.003f);
        // TextMeshPro faces -Z; the panel's front is -Z, so it reads correctly as built.
        return s;
    }

    Material Box(string name, Transform parent, Vector3 position, Vector3 size, Color color, float emission = 0f, bool transparent = false)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        Destroy(box.GetComponent<Collider>());
        box.transform.SetParent(parent, false);
        box.transform.localPosition = position;
        box.transform.localScale = size;
        var renderer = box.GetComponent<Renderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var material = Material(color, emission, transparent);
        renderer.sharedMaterial = material;
        return material;
    }

    Material Material(Color color, float emission, bool transparent)
    {
        Shader shader = transparent ? Shader.Find("Sprites/Default") : Shader.Find("Standard");
        if (shader == null) return null;
        var material = new Material(shader) { color = color };
        if (!transparent && emission > 0f)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * emission);
        }
        materials.Add(material);
        return material;
    }
}
