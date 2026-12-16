using UnityEngine;

/// <summary>
/// The weather icon in the corner of the HUD's destination sign: the current
/// state, with a moon in place of the sun after dark. The label beside it
/// (state and temperature) is written by <see cref="HUDManager"/>.
/// </summary>
public class WeatherUI : MonoBehaviour
{
    public WeatherIconGraphic icon;

    void Update()
    {
        if (icon == null) return;
        WeatherSystem weather = WeatherSystem.Instance;
        bool hasWeather = weather != null;
        if (icon.enabled != hasWeather) icon.enabled = hasWeather;
        if (!hasWeather) return;

        bool night = TimeOfDaySystem.Instance != null && TimeOfDaySystem.Instance.IsNight;
        icon.SetGlyph(WeatherIconGraphic.GlyphFor(weather.currentWeather, night));
    }
}
