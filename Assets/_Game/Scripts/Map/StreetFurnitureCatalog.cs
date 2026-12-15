using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Normalised street furniture built from the imported packs by
/// <c>StreetFurnitureImporter</c> (Tools &gt; RealBus &gt; Setup &gt; Build Street Furniture):
/// lamp posts, regulatory and warning signs, cones and barriers, plus the
/// guardrail material.
///
/// Every prefab stands on its own origin at ground level. Lamps hold their arm
/// along local +X (toward the road) and list their lamp heads; signs face local
/// -Z, so a sign rotated with <c>LookRotation(travelDirection)</c> faces the
/// traffic that approaches it.
/// </summary>
public class StreetFurnitureCatalog : ScriptableObject
{
    // Serialized as integers: append new items, never insert.
    public enum Item
    {
        LampSingleArm, LampDoubleArm, LampHighwaySingle, LampHighwayDouble, LampCityDouble,
        SignStop, SignGiveWay, SignRoundabout, SignSpeed30, SignSpeed40, SignSpeed50,
        SignNoOvertaking, SignBendRight, SignTrafficSignalsAhead, SignHump, SignRoadWorks,
        SignKeepLeft, SignTwoWay, SignMerge, SignSlippery, SignNoParking, SignParking,
        SignNoLeftTurn, SignNoRightTurn, SignTurnLeft, SignTurnRight, SignAnimals, SignUnevenRoad,
        Cone, JerseyBarrier, Bollard
    }

    [Serializable]
    public class Entry
    {
        public Item item;
        public GameObject prefab;
        [Tooltip("Lamp heads in prefab space (lamps only).")]
        public Vector3[] lampHeads = Array.Empty<Vector3>();
        public float height;
        public int triangles;
    }

    public Entry[] entries = Array.Empty<Entry>();

    [Header("Guardrail")]
    public Material guardrailMaterial;

    [Header("Lamp glass")]
    [Tooltip("Shared emissive material on every lamp head; its emission is driven by the clock.")]
    public Material lampGlassMaterial;

    [Tooltip("Additive ground glow under every lamp at night (RealBus/LightPool).")]
    public Material lightPoolMaterial;

    public Entry Find(Item item)
    {
        if (entries == null) return null;
        for (int i = 0; i < entries.Length; i++)
            if (entries[i] != null && entries[i].item == item && entries[i].prefab != null) return entries[i];
        return null;
    }

    public static bool IsLamp(Item item) => item <= Item.LampCityDouble;
    public static bool IsSign(Item item) => item >= Item.SignStop && item <= Item.SignUnevenRoad;

    /// <summary>
    /// Finds the pole foot (centroid of the lowest vertices), the arm direction
    /// (toward the vertex that reaches furthest from the pole near the top) and
    /// the lamp heads (the far ends of the arm or arms, at their underside).
    /// </summary>
    public static bool MeasureLamp(List<Vector3> vertices, bool twoHeads, out Vector3 foot, out Vector3 arm,
        out List<Vector3> heads, out float height)
    {
        foot = Vector3.zero; arm = Vector3.right; heads = new List<Vector3>(); height = 0f;
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (var v in vertices) { minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y); }
        height = maxY - minY;
        if (height < .5f) return false;

        Vector3 sum = Vector3.zero; int count = 0;
        foreach (var v in vertices)
            if (v.y < minY + height * .06f) { sum += v; count++; }
        if (count == 0) return false;
        foot = sum / count; foot.y = minY;

        float bandFloor = minY + height * .7f;
        Vector3 reach = Vector3.zero; float reachSqr = 0f;
        foreach (var v in vertices)
        {
            if (v.y < bandFloor) continue;
            Vector3 d = new Vector3(v.x - foot.x, 0f, v.z - foot.z);
            if (d.sqrMagnitude > reachSqr) { reachSqr = d.sqrMagnitude; reach = d; }
        }
        if (reachSqr < .04f) { heads.Add(new Vector3(foot.x, maxY - .3f, foot.z)); return true; }
        arm = reach.normalized;
        float maxP = Mathf.Sqrt(reachSqr), minP = 0f;
        foreach (var v in vertices)
            if (v.y >= bandFloor) minP = Mathf.Min(minP, Vector3.Dot(new Vector3(v.x - foot.x, 0f, v.z - foot.z), arm));

        heads.Add(HeadCluster(vertices, foot, arm, bandFloor, p => p > maxP * .75f));
        if (twoHeads && minP < -maxP * .3f)
            heads.Add(HeadCluster(vertices, foot, arm, bandFloor, p => p < minP * .75f));
        return true;
    }

    static Vector3 HeadCluster(List<Vector3> vertices, Vector3 foot, Vector3 arm, float bandFloor, Func<float, bool> inCluster)
    {
        Vector3 sum = Vector3.zero; int count = 0; float low = float.MaxValue;
        foreach (var v in vertices)
        {
            if (v.y < bandFloor) continue;
            float p = Vector3.Dot(new Vector3(v.x - foot.x, 0f, v.z - foot.z), arm);
            if (!inCluster(p)) continue;
            sum += v; count++; low = Mathf.Min(low, v.y);
        }
        Vector3 head = sum / Mathf.Max(1, count);
        head.y = low;
        return head;
    }
}
