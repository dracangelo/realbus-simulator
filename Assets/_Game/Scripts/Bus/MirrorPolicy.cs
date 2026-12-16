using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Rules for the bus mirrors: which exist on a quality tier, how sharp they are,
/// where they hang on a body, and which way each one looks. Pure and static, so
/// the layout can be checked without a bus or a camera.
///
/// Every mirror is a camera rendering into a texture on the glass. The budget is
/// one render per mirror per frame, and only for a mirror whose glass is on
/// screen: a mirror nobody can see costs nothing.
/// </summary>
public static class MirrorPolicy
{
    public enum Kind { LeftDoor, RightDoor, Interior, NearsideBlindSpot }

    /// <summary>Quality level at and below which the mirrors are plain dark glass.</summary>
    public const int DisabledAtOrBelowQuality = 0;
    public const int LowResolution = 256;
    public const int StandardResolution = 512;
    /// <summary>The kerb mirror is for low-speed work; above this it stops rendering.</summary>
    public const float BlindSpotMaxSpeedKmh = 25f;
    /// <summary>A mirror farther than this from the camera is a few pixels and is not rendered.</summary>
    public const float MaxRenderDistance = 45f;
    public const float FarClip = 300f;

    /// <summary>True when a quality tier renders mirrors at all.</summary>
    public static bool MirrorsEnabled(int qualityLevel) => qualityLevel > DisabledAtOrBelowQuality;

    /// <summary>Longest side of a mirror's texture: 256 px on Low, 512 on Medium and above, none on the lowest tier.</summary>
    public static int ResolutionFor(int qualityLevel)
    {
        if (!MirrorsEnabled(qualityLevel)) return 0;
        return qualityLevel <= 1 ? LowResolution : StandardResolution;
    }

    /// <summary>Texture size for a glass of the given proportions, longest side at <paramref name="resolution"/>.</summary>
    public static Vector2Int TextureSize(int resolution, Vector2 glassSize)
    {
        if (resolution <= 0 || glassSize.x <= 0f || glassSize.y <= 0f) return Vector2Int.zero;
        float aspect = glassSize.x / glassSize.y;
        return aspect >= 1f
            ? new Vector2Int(resolution, Mathf.Max(16, Mathf.RoundToInt(resolution / aspect)))
            : new Vector2Int(Mathf.Max(16, Mathf.RoundToInt(resolution * aspect)), resolution);
    }

    /// <summary>The nearside is the kerb side: the left under left-hand traffic, where the doors are.</summary>
    public static Kind NearsideDoor(bool drivesOnLeft) => drivesOnLeft ? Kind.LeftDoor : Kind.RightDoor;

    /// <summary>
    /// Whether a mirror renders this frame. One render per mirror per frame, only
    /// while its glass is on screen and near, and the kerb mirror only at
    /// manoeuvring speed.
    /// </summary>
    public static bool ShouldRender(Kind kind, bool glassOnScreen, float distanceToCamera, float busSpeedKmh, bool alreadyRenderedThisFrame)
    {
        if (alreadyRenderedThisFrame || !glassOnScreen || distanceToCamera > MaxRenderDistance) return false;
        if (kind == Kind.NearsideBlindSpot && busSpeedKmh > BlindSpotMaxSpeedKmh) return false;
        return true;
    }

    public static float FieldOfView(Kind kind)
    {
        switch (kind)
        {
            case Kind.Interior: return 46f;
            case Kind.NearsideBlindSpot: return 78f;
            default: return 36f;
        }
    }

    /// <summary>
    /// The glass faces halfway between the driver's eye and the direction the mirror
    /// should show, so the reflection of the driver's line of sight is that
    /// direction - the way a driver adjusts a real mirror.
    /// </summary>
    public static Vector3 GlassNormal(Vector3 glassCentre, Vector3 eye, Vector3 viewDirection)
    {
        Vector3 toEye = (eye - glassCentre).normalized;
        Vector3 normal = toEye + viewDirection.normalized;
        return normal.sqrMagnitude < 1e-6f ? toEye : normal.normalized;
    }

    public struct Plan
    {
        public Kind kind;
        /// <summary>Glass centre in the bus's local space.</summary>
        public Vector3 centre;
        /// <summary>Glass width and height in metres.</summary>
        public Vector2 size;
        /// <summary>What the mirror shows, in the bus's local space.</summary>
        public Vector3 view;
        /// <summary>Glass normal, toward the driver.</summary>
        public Vector3 normal;
        /// <summary>True when the head is built here rather than found on the model.</summary>
        public bool needsHousing;
    }

    /// <summary>
    /// Where the mirrors hang on a body (bounds and front face in the bus's local
    /// space, +Z forward): coach door mirrors on arms ahead of the windscreen
    /// corners, an interior mirror at the top of the windscreen, and an optional
    /// kerb mirror under the nearside door mirror looking down at the front door
    /// and the kerb.
    /// </summary>
    public static List<Plan> PlanLayout(Bounds body, float frontZ, Vector3 eye, bool drivesOnLeft, bool nearsideBlindSpot)
    {
        var plans = new List<Plan>(4);
        float width = Mathf.Max(2.2f, body.size.x);
        float height = Mathf.Max(2.6f, body.size.y);
        float halfWidth = width * .5f;

        for (int side = -1; side <= 1; side += 2)
        {
            var centre = new Vector3(body.center.x + side * (halfWidth + .2f), body.min.y + height * .70f, frontZ + .3f);
            // Back along the body, a little outward and down: the lane beside and behind the bus.
            var view = new Vector3(side * .16f, -.05f, -1f).normalized;
            plans.Add(new Plan
            {
                kind = side < 0 ? Kind.LeftDoor : Kind.RightDoor,
                centre = centre,
                size = new Vector2(.28f, .42f),
                view = view,
                normal = GlassNormal(centre, eye, view),
                needsHousing = true
            });
        }

        {
            var centre = new Vector3(body.center.x, Mathf.Min(body.max.y - .25f, eye.y + .42f), frontZ - .35f);
            var view = new Vector3(0f, -.08f, -1f).normalized;
            plans.Add(new Plan
            {
                kind = Kind.Interior,
                centre = centre,
                size = new Vector2(.34f, .1f),
                view = view,
                normal = GlassNormal(centre, eye, view),
                needsHousing = true
            });
        }

        if (nearsideBlindSpot)
        {
            int side = drivesOnLeft ? -1 : 1;
            var centre = new Vector3(body.center.x + side * (halfWidth + .2f), body.min.y + height * .70f - .42f, frontZ + .3f);
            // Down at the kerb and the front door, slightly ahead: what a door mirror cannot see.
            var view = new Vector3(side * .35f, -.85f, -.4f).normalized;
            plans.Add(new Plan
            {
                kind = Kind.NearsideBlindSpot,
                centre = centre,
                size = new Vector2(.2f, .2f),
                view = view,
                normal = GlassNormal(centre, eye, view),
                needsHousing = true
            });
        }
        return plans;
    }
}
