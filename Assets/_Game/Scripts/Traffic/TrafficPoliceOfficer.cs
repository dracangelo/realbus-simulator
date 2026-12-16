using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A traffic officer on duty at a signal junction: white cap, light-blue shirt,
/// reflective vest and white gloves, built from primitives. He faces the traffic
/// he is holding with a raised palm and waves the other axis through, turning as
/// the phase changes. While he is posted the junction runs long police phases.
/// </summary>
public class TrafficPoliceOfficer : MonoBehaviour
{
    TrafficSignalJunction junction;
    Transform body, stopArm, waveArm;
    readonly List<Material> materials = new List<Material>();
    float yaw;

    public TrafficSignalJunction Junction => junction;

    /// <summary>Posts an officer at a junction beside one of its signal poles.</summary>
    public static TrafficPoliceOfficer Post(TrafficSignalJunction junction)
    {
        if (junction == null) return null;
        var go = new GameObject("Traffic Police Officer");
        go.transform.SetParent(junction.transform, false);
        var officer = go.AddComponent<TrafficPoliceOfficer>();
        officer.junction = junction;
        go.transform.position = StandingPoint(junction);
        officer.Build();
        junction.SetPoliceControl(true);
        return officer;
    }

    /// <summary>Beside a signal pole, a step in toward the junction.</summary>
    static Vector3 StandingPoint(TrafficSignalJunction junction)
    {
        Vector3 centre = junction.transform.position;
        var pole = junction.FirstPole;
        if (pole == null) return centre;
        Vector3 p = pole.transform.position;
        Vector3 toCentre = centre - p;
        toCentre.y = 0f;
        Vector3 point = toCentre.sqrMagnitude > 1f ? p + toCentre.normalized * 1f : p;
        point.y = centre.y;
        return point;
    }

    public void Withdraw()
    {
        if (junction != null) junction.SetPoliceControl(false);
        Destroy(gameObject);
    }

    /// <summary>Which way the officer faces: toward the axis held at red (x for axis 1, z for axis 0), into the junction.</summary>
    public static Vector3 FacingFor(bool axisAMoving, Vector3 officer, Vector3 centre)
    {
        Vector3 toCentre = centre - officer;
        if (axisAMoving) return new Vector3(toCentre.x >= 0f ? 1f : -1f, 0f, 0f);
        return new Vector3(0f, 0f, toCentre.z >= 0f ? 1f : -1f);
    }

    void Update()
    {
        if (junction == null) { Destroy(gameObject); return; }
        var cam = Camera.main;
        if (cam != null && (cam.transform.position - transform.position).sqrMagnitude > 160f * 160f) return;

        bool axisAMoving = TrafficSignalJunction.AllowsAxis(junction.CurrentPhase, 0);
        Vector3 facing = FacingFor(axisAMoving, transform.position, junction.transform.position);
        float targetYaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
        yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, 120f * Time.deltaTime);
        body.localRotation = Quaternion.Euler(0f, yaw, 0f);

        float t = Time.time;
        // Raised palm toward the held traffic; the other arm beckons the moving
        // stream through across his body.
        stopArm.localRotation = Quaternion.Euler(-150f + 4f * Mathf.Sin(t * 1.3f), 0f, 0f);
        waveArm.localRotation = Quaternion.Euler(0f, 20f * Mathf.Sin(t * 3.2f), -80f + 28f * Mathf.Sin(t * 3.2f));
    }

    void Build()
    {
        Color trousers = new Color(0.07f, 0.09f, 0.16f);
        Color shirt = new Color(0.62f, 0.74f, 0.9f);
        Color vest = new Color(0.78f, 1f, 0.12f);
        Color skin = new Color(0.34f, 0.22f, 0.15f);
        Color white = new Color(0.95f, 0.95f, 0.95f);

        body = new GameObject("Body").transform;
        body.SetParent(transform, false);
        Part(PrimitiveType.Cube, body, new Vector3(0f, .44f, 0f), new Vector3(.34f, .88f, .22f), trousers, 0f);
        Part(PrimitiveType.Cube, body, new Vector3(0f, 1.16f, 0f), new Vector3(.42f, .58f, .25f), shirt, 0f);
        Part(PrimitiveType.Cube, body, new Vector3(0f, 1.18f, 0f), new Vector3(.445f, .4f, .27f), vest, .5f);
        Part(PrimitiveType.Sphere, body, new Vector3(0f, 1.6f, 0f), new Vector3(.22f, .25f, .23f), skin, 0f);
        Part(PrimitiveType.Cylinder, body, new Vector3(0f, 1.74f, 0f), new Vector3(.25f, .04f, .25f), white, 0f);
        Part(PrimitiveType.Cube, body, new Vector3(0f, 1.71f, .12f), new Vector3(.2f, .015f, .1f), trousers, 0f);

        stopArm = Arm(body, new Vector3(.27f, 1.4f, 0f), shirt, white);
        waveArm = Arm(body, new Vector3(-.27f, 1.4f, 0f), shirt, white);
    }

    Transform Arm(Transform parent, Vector3 shoulder, Color sleeve, Color glove)
    {
        var pivot = new GameObject("Arm").transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = shoulder;
        Part(PrimitiveType.Cube, pivot, new Vector3(0f, -.3f, 0f), new Vector3(.1f, .6f, .1f), sleeve, 0f);
        Part(PrimitiveType.Sphere, pivot, new Vector3(0f, -.63f, 0f), new Vector3(.11f, .12f, .11f), glove, .2f);
        return pivot;
    }

    void Part(PrimitiveType type, Transform parent, Vector3 position, Vector3 scale, Color color, float emission)
    {
        var part = GameObject.CreatePrimitive(type);
        var collider = part.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        var renderer = part.GetComponent<Renderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Shader shader = Shader.Find("Standard");
        if (shader == null) return;
        var material = new Material(shader) { color = color };
        if (emission > 0f)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * emission);
        }
        renderer.sharedMaterial = material;
        materials.Add(material);
    }

    void OnDestroy()
    {
        foreach (var material in materials) if (material != null) Destroy(material);
    }
}
