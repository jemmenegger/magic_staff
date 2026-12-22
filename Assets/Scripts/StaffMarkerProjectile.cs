using System.Collections;
using UnityEngine;

/// <summary>
/// After a summon shape completes, waits briefly then raycasts an invisible probe
/// from the crystal. Lightning or implosion plays where it hits.
/// </summary>
public class StaffMarkerProjectile : MonoBehaviour
{
    const OVRInput.Controller ChargeController = OVRInput.Controller.RTouch;
    [Header("References")]
    [SerializeField] Transform launchPoint;
    [SerializeField] Transform aimReference;
    [SerializeField] StaffEclipseLightningStrike eclipseStrike;
    [SerializeField] StaffAstralImplosion astralImplosion;

    [Header("Timing")]
    [SerializeField] float chargeDelay = 2.3f;

    [Header("Audio")]
    [SerializeField] AudioClip chargeClip;
    [SerializeField] float chargeVolume = 0.85f;

    [Header("Charge haptics (right controller)")]
    [SerializeField] float minHapticAmplitude = 0.06f;
    [SerializeField] float maxHapticAmplitude = 1f;
    [SerializeField] float minHapticFrequency = 0.35f;
    [SerializeField] float maxHapticFrequency = 0.95f;
    [SerializeField] float hapticRampExponent = 2.6f;
    [SerializeField] float releaseHapticAmplitude = 1f;
    [SerializeField] float releaseHapticDuration = 0.12f;
    [SerializeField] float castConfirmHapticAmplitude = 0.5f;
    [SerializeField] float castConfirmHapticDuration = 0.05f;

    [Header("Probe")]
    [SerializeField] float speed = 24f;
    [SerializeField] float maxRange = 52f;
    [Tooltip("Invisible hit volume — increase to make impacts easier to land.")]
    [SerializeField] float hitProbeRadius = 0.6f;
    [SerializeField] float hitSkinOffset = 0.008f;
    [SerializeField] LayerMask hitMask = ~0;

    readonly RaycastHit[] _probeHits = new RaycastHit[16];
    readonly RaycastHit[] _rayHits = new RaycastHit[16];

    AudioSource _chargeAudio;
    Coroutine _fireRoutine;
    System.Action<int, string> _markerResult;
    Coroutine _releaseHapticRoutine;
    Coroutine _castConfirmHapticRoutine;

    void OnDisable()
    {
        StopChargeHaptics();
    }

    void Awake()
    {
        if (launchPoint == null)
            launchPoint = FindTransform("CrystalTip", "StaffTop");

        if (aimReference == null)
            aimReference = FindTransform("ShaftGrip_Upper", "ShaftGrip_Handle");

        if (eclipseStrike == null)
            eclipseStrike = GetComponent<StaffEclipseLightningStrike>();

        if (astralImplosion == null)
            astralImplosion = GetComponent<StaffAstralImplosion>();

        EnsureChargeAudio();
        if (chargeClip != null && chargeClip.loadState == AudioDataLoadState.Unloaded)
            chargeClip.LoadAudioData();
    }

    Transform FindTransform(params string[] names)
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            foreach (var name in names)
            {
                if (t.name == name)
                    return t;
            }
        }

        return null;
    }

    public event System.Action<StaffSummonKind> SpellImpacted;

    public void Fire(StaffSummonKind kind)
    {
        if (_fireRoutine != null)
        {
            _markerResult?.Invoke(-1, "superseded_marker");
            StopCoroutine(_fireRoutine);
            StopChargeHaptics();
        }

        var result = StaffTrialTelemetry.RecordRitualRelease(kind);
        _markerResult = result;
        _fireRoutine = StartCoroutine(FireRoutine(kind, result));
        PulseCastConfirmHaptic();
    }

    IEnumerator FireRoutine(StaffSummonKind kind, System.Action<int, string> result)
    {
        try
        {
            if (launchPoint == null)
            {
                result?.Invoke(-1, "no_launch_point");
                yield break;
            }

            PlayChargeSound();

            if (chargeDelay > 0f)
                yield return ChargeWindUpRoutine();

            PulseReleaseHaptic();

            var direction = GetLaunchDirection();
            if (direction.sqrMagnitude < 1e-6f)
            {
                result?.Invoke(-1, "invalid_launch_direction");
                yield break;
            }

            var origin = launchPoint.position;
            var position = origin;
            var traveled = 0f;
            var stuck = false;
            var boundaryImpact = false;
            var impactPoint = origin + direction * maxRange;
            var impactNormal = Vector3.up;
            var boundaryLayer = LayerMask.NameToLayer(StaffSpellBoundary.LayerName);
            var boundaryMask = boundaryLayer >= 0 ? 1 << boundaryLayer : 0;

            while (!stuck && traveled < maxRange)
            {
                var step = Mathf.Min(speed * Time.deltaTime, maxRange - traveled);

                var hitSolid = TryGetSolidImpact(position, direction, step, out var hit);
                var boundaryDistance = hitSolid ? hit.distance : step;
                if (TryGetBoundaryImpact(position, direction, boundaryDistance, boundaryMask, out var boundaryPoint))
                {
                    impactPoint = boundaryPoint;
                    boundaryImpact = true;
                    stuck = true;
                    break;
                }

                if (hitSolid)
                {
                    ResolveImpact(hit, ref impactPoint, ref impactNormal);
                    impactPoint += impactNormal * hitSkinOffset;
                    stuck = true;
                    break;
                }

                traveled += step;
                position = origin + direction * traveled;
                yield return null;
            }

            if (stuck)
                PlaySummonAtImpact(kind, impactPoint, impactNormal, boundaryImpact, result);
            else
                result?.Invoke(0, "marker_missed_environment");
        }
        finally
        {
            StopChargeHaptics();
            _fireRoutine = null;
            _markerResult = null;
        }
    }

    bool TryGetSolidImpact(Vector3 position, Vector3 direction, float distance, out RaycastHit closest)
    {
        // Let the wide probe catch targets without grazing the rising terrain below a level cast.
        closest = default;
        var probeCount = Physics.SphereCastNonAlloc(position, hitProbeRadius, direction, _probeHits, distance,
            hitMask, QueryTriggerInteraction.Ignore);
        var probes = _probeHits;
        if (probeCount == probes.Length)
        {
            probes = Physics.SphereCastAll(position, hitProbeRadius, direction, distance, hitMask,
                QueryTriggerInteraction.Ignore);
            probeCount = probes.Length;
        }

        float nearest = float.PositiveInfinity;
        for (int i = 0; i < probeCount; i++)
        {
            var hit = probes[i];
            if (hit.distance >= nearest || hit.collider is TerrainCollider || !IsValidImpactCollider(hit.collider))
                continue;
            nearest = hit.distance;
            closest = hit;
        }

        var rayCount = Physics.RaycastNonAlloc(position, direction, _rayHits, Mathf.Min(distance, nearest),
            hitMask, QueryTriggerInteraction.Ignore);
        var rays = _rayHits;
        if (rayCount == rays.Length)
        {
            rays = Physics.RaycastAll(position, direction, Mathf.Min(distance, nearest), hitMask,
                QueryTriggerInteraction.Ignore);
            rayCount = rays.Length;
        }

        for (int i = 0; i < rayCount; i++)
        {
            var hit = rays[i];
            if (hit.distance >= nearest || hit.collider is not TerrainCollider)
                continue;
            nearest = hit.distance;
            closest = hit;
        }

        return closest.collider != null;
    }

    bool TryGetBoundaryImpact(Vector3 position, Vector3 direction, float distance, int mask, out Vector3 point)
    {
        point = default;
        if (mask == 0 ||
            !Physics.SphereCast(position, hitProbeRadius, direction, out var hit, distance, mask, QueryTriggerInteraction.Collide) ||
            !hit.collider.TryGetComponent<StaffSpellBoundary>(out var boundary) ||
            !boundary.isActiveAndEnabled)
            return false;

        point = boundary.ResolveImpactPoint(hit.point);
        return true;
    }

    IEnumerator ChargeWindUpRoutine()
    {
        var elapsed = 0f;
        while (elapsed < chargeDelay)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.Clamp01(elapsed / chargeDelay);
            var ramp = Mathf.Pow(t, hapticRampExponent);
            var amplitude = Mathf.Lerp(minHapticAmplitude, maxHapticAmplitude, ramp);
            var frequency = Mathf.Lerp(minHapticFrequency, maxHapticFrequency, ramp);
            SetRightHaptic(frequency, amplitude);
            yield return null;
        }

        StopChargeHaptics();
    }

    void PulseCastConfirmHaptic()
    {
        if (_castConfirmHapticRoutine != null)
            StopCoroutine(_castConfirmHapticRoutine);

        _castConfirmHapticRoutine = StartCoroutine(CastConfirmHapticRoutine());
    }

    IEnumerator CastConfirmHapticRoutine()
    {
        SetRightHaptic(maxHapticFrequency * 0.75f, castConfirmHapticAmplitude);
        yield return new WaitForSeconds(castConfirmHapticDuration);
        OVRInput.SetControllerVibration(0f, 0f, ChargeController);
        _castConfirmHapticRoutine = null;
    }

    void PulseReleaseHaptic()
    {
        if (_releaseHapticRoutine != null)
            StopCoroutine(_releaseHapticRoutine);

        _releaseHapticRoutine = StartCoroutine(ReleaseHapticRoutine());
    }

    IEnumerator ReleaseHapticRoutine()
    {
        SetRightHaptic(maxHapticFrequency, releaseHapticAmplitude);
        yield return new WaitForSeconds(releaseHapticDuration);
        StopChargeHaptics();
        _releaseHapticRoutine = null;
    }

    static void SetRightHaptic(float frequency, float amplitude)
    {
        if ((OVRInput.GetConnectedControllers() & ChargeController) == 0)
            return;

        OVRInput.SetControllerVibration(frequency, amplitude, ChargeController);
    }

    void StopChargeHaptics()
    {
        if (_releaseHapticRoutine != null)
        {
            StopCoroutine(_releaseHapticRoutine);
            _releaseHapticRoutine = null;
        }

        if (_castConfirmHapticRoutine != null)
        {
            StopCoroutine(_castConfirmHapticRoutine);
            _castConfirmHapticRoutine = null;
        }

        OVRInput.SetControllerVibration(0f, 0f, ChargeController);
    }

    Vector3 GetLaunchDirection()
    {
        if (launchPoint != null && aimReference != null)
        {
            var dir = launchPoint.position - aimReference.position;
            if (dir.sqrMagnitude > 1e-6f)
                return dir.normalized;
        }

        return launchPoint != null ? launchPoint.forward : transform.forward;
    }

    bool IsValidImpactCollider(Collider collider)
    {
        if (collider == null)
            return false;

        if (IsIgnoredCollider(collider.transform))
            return false;

        return true;
    }

    void ResolveImpact(RaycastHit hit, ref Vector3 impactPoint, ref Vector3 impactNormal)
    {
        impactPoint = hit.point;
        impactNormal = hit.normal.sqrMagnitude > 1e-6f ? hit.normal : -GetLaunchDirection();

        var spider = hit.collider.GetComponentInParent<SpiderEnemy>();
        if (spider == null || spider.IsDead)
            return;

        var bodyCollider = spider.GetComponent<Collider>();
        if (bodyCollider == null)
            return;

        impactPoint = bodyCollider.ClosestPoint(hit.point);
        impactNormal = (hit.point - impactPoint).sqrMagnitude > 1e-6f
            ? (hit.point - impactPoint).normalized
            : impactNormal;
    }

    void PlaySummonAtImpact(StaffSummonKind kind, Vector3 impactPoint, Vector3 impactNormal, bool boundaryImpact,
        System.Action<int, string> result)
    {
        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                if (eclipseStrike != null)
                    eclipseStrike.PlayStrike(impactPoint, impactNormal, NotifyEclipseImpact, impactHeightResolved: boundaryImpact, result: result);
                else
                    result?.Invoke(-1, "eclipse_effect_unavailable");
                break;
            case StaffSummonKind.SpiralAstral:
                if (astralImplosion != null)
                    astralImplosion.PlayImplosion(impactPoint, impactHeightResolved: boundaryImpact, result: result);
                else
                    result?.Invoke(-1, "astral_effect_unavailable");
                SpellImpacted?.Invoke(kind);
                break;
        }
    }

    void NotifyEclipseImpact() => SpellImpacted?.Invoke(StaffSummonKind.InfinityEclipse);

    bool IsIgnoredCollider(Transform target)
    {
        if (target == null)
            return false;

        return target == transform || target.IsChildOf(transform);
    }

    void EnsureChargeAudio()
    {
        if (_chargeAudio != null)
            return;

        _chargeAudio = gameObject.AddComponent<AudioSource>();
        _chargeAudio.playOnAwake = false;
        _chargeAudio.spatialBlend = 0.65f;
        _chargeAudio.minDistance = 0.08f;
        _chargeAudio.maxDistance = 12f;
        _chargeAudio.rolloffMode = AudioRolloffMode.Linear;
        _chargeAudio.dopplerLevel = 0f;
    }

    void PlayChargeSound()
    {
        if (chargeClip == null)
            return;

        EnsureChargeAudio();
        _chargeAudio.Stop();
        _chargeAudio.clip = chargeClip;
        _chargeAudio.volume = chargeVolume;
        _chargeAudio.Play();
    }
}
