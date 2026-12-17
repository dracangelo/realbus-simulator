using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

/// <summary>
/// Puts the cinematic post-processing on the gameplay camera and keeps the grade
/// following the sun and the weather (see <see cref="CinematicLook"/>).
///
/// The profile is built here in code, not loaded, so playing never edits a saved
/// asset; the tuning lives on Resources/CinematicLook.asset. It follows whichever
/// camera is Camera.main, so the menu, the intro and the drive all get the look;
/// the mirror cameras render to textures and are left plain.
/// </summary>
public class CinematicPostProcessing : MonoBehaviour
{
    public static CinematicPostProcessing Instance { get; private set; }
    const string SettingsResource = "CinematicLook";

    CinematicLookSettings settings;
    PostProcessVolume volume;
    PostProcessProfile profile;
    ColorGrading grading;
    Bloom bloom;
    Vignette vignette;
    AmbientOcclusion occlusion;
    Grain grain;

    Camera boundCamera;
    PostProcessLayer layer;
    CinematicLook.Tier tier = CinematicLook.Tier.Off;
    bool tierApplied;
    float nextCheck;
    CinematicLook.Grade current;
    bool hasGrade;

    public CinematicLook.Tier ActiveTier => tier;
    public bool IsActive => layer != null && layer.enabled && tier != CinematicLook.Tier.Off;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap() { EnsureExists(); }

    public static CinematicPostProcessing EnsureExists()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<CinematicPostProcessing>();
        return existing != null ? existing : new GameObject("CinematicPostProcessing").AddComponent<CinematicPostProcessing>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        settings = Resources.Load<CinematicLookSettings>(SettingsResource);
        if (settings == null || settings.resources == null)
        {
            Debug.LogWarning("[CinematicLook] Resources/CinematicLook.asset is missing or has no post-processing resources. Run Tools > RealBus > Setup > Build Cinematic Look.");
            enabled = false;
            return;
        }
        BuildProfile();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (profile != null) Destroy(profile);
    }

    void BuildProfile()
    {
        profile = ScriptableObject.CreateInstance<PostProcessProfile>();
        profile.name = "Cinematic Look (runtime)";

        grading = profile.AddSettings<ColorGrading>();
        grading.enabled.Override(true);
        grading.tonemapper.Override(Tonemapper.ACES);
        grading.gradingMode.Override(GradingMode.HighDefinitionRange);
        grading.temperature.overrideState = grading.tint.overrideState = true;
        grading.saturation.overrideState = grading.contrast.overrideState = true;
        grading.postExposure.overrideState = grading.brightness.overrideState = true;

        bloom = profile.AddSettings<Bloom>();
        bloom.enabled.Override(true);
        bloom.softKnee.Override(.6f);
        bloom.diffusion.Override(7f);
        // Warm bloom, like a lens catching sodium lamps.
        bloom.color.Override(new Color(1f, .93f, .84f));
        bloom.intensity.overrideState = bloom.threshold.overrideState = bloom.fastMode.overrideState = true;

        vignette = profile.AddSettings<Vignette>();
        vignette.enabled.Override(true);
        vignette.smoothness.Override(.42f);
        vignette.roundness.Override(.85f);
        vignette.intensity.overrideState = true;

        occlusion = profile.AddSettings<AmbientOcclusion>();
        occlusion.mode.Override(AmbientOcclusionMode.MultiScaleVolumetricObscurance);
        occlusion.thicknessModifier.Override(1.4f);
        occlusion.ambientOnly.Override(false);
        occlusion.enabled.overrideState = occlusion.intensity.overrideState = true;

        grain = profile.AddSettings<Grain>();
        grain.colored.Override(false);
        grain.size.Override(.7f);
        grain.lumContrib.Override(.8f);
        grain.enabled.overrideState = grain.intensity.overrideState = true;

        var volumeObject = new GameObject("Cinematic Look Volume");
        volumeObject.transform.SetParent(transform, false);
        volumeObject.layer = gameObject.layer;
        volume = volumeObject.AddComponent<PostProcessVolume>();
        volume.isGlobal = true;
        volume.priority = 10f;
        volume.weight = 1f;
        volume.sharedProfile = profile;
    }

    void Update()
    {
        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + .5f;
            BindCamera();
            ApplyTier();
        }
        if (layer == null || tier == CinematicLook.Tier.Off) return;
        UpdateGrade(Time.unscaledDeltaTime);
    }

    void BindCamera()
    {
        Camera cam = Camera.main;
        if (cam == boundCamera && layer != null) return;
        boundCamera = cam;
        layer = null;
        if (cam == null) return;
        layer = cam.GetComponent<PostProcessLayer>();
        if (layer == null) layer = cam.gameObject.AddComponent<PostProcessLayer>();
        layer.Init(settings.resources);
        layer.volumeLayer = 1 << volume.gameObject.layer;
        layer.volumeTrigger = cam.transform;
        layer.stopNaNPropagation = true;
        tierApplied = false;
    }

    void ApplyTier()
    {
        if (layer == null || boundCamera == null) return;
        var options = SettingsManager.EnsureExists().Current;
        float adaptive = MobilePerformanceManager.Instance != null ? MobilePerformanceManager.Instance.CurrentResolutionScale : 1f;
        CinematicLook.Tier next = CinematicLook.TierFor(QualitySettings.GetQualityLevel(), Application.isMobilePlatform,
            adaptive, options.cinematicEffects);
        if (tierApplied && next == tier) return;
        tier = next;
        tierApplied = true;

        bool on = tier != CinematicLook.Tier.Off;
        layer.enabled = on;
        volume.enabled = on;
        if (!on) return;

        bool hdr = CinematicLook.UsesHdr(tier);
        boundCamera.allowHDR = hdr;
        grading.gradingMode.value = hdr ? GradingMode.HighDefinitionRange : GradingMode.LowDefinitionRange;
        bloom.fastMode.value = CinematicLook.UsesFastBloom(tier);
        occlusion.enabled.value = CinematicLook.UsesAmbientOcclusion(tier) && settings.ambientOcclusion > 0f;
        occlusion.intensity.value = settings.ambientOcclusion;
        grain.enabled.value = CinematicLook.UsesGrain(tier) && settings.grain > 0f;
        grain.intensity.value = settings.grain;

        // MSAA already smooths the edges where the quality tier has it; otherwise the
        // stack does it: FXAA on phones, SMAA on desktop.
        if (QualitySettings.antiAliasing > 0)
            layer.antialiasingMode = PostProcessLayer.Antialiasing.None;
        else if (tier <= CinematicLook.Tier.Mobile)
        {
            layer.antialiasingMode = PostProcessLayer.Antialiasing.FastApproximateAntialiasing;
            layer.fastApproximateAntialiasing.fastMode = true;
        }
        else
        {
            layer.antialiasingMode = PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing;
            layer.subpixelMorphologicalAntialiasing.quality = tier >= CinematicLook.Tier.Ultra
                ? SubpixelMorphologicalAntialiasing.Quality.High
                : SubpixelMorphologicalAntialiasing.Quality.Medium;
        }
        hasGrade = false;
        Debug.Log($"[CinematicLook] tier={tier} hdr={hdr} aa={layer.antialiasingMode} ao={occlusion.enabled.value} camera={boundCamera.name}");
    }

    void UpdateGrade(float dt)
    {
        var clock = TimeOfDaySystem.Instance;
        float sun = clock != null ? clock.SunElevationDegrees : 45f;
        var weather = WeatherSystem.Instance;
        WeatherState state = weather != null ? weather.currentWeather : WeatherState.Clear;
        float intensity = weather != null ? weather.weatherIntensity : 0f;
        float flash = LightningSystem.Flash;
        bool hdr = CinematicLook.UsesHdr(tier);

        // The flash is applied at once; everything else eases, so a weather change
        // or a cloud passing never pops the grade.
        CinematicLook.Grade target = CinematicLook.For(sun, state, intensity, 0f, hdr, settings.Style);
        current = hasGrade
            ? CinematicLook.Grade.Lerp(current, target, 1f - Mathf.Exp(-dt / Mathf.Max(.05f, settings.transitionSeconds)))
            : target;
        hasGrade = true;
        CinematicLook.Grade shown = current;
        shown.exposure += 1.4f * Mathf.Clamp01(flash);

        grading.temperature.value = shown.temperature;
        grading.tint.value = shown.tint;
        grading.saturation.value = shown.saturation;
        grading.contrast.value = shown.contrast;
        // Exposure is an HDR control; the LDR grade takes the same intent as brightness.
        grading.postExposure.value = hdr ? shown.exposure : 0f;
        grading.brightness.value = hdr ? 0f : Mathf.Clamp(shown.exposure * 22f, -100f, 100f);
        bloom.intensity.value = shown.bloomIntensity;
        bloom.threshold.value = shown.bloomThreshold;
        vignette.intensity.value = shown.vignette;
        occlusion.intensity.value = settings.ambientOcclusion;
        grain.intensity.value = settings.grain;
    }
}
