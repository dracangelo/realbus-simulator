using UnityEngine;

public enum MobileThermalState { Nominal, Warm, Hot, Critical }

public class MobilePerformanceManager : MonoBehaviour
{
    public static MobilePerformanceManager Instance { get; private set; }
    public float CurrentResolutionScale { get; private set; } = 1f;
    public float AverageFrameMilliseconds { get; private set; }
    public MobileThermalState ThermalState { get; private set; }

    float smoothedDelta = 1f / 45f;
    float nextEvaluation;
    float nextThermalPoll;
    float goodPerformanceSeconds;
    float lowMemoryModeUntil;
    int adaptiveQualityLevel = -1;
    float adaptiveQualityScale = 1f;
    float baseLodBias = 1f;
    float baseShadowDistance;
    int baseAntiAliasing;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap() { EnsureExists(); }

    public static MobilePerformanceManager EnsureExists()
    {
        if (Instance != null) return Instance;
        MobilePerformanceManager existing = FindAnyObjectByType<MobilePerformanceManager>();
        return existing != null ? existing : new GameObject("MobilePerformanceManager").AddComponent<MobilePerformanceManager>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this; DontDestroyOnLoad(gameObject);
        SettingsManager settings = SettingsManager.EnsureExists(); settings.SettingsChanged += ApplySettings; ApplySettings();
    }

    void OnDestroy() { if (Instance == this && SettingsManager.Instance != null) SettingsManager.Instance.SettingsChanged -= ApplySettings; }

    void Update()
    {
        float delta = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.2f);
        smoothedDelta = Mathf.Lerp(smoothedDelta, delta, 0.04f);
        AverageFrameMilliseconds = smoothedDelta * 1000f;
        if (Time.unscaledTime >= nextThermalPoll) { nextThermalPoll = Time.unscaledTime + 10f; ThermalState = ReadThermalState(); }
        if (Time.unscaledTime < nextEvaluation) return;
        nextEvaluation = Time.unscaledTime + 3f;
        EvaluateAdaptiveScale();
    }

    public void EnterLowMemoryMode(float seconds = 45f)
    {
        lowMemoryModeUntil = Time.unscaledTime + Mathf.Max(10f, seconds);
        Application.targetFrameRate = 30;
        ApplyAdaptiveScale(0.65f);
    }

    /// <summary>
    /// Buffer scaling is available on mobile builds. Editor and desktop builds keep
    /// their resolution sharp and use the adaptive LOD, shadow and MSAA budget instead.
    /// </summary>
    public static bool AdaptiveScalingSupported => Application.isMobilePlatform;

    public void ApplySettings()
    {
        RealBusSettings settings = SettingsManager.EnsureExists().Current;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = settings.targetFrameRate;
        CaptureQualityBaselineIfNeeded();
        if (!settings.adaptivePerformance)
        {
            goodPerformanceSeconds = 0f;
            ApplyAdaptiveScale(1f);
        }
    }

    void EvaluateAdaptiveScale()
    {
        RealBusSettings settings = SettingsManager.EnsureExists().Current;
        if (!settings.adaptivePerformance)
        {
            if (!Mathf.Approximately(adaptiveQualityScale, 1f) || CurrentResolutionScale < 1f)
                ApplyAdaptiveScale(1f);
            return;
        }
        if (Time.unscaledTime < lowMemoryModeUntil)
        {
            Application.targetFrameRate = 30;
            ApplyAdaptiveScale(0.65f);
            return;
        }
        float budget = 1000f / Mathf.Max(30, settings.targetFrameRate);
        float next = RecommendScale(adaptiveQualityScale, AverageFrameMilliseconds, budget, ThermalState);
        if (AverageFrameMilliseconds < budget * 0.82f && ThermalState <= MobileThermalState.Warm) goodPerformanceSeconds += 3f;
        else goodPerformanceSeconds = 0f;
        if (next > adaptiveQualityScale && goodPerformanceSeconds < 12f) next = adaptiveQualityScale;
        if (!Mathf.Approximately(next, adaptiveQualityScale))
        {
            ApplyAdaptiveScale(next);
            goodPerformanceSeconds = 0f;
        }
        if (ThermalState >= MobileThermalState.Hot && Application.targetFrameRate > 30) Application.targetFrameRate = 30;
        else if (ThermalState <= MobileThermalState.Warm && Application.targetFrameRate != settings.targetFrameRate) Application.targetFrameRate = settings.targetFrameRate;
    }

    void CaptureQualityBaselineIfNeeded()
    {
        int qualityLevel = QualitySettings.GetQualityLevel();
        if (qualityLevel == adaptiveQualityLevel) return;
        adaptiveQualityLevel = qualityLevel;
        baseLodBias = Mathf.Max(0.1f, QualitySettings.lodBias);
        baseShadowDistance = Mathf.Max(0f, QualitySettings.shadowDistance);
        baseAntiAliasing = QualitySettings.antiAliasing;
        adaptiveQualityScale = 1f;
        ApplyAdaptiveScale(1f);
    }

    void ApplyAdaptiveScale(float scale)
    {
        adaptiveQualityScale = Mathf.Clamp(scale, 0.65f, 1f);
        QualitySettings.lodBias = Mathf.Max(0.1f, baseLodBias * adaptiveQualityScale);
        QualitySettings.shadowDistance = baseShadowDistance * adaptiveQualityScale;
        if (baseAntiAliasing >= 4)
            QualitySettings.antiAliasing = adaptiveQualityScale <= 0.78f ? 0 : adaptiveQualityScale <= 0.9f ? 2 : baseAntiAliasing;
        else if (baseAntiAliasing == 2 && adaptiveQualityScale <= 0.78f)
            QualitySettings.antiAliasing = 0;
        if (AdaptiveScalingSupported) SetResolutionScale(adaptiveQualityScale);
        else SetResolutionScale(1f);
    }

    public static float RecommendScale(float current, float frameMilliseconds, float budgetMilliseconds, MobileThermalState thermal)
    {
        float minimum = thermal >= MobileThermalState.Critical ? 0.65f : 0.72f;
        if (thermal >= MobileThermalState.Hot || frameMilliseconds > budgetMilliseconds * 1.12f)
            return Mathf.Max(minimum, current - (thermal >= MobileThermalState.Critical ? 0.1f : 0.05f));
        if (thermal == MobileThermalState.Nominal && frameMilliseconds < budgetMilliseconds * 0.82f)
            return Mathf.Min(1f, current + 0.05f);
        return current;
    }

    void SetResolutionScale(float value)
    {
        CurrentResolutionScale = Mathf.Clamp(value, 0.65f, 1f);
        ScalableBufferManager.ResizeBuffers(CurrentResolutionScale, CurrentResolutionScale);
    }

    MobileThermalState ReadThermalState()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var power = activity.Call<AndroidJavaObject>("getSystemService", "power"))
            {
                int status = power.Call<int>("getCurrentThermalStatus");
                if (status >= 5) return MobileThermalState.Critical;
                if (status >= 3) return MobileThermalState.Hot;
                if (status >= 1) return MobileThermalState.Warm;
            }
        }
        catch (System.Exception) { }
#endif
        return MobileThermalState.Nominal;
    }
}
