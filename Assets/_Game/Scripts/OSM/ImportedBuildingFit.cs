using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Picks the imported building model that best fits a footprint, so every mapped
/// footprint (and every infill lot) is an imported building and never a generated
/// box.
///
/// A model keeps its proportions within limits a viewer will not notice: it is
/// scaled uniformly between 0.6x and 1.6x (beyond that doors and windows stop
/// reading as human-sized), then stretched at most 20% along the street or into
/// the lot to fill it, and at most 15% in height toward the mapped height. The
/// fit cost weighs, in order: a height far from the mapped one, a model spilling
/// over the footprint, a scale far from authored, and a lot left mostly empty.
/// Among the models within a small margin of the best, the footprint's id picks
/// one, so a street of similar footprints is not one model repeated.
/// </summary>
public static class ImportedBuildingFit
{
    public const float MinScale = .6f;
    public const float MaxScale = 1.6f;
    public const float MaxStretch = 1.2f;
    public const float MaxHeightStretch = 1.15f;
    /// <summary>Footprints smaller than this (sheds, kiosks, garden huts) have no model small enough and are left empty.</summary>
    public const float MinFootprintArea = 10f;
    const float VarietyMargin = .12f;

    public struct Fit
    {
        public int index;
        public Vector3 scale;
        public float cost;
    }

    /// <summary>How well a model of <paramref name="bounds"/> fits, lower is better, with the scale to place it at.</summary>
    public static float Cost(Bounds bounds, float width, float depth, float targetHeight, out Vector3 scale)
    {
        scale = Vector3.one;
        Vector3 size = bounds.size;
        if (size.x <= .01f || size.y <= .01f || size.z <= .01f || width <= .5f || depth <= .5f) return float.PositiveInfinity;
        targetHeight = Mathf.Max(3f, targetHeight);

        float fitWidth = width / size.x, fitDepth = depth / size.z;
        float s = Mathf.Clamp(Mathf.Min(fitWidth, fitDepth), MinScale, MaxScale);
        float fx = Mathf.Clamp(fitWidth / s, 1f / MaxStretch, MaxStretch);
        float fz = Mathf.Clamp(fitDepth / s, 1f / MaxStretch, MaxStretch);
        float fy = Mathf.Clamp(targetHeight / (size.y * s), 1f / MaxHeightStretch, MaxHeightStretch);
        scale = new Vector3(s * fx, s * fy, s * fz);

        float placedWidth = size.x * scale.x, placedDepth = size.z * scale.z;
        float overflow = Mathf.Max(0f, placedWidth / width - 1f) + Mathf.Max(0f, placedDepth / depth - 1f);
        float underfill = 1f - Mathf.Min(1f, placedWidth * placedDepth / (width * depth));
        float heightError = Mathf.Abs(Mathf.Log(size.y * scale.y / targetHeight));
        float scaleError = Mathf.Abs(Mathf.Log(s));
        return heightError + overflow * 3f + scaleError * .4f + underfill * .7f;
    }

    /// <summary>
    /// The models to try for a footprint, best first: the near-best ones in an order
    /// set by <paramref name="hash"/>, then the rest by cost. Empty when the catalog
    /// is or the footprint is too small to build on.
    /// </summary>
    public static List<Fit> Rank(BuildingCatalog.Entry[] entries, float width, float depth, float targetHeight, uint hash)
    {
        var fits = new List<Fit>();
        if (entries == null || width * depth < MinFootprintArea) return fits;
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry == null || entry.prefab == null) continue;
            float cost = Cost(entry.bounds, width, depth, targetHeight, out Vector3 scale);
            if (float.IsInfinity(cost) || float.IsNaN(cost)) continue;
            fits.Add(new Fit { index = i, scale = scale, cost = cost });
        }
        if (fits.Count == 0) return fits;
        fits.Sort((a, b) => a.cost.CompareTo(b.cost));

        int near = 1;
        while (near < fits.Count && fits[near].cost <= fits[0].cost + VarietyMargin) near++;
        if (near > 1)
        {
            int first = (int)(hash % (uint)near);
            var rotated = new List<Fit>(fits.Count);
            for (int i = 0; i < near; i++) rotated.Add(fits[(first + i) % near]);
            for (int i = near; i < fits.Count; i++) rotated.Add(fits[i]);
            fits = rotated;
        }
        return fits;
    }
}
