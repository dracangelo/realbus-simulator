using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Small emissive rear lamps make slowing and night traffic legible without adding realtime lights.</summary>
[DisallowMultipleComponent]
public class TrafficVehicleLamps : MonoBehaviour
{
    static readonly Color LensColor = new Color(0.22f, 0.012f, 0.008f);
    static readonly Color BrakeEmission = new Color(1f, 0.025f, 0.01f);
    static Material sharedMaterial;

    AIVehicleController fullAi;
    SplineVehicle spline;
    MeshRenderer lampRenderer;
    MaterialPropertyBlock propertyBlock;

    void Awake()
    {
        fullAi = GetComponent<AIVehicleController>();
        spline = GetComponent<SplineVehicle>();
    }

    /// <summary>Builds two rear lenses from the measured dimensions of the traffic model.</summary>
    public void Configure(float widthMeters, float lengthMeters)
    {
        if (lampRenderer == null)
        {
            var lamps = new GameObject("Traffic Rear Lamps");
            lamps.transform.SetParent(transform, false);
            var filter = lamps.AddComponent<MeshFilter>();
            lampRenderer = lamps.AddComponent<MeshRenderer>();
            filter.sharedMesh = BuildLensMesh(widthMeters, lengthMeters);
            lampRenderer.sharedMaterial = GetSharedMaterial();
            lampRenderer.shadowCastingMode = ShadowCastingMode.Off;
            lampRenderer.receiveShadows = false;
            propertyBlock = new MaterialPropertyBlock();
        }

        lampRenderer.enabled = true;
        SetBrightness(0f);
    }

    void Update()
    {
        if (lampRenderer == null) return;

        bool braking = fullAi != null && fullAi.enabled ? fullAi.IsBraking
            : spline != null && spline.enabled && spline.IsBraking;
        float night = TimeOfDaySystem.Instance != null
            ? TimeOfDaySystem.Instance.ArtificialLightFactor : 0f;
        SetBrightness(Mathf.Max(Mathf.Clamp01(night) * 0.12f, braking ? 1f : 0f));
    }

    void SetBrightness(float brightness)
    {
        if (lampRenderer == null) return;
        if (propertyBlock == null) propertyBlock = new MaterialPropertyBlock();
        propertyBlock.Clear();
        if (sharedMaterial != null && sharedMaterial.HasProperty("_EmissionColor"))
            propertyBlock.SetColor("_EmissionColor", BrakeEmission * brightness * 2f);
        if (sharedMaterial != null && !sharedMaterial.HasProperty("_EmissionColor"))
            propertyBlock.SetColor("_Color", Color.Lerp(LensColor, BrakeEmission, brightness));
        lampRenderer.SetPropertyBlock(propertyBlock);
    }

    void OnDestroy()
    {
        if (lampRenderer == null) return;
        var filter = lampRenderer.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
    }

    Mesh BuildLensMesh(float widthMeters, float lengthMeters)
    {
        Bounds bounds = default;
        bool hasBounds = false;
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer candidate = renderers[i];
            if (candidate == null || candidate.gameObject == lampRenderer.gameObject) continue;
            if (!hasBounds) { bounds = candidate.bounds; hasBounds = true; }
            else bounds.Encapsulate(candidate.bounds);
        }

        Vector3 center = hasBounds ? transform.InverseTransformPoint(bounds.center) : Vector3.zero;
        float height = hasBounds ? bounds.size.y : 1.4f;
        float lampY = center.y - Mathf.Max(0.05f, height * 0.13f);
        float lampWidth = Mathf.Clamp(widthMeters * 0.10f, 0.10f, 0.24f);
        float lampHeight = Mathf.Clamp(height * 0.075f, 0.055f, 0.11f);
        float sideOffset = Mathf.Max(lampWidth * 1.1f, widthMeters * 0.31f);
        float rearZ = center.z - Mathf.Max(0.8f, lengthMeters * 0.47f) - 0.025f;

        var mesh = new Mesh { name = "Traffic Rear Lamp Lenses" };
        mesh.vertices = new[]
        {
            new Vector3(-sideOffset - lampWidth * .5f, lampY - lampHeight * .5f, rearZ),
            new Vector3(-sideOffset - lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3(-sideOffset + lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3(-sideOffset + lampWidth * .5f, lampY - lampHeight * .5f, rearZ),
            new Vector3( sideOffset - lampWidth * .5f, lampY - lampHeight * .5f, rearZ),
            new Vector3( sideOffset - lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3( sideOffset + lampWidth * .5f, lampY + lampHeight * .5f, rearZ),
            new Vector3( sideOffset + lampWidth * .5f, lampY - lampHeight * .5f, rearZ)
        };
        mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right,
                          Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        mesh.subMeshCount = 1;
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 }, 0);
        mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back,
                               Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        mesh.RecalculateBounds();
        return mesh;
    }

    static Material GetSharedMaterial()
    {
        if (sharedMaterial != null) return sharedMaterial;
        Shader shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) return null;

        sharedMaterial = new Material(shader) { name = "Traffic Rear Lamp Material" };
        if (sharedMaterial.HasProperty("_Color")) sharedMaterial.SetColor("_Color", LensColor);
        if (sharedMaterial.HasProperty("_EmissionColor"))
        {
            sharedMaterial.EnableKeyword("_EMISSION");
            sharedMaterial.SetColor("_EmissionColor", Color.black);
        }
        return sharedMaterial;
    }
}
