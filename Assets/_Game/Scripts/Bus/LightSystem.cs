using UnityEngine;

public enum InteriorLightMode { Auto, On, Off }

/// <summary>
/// Indicators, hazard lights and the saloon lights. Indicators flash the bus's
/// corner lamps and tick the relay, cancel themselves once a turn is done, and
/// tell traffic which way the bus means to go.
/// </summary>
public class LightSystem : MonoBehaviour
{
    public const float BlinkHz = 1.5f;
    const float ArmSteer = 0.35f;
    const float CentredSteer = 0.08f;

    /// <summary>The player's signal for traffic: -1 left, 1 right, 0 none (hazards say nothing about direction).</summary>
    public static int PlayerSignal { get; private set; }

    public int Indicator { get; private set; }
    public bool Hazard { get; private set; }
    public InteriorLightMode Interior { get; private set; } = InteriorLightMode.Auto;

    BusController bus;
    float blinkClock;
    bool lastPhase;
    bool cancelArmed;
    Material[] lampMaterials;
    int[] lampSides;
    bool lampsBuilt;

    static readonly Color Amber = new Color(1f, 0.55f, 0.05f);

    BusController Bus => bus != null ? bus : bus = GetComponent<BusController>();
    bool Flashing => Indicator != 0 || Hazard;
    public bool BlinkPhaseOn => Flashing && BlinkPhase(blinkClock);
    public bool LeftLampOn => (Hazard || Indicator < 0) && BlinkPhaseOn;
    public bool RightLampOn => (Hazard || Indicator > 0) && BlinkPhaseOn;
    public bool InteriorOn => Interior == InteriorLightMode.On ||
        (Interior == InteriorLightMode.Auto && TimeOfDaySystem.Instance != null && TimeOfDaySystem.Instance.ArtificialLightFactor > 0.005f);

    /// <summary>Lamp on for the first half of each flash.</summary>
    public static bool BlinkPhase(float secondsSinceStart) => Mathf.Repeat(secondsSinceStart * BlinkHz, 1f) < 0.5f;

    /// <summary>
    /// Self-cancelling indicator: steering well into the signalled turn arms it,
    /// and bringing the wheel back to centre afterwards cancels it.
    /// </summary>
    public static bool ShouldAutoCancel(int indicator, float steer, ref bool armed)
    {
        if (indicator == 0) { armed = false; return false; }
        if (steer * indicator > ArmSteer) armed = true;
        return armed && Mathf.Abs(steer) < CentredSteer;
    }

    /// <summary>Signals one way; the same direction again cancels it.</summary>
    public bool ToggleIndicator(int direction)
    {
        direction = direction < 0 ? -1 : 1;
        Indicator = Indicator == direction ? 0 : direction;
        cancelArmed = false;
        RestartFlash();
        return true;
    }

    public bool ToggleHazard()
    {
        Hazard = !Hazard;
        RestartFlash();
        return true;
    }

    /// <summary>Auto (on after dark), on, off.</summary>
    public bool CycleInterior()
    {
        Interior = Interior == InteriorLightMode.Auto ? InteriorLightMode.On
            : Interior == InteriorLightMode.On ? InteriorLightMode.Off
            : InteriorLightMode.Auto;
        TimeOfDaySystem.InteriorLightOverride = Interior == InteriorLightMode.Auto ? -1 : Interior == InteriorLightMode.On ? 1 : 0;
        if (TimeOfDaySystem.Instance != null && Bus != null) TimeOfDaySystem.Instance.BindBusInteriorLighting(Bus);
        return true;
    }

    void RestartFlash()
    {
        blinkClock = 0f;
        lastPhase = false;
    }

    void Update()
    {
        if (Bus == null) return;
        // Built on first use, by when the bus model has loaded and has its real size.
        if (!lampsBuilt && Flashing) BuildLamps();

        if (Indicator != 0 && ShouldAutoCancel(Indicator, Bus.steerInput, ref cancelArmed))
        {
            Indicator = 0;
            cancelArmed = false;
        }

        if (Flashing) blinkClock += Time.deltaTime;
        bool phase = BlinkPhaseOn;
        if (phase != lastPhase && Flashing)
        {
            // The relay: a tick as the lamps come on, a tock as they go off.
            BusControls.For(Bus).PlayCabin(phase ? ControlSounds.RelayTick : ControlSounds.RelayTock, 0.35f);
        }
        lastPhase = phase;

        PlayerSignal = Hazard ? 0 : Indicator;
        UpdateLamps();
    }

    void BuildLamps()
    {
        lampsBuilt = true;
        Bounds body = VehicleBodyFrame.LocalVisualBounds(transform);
        // vehicleWidth and the visual bounds both include the mirrors, so the front
        // pair sits well inside them on the measured front face (not the tip of a
        // mirror arm), and the rear pair beside the tail lamps.
        float width = Mathf.Min(body.size.x, Bus != null && Bus.vehicleWidth > 0.5f ? Bus.vehicleWidth : body.size.x);
        float frontX = Mathf.Max(0.5f, width * 0.39f);
        float frontY = body.min.y + Mathf.Clamp(body.size.y * 0.3f, 0.75f, 1.1f);
        float frontZ = VehicleBodyFrame.FrontFaceZ(transform, body) + 0.01f;
        Vector3 rearLeft = new Vector3(-frontX, body.min.y + body.size.y * 0.4f, body.min.z - 0.01f);
        Transform tail = transform.Find("BrakeTailLamp_0");
        if (tail != null)
        {
            Vector3 t = tail.localPosition;
            // Their lateral spacing and height, but on the measured rear face: the
            // generated tail lamps sit inside some bodies.
            rearLeft = new Vector3(-(Mathf.Abs(t.x) + 0.15f), t.y + 0.15f, body.min.z - 0.01f);
        }
        var positions = new[]
        {
            new Vector3(-frontX, frontY, frontZ), new Vector3(frontX, frontY, frontZ),
            rearLeft, new Vector3(-rearLeft.x, rearLeft.y, rearLeft.z),
        };
        string[] names = { "IndicatorLamp_FL", "IndicatorLamp_FR", "IndicatorLamp_RL", "IndicatorLamp_RR" };
        lampMaterials = new Material[4];
        lampSides = new[] { -1, 1, -1, 1 };
        Shader shader = Shader.Find("Standard");
        for (int i = 0; i < 4; i++)
        {
            GameObject lens = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lens.name = names[i];
            lens.transform.SetParent(transform, false);
            lens.transform.localPosition = positions[i];
            lens.transform.localScale = new Vector3(0.16f, 0.09f, 0.05f);
            Destroy(lens.GetComponent<Collider>());
            if (shader == null) continue;
            var material = new Material(shader) { color = new Color(0.55f, 0.32f, 0.05f) };
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
            lens.GetComponent<Renderer>().sharedMaterial = material;
            lampMaterials[i] = material;
        }
    }

    void UpdateLamps()
    {
        if (lampMaterials == null) return;
        for (int i = 0; i < lampMaterials.Length; i++)
        {
            if (lampMaterials[i] == null) continue;
            bool on = lampSides[i] < 0 ? LeftLampOn : RightLampOn;
            lampMaterials[i].SetColor("_EmissionColor", on ? Amber * 3f : Color.black);
        }
    }

    void OnDestroy()
    {
        if (PlayerSignal != 0) PlayerSignal = 0;
        if (Interior != InteriorLightMode.Auto) TimeOfDaySystem.InteriorLightOverride = -1;
        if (lampMaterials != null)
            foreach (var material in lampMaterials) if (material != null) Destroy(material);
    }
}
