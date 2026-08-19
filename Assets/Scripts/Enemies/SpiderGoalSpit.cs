using System.Collections;
using UnityEngine;

/// <summary>
/// When the spider reaches its walk goal, it settles to a halt and spits a glowing crystal
/// along a precomputed arc toward a target point.
/// </summary>
public class SpiderGoalSpit : MonoBehaviour
{
    [Header("Origin")]
    [SerializeField] Transform spitOrigin;
    [SerializeField] Vector3 spitOriginLocal = new(0f, 0.1f, 0.24f);

    [Header("Settle")]
    [SerializeField] float legSettleSeconds = 0.32f;
    [SerializeField] float faceTargetSpeed = 6f;

    [Header("Spit")]
    [SerializeField] float spitInterval = 2.1f;
    [SerializeField] float spitWindUpSeconds = 0.18f;
    [SerializeField] float spitSpeed = 7.5f;
    [SerializeField] float spitRadius = 0.045f;
    [SerializeField] float spitMaxRange = 14f;
    [SerializeField] float spitLifetime = 1.6f;
    [Tooltip("Peak height of the arc as a fraction of horizontal travel distance.")]
    [SerializeField] float arcHeightFactor = 0.24f;
    [SerializeField] float minArcHeight = 0.35f;
    [SerializeField] Color spitColor = new(0.48f, 0.96f, 0.82f, 0.72f);
    [SerializeField] float crystalEmissionBoost = 2.1f;
    [Tooltip("Scale spit size with the spider's world scale (small spiders shoot smaller crystals).")]
    [SerializeField] bool scaleProjectileWithSpider = true;
    [SerializeField] float smallSpiderScaleThreshold = 0.92f;
    [SerializeField] float largeSpiderScaleThreshold = 1.15f;

    [Header("Audio")]
    [SerializeField] AudioClip[] spitClips;
    [SerializeField] float spitVolume = 0.17f;
    [SerializeField] float spitMinDistance = 0.8f;
    [SerializeField] float spitMaxDistance = 18f;
    [SerializeField] Vector2 spitPitchRange = new(0.94f, 1.06f);

    WalkAlongPath _pathWalk;
    WalkToTarget _targetWalk;
    SpiderEnemy _spider;
    SpiderLegController _legs;
    SpiderIdleBoneWiggle _idleWiggle;
    Vector3 _spitTarget;
    bool _configured;
    bool _halted;
    Coroutine _spitLoopRoutine;
    Material _spitMaterial;

    public void Configure(WalkAlongPath pathWalk, WalkToTarget targetWalk, Vector3 spitTargetWorld)
    {
        Unsubscribe();
        _pathWalk = pathWalk;
        _targetWalk = targetWalk;
        _spitTarget = spitTargetWorld;
        _configured = true;
        _halted = false;

        if (_pathWalk != null)
            _pathWalk.OnReachedEnd += HandleReachedGoal;
        if (_targetWalk != null)
            _targetWalk.OnReachedGoal += HandleReachedGoal;

        if (_pathWalk != null && _pathWalk.HasReachedEnd)
            HandleReachedGoal();
        else if (_targetWalk != null && _targetWalk.HasReachedGoal)
            HandleReachedGoal();
    }

    void Awake()
    {
        _spider = GetComponent<SpiderEnemy>();
        _legs = GetComponent<SpiderLegController>();
        _idleWiggle = GetComponent<SpiderIdleBoneWiggle>();
        EnsureSpitOrigin();
        PreloadSpitClips();
        ApplySpiderScaleToSpit();
    }

    void ApplySpiderScaleToSpit()
    {
        if (!scaleProjectileWithSpider)
            return;

        var scale = Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);

        if (scale < smallSpiderScaleThreshold)
        {
            spitRadius *= scale;
            minArcHeight *= scale;
            return;
        }

        if (scale <= largeSpiderScaleThreshold)
            return;

        spitRadius *= scale;
        minArcHeight *= scale;
        spitSpeed /= Mathf.Sqrt(scale);
    }

    void OnDestroy()
    {
        Unsubscribe();
    }

    void Unsubscribe()
    {
        if (_pathWalk != null)
            _pathWalk.OnReachedEnd -= HandleReachedGoal;
        if (_targetWalk != null)
            _targetWalk.OnReachedGoal -= HandleReachedGoal;
    }

    void EnsureSpitOrigin()
    {
        if (spitOrigin != null)
            return;

        var go = new GameObject("SpitOrigin");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = spitOriginLocal;
        spitOrigin = go.transform;
    }

    void HandleReachedGoal()
    {
        if (!_configured || _halted || (_spider != null && _spider.IsDead))
            return;

        _halted = true;
        StartCoroutine(HaltAndSpitRoutine());
    }

    IEnumerator HaltAndSpitRoutine()
    {
        if (_pathWalk != null)
            _pathWalk.SetMovementSuspended(true);
        if (_targetWalk != null)
            _targetWalk.enabled = false;

        if (legSettleSeconds > 0f)
            yield return new WaitForSeconds(legSettleSeconds);

        if (_spider != null && _spider.IsDead)
            yield break;

        if (_legs != null)
            _legs.enabled = false;
        if (_idleWiggle != null)
            _idleWiggle.enabled = false;

        FaceTarget();

        if (_spitLoopRoutine != null)
            StopCoroutine(_spitLoopRoutine);

        _spitLoopRoutine = StartCoroutine(SpitLoopRoutine());
    }

    void FaceTarget()
    {
        var flat = _spitTarget - transform.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
    }

    IEnumerator SpitLoopRoutine()
    {
        yield return new WaitForSeconds(spitWindUpSeconds);

        while (enabled && (_spider == null || !_spider.IsDead))
        {
            FaceTowardTarget();
            yield return SpitOnceRoutine();
            yield return new WaitForSeconds(Mathf.Max(spitInterval, 0.05f));
        }
    }

    void FaceTowardTarget()
    {
        var flat = _spitTarget - transform.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        var desired = Quaternion.LookRotation(flat.normalized, Vector3.up);
        transform.rotation = Quaternion.Slerp(
            transform.rotation,
            desired,
            faceTargetSpeed * Time.deltaTime * SpellDrawSlowMotion.Scale);
    }

    IEnumerator SpitOnceRoutine()
    {
        EnsureSpitOrigin();
        if (spitOrigin == null)
            yield break;

        var origin = spitOrigin.position;
        var target = _spitTarget;
        var toTarget = target - origin;
        if (toTarget.sqrMagnitude < 1e-6f)
            target = origin + transform.forward * 2f;

        var distance = Vector3.Distance(origin, target);
        if (distance > spitMaxRange)
            target = origin + (target - origin).normalized * spitMaxRange;

        PlaySpitSound(origin);

        var projectile = CreateSpitVisual();
        var control = ComputeArcControlPoint(origin, target);
        var arcLength = EstimateQuadraticBezierLength(origin, control, target);
        var flightDuration = arcLength / Mathf.Max(spitSpeed, 0.01f);
        var elapsed = 0f;

        projectile.transform.SetPositionAndRotation(origin, Quaternion.LookRotation((control - origin).normalized));

        while (elapsed < flightDuration)
        {
            if (_spider != null && _spider.IsDead)
            {
                Destroy(projectile);
                yield break;
            }

            elapsed += Time.deltaTime * SpellDrawSlowMotion.Scale;
            var t = Mathf.Clamp01(elapsed / flightDuration);
            var position = EvaluateQuadraticBezier(origin, control, target, t);
            projectile.transform.position = position;

            var lookAheadT = Mathf.Clamp01(t + 0.04f);
            var ahead = EvaluateQuadraticBezier(origin, control, target, lookAheadT);
            var velocity = ahead - position;
            if (velocity.sqrMagnitude > 1e-6f)
                projectile.transform.rotation = Quaternion.LookRotation(velocity.normalized);

            yield return null;
        }

        projectile.transform.position = target;
        Destroy(projectile, spitLifetime);
    }

    Vector3 ComputeArcControlPoint(Vector3 origin, Vector3 target)
    {
        var midpoint = (origin + target) * 0.5f;
        var horizontal = target - origin;
        horizontal.y = 0f;
        var horizontalDistance = horizontal.magnitude;
        var lift = Mathf.Max(minArcHeight, horizontalDistance * arcHeightFactor);
        return midpoint + Vector3.up * lift;
    }

    static Vector3 EvaluateQuadraticBezier(Vector3 start, Vector3 control, Vector3 end, float t)
    {
        var u = 1f - t;
        return u * u * start + 2f * u * t * control + t * t * end;
    }

    static float EstimateQuadraticBezierLength(Vector3 start, Vector3 control, Vector3 end, int samples = 16)
    {
        var length = 0f;
        var previous = start;
        for (var i = 1; i <= samples; i++)
        {
            var t = i / (float)samples;
            var point = EvaluateQuadraticBezier(start, control, end, t);
            length += Vector3.Distance(previous, point);
            previous = point;
        }

        return length;
    }

    GameObject CreateSpitVisual()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "SpiderSpitCrystal";
        go.transform.localScale = Vector3.one * spitRadius * 2f;

        var collider = go.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);

        var renderer = go.GetComponent<Renderer>();
        if (renderer != null)
        {
            var mat = new Material(EnsureSpitMaterialTemplate());
            ApplyCrystalColor(mat);
            renderer.material = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        return go;
    }

    void ApplyCrystalColor(Material mat)
    {
        var emission = new Color(
            spitColor.r * crystalEmissionBoost,
            spitColor.g * crystalEmissionBoost,
            spitColor.b * crystalEmissionBoost,
            spitColor.a);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", emission);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", spitColor);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission);
        }
    }

    Material EnsureSpitMaterialTemplate()
    {
        if (_spitMaterial != null)
            return _spitMaterial;

        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        _spitMaterial = new Material(shader);
        if (_spitMaterial.HasProperty("_Surface"))
            _spitMaterial.SetFloat("_Surface", 1f);
        if (_spitMaterial.HasProperty("_Blend"))
            _spitMaterial.SetFloat("_Blend", 1f);

        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(_spitMaterial);
        return _spitMaterial;
    }

    void PreloadSpitClips()
    {
        if (spitClips == null)
            return;

        for (var i = 0; i < spitClips.Length; i++)
        {
            var clip = spitClips[i];
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }

    AudioClip PickRandomSpitClip()
    {
        if (spitClips == null || spitClips.Length == 0)
            return null;

        var start = UnityEngine.Random.Range(0, spitClips.Length);
        for (var i = 0; i < spitClips.Length; i++)
        {
            var clip = spitClips[(start + i) % spitClips.Length];
            if (clip != null)
                return clip;
        }

        return null;
    }

    void PlaySpitSound(Vector3 position)
    {
        var clip = PickRandomSpitClip();
        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        var go = new GameObject("SpiderSpitSfx");
        go.transform.position = position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = spitVolume;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = spitMinDistance;
        source.maxDistance = spitMaxDistance;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;

        var pitch = SpellDrawSlowMotionAudio.ConfigureSpatialOneShot(go, source, spitPitchRange);
        source.Play();

        Destroy(go, SpellDrawSlowMotionAudio.OneShotLifetime(clip, pitch, 0.1f));
    }
}
