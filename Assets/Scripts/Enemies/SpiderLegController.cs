using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Coordinates procedural spider legs with per-row settings (front / middle / back).
/// </summary>
[DefaultExecutionOrder(99)]
public class SpiderLegController : MonoBehaviour
{
    public enum LegRow
    {
        Auto,
        Front,
        Middle,
        Back
    }

    [System.Serializable]
    public class LegGroupSettings
    {
        [Tooltip("Yellow gizmo radius. Foot steps when drag exceeds this. Lower = pick foot up earlier.")]
        public float stepDistance = 0.35f;
        public float stepHeight = 0.12f;
        public float stepDuration = 0.22f;
        [Tooltip("Green landing gizmo. Extra meters the foot lands ahead in the walk direction.")]
        public float landingForwardOffset = 0.15f;
        [Tooltip("Pause after landing before this leg can step again.")]
        public float stepCooldown = 0.18f;
    }

    [System.Serializable]
    public class LegSetup
    {
        public string legId = "L1";
        public LegRow row = LegRow.Auto;
        [Tooltip("Body-local foot slot. Moves with the spider. Raycast from here to find the next step.")]
        public Transform home;
        [Tooltip("IK goal. Stays world-locked on the ground while planted.")]
        public Transform target;
        public bool enabled = true;
    }

    [Header("Hierarchy")]
    [SerializeField] Transform footHomesRoot;
    [SerializeField] Transform worldTargetsRoot;

    [Header("Legs")]
    [SerializeField] LegSetup[] legs =
    {
        new() { legId = "L1", enabled = true },
        new() { legId = "L2", enabled = true },
        new() { legId = "L3", enabled = true },
        new() { legId = "R1", enabled = true },
        new() { legId = "R2", enabled = true },
        new() { legId = "R3", enabled = true }
    };

    [Header("Front legs (L1, R1)")]
    [SerializeField] LegGroupSettings frontLegs = new();

    [Header("Middle legs (L2, R2)")]
    [SerializeField] LegGroupSettings middleLegs = new();

    [Header("Back legs (L3, R3)")]
    [SerializeField] LegGroupSettings backLegs = new();

    [Header("Shared")]
    [SerializeField] float raycastHeight = 0.75f;
    [SerializeField] float raycastDistance = 2.5f;
    [SerializeField] LayerMask groundLayer = ~0;
    [SerializeField] int maxSimultaneousSteps = 2;
    [Tooltip("Body speed below this ignores forward bias and uses foot drift for landing direction.")]
    [SerializeField] float velocityMin = 0.04f;

    [Header("Footsteps")]
    [SerializeField] bool playFootsteps = true;
    [SerializeField] AudioClip[] stepClips;
    [SerializeField] float stepVolume = 0.28f;
    [SerializeField] float stepMinDistance = 0.4f;
    [SerializeField] float stepMaxDistance = 12f;
    [SerializeField] Vector2 stepPitchRange = new(0.92f, 1.08f);

    [Header("Gizmos")]
    [SerializeField] bool drawGizmos = true;
    [SerializeField] Color homeColor = new(0.2f, 0.85f, 1f, 0.9f);
    [SerializeField] Color plantedColor = new(0.3f, 1f, 0.35f, 0.9f);
    [SerializeField] Color desiredColor = new(1f, 0.85f, 0.2f, 0.9f);
    [SerializeField] Color landingColor = new(0.55f, 1f, 0.55f, 0.9f);
    [SerializeField] Color steppingColor = new(1f, 0.45f, 0.2f, 0.9f);
    [SerializeField] Color dragColor = new(1f, 0.25f, 0.25f, 0.85f);

    readonly List<SpiderLeg> _runtimeLegs = new();
    readonly List<SpiderLeg> _stepCandidates = new();
    bool _createdWorldTargetsRoot;
    Vector3 _lastBodyPosition;
    bool _hasLastBodyPosition;

    void OnValidate()
    {
        if (Application.isPlaying)
            return;

        if (footHomesRoot == null)
        {
            var existing = transform.Find("FootHomes");
            if (existing != null)
                footHomesRoot = existing;
        }

        if (legs == null)
            return;

        for (var i = 0; i < legs.Length; i++)
        {
            var setup = legs[i];
            if (string.IsNullOrWhiteSpace(setup.legId))
                continue;

            setup.target ??= FindDeepChild(transform, $"{setup.legId}_Target");
            if (setup.home == null && footHomesRoot != null)
                setup.home = footHomesRoot.Find($"{setup.legId}_Home");

            if (setup.home != null && footHomesRoot != null && !setup.home.IsChildOf(footHomesRoot))
                Debug.LogWarning(
                    $"{name}: {setup.legId} Home should be {setup.legId}_Home under FootHomes, not a leg bone.",
                    setup.home);
        }
    }

    void Awake()
    {
        EnsureFootHomesRoot();
        ResolveLegReferences();
        ReparentTargetsToWorldSpace();
        BuildRuntimeLegs();
    }

    void OnDestroy()
    {
        if (!_createdWorldTargetsRoot || worldTargetsRoot == null || !Application.isPlaying)
            return;

        Destroy(worldTargetsRoot.gameObject);
    }

    void OnEnable()
    {
        _lastBodyPosition = transform.position;
        _hasLastBodyPosition = true;
        InitializeLegs();
    }

    void LateUpdate()
    {
        var deltaTime = Time.deltaTime * SpellDrawSlowMotion.Scale;
        var bodyVelocity = Vector3.zero;
        if (_hasLastBodyPosition && deltaTime > 1e-5f)
            bodyVelocity = (transform.position - _lastBodyPosition) / deltaTime;
        bodyVelocity.y = 0f;
        _lastBodyPosition = transform.position;
        _hasLastBodyPosition = true;

        for (var i = 0; i < _runtimeLegs.Count; i++)
        {
            var leg = _runtimeLegs[i];
            leg.ApplySettings(GetGroupSettingsForRow(leg.Row));
            leg.SetBodyVelocity(bodyVelocity);
            leg.Tick(deltaTime);
        }

        var steppingCount = 0;
        for (var i = 0; i < _runtimeLegs.Count; i++)
        {
            if (_runtimeLegs[i].IsStepping)
                steppingCount++;
        }

        var stepSlots = maxSimultaneousSteps - steppingCount;
        if (stepSlots <= 0)
            return;

        _stepCandidates.Clear();
        for (var i = 0; i < _runtimeLegs.Count; i++)
        {
            var leg = _runtimeLegs[i];
            if (leg.IsStepping || !leg.WantsToStep)
                continue;

            _stepCandidates.Add(leg);
        }

        _stepCandidates.Sort(static (a, b) => b.DragDistance.CompareTo(a.DragDistance));

        for (var i = 0; i < _stepCandidates.Count && i < stepSlots; i++)
            _stepCandidates[i].TryBeginStep();
    }

    [ContextMenu("Snap Homes To Target Positions")]
    void SnapHomesToTargets()
    {
        EnsureFootHomesRoot();
        ResolveLegReferences();
        for (var i = 0; i < legs.Length; i++)
        {
            var setup = legs[i];
            if (setup.home == null || setup.target == null)
                continue;

            setup.home.position = setup.target.position;
            setup.home.rotation = setup.target.rotation;
        }
    }

    void EnsureFootHomesRoot()
    {
        if (footHomesRoot != null)
            return;

        var existing = transform.Find("FootHomes");
        if (existing != null)
        {
            footHomesRoot = existing;
            return;
        }

        var go = new GameObject("FootHomes");
        go.transform.SetParent(transform, false);
        footHomesRoot = go.transform;
    }

    void ReparentTargetsToWorldSpace()
    {
        EnsureWorldTargetsRoot();

        for (var i = 0; i < legs.Length; i++)
        {
            var target = legs[i].target;
            if (target == null || target.parent == worldTargetsRoot)
                continue;

            target.SetParent(worldTargetsRoot, true);
        }
    }

    void EnsureWorldTargetsRoot()
    {
        if (worldTargetsRoot != null)
            return;

        var existing = transform.Find("FootTargetsWorld");
        if (existing != null)
        {
            worldTargetsRoot = existing;
            return;
        }

        var go = new GameObject($"{name}_FootTargetsWorld");
        go.transform.SetParent(null);
        worldTargetsRoot = go.transform;
        _createdWorldTargetsRoot = true;
    }

    void ResolveLegReferences()
    {
        for (var i = 0; i < legs.Length; i++)
        {
            var setup = legs[i];
            if (string.IsNullOrWhiteSpace(setup.legId))
                continue;

            setup.target ??= FindDeepChild(transform, $"{setup.legId}_Target");
            if (setup.home == null)
                setup.home = EnsureHomeTransform(setup.legId, setup.target);
        }
    }

    Transform EnsureHomeTransform(string legId, Transform target)
    {
        var homeName = $"{legId}_Home";
        var existing = footHomesRoot.Find(homeName);
        if (existing != null)
            return existing;

        var homeGo = new GameObject(homeName);
        homeGo.transform.SetParent(footHomesRoot, false);

        if (target != null)
        {
            homeGo.transform.position = target.position;
            homeGo.transform.rotation = target.rotation;
        }

        return homeGo.transform;
    }

    void BuildRuntimeLegs()
    {
        _runtimeLegs.Clear();

        for (var i = 0; i < legs.Length; i++)
        {
            var setup = legs[i];
            if (!setup.enabled || setup.home == null || setup.target == null)
                continue;

            var row = ResolveRow(setup);
            var leg = new SpiderLeg(
                setup.legId,
                row,
                setup.home,
                setup.target,
                raycastHeight,
                raycastDistance,
                groundLayer,
                velocityMin);
            leg.ApplySettings(GetGroupSettingsForRow(row));
            leg.SetStepLandedCallback(PlayFootstepSound);
            _runtimeLegs.Add(leg);
        }
    }

    void PlayFootstepSound(Vector3 worldPosition)
    {
        if (!playFootsteps || stepClips == null || stepClips.Length == 0)
            return;

        AudioClip clip = null;
        for (var attempt = 0; attempt < stepClips.Length; attempt++)
        {
            var candidate = stepClips[UnityEngine.Random.Range(0, stepClips.Length)];
            if (candidate != null)
            {
                clip = candidate;
                break;
            }
        }

        if (clip == null)
            return;

        PlaySpatialOneShot(
            clip,
            worldPosition,
            stepVolume,
            stepMinDistance,
            stepMaxDistance,
            stepPitchRange);
    }

    static void PlaySpatialOneShot(
        AudioClip clip,
        Vector3 position,
        float volume,
        float minDistance,
        float maxDistance,
        Vector2 pitchRange)
    {
        var go = new GameObject("SpiderFootstepAudio");
        go.transform.position = position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = volume;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;

        var pitch = SpellDrawSlowMotionAudio.ConfigureSpatialOneShot(go, source, pitchRange);
        source.Play();

        Destroy(go, SpellDrawSlowMotionAudio.OneShotLifetime(clip, pitch));
    }

    LegGroupSettings GetGroupSettingsForRow(LegRow row)
    {
        return row switch
        {
            LegRow.Front => frontLegs,
            LegRow.Middle => middleLegs,
            LegRow.Back => backLegs,
            _ => frontLegs
        };
    }

    LegGroupSettings GetGroupSettings(LegSetup setup) => GetGroupSettingsForRow(ResolveRow(setup));

    LegRow ResolveRow(LegSetup setup)
    {
        if (setup.row != LegRow.Auto)
            return setup.row;

        return ResolveRowFromLegId(setup.legId);
    }

    static LegRow ResolveRowFromLegId(string legId)
    {
        if (string.IsNullOrEmpty(legId))
            return LegRow.Front;

        return legId[^1] switch
        {
            '1' => LegRow.Front,
            '2' => LegRow.Middle,
            '3' => LegRow.Back,
            _ => LegRow.Front
        };
    }

    void InitializeLegs()
    {
        for (var i = 0; i < _runtimeLegs.Count; i++)
            _runtimeLegs[i].Initialize();
    }

    static Transform FindDeepChild(Transform parent, string name)
    {
        if (parent.name == name)
            return parent;

        for (var i = 0; i < parent.childCount; i++)
        {
            var found = FindDeepChild(parent.GetChild(i), name);
            if (found != null)
                return found;
        }

        return null;
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos)
            return;

        DrawAllGizmos();
    }

    void DrawAllGizmos()
    {
        if (_runtimeLegs.Count == 0)
        {
            for (var i = 0; i < legs.Length; i++)
            {
                var setup = legs[i];
                if (setup.home == null)
                    continue;

                DrawHomePreview(setup.home.position, GetGroupSettings(setup).stepDistance);
            }

            return;
        }

        for (var i = 0; i < _runtimeLegs.Count; i++)
            DrawLegGizmos(_runtimeLegs[i].GetGizmoData());
    }

    float MarkerRadius(float stepDistance, float scale) =>
        Mathf.Max(0.06f, stepDistance * scale);

    void DrawHomePreview(Vector3 homePos, float stepDistance)
    {
        var homeRadius = MarkerRadius(stepDistance, 0.12f);
        var landingRadius = MarkerRadius(stepDistance, 0.15f);

        Gizmos.color = homeColor;
        Gizmos.DrawWireSphere(homePos, homeRadius);

        var origin = homePos + Vector3.up * raycastHeight;
        Gizmos.color = desiredColor;
        Gizmos.DrawLine(origin, origin + Vector3.down * raycastDistance);

        if (Physics.Raycast(
                origin,
                Vector3.down,
                out var hit,
                raycastHeight + raycastDistance,
                groundLayer,
                QueryTriggerInteraction.Ignore))
        {
            Gizmos.color = desiredColor;
            Gizmos.DrawWireSphere(hit.point, stepDistance);
            Gizmos.DrawSphere(hit.point, landingRadius * 0.35f);
        }
    }

    static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    void DrawLegGizmos(SpiderLegGizmoData data)
    {
        var homeRadius = MarkerRadius(data.StepDistance, 0.12f);
        var plantedRadius = MarkerRadius(data.StepDistance, 0.15f);
        var landingRadius = MarkerRadius(data.StepDistance, 0.15f);

        Gizmos.color = homeColor;
        Gizmos.DrawWireSphere(data.HomePosition, homeRadius);

        Gizmos.color = desiredColor;
        Gizmos.DrawLine(data.HomePosition, data.DesiredGround);

        if (data.HasGroundHit)
        {
            Gizmos.color = desiredColor;
            Gizmos.DrawWireSphere(data.DesiredGround, data.StepDistance);
            Gizmos.DrawSphere(data.DesiredGround, landingRadius * 0.35f);
        }

        Gizmos.color = data.Stepping ? steppingColor : plantedColor;
        Gizmos.DrawWireSphere(data.PlantedPosition, plantedRadius);
        Gizmos.DrawLine(data.PlantedPosition, data.TargetPosition);

        if (!data.Stepping && data.DragDistance > 0.01f)
        {
            Gizmos.color = dragColor;
            Gizmos.DrawLine(data.PlantedPosition, data.DesiredGround);
        }

        if (!data.Stepping && data.DragDistance > data.StepDistance)
        {
            Gizmos.color = landingColor;
            Gizmos.DrawWireSphere(data.StepLanding, landingRadius);
            Gizmos.DrawLine(data.DesiredGround, data.StepLanding);

            if (data.LandingForwardOffset > 0.01f && TryGetWalkDir(data, out var walkDir))
            {
                Gizmos.color = steppingColor;
                Gizmos.DrawWireSphere(
                    data.DesiredGround + walkDir * data.StepDistance,
                    landingRadius * 0.5f);
            }
        }
    }

    static bool TryGetWalkDir(SpiderLegGizmoData data, out Vector3 walkDir)
    {
        var delta = data.StepLanding - data.DesiredGround;
        delta.y = 0f;
        if (delta.sqrMagnitude < 1e-6f)
        {
            walkDir = default;
            return false;
        }

        walkDir = delta.normalized;
        return true;
    }
}
