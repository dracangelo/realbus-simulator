using NUnit.Framework;
using UnityEngine;

public class PassengerAnimationTests
{
    GameObject root;
    readonly System.Collections.Generic.List<GameObject> models = new System.Collections.Generic.List<GameObject>();

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("PassengerAnimationTest");
    }

    [TearDown]
    public void TearDown()
    {
        if (root != null) Object.DestroyImmediate(root);
        foreach (var model in models) if (model != null) Object.DestroyImmediate(model);
        models.Clear();
    }

    /// <summary>
    /// A stand-in for an imported person: a body mesh and, when rigged, a
    /// Character Creator style leg chain (hip 0.9 m, knee 0.48 m, ankle 0.08 m,
    /// toes forward along +Z).
    /// </summary>
    GameObject Person(bool rigged)
    {
        var model = new GameObject(rigged ? "RiggedPerson" : "ScannedPerson");
        models.Add(model);
        var mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(mesh.GetComponent<Collider>());
        mesh.transform.SetParent(model.transform, false);
        mesh.transform.localPosition = new Vector3(0f, .9f, 0f);
        mesh.transform.localScale = new Vector3(.45f, 1.75f, .3f);
        if (!rigged) return model;

        var hips = new GameObject("CC_Base_Pelvis").transform;
        hips.SetParent(model.transform, false);
        hips.localPosition = new Vector3(0f, .95f, 0f);
        foreach (var (side, x) in new[] { ("L", -.1f), ("R", .1f) })
        {
            Transform thigh = Bone($"CC_Base_{side}_Thigh", hips, new Vector3(x, -.05f, 0f));
            Bone($"CC_Base_{side}_ThighTwist01", thigh, new Vector3(0f, -.2f, 0f));
            Transform calf = Bone($"CC_Base_{side}_Calf", thigh, new Vector3(0f, -.42f, 0f));
            Transform foot = Bone($"CC_Base_{side}_Foot", calf, new Vector3(0f, -.4f, 0f));
            Bone($"CC_Base_{side}_ToeBase", foot, new Vector3(0f, -.06f, .14f));
        }
        return model;
    }

    static Transform Bone(string name, Transform parent, Vector3 localPosition)
    {
        var bone = new GameObject(name).transform;
        bone.SetParent(parent, false);
        bone.localPosition = localPosition;
        return bone;
    }

    [Test]
    public void ResolveState_MapsSimulationFlagsToPoses()
    {
        var agent = new PassengerAgent(0, 2, 60f, false, PassengerArchetype.Commuter);

        Assert.That(PassengerVisual.ResolveState(null, true), Is.EqualTo(PassengerVisualState.Idle));
        Assert.That(PassengerVisual.ResolveState(agent, true), Is.EqualTo(PassengerVisualState.Idle));

        agent.isBoarding = true;
        Assert.That(PassengerVisual.ResolveState(agent, false), Is.EqualTo(PassengerVisualState.Board));

        agent.isBoarding = false;
        agent.isSeated = true;
        Assert.That(PassengerVisual.ResolveState(agent, false), Is.EqualTo(PassengerVisualState.Seated));

        agent.isSeated = false;
        agent.isAlighting = true;
        Assert.That(PassengerVisual.ResolveState(agent, false), Is.EqualTo(PassengerVisualState.Exit));

        agent.isAlighting = false;
        agent.isWheelchairPassenger = true;
        Assert.That(PassengerVisual.ResolveState(agent, true), Is.EqualTo(PassengerVisualState.Seated));
    }

    [Test]
    public void ImportedVisual_BindsReactsAndResetsOnRelease()
    {
        PassengerVisual visual = PassengerVisual.Create(Person(true), root.transform);

        Assert.That(visual.RendererCount, Is.GreaterThanOrEqualTo(1), "the imported body is drawn");
        Assert.That(visual.HasLegRig, Is.True, "the CC leg bones are found (twist helpers ignored)");

        var agent = new PassengerAgent(0, 3, 60f, false, PassengerArchetype.Student);
        visual.Bind(agent, PassengerVisual.ResolveState(agent, false), false);

        Assert.That(visual.Agent, Is.SameAs(agent));
        Assert.That(visual.CurrentState, Is.EqualTo(PassengerVisualState.Idle));

        visual.PlayReaction("Wave");
        Assert.That(visual.ReactionActive, Is.True);
        for (int i = 0; i < 20; i++)
            visual.Tick(0.1f, 5f, true);

        Assert.That(visual.ReactionActive, Is.False,
            "the reaction must end instead of sticking to the visual");

        visual.Release();

        Assert.That(visual.Agent, Is.Null);
        Assert.That(visual.CurrentState, Is.EqualTo(PassengerVisualState.Idle));
        Assert.That(visual.ReactionActive, Is.False);
    }

    [Test]
    public void RiggedPassenger_SitsWithHipsOnTheSeatAndFeetOnTheFloor()
    {
        PassengerVisual visual = PassengerVisual.Create(Person(true), root.transform);
        var agent = new PassengerAgent(0, 2, 60f, false, PassengerArchetype.Commuter) { isSeated = true };

        visual.Bind(agent, PassengerVisual.ResolveState(agent, false), false);
        for (int i = 0; i < 60; i++)
            visual.Tick(1f / 30f, 4f, true);

        Assert.That(visual.CurrentState, Is.EqualTo(PassengerVisualState.Seated));
        Assert.That(visual.CanSit, Is.True);
        Transform thigh = FindDeep(visual.transform, "CC_Base_L_Thigh");
        Transform calf = FindDeep(visual.transform, "CC_Base_L_Calf");
        Transform foot = FindDeep(visual.transform, "CC_Base_L_Foot");
        Vector3 hip = visual.transform.InverseTransformPoint(thigh.position);
        Vector3 knee = visual.transform.InverseTransformPoint(calf.position);
        Vector3 ankle = visual.transform.InverseTransformPoint(foot.position);
        Assert.That(hip.y, Is.EqualTo(0f).Within(.06f), "the hips rest on the seat (the visual's origin when seated)");
        Assert.That(knee.z, Is.GreaterThan(hip.z + .3f), "the thigh points forward, not back");
        Assert.That(knee.y, Is.EqualTo(hip.y).Within(.08f), "the thigh is level on the cushion");
        Assert.That(ankle.y, Is.LessThan(knee.y - .3f), "the shin hangs down to the floor");

        visual.Release();
        Assert.That(visual.transform.InverseTransformPoint(thigh.position).y, Is.EqualTo(.9f).Within(.01f),
            "a released visual stands up again for the next passenger");
    }

    [Test]
    public void StaticScan_CannotSit_AndThePoolSeatsARiggedModelInstead()
    {
        PassengerVisual scan = PassengerVisual.Create(Person(false), root.transform);
        Assert.That(scan.CanSit, Is.False, "a scan has no joints to bend");

        var pool = root.AddComponent<PassengerVisualPool>();
        pool.Build(new System.Collections.Generic.List<GameObject> { Person(true), Person(false) }, 5);
        Assert.That(pool.SpareCount, Is.EqualTo(5));
        int sitters = 0;
        foreach (var visual in root.GetComponentsInChildren<PassengerVisual>(true))
            if (visual != scan && visual.CanSit) sitters++;
        Assert.That(sitters, Is.EqualTo(3), "three in five pooled visuals can take a seat");
    }

    [Test]
    public void WalkStateSwingsTheLegs_AndFarLodHidesTheVisual()
    {
        PassengerVisual visual = PassengerVisual.Create(Person(true), root.transform);
        var agent = new PassengerAgent(0, 2, 60f, false, PassengerArchetype.Commuter);
        visual.Bind(agent, PassengerVisualState.Walk, false);

        for (int i = 0; i < 30; i++)
            visual.Tick(1f / 60f, 5f, true);

        Transform thigh = FindDeep(visual.transform, "CC_Base_L_Thigh");
        Assert.That(Quaternion.Angle(thigh.localRotation, Quaternion.identity), Is.GreaterThan(1f),
            "walking must swing the leg instead of leaving the figure frozen");
        Assert.That(visual.RenderersVisible, Is.True);

        // Past the crowd cutoff the pose is frozen and the renderers are hidden.
        visual.Tick(0.1f, CrowdPerformancePolicy.AnimationCutoffMeters + 50f, false);
        Assert.That(visual.RenderersVisible, Is.False);

        visual.Tick(0.1f, 5f, true);
        Assert.That(visual.RenderersVisible, Is.True, "coming back into range must show the visual again");
    }

    [Test]
    public void ReusedAgentInstance_ResetsVisualStateOnRebind()
    {
        PassengerVisual visual = PassengerVisual.Create(Person(true), root.transform);

        var agent = new PassengerAgent(0, 2, 60f, true, PassengerArchetype.Elderly);
        visual.Bind(agent, PassengerVisual.ResolveState(agent, false), false);
        for (int i = 0; i < 30; i++)
            visual.Tick(0.1f, 4f, true);
        Transform thigh = FindDeep(visual.transform, "CC_Base_L_Thigh");
        Assert.That(Quaternion.Angle(thigh.localRotation, Quaternion.identity), Is.GreaterThan(45f), "a wheelchair passenger is seated");

        // The manager recycles the very same object; the visual must still treat
        // it as a new passenger instead of keeping the seated pose.
        agent.ResetForReuse(1, 3, 45f, false, PassengerArchetype.Student);
        visual.Bind(agent, PassengerVisual.ResolveState(agent, true), true);

        Assert.That(visual.Agent, Is.SameAs(agent));
        Assert.That(visual.CurrentState, Is.EqualTo(PassengerVisualState.Idle));
        Assert.That(Quaternion.Angle(thigh.localRotation, Quaternion.identity), Is.LessThan(1f),
            "same-instance reuse must stand the previous passenger up");
    }

    static Transform FindDeep(Transform parent, string name)
    {
        foreach (var t in parent.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    [Test]
    public void AnimatorParameterContractNamesAndStateIndicesAreStable()
    {
        Assert.That(PassengerAnimatorParameters.Speed, Is.EqualTo("Speed"));
        Assert.That(PassengerAnimatorParameters.Seated, Is.EqualTo("Seated"));
        Assert.That(PassengerAnimatorParameters.Boarding, Is.EqualTo("Boarding"));
        Assert.That(PassengerAnimatorParameters.Alighting, Is.EqualTo("Alighting"));
        Assert.That(PassengerAnimatorParameters.State, Is.EqualTo("State"));
        Assert.That(PassengerAnimatorParameters.Reaction, Is.EqualTo("Reaction"));

        Assert.That(PassengerAnimatorParameters.StateIndex(PassengerVisualState.Idle), Is.EqualTo(0));
        Assert.That(PassengerAnimatorParameters.StateIndex(PassengerVisualState.Walk), Is.EqualTo(1));
        Assert.That(PassengerAnimatorParameters.StateIndex(PassengerVisualState.Board), Is.EqualTo(2));
        Assert.That(PassengerAnimatorParameters.StateIndex(PassengerVisualState.Seated), Is.EqualTo(3));
        Assert.That(PassengerAnimatorParameters.StateIndex(PassengerVisualState.Exit), Is.EqualTo(4));
        Assert.That(PassengerAnimatorParameters.HasParameter(null, "Speed",
            AnimatorControllerParameterType.Float), Is.False);
    }
}
