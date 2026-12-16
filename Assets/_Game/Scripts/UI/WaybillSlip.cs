using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>The ticket machine's printout: feeds out of the left edge, stays a moment, fades.</summary>
public class WaybillSlip : MonoBehaviour
{
    const float HoldSeconds = 5f;
    static WaybillSlip active;

    RectTransform paper;
    CanvasGroup group;
    float fullHeight;

    public static void Show(string text)
    {
        if (active != null) Destroy(active.gameObject);
        var canvasObject = new GameObject("WaybillSlipCanvas", typeof(Canvas), typeof(CanvasScaler));
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        active = canvasObject.AddComponent<WaybillSlip>();
        active.Build(text);
    }

    void Build(string text)
    {
        int lines = text.Split('\n').Length;
        fullHeight = 34f + lines * 24f;
        var paperImage = ShiftUi.Box("Paper", transform, new Color(0.95f, 0.94f, 0.9f, 0.97f));
        paper = paperImage.rectTransform;
        // Left edge, between the minimap buttons and the steering wheel.
        paper.anchorMin = paper.anchorMax = new Vector2(0f, 0.5f);
        paper.pivot = new Vector2(0f, 1f);
        paper.anchoredPosition = new Vector2(24f, 140f);
        paper.sizeDelta = new Vector2(320f, 0f);
        paperImage.gameObject.AddComponent<RectMask2D>();
        group = paperImage.gameObject.AddComponent<CanvasGroup>();

        var body = ShiftUi.Text("Text", paper, text, 17f, UITheme.FontWeight.Medium, new Color(0.13f, 0.13f, 0.15f), TextAlignmentOptions.TopLeft);
        var rect = body.rectTransform;
        rect.anchorMin = new Vector2(0f, 1f); rect.anchorMax = new Vector2(1f, 1f); rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(-32f, fullHeight - 20f);
        rect.anchoredPosition = new Vector2(0f, -16f);
        body.lineSpacing = 6f;
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        // Paper feeding out of the printer.
        for (float t = 0f; t < TicketMachine.PrintSeconds; t += Time.unscaledDeltaTime)
        {
            paper.sizeDelta = new Vector2(320f, fullHeight * (t / TicketMachine.PrintSeconds));
            yield return null;
        }
        paper.sizeDelta = new Vector2(320f, fullHeight);
        yield return new WaitForSecondsRealtime(HoldSeconds);
        for (float t = 0f; t < 0.4f; t += Time.unscaledDeltaTime) { group.alpha = 1f - t / 0.4f; yield return null; }
        Destroy(gameObject);
    }

    void OnDestroy() { if (active == this) active = null; }
}
