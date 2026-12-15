using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Section 3.4: a small spinner while the map streams: tile downloads in
/// <see cref="MapTileLoader"/> or LOD mesh builds in <see cref="TileStreamManager"/>.
///
/// It waits <see cref="showDelaySeconds"/> before appearing and
/// <see cref="hideDelaySeconds"/> before leaving, so one quick tile does not
/// flash it. Without a scene-authored <see cref="spinner"/> it builds its own
/// overlay in the top-left corner of the safe area.
/// </summary>
[DisallowMultipleComponent]
public sealed class TileStreamingIndicator : MonoBehaviour
{
    public Image spinner;
    [Min(0f)] public float showDelaySeconds = 0.4f;
    [Min(0f)] public float hideDelaySeconds = 0.3f;
    public float spinDegreesPerSecond = 300f;
    [Tooltip("Spinner size in reference pixels (1280×720).")]
    public float sizePixels = 34f;

    TileStreamManager lod;
    GameObject ownedCanvas;
    RectTransform safeArea;
    Rect appliedSafeArea;
    Texture2D ringTexture;
    Sprite ringSprite;
    float busyTime, idleTime;
    bool shown;

    /// <summary>Whether map streaming work is in flight.</summary>
    public static bool IsStreaming(int tileDownloadsInFlight, int lodBuildsInFlight)
        => tileDownloadsInFlight > 0 || lodBuildsInFlight > 0;

    /// <summary>Visibility after hysteresis: show once busy for showDelay, hide once idle for hideDelay.</summary>
    public static bool NextVisible(bool shown, float busyFor, float idleFor, float showDelay, float hideDelay)
        => shown ? idleFor < hideDelay : busyFor >= showDelay;

    void Start()
    {
        lod = GetComponent<TileStreamManager>();
        if (spinner == null) spinner = BuildOverlay();
        spinner.enabled = false;
    }

    void Update()
    {
        if (spinner == null) return;
        MapTileLoader loader = MapTileLoader.Instance;
        bool busy = IsStreaming(loader != null ? loader.RequestedTileCount : 0, lod != null ? lod.PendingTileCount : 0);

        float dt = Time.unscaledDeltaTime;
        if (busy) { busyTime += dt; idleTime = 0f; }
        else { idleTime += dt; busyTime = 0f; }

        shown = NextVisible(shown, busyTime, idleTime, showDelaySeconds, hideDelaySeconds);
        if (spinner.enabled != shown) spinner.enabled = shown;
        if (shown) spinner.rectTransform.Rotate(0f, 0f, -spinDegreesPerSecond * dt);
        if (safeArea != null && Screen.safeArea != appliedSafeArea) FitSafeArea();
    }

    Image BuildOverlay()
    {
        ownedCanvas = new GameObject("Map streaming indicator", typeof(Canvas), typeof(CanvasScaler));
        ownedCanvas.transform.SetParent(transform, false);
        var canvas = ownedCanvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400;
        var scaler = ownedCanvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.matchWidthOrHeight = 0.5f;

        safeArea = new GameObject("Safe area", typeof(RectTransform)).GetComponent<RectTransform>();
        safeArea.SetParent(ownedCanvas.transform, false);
        FitSafeArea();

        var image = new GameObject("Spinner", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.rectTransform.SetParent(safeArea, false);
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0f, 1f);
        image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        image.rectTransform.sizeDelta = new Vector2(sizePixels, sizePixels);
        image.rectTransform.anchoredPosition = new Vector2(24f + sizePixels * 0.5f, -(24f + sizePixels * 0.5f));
        image.raycastTarget = false;
        ringTexture = BuildRingTexture(64);
        ringSprite = Sprite.Create(ringTexture, new Rect(0, 0, ringTexture.width, ringTexture.height), new Vector2(0.5f, 0.5f));
        image.sprite = ringSprite;
        image.color = UITheme.Accent;
        return image;
    }

    void FitSafeArea()
    {
        appliedSafeArea = Screen.safeArea;
        if (Screen.width <= 0 || Screen.height <= 0) return;
        safeArea.anchorMin = new Vector2(appliedSafeArea.xMin / Screen.width, appliedSafeArea.yMin / Screen.height);
        safeArea.anchorMax = new Vector2(appliedSafeArea.xMax / Screen.width, appliedSafeArea.yMax / Screen.height);
        safeArea.offsetMin = safeArea.offsetMax = Vector2.zero;
    }

    /// <summary>A three-quarter ring with a fading tail, so rotation reads as progress.</summary>
    static Texture2D BuildRingTexture(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        float centre = (size - 1) * 0.5f, outer = size * 0.5f - 1f, inner = outer * 0.68f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x - centre, dy = y - centre;
            float radius = Mathf.Sqrt(dx * dx + dy * dy);
            float edge = Mathf.Clamp01(Mathf.Min(outer - radius, radius - inner) + 0.5f); // anti-aliased band
            float angle = (Mathf.Atan2(dy, dx) * Mathf.Rad2Deg + 360f) % 360f;
            float tail = Mathf.Clamp01(angle / 270f); // 0..270° fades in, last quarter open
            float alpha = angle > 270f ? 0f : edge * Mathf.Lerp(0.15f, 1f, tail);
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    void OnDestroy()
    {
        if (ownedCanvas != null) Destroy(ownedCanvas);
        if (ringSprite != null) Destroy(ringSprite);
        if (ringTexture != null) Destroy(ringTexture);
    }
}
