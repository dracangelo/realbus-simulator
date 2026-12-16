using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Photographed skies the weather can show by day, read from
/// <c>Resources/SkyHdri</c>.
///
/// The procedural sky and its noise clouds work at any hour, but a grey sky with
/// white noise on it is a poor overcast and a poorer storm. These panoramas are
/// real skies; <see cref="SkyEnvironmentController"/> draws the one the weather
/// calls for on a dome between the stars and the drifting cloud layer, and fades it
/// out at night and in clear weather, when the procedural sky is the better answer.
///
/// <c>SkyHdriCatalog.json</c> lists each panorama with the weather it fits, an
/// exposure that brings its upper-hemisphere median to a common brightness, and the
/// column its sun (or its brightest patch) sits in, so the dome can be turned until
/// that sun is where the game's sun is. A panorama with its sun on the wrong side
/// of the sky would light the clouds from one direction and the city from another.
/// To add a sky, drop the .hdr in that folder and add an entry.
///
/// The rules are pure so they can be tested without a frame.
/// </summary>
public static class SkyHdriLibrary
{
    public const string ResourceFolder = "SkyHdri";
    public const string CatalogResource = ResourceFolder + "/SkyHdriCatalog";

    /// <summary>The weather a panorama is shot in.</summary>
    public enum Kind { Clouds, Overcast, Storm, Twilight }

    /// <summary>Below this elevation the dome is transparent: a panorama's own ground and horizon must not show.</summary>
    public const float HorizonFadeStartDegrees = 1f;
    /// <summary>Above this elevation the dome is fully drawn.</summary>
    public const float HorizonFadeEndDegrees = 12f;
    /// <summary>A partly cloudy sky with the sun under this elevation is a dawn or dusk sky.</summary>
    public const float TwilightSunElevation = 12f;
    /// <summary>Coverage from which a sky reads as overcast rather than broken cloud.</summary>
    public const float OvercastCoverage = 0.6f;
    /// <summary>Weather darkness from which a sky reads as rain cloud.</summary>
    public const float StormDarkness = 0.35f;

    [Serializable]
    public class Entry
    {
        public string texture;
        public string kind;
        public float exposure = 1f;
        public float sunU;
        public string note;
    }

    [Serializable]
    class CatalogFile
    {
        public Entry[] entries;
    }

    /// <summary>A catalog entry with its texture loaded.</summary>
    public sealed class Sky
    {
        public Kind kind;
        public Texture2D texture;
        public float exposure;
        public float sunU;
        public string name;
    }

    // ── Loading ──────────────────────────────────────────────────────

    /// <summary>Entries from catalog JSON; an empty list for missing or malformed text.</summary>
    public static List<Entry> Parse(string json)
    {
        var result = new List<Entry>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        CatalogFile file;
        try { file = JsonUtility.FromJson<CatalogFile>(json); }
        catch (ArgumentException) { return result; }
        if (file?.entries == null) return result;
        foreach (var entry in file.entries)
            if (entry != null && !string.IsNullOrWhiteSpace(entry.texture)) result.Add(entry);
        return result;
    }

    public static bool TryParseKind(string value, out Kind kind)
        => Enum.TryParse(value?.Trim(), true, out kind) && Enum.IsDefined(typeof(Kind), kind);

    /// <summary>
    /// Every catalogued sky whose texture is present. A missing texture or an unknown
    /// kind is reported and skipped, never drawn as a black or magenta dome.
    /// </summary>
    public static List<Sky> Load()
    {
        var skies = new List<Sky>();
        var catalog = Resources.Load<TextAsset>(CatalogResource);
        if (catalog == null) return skies;

        foreach (var entry in Parse(catalog.text))
        {
            if (!TryParseKind(entry.kind, out Kind kind))
            {
                Debug.LogWarning($"[SkyHdri] '{entry.texture}' has unknown kind '{entry.kind}'; expected one of {string.Join(", ", Enum.GetNames(typeof(Kind)))}.");
                continue;
            }
            var texture = Resources.Load<Texture2D>($"{ResourceFolder}/{entry.texture}");
            if (texture == null)
            {
                Debug.LogWarning($"[SkyHdri] '{entry.texture}' is listed in the catalog but no texture of that name is in Resources/{ResourceFolder}.");
                continue;
            }
            skies.Add(new Sky
            {
                kind = kind,
                texture = texture,
                exposure = Mathf.Max(0f, entry.exposure),
                sunU = Mathf.Repeat(entry.sunU, 1f),
                name = entry.texture
            });
        }
        return skies;
    }

    // ── Rules ────────────────────────────────────────────────────────

    /// <summary>
    /// How strongly the panorama is drawn. None in clear weather, where the
    /// procedural sky already is the right answer; most of the sky under full cloud;
    /// and nothing at night, because every panorama here was shot in daylight.
    /// </summary>
    public static float WeightFor(float cloudCoverage, float sunElevationDegrees, float maxOpacity)
    {
        float cloud = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.6f, cloudCoverage));
        float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-6f, 6f, sunElevationDegrees));
        return Mathf.Clamp01(maxOpacity) * cloud * day;
    }

    /// <summary>The kind of sky the weather and the hour call for.</summary>
    public static Kind KindFor(float cloudCoverage, float cloudDarkness, float sunElevationDegrees)
    {
        if (cloudDarkness >= StormDarkness) return Kind.Storm;
        if (cloudCoverage >= OvercastCoverage) return Kind.Overcast;
        if (sunElevationDegrees < TwilightSunElevation) return Kind.Twilight;
        return Kind.Clouds;
    }

    static readonly Kind[][] Preference =
    {
        new[] { Kind.Clouds, Kind.Twilight, Kind.Overcast, Kind.Storm },   // Clouds
        new[] { Kind.Overcast, Kind.Storm, Kind.Clouds, Kind.Twilight },   // Overcast
        new[] { Kind.Storm, Kind.Overcast, Kind.Clouds, Kind.Twilight },   // Storm
        new[] { Kind.Twilight, Kind.Clouds, Kind.Overcast, Kind.Storm },   // Twilight
    };

    /// <summary>
    /// Index of the sky to show for <paramref name="wanted"/>: the first of that kind,
    /// else the nearest kind that is installed, else -1 for an empty library.
    /// </summary>
    public static int Pick(IList<Kind> available, Kind wanted)
    {
        if (available == null) return -1;
        foreach (Kind kind in Preference[(int)wanted])
            for (int i = 0; i < available.Count; i++)
                if (available[i] == kind) return i;
        return -1;
    }

    /// <summary>
    /// Compass bearing (degrees clockwise from +Z toward +X, the convention
    /// <see cref="TimeOfDaySystem.GetSunDirection"/> uses) at which an unrotated
    /// dome shows texture column <paramref name="u"/>.
    /// </summary>
    public static float BearingOfU(float u) => Mathf.Repeat(360f * u + 90f, 360f);

    /// <summary>Yaw that turns the dome so the panorama's sun column faces the game's sun.</summary>
    public static float YawToSun(float sunU, Vector3 toSun)
    {
        if (toSun.x * toSun.x + toSun.z * toSun.z < 1e-6f) return 0f;
        float sunBearing = Mathf.Atan2(toSun.x, toSun.z) * Mathf.Rad2Deg;
        return Mathf.Repeat(sunBearing - BearingOfU(sunU), 360f);
    }

    /// <summary>Equirectangular row for an elevation: 0 at the nadir, 0.5 on the horizon, 1 at the zenith.</summary>
    public static float EquirectV(float elevationDegrees) => Mathf.Clamp01(0.5f + elevationDegrees / 180f);

    /// <summary>Dome opacity by elevation, hiding the panorama's own ground, trees and horizon.</summary>
    public static float HorizonFade(float elevationDegrees)
        => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(HorizonFadeStartDegrees, HorizonFadeEndDegrees, elevationDegrees));

    /// <summary>
    /// Linear colour the panorama is multiplied by: its exposure, dimmed as the sun
    /// sinks and as the weather darkens, and warmed a little by the sky tint so a
    /// dusk overcast is not lit like noon.
    /// </summary>
    public static Color TintFor(float exposure, float skyLightLevel, float cloudDarkness, float stormDarkening, Color skyTint)
    {
        float light = Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(skyLightLevel));
        float weather = 1f - Mathf.Clamp01(cloudDarkness) * Mathf.Clamp01(stormDarkening) * 0.5f;
        Color tint = Color.Lerp(Color.white, skyTint, 0.25f) * (Mathf.Max(0f, exposure) * light * weather);
        tint.a = 1f;
        return tint;
    }
}
