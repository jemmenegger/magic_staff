using System.Collections;
using UnityEngine;

/// <summary>
/// After a summon shape completes, waits briefly then fires a marker projectile
/// from the crystal. It sticks where it hits (or at max range).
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
    [SerializeField] float stickLifetime = 3f;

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

    [Header("Projectile")]
    [SerializeField] float speed = 10f;
    [SerializeField] float maxRange = 35f;
    [SerializeField] float markerRadius = 0.012f;
    [Tooltip("Physics probe radius — larger than the visible marker so spiders and floor are easier to hit.")]
    [SerializeField] float hitProbeRadius = 0.18f;
    [SerializeField] float hitSkinOffset = 0.008f;
    [SerializeField] LayerMask hitMask = ~0;

    [Header("Look — infinity")]
    [SerializeField] Color circleColor = new(0.55f, 0.92f, 1f, 0.55f);
    [SerializeField] Color circleEclipseColor = new(1f, 0.35f, 0.14f, 0.6f);

    [Header("Look — spiral")]
    [SerializeField] Color spiralColor = new(0.5f, 0.95f, 0.72f, 0.55f);
    [SerializeField] Color spiralAstralColor = new(0.82f, 0.38f, 1f, 0.65f);

    Material _markerMaterial;
    AudioSource _chargeAudio;
    Coroutine _fireRoutine;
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

        EnsureMarkerMaterial();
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
            StopCoroutine(_fireRoutine);
            StopChargeHaptics();
        }

        _fireRoutine = StartCoroutine(FireRoutine(kind));
        PulseCastConfirmHaptic();
    }

    IEnumerator FireRoutine(StaffSummonKind kind)
    {
        try
        {
            if (launchPoint == null)
                yield break;

            PlayChargeSound();

            if (chargeDelay > 0f)
                yield return ChargeWindUpRoutine();

            PulseReleaseHaptic();

            var direction = GetLaunchDirection();
            if (direction.sqrMagnitude < 1e-6f)
                yield break;

            var projectile = CreateMarkerVisual(kind);
            var origin = launchPoint.position;
            projectile.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(direction));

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
                        projectile.transform.position = impactPoint + impactNormal * hitSkinOffset;
                        stuck = true;
                        break;
                    }

                    var skip = hit.distance + 0.02f;
                    if (skip <= 1e-4f)
                        break;

                    traveled += skip;
                    position = origin + direction * traveled;
                    projectile.transform.position = position;
                    continue;
                }

                traveled += step;
                position = origin + direction * traveled;
                projectile.transform.position = position;
                yield return null;
            }

            if (!stuck)
                projectile.transform.position = impactPoint;

            if (stuck)
                PlaySummonAtImpact(kind, impactPoint, impactNormal);

            StartCoroutine(DespawnAfterDelay(projectile, stickLifetime));
        }
        finally
        {
            StopChargeHaptics();
            _fireRoutine = null;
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

    IEnumerator DespawnAfterDelay(GameObject projectile, float delay)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        if (projectile != null)
            Destroy(projectile);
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

    GameObject CreateMarkerVisual(StaffSummonKind kind)
    {
        EnsureMarkerMaterial();

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = kind switch
        {
            StaffSummonKind.InfinityEclipse => "SummonMarker_Eclipse",
            StaffSummonKind.SpiralAstral => "SummonMarker_Astral",
            StaffSummonKind.Spiral => "SummonMarker_Spiral",
            _ => "SummonMarker"
        };
        go.transform.localScale = Vector3.one * (markerRadius * 2f);

        var collider = go.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);

        var renderer = go.GetComponent<Renderer>();
        var mat = new Material(_markerMaterial);
        var color = GetColorForKind(kind);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", new Color(color.r * 2f, color.g * 2f, color.b * 2f, color.a));
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);
        renderer.material = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        return go;
    }

    Color GetColorForKind(StaffSummonKind kind)
    {
        return kind switch
        {
            StaffSummonKind.InfinityEclipse => circleEclipseColor,
            StaffSummonKind.Spiral => spiralColor,
            StaffSummonKind.SpiralAstral => spiralAstralColor,
            _ => circleColor
        };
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

    void PlaySummonAtImpact(StaffSummonKind kind, Vector3 impactPoint, Vector3 impactNormal)
    {
        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                eclipseStrike?.PlayStrike(impactPoint, impactNormal);
                break;
            case StaffSummonKind.SpiralAstral:
                astralImplosion?.PlayImplosion(impactPoint);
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

    void EnsureMarkerMaterial()
    {
        if (_markerMaterial != null)
            return;

        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        _markerMaterial = new Material(shader);
        if (_markerMaterial.HasProperty("_Surface"))
            _markerMaterial.SetFloat("_Surface", 1f);
        if (_markerMaterial.HasProperty("_Blend"))
            _markerMaterial.SetFloat("_Blend", 1f);
    }
}
