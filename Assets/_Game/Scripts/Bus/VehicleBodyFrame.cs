using UnityEngine;

/// <summary>
/// Where the body of an imported bus model actually is, in the bus's own space.
/// The models come from many sources with different pivots and sizes, so parts
/// fitted at run time (headlamps, wipers) are placed from the rendered body, not
/// from fixed offsets.
/// </summary>
public static class VehicleBodyFrame
{
    /// <summary>Names of parts this game adds to a bus. They are not the body.</summary>
    static readonly string[] GeneratedPartPrefixes = { "BrakeTailLamp_", "ReverseLamp_", "Headlamp", "Wiper", "IndicatorLamp_", "Dash_",
                                                              "MirrorHead_", "MirrorArm_", "MirrorStem_", "MirrorGlass_" };

    /// <summary>Bounds of the model's renderers in <paramref name="root"/>'s local space.</summary>
    public static Bounds LocalVisualBounds(Transform root)
    {
        Bounds fallback = new Bounds(new Vector3(0f, 1.5f, 0f), new Vector3(2.5f, 3f, 10f));
        if (root == null) return fallback;
        var renderers = ModelRenderers(root);
        bool any = false;
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        foreach (Renderer renderer in renderers)
        {
            if (!IsBodyRenderer(renderer)) continue;
            Encapsulate(root, renderer, ref min, ref max);
            any = true;
        }
        return any ? new Bounds((min + max) * 0.5f, max - min) : fallback;
    }

    /// <summary>
    /// The front face of the body: the foremost point of the renderers that span
    /// at least half the body width. Mirrors on forward arms and other narrow
    /// parts are left out, so the face is the windscreen and bumper, not the tip
    /// of a mirror half a metre ahead of the glass.
    /// </summary>
    public static float FrontFaceZ(Transform root, Bounds body)
    {
        if (root == null) return body.max.z;
        float best = float.NegativeInfinity;
        foreach (Renderer renderer in ModelRenderers(root))
        {
            if (!IsBodyRenderer(renderer)) continue;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            Encapsulate(root, renderer, ref min, ref max);
            if (max.x - min.x < body.size.x * 0.5f) continue;
            best = Mathf.Max(best, max.z);
        }
        return float.IsNegativeInfinity(best) ? body.max.z : Mathf.Min(best, body.max.z);
    }

    /// <summary>
    /// Renderers of the model's own parts whose object name (or a parent's, up to
    /// the bus) contains one of <paramref name="keywords"/>, case-insensitive.
    /// Several imported buses ship static wipers named "wiper", "wipper", "WIPER".
    /// </summary>
    public static System.Collections.Generic.List<Renderer> FindNamedParts(Transform root, params string[] keywords)
    {
        var found = new System.Collections.Generic.List<Renderer>();
        if (root == null || keywords == null) return found;
        foreach (Renderer renderer in ModelRenderers(root))
        {
            if (!IsBodyRenderer(renderer)) continue;
            for (Transform t = renderer.transform; t != null && t != root; t = t.parent)
            {
                if (NameHas(t.name, keywords)) { found.Add(renderer); break; }
            }
        }
        return found;
    }

    static readonly string[] HeadlampWords = { "headlight", "headlamp", "head lamp", "head light", "lampu depan", "lampu_depan", "front lamp", "front light" };
    static readonly string[] AnyLampWords = { "lampu", "lamp", "light" };
    static readonly string[] NotHeadlampWords = { "belakang", "blakang", "rear", "tail", "brake", "rem", "sein", "indicator", "turn", "signal",
                                                  "dalem", "dalam", "interior", "cabin", "ac", "atret", "reverse", "mundur", "plat", "kabin" };

    /// <summary>
    /// The model's own headlamp material slots: named as a headlamp anywhere, or
    /// named as a lamp and sitting low in the front of the body. Each entry is a
    /// renderer and the index of the material slot to light.
    /// </summary>
    public static System.Collections.Generic.List<(Renderer renderer, int slot)> FindHeadlampSlots(Transform root, Bounds body)
    {
        var slots = new System.Collections.Generic.List<(Renderer, int)>();
        if (root == null) return slots;
        float frontZone = body.center.z + body.size.z * 0.3f;
        float topOfZone = body.min.y + body.size.y * 0.6f;
        foreach (Renderer renderer in ModelRenderers(root))
        {
            if (!IsBodyRenderer(renderer)) continue;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            Encapsulate(root, renderer, ref min, ref max);
            bool inFrontZone = min.z >= frontZone && max.y <= topOfZone + 0.2f;
            string objectName = renderer.gameObject.name;
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                string materialName = materials[i] != null ? materials[i].name : string.Empty;
                if (IsHeadlampName(objectName, materialName, inFrontZone)) slots.Add((renderer, i));
            }
        }
        return slots;
    }

    /// <summary>Pure naming rule behind <see cref="FindHeadlampSlots"/>.</summary>
    public static bool IsHeadlampName(string objectName, string materialName, bool inFrontZone)
    {
        foreach (string name in new[] { materialName, objectName })
        {
            if (string.IsNullOrEmpty(name) || NameHas(name, NotHeadlampWords)) continue;
            if (NameHas(name, HeadlampWords)) return true;
            if (inFrontZone && NameHas(name, AnyLampWords)) return true;
        }
        return false;
    }

    static bool NameHas(string name, string[] words)
    {
        if (string.IsNullOrEmpty(name)) return false;
        string lower = name.ToLowerInvariant();
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            // Short words ("ac", "rem") only count as whole words, or "back" and
            // "premium" would read as an air conditioner and a brake.
            if (w.Length <= 3 ? HasWholeWord(lower, w) : lower.Contains(w)) return true;
        }
        return false;
    }

    static bool HasWholeWord(string text, string word)
    {
        int index = 0;
        while ((index = text.IndexOf(word, index, System.StringComparison.Ordinal)) >= 0)
        {
            bool startOk = index == 0 || !char.IsLetter(text[index - 1]);
            int end = index + word.Length;
            bool endOk = end >= text.Length || !char.IsLetter(text[end]);
            if (startOk && endOk) return true;
            index = end;
        }
        return false;
    }

    static Renderer[] ModelRenderers(Transform root)
    {
        var controller = root.GetComponent<BusController>();
        Transform visual = controller != null && controller.modelRoot != null ? controller.modelRoot : root;
        return visual.GetComponentsInChildren<Renderer>(true);
    }

    static bool IsBodyRenderer(Renderer renderer)
    {
        if (renderer == null || renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer)
            return false;
        string name = renderer.gameObject.name;
        for (int i = 0; i < GeneratedPartPrefixes.Length; i++)
            if (name.StartsWith(GeneratedPartPrefixes[i], System.StringComparison.Ordinal)) return false;
        return true;
    }

    static void Encapsulate(Transform root, Renderer renderer, ref Vector3 min, ref Vector3 max)
    {
        Bounds b = renderer.localBounds;
        for (int x = -1; x <= 1; x += 2)
        for (int y = -1; y <= 1; y += 2)
        for (int z = -1; z <= 1; z += 2)
        {
            Vector3 corner = root.InverseTransformPoint(renderer.transform.TransformPoint(
                b.center + Vector3.Scale(b.extents, new Vector3(x, y, z))));
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }
    }
}
