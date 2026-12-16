using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The duty card and walk-round check, shown once as the driver signs on for a
/// shift: each item is ticked off in turn, defects are marked as written up for
/// the workshop, and a low tank shows as filled at the depot pump. It does not
/// hold the bus; tap it, or wait, and it goes.
/// </summary>
public class ShiftInspectionCard : MonoBehaviour
{
    public const float VisibleSeconds = 8f;
    const float RowInterval = 0.32f;

    public enum Severity { Ok, Fixed, Defect }

    public struct Row
    {
        public string label;
        public string value;
        public Severity severity;
    }

    static ShiftInspectionCard active;

    CanvasGroup group;
    TextMeshProUGUI[] rowValues;
    Row[] rows;
    bool closing;

    /// <summary>The card's rows for an inspection: what was checked and what came of it.</summary>
    public static Row[] RowsFor(ShiftInspectionChecklist check)
    {
        check ??= new ShiftInspectionChecklist();
        return new[]
        {
            new Row { label = "TYRES", value = check.tyreConditionPassed ? $"{check.lowestTyreConditionPercent:0}%  OK" : $"{check.lowestTyreConditionPercent:0}%  WRITTEN UP", severity = check.tyreConditionPassed ? Severity.Ok : Severity.Defect },
            new Row { label = "BRAKES", value = check.brakeConditionPassed ? $"{check.brakeConditionPercent:0}%  OK" : $"{check.brakeConditionPercent:0}%  WRITTEN UP", severity = check.brakeConditionPassed ? Severity.Ok : Severity.Defect },
            new Row { label = "FUEL", value = check.fuelToppedUp ? $"{check.fuelPercent:0}%  FILLED AT PUMP" : check.fuelLevelPassed ? $"{check.fuelPercent:0}%  OK" : $"{check.fuelPercent:0}%  LOW", severity = check.fuelToppedUp ? Severity.Fixed : check.fuelLevelPassed ? Severity.Ok : Severity.Defect },
            new Row { label = "DOORS", value = check.doorFunctionPassed ? "OK" : "FAULT  WRITTEN UP", severity = check.doorFunctionPassed ? Severity.Ok : Severity.Defect },
            new Row { label = "LIGHTS", value = check.exteriorLightsPassed ? "OK" : "FAULT  WRITTEN UP", severity = check.exteriorLightsPassed ? Severity.Ok : Severity.Defect },
        };
    }

    /// <summary>"Signed on 07:45  •  break after trip 2 (15 min)  •  sign off 09:00".</summary>
    public static string DutyLine(DriverShiftSystem shift)
    {
        if (shift == null) return string.Empty;
        return $"Signed on {DriverShiftSystem.ClockLabel(shift.signOnMinutes)}  •  break after trip {shift.breakAfterTrip} ({DriverShiftSystem.BreakMinutes:0} min)  •  sign off {DriverShiftSystem.ClockLabel(shift.SignOffMinutes)}";
    }

    public static void Show(DriverShiftSystem shift)
    {
        if (shift == null) return;
        if (active != null) Destroy(active.gameObject);
        var canvasObject = new GameObject("ShiftInspectionCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        ShiftUi.EnsureEventSystem();
        active = canvasObject.AddComponent<ShiftInspectionCard>();
        active.Build(shift);
    }

    void Build(DriverShiftSystem shift)
    {
        rows = RowsFor(shift.lastInspection);

        var cardImage = ShiftUi.Box("Card", transform, UITheme.WithAlpha(UITheme.TransitPanel, 0.96f));
        cardImage.raycastTarget = true;
        var card = cardImage.rectTransform;
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(1f, 0.5f);
        card.sizeDelta = new Vector2(520f, 150f + rows.Length * 40f);
        // Right side, between the vehicle-status panel above and the touch pedals below.
        card.anchoredPosition = new Vector2(-40f, -95f);
        group = cardImage.gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        cardImage.gameObject.AddComponent<Button>().onClick.AddListener(Close);

        var stripe = ShiftUi.Box("Stripe", card, UITheme.BusAmber);
        stripe.rectTransform.anchorMin = new Vector2(0f, 1f); stripe.rectTransform.anchorMax = Vector2.one;
        stripe.rectTransform.pivot = new Vector2(0.5f, 1f); stripe.rectTransform.sizeDelta = new Vector2(0f, 4f);
        stripe.rectTransform.anchoredPosition = Vector2.zero;

        var title = ShiftUi.Text("Title", card, "WALK-ROUND CHECK", 24f, UITheme.FontWeight.Bold, UITheme.TextPrimary, TextAlignmentOptions.Left);
        TopRow(title.rectTransform, 22f, 30f);
        var duty = ShiftUi.Text("Duty", card, $"DUTY {shift.dutyNumber}  •  {shift.plannedRouteCount} TRIPS  •  {shift.assignedDepotBayId.Replace('-', ' ')}", 15f, UITheme.FontWeight.Bold, UITheme.BusAmber, TextAlignmentOptions.Left);
        TopRow(duty.rectTransform, 56f, 22f);
        duty.characterSpacing = 2f;

        rowValues = new TextMeshProUGUI[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 92f + i * 40f;
            var line = ShiftUi.Box($"Row_{i}", card, UITheme.WithAlpha(UITheme.TransitCard, 0.9f));
            TopRow(line.rectTransform, y, 34f);
            var label = ShiftUi.Text("Label", line.transform, rows[i].label, 15f, UITheme.FontWeight.Bold, UITheme.TextSecondary, TextAlignmentOptions.Left);
            ShiftUi.Inset(label.rectTransform, new Vector2(14f, 0f), new Vector2(-260f, 0f));
            label.characterSpacing = 2f;
            rowValues[i] = ShiftUi.Text("Value", line.transform, "...", 15f, UITheme.FontWeight.Bold, UITheme.TextMuted, TextAlignmentOptions.Right);
            ShiftUi.Inset(rowValues[i].rectTransform, new Vector2(160f, 0f), new Vector2(-14f, 0f));
        }

        var footer = ShiftUi.Text("Footer", card, DutyLine(shift), 13f, UITheme.FontWeight.Medium, UITheme.TextSecondary, TextAlignmentOptions.Left);
        TopRow(footer.rectTransform, 98f + rows.Length * 40f, 22f);
        var hint = ShiftUi.Text("Hint", card, shift.lastInspectionDefects.Length > 0
            ? "Defects are logged for the workshop. Service the bus in the garage."
            : "All clear. Tap to close.", 13f, UITheme.FontWeight.Medium, UITheme.TextMuted, TextAlignmentOptions.Left);
        TopRow(hint.rectTransform, 122f + rows.Length * 40f, 20f);

        StartCoroutine(Play());
    }

    static void TopRow(RectTransform rect, float top, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f); rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(22f, -top - height);
        rect.offsetMax = new Vector2(-22f, -top);
    }

    static Color SeverityColor(Severity severity) =>
        severity == Severity.Ok ? UITheme.Success : severity == Severity.Fixed ? UITheme.Tertiary : UITheme.Error;

    IEnumerator Play()
    {
        for (float t = 0f; t < 0.3f; t += Time.unscaledDeltaTime) { group.alpha = t / 0.3f; yield return null; }
        group.alpha = 1f;
        for (int i = 0; i < rows.Length; i++)
        {
            yield return new WaitForSecondsRealtime(RowInterval);
            rowValues[i].text = rows[i].value;
            rowValues[i].color = SeverityColor(rows[i].severity);
            rowValues[i].transform.localScale = Vector3.one * 1.12f;
            StartCoroutine(Settle(rowValues[i].transform));
        }
        yield return new WaitForSecondsRealtime(VisibleSeconds);
        Close();
    }

    static IEnumerator Settle(Transform target)
    {
        for (float t = 0f; t < 0.18f && target != null; t += Time.unscaledDeltaTime)
        {
            target.localScale = Vector3.one * Mathf.Lerp(1.12f, 1f, t / 0.18f);
            yield return null;
        }
        if (target != null) target.localScale = Vector3.one;
    }

    void Close()
    {
        if (closing) return;
        closing = true;
        StopAllCoroutines();
        StartCoroutine(FadeOutAndDestroy());
    }

    IEnumerator FadeOutAndDestroy()
    {
        float from = group != null ? group.alpha : 0f;
        for (float t = 0f; t < 0.3f && group != null; t += Time.unscaledDeltaTime) { group.alpha = Mathf.Lerp(from, 0f, t / 0.3f); yield return null; }
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (active == this) active = null;
    }
}
