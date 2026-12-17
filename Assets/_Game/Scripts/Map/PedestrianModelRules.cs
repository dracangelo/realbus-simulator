using UnityEngine;

/// <summary>
/// Which downloaded people can stand at a bus stop as they are. Pure, so the
/// importer and its tests agree.
/// </summary>
public static class PedestrianModelRules
{
    /// <summary>Most triangles a standing figure may have: a stop shows a few at once on a phone.</summary>
    public const int MaxTriangles = 80000;
    public const float MinHeight = 1.05f;
    public const float MaxHeight = 2.2f;
    /// <summary>A standing person is well over one and a half times as tall as they are wide; a T-pose is not.</summary>
    public const float MinUprightRatio = 1.6f;

    /// <summary>Why a model cannot be used, or null when it can.</summary>
    public static string Rejection(Vector3 size, int triangles)
    {
        float height = size.y;
        float across = Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.z));
        if (triangles > MaxTriangles) return $"too heavy for a street crowd (budget {MaxTriangles:N0} triangles; decimate it or use a lower-poly version)";
        if (height < MinHeight || height > MaxHeight) return $"not a person-sized model at its import scale (needs {MinHeight}-{MaxHeight} m tall)";
        if (height < across * MinUprightRatio) return "not standing: arms out in a T-pose or lying down (a posed or animated version is needed)";
        return null;
    }
}
