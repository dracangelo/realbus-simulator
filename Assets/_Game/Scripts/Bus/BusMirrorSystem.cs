using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Working mirrors on the player's bus: left and right door mirrors, the interior
/// rear-view mirror and, optionally, a nearside kerb mirror for low-speed work at
/// stops. Each is a camera at the glass rendering into a texture shown on the
/// glass, so the driver lines up a stop, checks door-side clearance and watches
/// the lane before pulling out with the mirrors, as in a real bus.
///
/// Cost is bounded by <see cref="MirrorPolicy"/>: one render per mirror per frame,
/// only while that glass is on screen, at 256 px on Low and 512 px above, and
/// none at all on the lowest tier, where the glass is plain dark glass. Mirror
/// renders skip shadows and drop detail sooner than the main view.
///
/// Where the bus model has its own mirror heads (named "mirror" or "spion") the
/// glass is fitted to them; otherwise coach-style heads are built on arms ahead
/// of the windscreen. In the cockpit a tap on a mirror glances at it.
/// </summary>
[DefaultExecutionOrder(1000)]
public class BusMirrorSystem : MonoBehaviour
{
    const string PrefNearside = "realbus.mirrors.nearside";
    static readonly string[] MirrorWords = { "mirror", "spion", "spiegel", "retrovisor", "kaca spion" };

    /// <summary>Whether the nearside kerb mirror is fitted. Saved between sessions.</summary>
    public static bool NearsideMirrorFitted
    {
        get => PlayerPrefs.GetInt(PrefNearside, 1) == 1;
        set { PlayerPrefs.SetInt(PrefNearside, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    sealed class Mirror
    {
        public MirrorPolicy.Plan plan;
        public Transform glassTransform;
        public MeshRenderer glass;
        public Camera camera;
        public RenderTexture texture;
        public Material material;
        public int renderedFrame = -1;
        public int renders;
    }

    readonly List<Mirror> mirrors = new List<Mirror>();
    readonly List<GameObject> built = new List<GameObject>();
    readonly Plane[] frustum = new Plane[6];
    BusController bus;
    Transform root;
    Vector3 builtSize;
    int appliedQuality = int.MinValue;
    bool builtNearside;
    static Material housingMaterial, darkGlassMaterial;
    static Mesh glassMesh;

    /// <summary>Mirrors that rendered this frame.</summary>
    public int RendersThisFrame { get; private set; }
    public int MirrorCount => mirrors.Count;
    public int ActiveMirrorCount
    {
        get { int n = 0; foreach (var m in mirrors) if (m.camera != null) n++; return n; }
    }

    void Awake() { bus = GetComponent<BusController>(); }

    void OnDestroy() { Teardown(); }

    void LateUpdate()
    {
        RendersThisFrame = 0;
        var rig = MobileCameraController.Instance;
        if (rig == null || rig.BoundBus != bus || bus == null) return;
        if (!rig.TryGetCockpitEye(out Vector3 eye, out _)) return;

        // The model may finish loading after the bus appears; build against the real body.
        Bounds body = VehicleBodyFrame.LocalVisualBounds(transform);
        if (root == null || (body.size - builtSize).sqrMagnitude > .09f || builtNearside != NearsideMirrorFitted)
            Build(body, eye);

        int quality = QualitySettings.GetQualityLevel();
        if (quality != appliedQuality) ApplyQuality(quality);

        if (!rig.CinematicOverride) RenderVisible(rig);
        if (rig.CurrentPreset == BusCameraPreset.Cockpit) HandleTap(rig);
    }

    // ── Building ────────────────────────────────────────────────────────────

    void Build(Bounds body, Vector3 eye)
    {
        Teardown();
        builtSize = body.size;
        builtNearside = NearsideMirrorFitted;
        root = new GameObject("Mirrors").transform;
        root.SetParent(transform, false);
        built.Add(root.gameObject);

        bool drivesOnLeft = RoadSpawnResolver.ResolveCountry()?.DrivesOnLeft ?? true;
        float front = VehicleBodyFrame.FrontFaceZ(transform, body);
        var plans = MirrorPolicy.PlanLayout(body, front, eye, drivesOnLeft, builtNearside);
        FitToModelMirrors(plans, body, eye);

        foreach (var plan in plans)
        {
            var mirror = new Mirror { plan = plan };
            if (plan.needsHousing) BuildHousing(plan, body, front);
            var glassObject = new GameObject($"MirrorGlass_{plan.kind}");
            glassObject.transform.SetParent(root, false);
            glassObject.transform.localPosition = plan.centre + plan.normal * .012f;
            glassObject.transform.localRotation = Quaternion.LookRotation(plan.normal, Vector3.up);
            glassObject.transform.localScale = new Vector3(plan.size.x, plan.size.y, 1f);
            glassObject.AddComponent<MeshFilter>().sharedMesh = GlassMesh();
            mirror.glass = glassObject.AddComponent<MeshRenderer>();
            mirror.glass.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mirror.glass.receiveShadows = false;
            mirror.glassTransform = glassObject.transform;
            mirrors.Add(mirror);
        }
        appliedQuality = int.MinValue;
    }

    /// <summary>
    /// Moves the door and interior glass onto the model's own mirror heads where it
    /// has them: the rear face of a narrow part named as a mirror, on the matching side.
    /// </summary>
    void FitToModelMirrors(List<MirrorPolicy.Plan> plans, Bounds body, Vector3 eye)
    {
        var parts = VehicleBodyFrame.FindNamedParts(transform, MirrorWords);
        if (parts.Count == 0) return;
        for (int i = 0; i < plans.Count; i++)
        {
            var plan = plans[i];
            if (plan.kind == MirrorPolicy.Kind.NearsideBlindSpot) continue;
            Bounds best = default;
            bool found = false;
            foreach (var part in parts)
            {
                Bounds local = LocalBounds(part);
                if (local.size.x > 1f || local.size.y > 1.2f || local.size.x < .05f) continue;
                float offset = local.center.x - body.center.x;
                bool interior = Mathf.Abs(offset) < body.size.x * .3f;
                bool matches = plan.kind == MirrorPolicy.Kind.Interior ? interior
                    : !interior && (plan.kind == MirrorPolicy.Kind.LeftDoor ? offset < 0f : offset > 0f);
                if (!matches) continue;
                if (!found || local.center.z > best.center.z) { best = local; found = true; }
            }
            if (!found) continue;
            plan.centre = new Vector3(best.center.x, best.center.y, best.min.z - .01f);
            plan.size = new Vector2(Mathf.Max(.12f, best.size.x * .8f), Mathf.Max(.08f, best.size.y * .75f));
            plan.normal = MirrorPolicy.GlassNormal(plan.centre, eye, plan.view);
            plan.needsHousing = false;
            plans[i] = plan;
        }
    }

    Bounds LocalBounds(Renderer renderer)
    {
        Bounds world = renderer.bounds;
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = world.center + Vector3.Scale(world.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 local = transform.InverseTransformPoint(corner);
            min = Vector3.Min(min, local); max = Vector3.Max(max, local);
        }
        return new Bounds((min + max) * .5f, max - min);
    }

    void BuildHousing(MirrorPolicy.Plan plan, Bounds body, float front)
    {
        var material = HousingMaterial();
        var rotation = Quaternion.LookRotation(plan.normal, Vector3.up);
        // The head: a shallow shell behind the glass.
        var head = Box($"MirrorHead_{plan.kind}", plan.centre - plan.normal * .04f, rotation,
            new Vector3(plan.size.x + .04f, plan.size.y + .04f, .08f), material);
        if (plan.kind == MirrorPolicy.Kind.Interior)
        {
            // A short stem to the roof inside the windscreen.
            Vector3 top = new Vector3(plan.centre.x, Mathf.Min(body.max.y - .12f, plan.centre.y + .22f), plan.centre.z);
            Stem($"MirrorStem_{plan.kind}", plan.centre + Vector3.up * plan.size.y * .5f, top, .03f, material);
            return;
        }
        // Door and kerb mirrors hang on an arm from the roof corner ahead of the windscreen.
        float side = Mathf.Sign(plan.centre.x - body.center.x);
        Vector3 mount = new Vector3(body.center.x + side * (body.size.x * .5f - .04f), body.min.y + body.size.y * .88f, front - .12f);
        Vector3 headTop = head.transform.localPosition + Vector3.up * (plan.size.y * .5f + .02f);
        Stem($"MirrorArm_{plan.kind}", mount, headTop, .04f, material);
    }

    GameObject Box(string name, Vector3 localCentre, Quaternion localRotation, Vector3 size, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(root, false);
        go.transform.localPosition = localCentre;
        go.transform.localRotation = localRotation;
        go.transform.localScale = size;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    void Stem(string name, Vector3 from, Vector3 to, float thickness, Material material)
    {
        Vector3 delta = to - from;
        if (delta.sqrMagnitude < 1e-4f) return;
        Box(name, (from + to) * .5f, Quaternion.LookRotation(delta.normalized, Vector3.up),
            new Vector3(thickness, thickness, delta.magnitude), material);
    }

    void Teardown()
    {
        foreach (var mirror in mirrors) ReleaseRender(mirror);
        mirrors.Clear();
        foreach (var go in built) if (go != null) Destroy(go);
        built.Clear();
        root = null;
    }

    // ── Quality ─────────────────────────────────────────────────────────────

    void ApplyQuality(int quality)
    {
        appliedQuality = quality;
        int resolution = MirrorPolicy.ResolutionFor(quality);
        foreach (var mirror in mirrors)
        {
            ReleaseRender(mirror);
            if (resolution <= 0)
            {
                // The lowest tier keeps the heads but shows plain dark glass.
                mirror.glass.sharedMaterial = DarkGlassMaterial();
                continue;
            }
            Vector2Int size = MirrorPolicy.TextureSize(resolution, mirror.plan.size);
            mirror.texture = new RenderTexture(size.x, size.y, 16, RenderTextureFormat.ARGB32)
            {
                name = $"Mirror_{mirror.plan.kind}",
                useMipMap = false,
                antiAliasing = 1
            };
            mirror.material = new Material(Shader.Find("Standard")) { name = $"MirrorGlass_{mirror.plan.kind}" };
            // The reflection is already lit; show it through emission over black glass
            // so the cab lighting does not darken it twice, with a glassy highlight.
            mirror.material.SetColor("_Color", Color.black);
            mirror.material.SetFloat("_Glossiness", .92f);
            mirror.material.EnableKeyword("_EMISSION");
            mirror.material.SetTexture("_EmissionMap", mirror.texture);
            mirror.material.SetColor("_EmissionColor", Color.white * .95f);
            mirror.material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            mirror.glass.sharedMaterial = mirror.material;

            var cameraObject = new GameObject($"MirrorCamera_{mirror.plan.kind}");
            cameraObject.transform.SetParent(root, false);
            cameraObject.transform.localPosition = mirror.plan.centre + mirror.plan.view * .06f;
            cameraObject.transform.localRotation = Quaternion.LookRotation(mirror.plan.view, Vector3.up);
            var camera = cameraObject.AddComponent<Camera>();
            // Rendered on demand from LateUpdate, never by the camera loop, so each
            // mirror costs at most one render a frame.
            camera.enabled = false;
            camera.targetTexture = mirror.texture;
            camera.fieldOfView = MirrorPolicy.FieldOfView(mirror.plan.kind);
            camera.aspect = mirror.plan.size.x / mirror.plan.size.y;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = MirrorPolicy.FarClip;
            camera.cullingMask = ~(1 << 5); // Everything but UI.
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            camera.clearFlags = CameraClearFlags.Skybox;
            mirror.camera = camera;
        }
    }

    void ReleaseRender(Mirror mirror)
    {
        if (mirror.camera != null) Destroy(mirror.camera.gameObject);
        if (mirror.texture != null) { mirror.texture.Release(); Destroy(mirror.texture); }
        if (mirror.material != null) Destroy(mirror.material);
        mirror.camera = null; mirror.texture = null; mirror.material = null;
    }

    // ── Rendering ───────────────────────────────────────────────────────────

    void RenderVisible(MobileCameraController rig)
    {
        Camera main = Camera.main;
        if (main == null) return;
        GeometryUtility.CalculateFrustumPlanes(main, frustum);
        float speed = bus.currentSpeedKmh;
        int frame = Time.frameCount;
        foreach (var mirror in mirrors)
        {
            if (mirror.camera == null || mirror.glass == null) continue;
            bool onScreen = GeometryUtility.TestPlanesAABB(frustum, mirror.glass.bounds);
            float distance = Vector3.Distance(main.transform.position, mirror.glassTransform.position);
            if (!MirrorPolicy.ShouldRender(mirror.plan.kind, onScreen, distance, speed, mirror.renderedFrame == frame)) continue;
            Render(mirror);
            mirror.renderedFrame = frame;
            mirror.renders++;
            RendersThisFrame++;
        }
    }

    static void Render(Mirror mirror)
    {
        // Shadows, extra pixel lights and full detail are what the main view is for;
        // a palm-sized mirror does without them.
        var shadows = QualitySettings.shadows;
        float lodBias = QualitySettings.lodBias;
        int pixelLights = QualitySettings.pixelLightCount;
        QualitySettings.shadows = ShadowQuality.Disable;
        QualitySettings.lodBias = lodBias * .5f;
        QualitySettings.pixelLightCount = Mathf.Min(pixelLights, 1);
        try { mirror.camera.Render(); }
        finally
        {
            QualitySettings.shadows = shadows;
            QualitySettings.lodBias = lodBias;
            QualitySettings.pixelLightCount = pixelLights;
        }
    }

    // ── Glance ──────────────────────────────────────────────────────────────

    void HandleTap(MobileCameraController rig)
    {
        if (!TryGetPress(out Vector2 screen, out int pointerId)) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(pointerId)) return;
        Camera camera = Camera.main;
        if (camera == null) return;
        Ray ray = camera.ScreenPointToRay(screen);
        foreach (var mirror in mirrors)
        {
            if (mirror.glass == null) continue;
            Bounds bounds = mirror.glass.bounds;
            bounds.Expand(.12f);
            if (bounds.IntersectRay(ray))
            {
                rig.NudgeToward(mirror.glassTransform.position);
                return;
            }
        }
    }

    static bool TryGetPress(out Vector2 position, out int pointerId)
    {
        position = Vector2.zero; pointerId = -1;
        var touch = Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.wasPressedThisFrame)
        {
            position = touch.primaryTouch.position.ReadValue();
            pointerId = touch.primaryTouch.touchId.ReadValue();
            return true;
        }
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            position = mouse.position.ReadValue();
            return true;
        }
        return false;
    }

    // ── Shared assets ───────────────────────────────────────────────────────

    /// <summary>A unit quad facing +Z, its texture laid out so the glass reads as a mirror from the driver's seat.</summary>
    static Mesh GlassMesh()
    {
        if (glassMesh != null) return glassMesh;
        glassMesh = new Mesh { name = "MirrorGlass" };
        glassMesh.SetVertices(new List<Vector3> { new Vector3(-.5f, -.5f, 0f), new Vector3(.5f, -.5f, 0f), new Vector3(.5f, .5f, 0f), new Vector3(-.5f, .5f, 0f) });
        glassMesh.SetNormals(new List<Vector3> { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
        // Local +X is the driver's left. The camera looks back, so its right-hand
        // side is the bus's left too: u runs with +X and the image is already mirrored.
        glassMesh.SetUVs(0, new List<Vector2> { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) });
        // Visible from +Z, the side the normal points to (toward the driver).
        glassMesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
        glassMesh.RecalculateBounds();
        return glassMesh;
    }

    static Material HousingMaterial()
    {
        if (housingMaterial != null) return housingMaterial;
        housingMaterial = new Material(Shader.Find("Standard")) { name = "MirrorHousing", color = new Color(.05f, .05f, .055f) };
        housingMaterial.SetFloat("_Glossiness", .45f);
        return housingMaterial;
    }

    static Material DarkGlassMaterial()
    {
        if (darkGlassMaterial != null) return darkGlassMaterial;
        darkGlassMaterial = new Material(Shader.Find("Standard")) { name = "MirrorGlassPlain", color = new Color(.18f, .2f, .23f) };
        darkGlassMaterial.SetFloat("_Glossiness", .95f);
        darkGlassMaterial.SetFloat("_Metallic", .6f);
        return darkGlassMaterial;
    }
}
