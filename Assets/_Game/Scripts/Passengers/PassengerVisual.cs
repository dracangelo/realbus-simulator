using System.Collections.Generic;
using UnityEngine;

public enum PassengerVisualState
{
    Idle,
    Walk,
    Board,
    Seated,
    Exit
}

/// <summary>
/// The parameter contract an authored passenger Animator Controller can use.
/// A controller that exposes these parameters works without any code changes;
/// a controller that does not is left alone and the imported model is posed in
/// code (legs, lean and bob). The contract is intentionally small so a mobile controller
/// needs one float, three bools, one int and one trigger at most.
/// </summary>
public static class PassengerAnimatorParameters
{
    public const string Speed = "Speed";
    public const string Seated = "Seated";
    public const string Boarding = "Boarding";
    public const string Alighting = "Alighting";
    public const string State = "State";
    public const string Reaction = "Reaction";

    public static int StateIndex(PassengerVisualState state) => (int)state;

    public static bool HasParameter(Animator animator, string parameterName, AnimatorControllerParameterType type)
    {
        if (animator == null || string.IsNullOrEmpty(parameterName))
            return false;

        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name == parameterName && parameters[i].type == type)
                return true;
        }
        return false;
    }
}

/// <summary>
/// Drives one pooled passenger visual: an imported person from the model packs.
///
/// A model with an Animator Controller is driven through
/// <see cref="PassengerAnimatorParameters"/>. A rigged model without clips (the
/// Character Creator passenger, for example) is posed in code through its leg bones
/// (<see cref="HumanLegRig"/>): it steps when it walks, boards and exits, and sits
/// properly in a seat. A static scan has no joints, so it only stands; the pool
/// never gives one a seat (<see cref="CanSit"/>). Every model also gets the body
/// lean and bob the bus's motion causes.
/// </summary>
[DisallowMultipleComponent]
public class PassengerVisual : MonoBehaviour
{
    public const float ReactionSeconds = 1.35f;

    const float PoseSmoothing = 14f;
    const float WalkPhaseSpeed = 8.5f;
    const float BoardPhaseSpeed = 5.5f;
    const float ExitPhaseSpeed = 9.5f;
    const float IdlePhaseSpeed = 1.4f;

    static readonly int SpeedId = Animator.StringToHash(PassengerAnimatorParameters.Speed);
    static readonly int SeatedId = Animator.StringToHash(PassengerAnimatorParameters.Seated);
    static readonly int BoardingId = Animator.StringToHash(PassengerAnimatorParameters.Boarding);
    static readonly int AlightingId = Animator.StringToHash(PassengerAnimatorParameters.Alighting);
    static readonly int StateId = Animator.StringToHash(PassengerAnimatorParameters.State);
    static readonly int ReactionId = Animator.StringToHash(PassengerAnimatorParameters.Reaction);

    public Animator animator;

    Transform modelRoot;
    HumanLegRig legs;
    readonly List<Renderer> renderers = new List<Renderer>();

    PassengerAgent agent;
    int boundVersion = -1;
    PassengerVisualState state = PassengerVisualState.Idle;
    float animationTime;
    float updateAccumulator;
    float reactionTimer;
    float reactionAge;
    string reactionTrigger;
    float seatBlend;
    bool visible = true;

    bool hasSpeed;
    bool hasSeated;
    bool hasBoarding;
    bool hasAlighting;
    bool hasState;
    bool hasReaction;

    public PassengerAgent Agent => agent;
    public PassengerVisualState CurrentState => state;
    public bool ReactionActive => reactionTimer > 0f;
    public bool UsesAnimator => animator != null && animator.runtimeAnimatorController != null;
    /// <summary>Whether this model can be shown in a seat: it has legs to bend, or a controller with a seated state.</summary>
    public bool CanSit => legs != null || (UsesAnimator && hasSeated);
    public bool HasLegRig => legs != null;
    public int RendererCount => renderers.Count;
    public bool RenderersVisible => visible;
    /// <summary>The imported model this visual was made from, so the pool can recycle it by kind.</summary>
    public GameObject SourceModel { get; private set; }

    void Awake()
    {
        CacheAnimator();
    }

    /// <summary>A passenger visual made from an imported person model, ready for the pool.</summary>
    public static PassengerVisual Create(GameObject model, Transform parent)
    {
        if (model == null) return null;
        GameObject go = Instantiate(model, parent);
        go.name = model.name + " (Passenger)";
        foreach (var collider in go.GetComponentsInChildren<Collider>(true))
        {
            collider.enabled = false;
            if (Application.isPlaying) Destroy(collider); else DestroyImmediate(collider);
        }
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var visual = go.GetComponent<PassengerVisual>();
        if (visual == null) visual = go.AddComponent<PassengerVisual>();
        visual.SourceModel = model;
        visual.PrepareExisting();
        return visual;
    }

    /// <summary>Prepares an imported model: finds its Animator, wraps its children so
    /// they can lean and bob, and finds its leg bones.</summary>
    public void PrepareExisting()
    {
        CacheAnimator();
        CacheRenderers();
        if (!UsesAnimator)
        {
            EnsureModelRoot();
            legs = HumanLegRig.Find(modelRoot);
        }
    }

    /// <summary>Maps the simulation flags to the animation state the visual should show.</summary>
    public static PassengerVisualState ResolveState(PassengerAgent agent, bool waitingOnPlatform)
    {
        if (agent == null)
            return PassengerVisualState.Idle;
        if (agent.isAlighting)
            return PassengerVisualState.Exit;
        if (agent.isBoarding)
            return PassengerVisualState.Board;
        if (agent.isWheelchairPassenger || agent.isSeated)
            return PassengerVisualState.Seated;
        // Waiting agents stand until BeginBoarding(), so both the platform and
        // the bus interior resolve to Idle here; Walk stays available to authored
        // controllers that drive State themselves.
        return PassengerVisualState.Idle;
    }

    /// <summary>Binds this visual to an agent. Reuse of a visual always resets the pose first.</summary>
    public void Bind(PassengerAgent newAgent, PassengerVisualState newState, bool waiting)
    {
        if (newAgent == null)
        {
            Release();
            return;
        }

        // Reference equality is not enough: PassengerManager recycles the same
        // agent object, so the version catches a same-frame reuse that would
        // otherwise keep the previous passenger's pose and archetype.
        if (agent != newAgent || boundVersion != newAgent.reuseVersion)
        {
            agent = newAgent;
            boundVersion = newAgent.reuseVersion;
            ResetPoseImmediate();
            ApplyArchetype();
        }

        state = newState;
        // Visibility is owned by Tick, which knows the distance. Forcing the
        // renderers on here would toggle every far visual once per frame.
        ApplyAnimatorState();
    }

    /// <summary>
    /// Advances the visual. Distance uses the same bands as the pedestrian crowd,
    /// so a passenger at the far end of the platform updates at 4 Hz while one
    /// beside the camera keeps the full cycle every frame.
    /// </summary>
    public void Tick(float deltaTime, float distanceMeters, bool full)
    {
        if (agent == null)
            return;

        if (!CrowdPerformancePolicy.AnimatesAt(distanceMeters))
        {
            SetRenderersVisible(false);
            return;
        }

        SetRenderersVisible(true);

        float interval = CrowdPerformancePolicy.AnimationInterval(distanceMeters);
        updateAccumulator += Mathf.Max(0f, deltaTime);
        if (interval > 0f && updateAccumulator < interval)
            return;

        float step = interval > 0f ? updateAccumulator : Mathf.Max(0.0001f, deltaTime);
        updateAccumulator = 0f;

        animationTime += step * (full ? 1f : 0.65f);
        if (reactionTimer > 0f)
        {
            reactionTimer = Mathf.Max(0f, reactionTimer - step);
            reactionAge += step;
        }

        if (UsesAnimator)
        {
            ApplyAnimatorState();
            return;
        }
        ApplyPose(step, full);
    }

    /// <summary>Plays a reaction trigger on the Animator or as a short body gesture.</summary>
    public void PlayReaction(string trigger)
    {
        if (string.IsNullOrWhiteSpace(trigger))
            return;

        reactionTrigger = trigger;
        reactionTimer = ReactionSeconds;
        reactionAge = 0f;

        if (UsesAnimator && hasReaction)
            animator.SetTrigger(ReactionId);
    }

    /// <summary>Returns the visual to a neutral pose. Called before it enters the spare pool.</summary>
    public void Release()
    {
        agent = null;
        boundVersion = -1;
        state = PassengerVisualState.Idle;
        reactionTimer = 0f;
        reactionAge = 0f;
        reactionTrigger = null;
        updateAccumulator = 0f;
        animationTime = 0f;
        ResetPoseImmediate();
        SetRenderersVisible(false);

        if (animator != null)
        {
            animator.Rebind();
            animator.Update(0f);
        }
    }

    /// <summary>Height variety from the archetype; the model keeps its own authored look.</summary>
    void ApplyArchetype()
    {
        if (agent == null)
            return;
        float scale;
        switch (agent.archetype)
        {
            case PassengerArchetype.Tourist: scale = 1.01f; break;
            case PassengerArchetype.Student: scale = 0.95f; break;
            case PassengerArchetype.Elderly: scale = 0.97f; break;
            default: scale = 1f; break;
        }
        transform.localScale = Vector3.one * scale;
    }

    void ApplyPose(float step, bool full)
    {
        if (modelRoot == null)
            return;

        float alpha = 1f - Mathf.Exp(-PoseSmoothing * Mathf.Max(0.0001f, step));
        float phase = animationTime * PhaseSpeedFor(state);
        bool seated = state == PassengerVisualState.Seated || (agent != null && agent.isWheelchairPassenger);
        bool stepping = state == PassengerVisualState.Walk || state == PassengerVisualState.Board ||
                        state == PassengerVisualState.Exit;

        seatBlend = Mathf.Lerp(seatBlend, seated ? 1f : 0f, alpha);

        // Legs: a hip swing with the knee folding on the forward stroke when walking;
        // hips and knees at right angles in a seat.
        if (legs != null)
        {
            float swing = stepping ? Mathf.Sin(phase) * (state == PassengerVisualState.Board ? 22f : 28f) : 0f;
            float kneeL = stepping ? Mathf.Max(0f, Mathf.Sin(phase + 1.1f)) * 35f : 0f;
            float kneeR = stepping ? Mathf.Max(0f, Mathf.Sin(phase + 1.1f + Mathf.PI)) * 35f : 0f;
            legs.Pose(Mathf.Lerp(swing, 90f, seatBlend), Mathf.Lerp(-swing, 90f, seatBlend),
                Mathf.Lerp(kneeL, 90f, seatBlend), Mathf.Lerp(kneeR, 90f, seatBlend));
        }

        float bob = stepping
            ? Mathf.Abs(Mathf.Sin(phase)) * 0.03f
            : Mathf.Sin(phase * 0.7f) * 0.01f;
        // The pool puts a seated passenger's origin on the seat cushion, so the hips
        // come down by their standing height onto it, and with the knees at right
        // angles the shins hang to the floor in front.
        float drop = legs != null ? legs.HipHeight * seatBlend : 0f;
        float lean = state == PassengerVisualState.Board ? 7f : 0f;
        // Standing passengers sway with the bus's acceleration; a seated one is held by the seat.
        if (!seated && full && agent != null && !agent.isBoarding && !agent.isAlighting)
            lean += agent.standingSway * 22f;
        lean += ReactionLean();

        modelRoot.localPosition = Vector3.Lerp(modelRoot.localPosition, Vector3.up * (bob * (1f - seatBlend) - drop), alpha);
        modelRoot.localRotation = Quaternion.Slerp(modelRoot.localRotation, Quaternion.Euler(lean, 0f, 0f), alpha);
    }

    /// <summary>A short whole-body gesture for a reaction line: brace back, or a nod.</summary>
    float ReactionLean()
    {
        if (reactionTimer <= 0f || string.IsNullOrEmpty(reactionTrigger))
            return 0f;
        string trigger = reactionTrigger.ToLowerInvariant();
        float fade = Mathf.Clamp01(reactionTimer / ReactionSeconds);
        if (trigger.Contains("brace") || trigger.Contains("rough") || trigger.Contains("complain"))
            return -7f * fade;
        if (trigger.Contains("weather"))
            return 4f * fade;
        return Mathf.Sin(reactionAge * 14f) * 3f * fade;
    }

    static float PhaseSpeedFor(PassengerVisualState state)
    {
        switch (state)
        {
            case PassengerVisualState.Walk: return WalkPhaseSpeed;
            case PassengerVisualState.Board: return BoardPhaseSpeed;
            case PassengerVisualState.Exit: return ExitPhaseSpeed;
            default: return IdlePhaseSpeed;
        }
    }

    void ResetPoseImmediate()
    {
        seatBlend = 0f;
        if (legs != null) legs.Reset();
        if (modelRoot != null)
        {
            modelRoot.localPosition = Vector3.zero;
            modelRoot.localRotation = Quaternion.identity;
        }
    }

    void CacheAnimator()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);

        hasSpeed = PassengerAnimatorParameters.HasParameter(animator, PassengerAnimatorParameters.Speed,
            AnimatorControllerParameterType.Float);
        hasSeated = PassengerAnimatorParameters.HasParameter(animator, PassengerAnimatorParameters.Seated,
            AnimatorControllerParameterType.Bool);
        hasBoarding = PassengerAnimatorParameters.HasParameter(animator, PassengerAnimatorParameters.Boarding,
            AnimatorControllerParameterType.Bool);
        hasAlighting = PassengerAnimatorParameters.HasParameter(animator, PassengerAnimatorParameters.Alighting,
            AnimatorControllerParameterType.Bool);
        hasState = PassengerAnimatorParameters.HasParameter(animator, PassengerAnimatorParameters.State,
            AnimatorControllerParameterType.Int);
        hasReaction = PassengerAnimatorParameters.HasParameter(animator, PassengerAnimatorParameters.Reaction,
            AnimatorControllerParameterType.Trigger);
    }

    void ApplyAnimatorState()
    {
        if (!UsesAnimator)
            return;

        if (hasSpeed)
            animator.SetFloat(SpeedId, state == PassengerVisualState.Idle || state == PassengerVisualState.Seated ? 0f : 1f);
        if (hasSeated)
            animator.SetBool(SeatedId, state == PassengerVisualState.Seated);
        if (hasBoarding)
            animator.SetBool(BoardingId, state == PassengerVisualState.Board);
        if (hasAlighting)
            animator.SetBool(AlightingId, state == PassengerVisualState.Exit);
        if (hasState)
            animator.SetInteger(StateId, PassengerAnimatorParameters.StateIndex(state));
    }

    void CacheRenderers()
    {
        renderers.Clear();
        renderers.AddRange(GetComponentsInChildren<Renderer>(true));
    }

    void EnsureModelRoot()
    {
        if (modelRoot != null)
            return;

        var go = new GameObject("Passenger Model");
        modelRoot = go.transform;
        modelRoot.SetParent(transform, false);

        var children = new List<Transform>();
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if (child != modelRoot)
                children.Add(child);
        }

        for (int i = 0; i < children.Count; i++)
            children[i].SetParent(modelRoot, true);
    }

    void SetRenderersVisible(bool value)
    {
        if (visible == value)
            return;

        visible = value;
        for (int i = 0; i < renderers.Count; i++)
        {
            if (renderers[i] != null)
                renderers[i].enabled = value;
        }
    }
}
