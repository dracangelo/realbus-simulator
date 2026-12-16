using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

public class PassengerPhase5Tests
{
    const string HudFontPath = "Assets/_Game/Scripts/Fonts/SpaceGrotesk-Medium SDF.asset";

    [Test]
    public void StandingSwayOpposesBusAcceleration()
    {
        // + is a forward lean.
        Assert.Greater(PassengerManager.StandingSwayAcceleration(-4f, 0f), 0f, "braking throws standing passengers forward");
        Assert.Less(PassengerManager.StandingSwayAcceleration(2f, 0f), 0f, "pulling away leans them back");
        Assert.Less(PassengerManager.StandingSwayAcceleration(0f, 0.5f), 0f, "uphill leans them back");
        Assert.Greater(PassengerManager.StandingSwayAcceleration(0f, -0.5f), 0f, "downhill leans them forward");
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void MoodIconRendersInHudFontWithoutMissingGlyphs(int band)
    {
        Assert.IsTrue(RendersInHudFont(PassengerFeedbackSystem.MoodIconForBand(band), out string detail),
            $"band {band} face: {detail}");
    }

    [Test]
    public void MissingGlyphProbeDetectsUnsupportedCharacters()
    {
        // The old "unhappy" icon (U+25B3) is in no game font or sprite asset; it
        // must be reported, or the test above would pass vacuously.
        Assert.IsFalse(RendersInHudFont("\u25B3", out string detail), detail);
    }

    static bool RendersInHudFont(string value, out string detail)
    {
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(HudFontPath);
        Assert.IsNotNull(font, "HUD font asset not found");

        var go = new GameObject("MoodIconProbe");
        try
        {
            var text = go.AddComponent<TextMeshPro>();
            text.font = font;
            text.richText = true;
            text.text = value;
            text.ForceMeshUpdate(true, true);

            Assert.Greater(text.textInfo.characterCount, 0);
            var info = text.textInfo.characterInfo[0];
            uint unicode = info.textElement != null ? info.textElement.unicode : 0;
            detail = $"rendered as {info.elementType} U+{unicode:X4}";
            if (info.elementType == TMP_TextElementType.Sprite) return true;
            return info.textElement != null && unicode != 0 && unicode != 0x25A1 && unicode == char.ConvertToUtf32(value, 0);
        }
        finally { Object.DestroyImmediate(go); }
    }
}
