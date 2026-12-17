using UnityEngine;

/// <summary>
/// A pair of windscreen wipers fitted to the player's bus at run time. None of
/// the imported bus models has animated wipers: some have none, and several
/// ship static ones baked in the rest pose (named "wiper", "wipper", "WIPER").
/// Those are hidden and replaced by this pair, so every bus has wipers that move
/// and none shows two sets. The rain decides whether they run and how fast
/// (<see cref="RainController.WipersRequested"/>); this only moves the arms.
///
/// Like real wipers they finish the sweep they are on and come to rest at the
/// bottom of the glass when switched off, and in drizzle they run intermittently.
/// </summary>
[DisallowMultipleComponent]
public class BusWipers : MonoBehaviour
{
    public BusController bus;

    [Header("Motion")]
    [Tooltip("Arm angle at rest, lying along the bottom of the windscreen.")]
    public float parkedAngle = -86f;
    [Tooltip("How far the arms swing from rest.")]
    public float sweepDegrees = 98f;
    [Tooltip("Full wipes per second at the lowest and highest rain.")]
    public float slowCyclesPerSecond = 0.7f;
    public float fastCyclesPerSecond = 1.15f;
    [Tooltip("Below this rain intensity the wipers pause at rest between wipes.")]
    [Range(0f, 1f)] public float intermittentBelow = 0.3f;
    public float intermittentPauseSeconds = 2.5f;

    [Header("Look")]
    public Color armColor = new Color(0.06f, 0.06f, 0.065f);

    Transform[] pivots;
    Material armMaterial;
    float phase;           // 0..1 through one wipe and back; 0 is at rest
    float pauseTimer;
    bool built;

    /// <summary>True while an arm is off its rest position.</summary>
    public bool IsMoving => phase > 0f;

    // Geometry for the water on the glass (WindscreenRain), in the bus's local
    // space: the arms turn about local Z from their pivots, and the blade covers
    // BladeInner..BladeOuter metres out along the arm.
    /// <summary>True once the arms exist.</summary>
    public bool Built => built && pivots != null;
    /// <summary>Arm angle now, degrees about local Z (<see cref="parkedAngle"/> at rest).</summary>
    public float CurrentAngle { get; private set; }
    public float BladeInner { get; private set; }
    public float BladeOuter { get; private set; }
    /// <summary>The windscreen the arms sweep: x and y extents in bus-local metres.</summary>
    public Rect GlassRect { get; private set; }
    /// <summary>Bus-local Z of the face of the glass.</summary>
    public float GlassZ { get; private set; }
    public int PivotCount => pivots != null ? pivots.Length : 0;
    public Vector2 PivotXY(int index)
    {
        Transform pivot = pivots != null && index >= 0 && index < pivots.Length ? pivots[index] : null;
        return pivot != null ? (Vector2)pivot.localPosition : Vector2.zero;
    }

    void Awake()
    {
        if (bus == null) bus = GetComponent<BusController>();
    }

    /// <summary>Names the imported models give their static wipers.</summary>
    public static readonly string[] ModelWiperNames = { "wiper", "wipper" };

    WiperSystem switchPanel;

    void Start()
    {
        if (!built) Build();
    }

    void Update()
    {
        // The dashboard switch decides; on Auto it follows the rain sensor.
        if (switchPanel == null) switchPanel = GetComponent<WiperSystem>();
        bool requested = switchPanel != null ? switchPanel.Requested : RainController.WipersRequested;
        if (!built) Build();

        float intensity = switchPanel != null ? switchPanel.Intensity : RainController.WiperIntensity;
        float dt = Time.deltaTime;
        if (phase <= 0f)
        {
            if (!requested) return;
            if (pauseTimer > 0f) { pauseTimer -= dt; return; }
        }

        phase += dt * CyclesPerSecond(intensity, slowCyclesPerSecond, fastCyclesPerSecond);
        if (phase >= 1f)
        {
            // Back at rest: stop there if switched off, or wait out the interval.
            phase = requested ? phase - 1f : 0f;
            if (requested && intensity < intermittentBelow)
            {
                phase = 0f;
                pauseTimer = intermittentPauseSeconds;
            }
        }
        ApplyAngle(ArmAngle(phase, parkedAngle, sweepDegrees));
    }

    /// <summary>Arm angle at a point of the wipe: rest, out to full sweep at half way, and back.</summary>
    public static float ArmAngle(float phase01, float parked, float sweep)
    {
        float p = Mathf.Repeat(phase01, 1f);
        return parked + sweep * (1f - Mathf.Cos(p * Mathf.PI * 2f)) * 0.5f;
    }

    /// <summary>Wipe rate for the rain: slow in light rain, fast in a downpour.</summary>
    public static float CyclesPerSecond(float intensity01, float slow, float fast)
        => Mathf.Lerp(slow, fast, Mathf.Clamp01(intensity01));

    void ApplyAngle(float angle)
    {
        CurrentAngle = angle;
        if (pivots == null) return;
        Quaternion rotation = Quaternion.Euler(0f, 0f, angle);
        for (int i = 0; i < pivots.Length; i++)
            if (pivots[i] != null) pivots[i].localRotation = rotation;
    }

    void Build()
    {
        built = true;
        var modelWipers = VehicleBodyFrame.FindNamedParts(transform, ModelWiperNames);
        foreach (Renderer modelWiper in modelWipers)
        {
            // Deactivate the part rather than its renderer: the imported-model
            // repair re-enables every renderer on the bus when it runs again.
            if (modelWiper.transform.childCount == 0) modelWiper.gameObject.SetActive(false);
            else modelWiper.enabled = false;
        }
        if (modelWipers.Count > 0)
            Debug.Log($"BusWipers: replaced {modelWipers.Count} static model wiper part(s) on {name}: " +
                      string.Join(", ", modelWipers.ConvertAll(r => r.name)));
        Bounds body = VehicleBodyFrame.LocalVisualBounds(transform);
        float front = VehicleBodyFrame.FrontFaceZ(transform, body);
        float width = Mathf.Max(2f, body.size.x);
        float height = Mathf.Max(2.5f, body.size.y);
        // The cockpit camera sits at about 0.53 of the body height, so the base of
        // the glass is a little below it.
        float baseY = body.min.y + height * 0.40f;
        float length = Mathf.Min(width * 0.42f, height * 0.35f, 1.1f);
        // Blade: centred 0.56 of the way out, 0.86 of the arm long (see CreatePart below).
        BladeInner = length * (0.56f - 0.43f);
        BladeOuter = length * (0.56f + 0.43f);
        GlassZ = front;
        float glassTop = Mathf.Min(body.max.y - 0.08f, body.min.y + height * 0.93f);
        float glassHalf = width * 0.47f;
        GlassRect = Rect.MinMaxRect(body.center.x - glassHalf, baseY - 0.06f, body.center.x + glassHalf, glassTop);

        Shader shader = Shader.Find("Standard");
        if (shader != null)
        {
            armMaterial = new Material(shader) { color = armColor };
            if (armMaterial.HasProperty("_Glossiness")) armMaterial.SetFloat("_Glossiness", 0.35f);
        }

        // Tandem pair: both rest pointing the same way and sweep together.
        float[] pivotX = { body.center.x - width * 0.30f, body.center.x + width * 0.08f };
        pivots = new Transform[pivotX.Length];
        for (int i = 0; i < pivotX.Length; i++)
        {
            var pivot = new GameObject("Wiper_" + i).transform;
            pivot.SetParent(transform, false);
            pivot.localPosition = new Vector3(pivotX[i], baseY, front + 0.03f);
            CreatePart("Wiper_Arm", pivot, new Vector3(0f, length * 0.5f, 0f), new Vector3(0.022f, length, 0.018f));
            CreatePart("Wiper_Blade", pivot, new Vector3(0f, length * 0.56f, -0.012f), new Vector3(0.032f, length * 0.86f, 0.02f));
            pivots[i] = pivot;
        }
        ApplyAngle(parkedAngle);
    }

    void CreatePart(string label, Transform parent, Vector3 localPosition, Vector3 localScale)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = label;
        var collider = part.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = localScale;
        var renderer = part.GetComponent<Renderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (armMaterial != null) renderer.sharedMaterial = armMaterial;
    }

    void OnDestroy()
    {
        if (armMaterial != null) Destroy(armMaterial);
    }
}
