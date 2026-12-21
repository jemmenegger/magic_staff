using System.Collections;
using UnityEngine;

/// <summary>
/// When the spider reaches its walk goal, it settles to a halt and spits a glowing crystal
/// along a precomputed arc toward a target point.
/// </summary>
[DefaultExecutionOrder(25)]
public class SpiderGoalSpit : MonoBehaviour
{
    [Header("Origin")]
    [SerializeField] Transform spitOrigin;
    [SerializeField] Vector3 spitOriginLocal = new(0f, 0.1f, 0.24f);

    [Header("Settle")]
    [SerializeField] float legSettleSeconds = 0.32f;
    [SerializeField] float faceTargetSpeed = 6f;
    [SerializeField] float spitSwayDegrees = 2.4f;
    [SerializeField] float spitSwaySpeed = 1.05f;
    [SerializeField] float spitBobAmount = 0.028f;

    [Header("Spit")]
    [SerializeField] float spitInterval = 2.1f;
    [SerializeField] float spitWindUpSeconds = 0.18f;
    [SerializeField] float spitSpeed = 14f;
    [SerializeField] float spitRadius = 0.045f;
    [Tooltip("Legacy cap — spits always fly to the configured target; speed scales up for long shots.")]
    [SerializeField] float spitMaxRange = 14f;
    [SerializeField] float spitLifetime = 1.6f;
    [Tooltip("Peak height of the arc as a fraction of horizontal travel distance.")]
    [SerializeField] float arcHeightFactor = 0.2f;
    [SerializeField] float minArcHeight = 0.32f;
    [SerializeField] Color spitColor = new(0.48f, 0.96f, 0.82f, 0.85f);
    [SerializeField] float crystalEmissionBoost = 5.6f;
    [Tooltip("Scale spit size with the spider's world scale (small spiders shoot smaller crystals).")]
    [SerializeField] bool scaleProjectileWithSpider = true;
    [SerializeField] float smallSpiderScaleThreshold = 0.92f;
    [SerializeField] float largeSpiderScaleThreshold = 1.15f;

    [Header("Spit trail")]
    [SerializeField] bool enableSpitTrail = true;
    [SerializeField] float trailLifetime = 0.16f;
    [SerializeField] float trailWidthScale = 1.45f;
    [SerializeField] [Range(0f, 1f)] float trailStartAlpha = 0.78f;
    [SerializeField] float trailEmissionBoost = 2.4f;

    [Header("Audio")]
    [SerializeField] AudioClip[] spitClips;
    [SerializeField] float spitVolume = 0.17f;
    [SerializeField] float spitMinDistance = 0.8f;
    [SerializeField] float spitMaxDistance = 18f;
    [SerializeField] Vector2 spitPitchRange = new(0.94f, 1.06f);

    [Header("Impact")]
    [SerializeField] AudioClip[] impactClips;
    [SerializeField] AudioClip[] magicEscapeClips;
    [SerializeField] float impactVolume = 0.95f;
    [SerializeField, Min(0f)] float impactPlaybackGain = 1.7f;
    [SerializeField, Min(0f)] float magicEscapeGain = 1f;
    [SerializeField] float impactMinDistance = 1.5f;
    [SerializeField] float impactMaxDistance = 48f;
    [Tooltip("Extra volume at long range so hits on the distant crystal stay audible.")]
    [SerializeField] float impactFarBoost = 1.55f;
    [Tooltip("Non-spatial mix played at the headset so crystal hits are always heard in VR.")]
    [SerializeField] float playerImpactMix = 0.28f;
    [SerializeField] Vector2 impactPitchRange = new(0.94f, 1.06f);

    WalkAlongPath _pathWalk;
    WalkToTarget _targetWalk;
    SpiderEnemy _spider;
    SpiderGoalLine _goalLine;
    SpiderLegController _legs;
    SpiderIdleBoneWiggle _idleWiggle;
    Vector3 _spitTarget;
    bool _configured;
    bool _shooting;
    float _swaySeed;
    float _swayPhase;
    Coroutine _spitLoopRoutine;
    Coroutine _beginShootingRoutine;
    Material _spitMaterial;
    Material _trailMaterial;

    public bool IsShooting => _shooting;

    public void Configure(WalkAlongPath pathWalk, WalkToTarget targetWalk, Vector3 spitTargetWorld, SpiderGoalLine goalLine = null)
    {
        Unsubscribe();
        _pathWalk = pathWalk;
        _targetWalk = targetWalk;
        _spitTarget = spitTargetWorld;
        _goalLine = goalLine;
        _configured = true;
        _shooting = false;

        _goalLine?.Register(this, _pathWalk, _targetWalk);

        if (_pathWalk != null)
        {
            _pathWalk.OnReachedEnd += HandleReachedGoal;
            _pathWalk.OnQueueHoldReduced += HandleQueueHoldReduced;
        }

        if (_targetWalk != null)
        {
            _targetWalk.OnReachedGoal += HandleReachedGoal;
            _targetWalk.OnQueueHoldReduced += HandleQueueHoldReduced;
        }

        if (_pathWalk != null && _pathWalk.HasReachedEnd && IsAtFrontOfQueue())
            HandleReachedGoal();
        else if (_targetWalk != null && _targetWalk.HasReachedGoal && IsAtFrontOfQueue())
            HandleReachedGoal();
    }

    void Awake()
    {
        _spider = GetComponent<SpiderEnemy>();
        _legs = GetComponent<SpiderLegController>();
        _idleWiggle = GetComponent<SpiderIdleBoneWiggle>();
        _swaySeed = Random.Range(0f, 100f);
        EnsureSpitOrigin();
        PreloadSpitClips();
        PreloadImpactClips();
        ApplySpiderScaleToSpit();
    }

    void LateUpdate()
    {
        if (!_shooting || (_spider != null && _spider.IsDead))
            return;

        ApplySpitSway();
    }

    void OnDestroy()
    {
        _goalLine?.Unregister(this);
        Unsubscribe();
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
        spitSpeed *= Mathf.Lerp(1.08f, 1.32f, Mathf.InverseLerp(largeSpiderScaleThreshold, 2.2f, scale));
    }

    float GetSpiderScale()
    {
        return Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);
    }

    float GetProjectileEmissionBoost()
    {
        if (!scaleProjectileWithSpider)
            return crystalEmissionBoost;

        var scale = GetSpiderScale();
        if (scale > largeSpiderScaleThreshold)
            return crystalEmissionBoost * Mathf.Lerp(1.45f, 2.35f, Mathf.InverseLerp(largeSpiderScaleThreshold, 2.2f, scale));

        if (scale < smallSpiderScaleThreshold)
            return crystalEmissionBoost * 0.9f;

        return crystalEmissionBoost;
    }

    void Unsubscribe()
    {
        if (_pathWalk != null)
        {
            _pathWalk.OnReachedEnd -= HandleReachedGoal;
            _pathWalk.OnQueueHoldReduced -= HandleQueueHoldReduced;
        }

        if (_targetWalk != null)
        {
            _targetWalk.OnReachedGoal -= HandleReachedGoal;
            _targetWalk.OnQueueHoldReduced -= HandleQueueHoldReduced;
        }
    }

    void HandleQueueHoldReduced()
    {
        if (IsAtFrontOfQueue() && IsAtGoalEnd())
            return;

        CancelShootingMode();
    }

    bool IsAtFrontOfQueue()
    {
        const float epsilon = 0.05f;
        if (_pathWalk != null && _pathWalk.QueueHoldFromEnd > epsilon)
            return false;
        if (_targetWalk != null && _targetWalk.QueueHoldFromGoal > epsilon)
            return false;
        return true;
    }

    bool IsAtGoalEnd()
    {
        if (_pathWalk != null && _pathWalk.HasReachedEnd && _pathWalk.QueueHoldFromEnd <= 0.05f)
            return true;
        if (_targetWalk != null && _targetWalk.HasReachedGoal && _targetWalk.QueueHoldFromGoal <= 0.05f)
            return true;
        return false;
    }

    void CancelShootingMode()
    {
        if (!_shooting && (_legs == null || _legs.enabled))
            return;

        _shooting = false;

        if (_beginShootingRoutine != null)
        {
            StopCoroutine(_beginShootingRoutine);
            _beginShootingRoutine = null;
        }

        if (_spitLoopRoutine != null)
        {
            StopCoroutine(_spitLoopRoutine);
            _spitLoopRoutine = null;
        }

        if (_legs != null)
            _legs.enabled = true;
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
        if (!_configured || _shooting || (_spider != null && _spider.IsDead))
            return;

        if (!IsAtFrontOfQueue())
            return;

        _shooting = true;
        _beginShootingRoutine = StartCoroutine(BeginShootingRoutine());
    }

    IEnumerator BeginShootingRoutine()
    {
        if (legSettleSeconds > 0f)
            yield return new WaitForSeconds(legSettleSeconds);

        _beginShootingRoutine = null;

        if (_spider != null && _spider.IsDead)
            yield break;

        if (!IsAtFrontOfQueue() || !IsAtGoalEnd())
        {
            CancelShootingMode();
            yield break;
        }

        if (_legs != null)
            _legs.enabled = false;

        FaceTarget();

        if (_spitLoopRoutine != null)
            StopCoroutine(_spitLoopRoutine);

        _spitLoopRoutine = StartCoroutine(SpitLoopRoutine());
    }

    void ApplySpitSway()
    {
        var flat = _spitTarget - transform.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        var scale = SpellDrawSlowMotion.Scale;
        _swayPhase += Time.deltaTime * spitSwaySpeed * scale;
        var t = _swayPhase + _swaySeed;

        var yaw = Mathf.Sin(t * 1.05f) * spitSwayDegrees;
        var pitch = Mathf.Sin(t * 0.82f + 0.6f) * spitSwayDegrees * 0.35f;
        var roll = Mathf.Cos(t * 0.93f) * spitSwayDegrees * 0.28f;
        var desired = Quaternion.LookRotation(flat.normalized, Vector3.up);
        transform.rotation = desired * Quaternion.Euler(pitch, yaw, roll);

        if (spitBobAmount <= 1e-5f)
            return;

        var bob = Mathf.Sin(t * 1.2f) * spitBobAmount;
        var right = transform.right;
        right.y = 0f;
        if (right.sqrMagnitude > 1e-6f)
            right.Normalize();

        transform.position += Vector3.up * bob * 0.35f + right * Mathf.Cos(t * 0.76f) * spitBobAmount * 0.45f;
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

        PlaySpitSound(origin);

        var projectile = CreateSpitVisual();
        var control = ComputeArcControlPoint(origin, target);
        var arcLength = EstimateQuadraticBezierLength(origin, control, target);
        var travelSpeed = ResolveTravelSpeed(origin, target, arcLength);
        var flightDuration = arcLength / travelSpeed;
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
        PlayImpactSound(target);
        Destroy(projectile, spitLifetime);
    }

    float ResolveTravelSpeed(Vector3 origin, Vector3 target, float arcLength)
    {
        var horizontal = target - origin;
        horizontal.y = 0f;
        var horizontalDistance = horizontal.magnitude;

        if (spitMaxRange > 0f && horizontalDistance > spitMaxRange)
        {
            var rangeScale = horizontalDistance / spitMaxRange;
            return spitSpeed * Mathf.Max(1f, rangeScale * 0.92f);
        }

        return Mathf.Max(spitSpeed, 0.01f);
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
            ApplyCrystalColor(mat, GetProjectileEmissionBoost());
            renderer.material = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        if (enableSpitTrail)
            AttachSpitTrail(go, spitRadius);

        return go;
    }

    void AttachSpitTrail(GameObject projectile, float radius)
    {
        var trail = projectile.AddComponent<TrailRenderer>();
        trail.time = trailLifetime;
        trail.minVertexDistance = 0.012f;
        trail.numCapVertices = 2;
        trail.numCornerVertices = 2;
        trail.alignment = LineAlignment.View;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.textureMode = LineTextureMode.Stretch;
        trail.widthMultiplier = radius * trailWidthScale;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0.12f);
        trail.material = EnsureTrailMaterial();

        var start = spitColor;
        start.a = trailStartAlpha;
        var end = spitColor;
        end.a = 0f;
        trail.startColor = start;
        trail.endColor = end;
    }

    void ApplyCrystalColor(Material mat, float emissionBoost)
    {
        var emission = new Color(
            spitColor.r * emissionBoost * 1.4f,
            spitColor.g * emissionBoost * 1.4f,
            spitColor.b * emissionBoost * 1.4f,
            1f);
        var core = Color.Lerp(emission, Color.white, 0.28f);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", core);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", core);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            mat.SetColor("_EmissionColor", emission);
        }
    }

    Material EnsureSpitMaterialTemplate()
    {
        if (_spitMaterial != null)
            return _spitMaterial;

        _spitMaterial = StaffQuestVfxUtil.CreateParticleMaterial(
            new Color(1.8f, 3.4f, 2.8f, 1f),
            additive: true);
        return _spitMaterial;
    }

    Material EnsureTrailMaterial()
    {
        if (_trailMaterial != null)
            return _trailMaterial;

        _trailMaterial = StaffQuestVfxUtil.CreateParticleMaterial(
            new Color(1.2f * trailEmissionBoost, 2.6f * trailEmissionBoost, 2.1f * trailEmissionBoost, 0.72f),
            additive: true);
        return _trailMaterial;
    }

    void PreloadSpitClips()
    {
        PreloadClips(spitClips);
    }

    void PreloadImpactClips()
    {
        PreloadClips(impactClips);
        PreloadClips(magicEscapeClips);
    }

    static void PreloadClips(AudioClip[] clips)
    {
        if (clips == null)
            return;

        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }

    AudioClip PickRandomSpitClip()
    {
        return PickRandomClip(spitClips);
    }

    void PlaySpitSound(Vector3 position)
    {
        var clip = PickRandomSpitClip();
        if (clip == null)
            return;

        StaffSpatialSfxPool.TryPlay(
            clip,
            position,
            spitVolume,
            spitMinDistance,
            spitMaxDistance,
            spitPitchRange,
            StaffSpatialSfxPool.Category.General,
            spatialize: true,
            spatialBlend: 1f,
            rolloff: AudioRolloffMode.Linear);
    }

    AudioClip PickRandomImpactClip()
    {
        return PickRandomClip(impactClips);
    }

    static AudioClip PickRandomClip(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0)
            return null;

        var start = UnityEngine.Random.Range(0, clips.Length);
        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[(start + i) % clips.Length];
            if (clip != null)
                return clip;
        }

        return null;
    }

    void PlayImpactSound(Vector3 position)
    {
        var clip = PickRandomImpactClip();
        if (clip == null)
            return;

        var pitch = Random.Range(impactPitchRange.x, impactPitchRange.y);
        var spatialVolume = ComputeImpactVolume(position) * (1f + playerImpactMix);
        if (PlayImpactLayer(clip, position, spatialVolume, pitch, StaffSpatialSfxPool.Category.Impact, impactPlaybackGain))
            PlayImpactLayer(PickRandomClip(magicEscapeClips), position, spatialVolume, pitch,
                StaffSpatialSfxPool.Category.ImpactTail, magicEscapeGain);
    }

    bool PlayImpactLayer(AudioClip clip, Vector3 position, float volume, float pitch,
        StaffSpatialSfxPool.Category category, float gain)
    {
        return StaffSpatialSfxPool.TryPlay(
            clip,
            position,
            volume,
            impactMinDistance,
            impactMaxDistance,
            new Vector2(pitch, pitch),
            category,
            spatialize: true,
            spatialBlend: 1f,
            rolloff: AudioRolloffMode.Logarithmic,
            spread: 16f,
            playbackGain: gain);
    }

    float ComputeImpactVolume(Vector3 position)
    {
        var listener = StaffListenerCache.Listener;
        if (listener == null)
            return impactVolume;

        var dist = Vector3.Distance(position, listener.position);
        var distanceMul = Mathf.Lerp(1f, impactFarBoost, Mathf.InverseLerp(impactMinDistance, impactMaxDistance, dist));
        return impactVolume * distanceMul;
    }
}
