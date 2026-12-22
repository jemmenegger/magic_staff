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
    [SerializeField] float speed = 10f;
    [SerializeField] float maxRange = 35f;
    [Tooltip("Invisible hit volume — increase to make impacts easier to land.")]
    [SerializeField] float hitProbeRadius = 0.6f;
    [SerializeField] float hitSkinOffset = 0.008f;
    [SerializeField] LayerMask hitMask = ~0;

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
            var impactPoint = origin + direction * maxRange;
            var impactNormal = Vector3.up;

            while (!stuck && traveled < maxRange)
            {
                var step = Mathf.Min(speed * Time.deltaTime, maxRange - traveled);

                if (Physics.SphereCast(
                        position,
                        hitProbeRadius,
                        direction,
                        out var hit,
                        step,
                        hitMask,
                        QueryTriggerInteraction.Ignore))
                {
                    if (IsValidImpactCollider(hit.collider))
                    {
                        ResolveImpact(hit, ref impactPoint, ref impactNormal);
                        impactPoint += impactNormal * hitSkinOffset;
                        stuck = true;
                        break;
                    }

                    var skip = hit.distance + 0.02f;
                    if (skip <= 1e-4f)
                        break;

                    traveled += skip;
                    position = origin + direction * traveled;
                    continue;
                }

                traveled += step;
                position = origin + direction * traveled;
                yield return null;
            }

            if (stuck)
                PlaySummonAtImpact(kind, impactPoint, impactNormal, result);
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

    void PlaySummonAtImpact(StaffSummonKind kind, Vector3 impactPoint, Vector3 impactNormal,
        System.Action<int, string> result)
    {
        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                if (eclipseStrike != null)
                    eclipseStrike.PlayStrike(impactPoint, impactNormal, result: result);
                else
                    result?.Invoke(-1, "eclipse_effect_unavailable");
                break;
            case StaffSummonKind.SpiralAstral:
                if (astralImplosion != null)
                    astralImplosion.PlayImplosion(impactPoint, result: result);
                else
                    result?.Invoke(-1, "astral_effect_unavailable");
                break;
        }
    }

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
