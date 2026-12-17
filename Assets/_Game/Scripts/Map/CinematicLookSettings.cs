using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

/// <summary>
/// The cinematic look's tuning, at Resources/CinematicLook.asset. Select the asset
/// to adjust the grade while the game runs: every change is picked up live. It also
/// carries the post-processing shaders, which is what puts them into a build.
/// Created and kept up to date by Tools > RealBus > Setup > Build Cinematic Look.
/// </summary>
[CreateAssetMenu(menuName = "RealBus/Cinematic Look", fileName = "CinematicLook")]
public class CinematicLookSettings : ScriptableObject
{
    [Tooltip("The post-processing shaders and textures. Filled in by the builder.")]
    public PostProcessResources resources;

    [Header("Grade (added to the time-of-day and weather grade)")]
    [Range(-40f, 40f)] public float warmth = 0f;
    [Range(-40f, 40f)] public float saturation = 0f;
    [Range(-40f, 40f)] public float contrast = 0f;
    [Range(-1.5f, 1.5f)] public float exposure = 0f;

    [Header("Effects")]
    [Range(0f, 3f)] public float bloom = 1f;
    [Range(0f, 2f)] public float vignette = 1f;
    [Tooltip("Contact shadows where walls meet the street and under cars. Desktop tiers only.")]
    [Range(0f, 2f)] public float ambientOcclusion = .55f;
    [Tooltip("Film grain strength on the Ultra tier.")]
    [Range(0f, 1f)] public float grain = .18f;
    [Tooltip("Seconds the grade takes to follow a change of light or weather.")]
    [UnityEngine.Min(0.05f)] public float transitionSeconds = 1.5f;

    public CinematicLook.Style Style => new CinematicLook.Style
    {
        warmth = warmth, saturation = saturation, contrast = contrast,
        exposure = exposure, bloom = bloom, vignette = vignette
    };
}
