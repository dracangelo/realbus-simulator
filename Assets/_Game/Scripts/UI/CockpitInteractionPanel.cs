using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Fits the player's bus with the shared control hub (<see cref="BusControls"/>)
/// and the physical switch panel (<see cref="CockpitDashboard"/>) in every scene.
/// This used to draw a flat overlay bar of cockpit buttons; those controls now
/// live on the 3D dashboard and the HUD dock, both operating the same systems.
/// </summary>
public class CockpitInteractionPanel : MonoBehaviour
{
    public static CockpitInteractionPanel Instance { get; private set; }
    BusController bound;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap() { EnsureExists(); }

    public static CockpitInteractionPanel EnsureExists()
    {
        if (Instance != null) return Instance;
        CockpitInteractionPanel existing = FindAnyObjectByType<CockpitInteractionPanel>();
        return existing != null ? existing : new GameObject("CockpitInteractionPanel").AddComponent<CockpitInteractionPanel>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this; DontDestroyOnLoad(gameObject); SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void Start() { StartCoroutine(BindWhenReady()); }
    void OnSceneLoaded(Scene scene, LoadSceneMode mode) { bound = null; StartCoroutine(BindWhenReady()); }
    void OnDestroy() { if (Instance == this) SceneManager.sceneLoaded -= OnSceneLoaded; }

    IEnumerator BindWhenReady()
    {
        for (int frame = 0; frame < 240 && bound == null; frame++)
        {
            Fit(PlayerBus());
            if (bound != null) yield break;
            yield return null;
        }
    }

    void Update()
    {
        // The player can switch buses (garage, restarts): keep the current one fitted.
        if (bound == null || !bound.isActiveAndEnabled) Fit(PlayerBus());
    }

    static BusController PlayerBus()
    {
        if (MissionManager.Instance != null && MissionManager.Instance.busController != null) return MissionManager.Instance.busController;
        if (MobileCameraController.Instance != null && MobileCameraController.Instance.BoundBus != null) return MobileCameraController.Instance.BoundBus;
        return FindAnyObjectByType<BusController>();
    }

    void Fit(BusController bus)
    {
        if (bus == null || !bus.isActiveAndEnabled) return;
        BusControls.For(bus);
        if (bus.GetComponent<CockpitDashboard>() == null) bus.gameObject.AddComponent<CockpitDashboard>();
        if (bus.GetComponent<BusMirrorSystem>() == null) bus.gameObject.AddComponent<BusMirrorSystem>();
        bound = bus;
    }
}
