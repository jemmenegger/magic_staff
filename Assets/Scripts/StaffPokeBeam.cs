using System.Collections;
using UnityEngine;

/// <summary>
/// Detects a quick forward-then-back poke along the staff axis and fires a short beam
/// from the crystal tip. Ignores fast left/right swipes.
/// </summary>
[DefaultExecutionOrder(251)]
public class StaffPokeBeam : MonoBehaviour
{
    enum PokePhase { Idle, ThrustForward }

    [Header("References")]
    [SerializeField] Transform penTip;
    [SerializeField] Transform shaftBase;
    [SerializeField] Material beamMaterial;
    [SerializeField] StaffLightningPostFX lightningPostFx;

    [Header("Poke detection")]
    [SerializeField] float forwardSpeedThreshold = 1.1f;
    [SerializeField] float backwardSpeedThreshold = 0.85f;
    [SerializeField] float pokeWindow = 0.35f;
    [SerializeField] float maxLateralRatio = 0.55f;
    [SerializeField] float minAxialDominance = 1.4f;
    [SerializeField] float pokeCooldown = 0.55f;

    [Header("Lightning")]
    [SerializeField] float maxBeamLength = 60f;
    [SerializeField] float rayStartOffset = 0.15f;
    [SerializeField] float boltTravelSpeed = 110f;
    [SerializeField] float hitSkinOffset = 0.03f;
    [SerializeField] float coreWidth = 0.009f;
    [SerializeField] float haloWidth = 0.018f;
    [SerializeField] float connectFadeDuration = 0.03f;
    [SerializeField] int jagSegments = 12;
    [SerializeField] float jagAmount = 0.04f;
    [SerializeField] float wobbleSpeed = 42f;
    [SerializeField] int maxConcurrentBolts = 2;
    [SerializeField] LayerMask hitMask = ~0;
    [SerializeField] Color coreColor = new(0.92f, 0.97f, 1f, 1f);
    [SerializeField] Color haloColor = new(0.45f, 0.78f, 1f, 0.22f);

    [Header("Hit audio")]
    [SerializeField] AudioClip[] hitClips;
    [SerializeField] float minHitVolume = 0.35f;
    [SerializeField] float maxHitVolume = 1f;
    [SerializeField] float hitAudibleRange = 20f;
    [SerializeField] float hitMinDistance = 1f;

    [Header("Fire audio")]
    [SerializeField] AudioClip[] fireClips;
    [SerializeField] float fireVolume = 0.55f;

    struct BoltHitInfo
    {
        public float length;
        public Vector3 hitPoint;
        public bool didHit;
        public Collider hitCollider;
    }

    PokePhase _phase;
    float _forwardPhaseStart;
    float _peakForwardSpeed;
    Vector3 _lastTipPos;
    bool _hasLastTipPos;
    float _lastPokeTime = -999f;
    float _lastAxialSpeed;
    string _status = "Ready";
    AudioSource _fireAudio;
    Material _coreBoltMat;
    Material _haloBoltMat;
    Material _tipFlashMat;
    ParticleSystem _tipFlashPs;
    int _activeBoltCount;

    public string DiagnosticLines => $"Poke: {_status}  axial:{_lastAxialSpeed:F1} m/s";

    void Awake()
    {
        if (penTip == null)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name is "CrystalTip" or "StaffTop")
                {
                    penTip = t;
                    break;
                }
            }
        }

        if (lightningPostFx == null)
            lightningPostFx = StaffLightningPostFX.Instance;

        EnsureBoltMaterials();
        EnsureTipFlash();
    }

    void LateUpdate()
    {
        if (penTip == null)
            return;

        if (_phase == PokePhase.ThrustForward && Time.time - _forwardPhaseStart > pokeWindow)
            StaffTrialTelemetry.EndQuick("failed", "retraction_not_detected");

        if (SpellDrawSlowMotion.IsActive)
        {
            StaffTrialTelemetry.EndQuick("interrupted", "input_locked");
            _phase = PokePhase.Idle;
            _status = "Drawing…";
            _lastTipPos = penTip.position;
            _hasLastTipPos = true;
            return;
        }

        var pos = penTip.position;
        if (!_hasLastTipPos)
        {
            _lastTipPos = pos;
            _hasLastTipPos = true;
            return;
        }

        var dt = Mathf.Max(Time.deltaTime, 1e-4f);
        var velocity = (pos - _lastTipPos) / dt;
        _lastTipPos = pos;

        var forward = GetStaffForward();
        if (forward.sqrMagnitude < 1e-6f)
            return;

        var axial = Vector3.Dot(velocity, forward);
        var lateral = Vector3.ProjectOnPlane(velocity, forward).magnitude;
        _lastAxialSpeed = axial;

        if (Time.time - _lastPokeTime < pokeCooldown)
        {
            _status = "Cooldown";
            return;
        }

        if (!IsAxialDominant(axial, lateral))
        {
            if (_phase == PokePhase.Idle)
                _status = "Ready";
            return;
        }

        switch (_phase)
        {
            case PokePhase.Idle:
                if (axial >= forwardSpeedThreshold)
                {
                    _phase = PokePhase.ThrustForward;
                    _forwardPhaseStart = Time.time;
                    StaffTrialTelemetry.BeginQuick();
                    _peakForwardSpeed = axial;
                    _status = "Thrust…";
                }
                else
                {
                    _status = "Ready";
                }
                break;

            case PokePhase.ThrustForward:
                if (axial > _peakForwardSpeed)
                    _peakForwardSpeed = axial;

                if (Time.time - _forwardPhaseStart > pokeWindow)
                {
                    _phase = PokePhase.Idle;
                    _status = "Ready";
                    break;
                }

                if (axial <= -backwardSpeedThreshold)
                {
                    FireBeam(forward, _peakForwardSpeed);
                    _phase = PokePhase.Idle;
                    _lastPokeTime = Time.time;
                    _status = "Beam!";
                }

                break;
        }
    }

    bool IsAxialDominant(float axial, float lateral)
    {
        var axialMag = Mathf.Abs(axial);
        if (axialMag < 0.15f)
            return lateral <= maxLateralRatio;

        return lateral <= axialMag * maxLateralRatio
            && axialMag >= lateral * minAxialDominance;
    }

    Vector3 GetStaffForward()
    {
        if (penTip != null && shaftBase != null)
        {
            var dir = penTip.position - shaftBase.position;
            if (dir.sqrMagnitude > 1e-6f)
                return dir.normalized;
        }

        return penTip != null ? penTip.forward : transform.forward;
    }

    void FireBeam(Vector3 forward, float peakForwardSpeed)
    {
        if (SpellDrawSlowMotion.IsActive)
            return;

        if (_activeBoltCount >= maxConcurrentBolts)
        {
            StaffTrialTelemetry.EndQuick("interrupted", "bolt_limit");
            return;
        }

        forward.Normalize();
        var tipOrigin = penTip.position;
        var boltHit = GetBoltHit(tipOrigin, forward, maxBeamLength);
        ResolveVisualBolt(tipOrigin, forward, boltHit, out var visualOrigin, out var visualLength);

        PlayFireSound();
        lightningPostFx ??= StaffLightningPostFX.Instance;
        lightningPostFx?.PulseLightning();
        var result = StaffTrialTelemetry.RecordRelease(StaffTrialTelemetry.CastKind.QuickLightning);
        StartCoroutine(LightningBoltRoutine(visualOrigin, forward, visualLength, boltHit, result));
        StaffTrialTelemetry.EndQuick("succeeded", boltHit.didHit ? "beam_hit_surface" : "beam_no_surface_hit");
#if UNITY_EDITOR
        Debug.Log(
            $"StaffPokeBeam: lightning {visualLength:F2}m{(boltHit.didHit ? " (hit)" : "")} (peak {peakForwardSpeed:F1} m/s)",
            this);
#endif
    }

    void ResolveVisualBolt(Vector3 tipOrigin, Vector3 forward, BoltHitInfo boltHit,
        out Vector3 visualOrigin, out float visualLength)
    {
        if (boltHit.didHit && boltHit.length <= rayStartOffset + hitSkinOffset)
        {
            visualOrigin = tipOrigin;
            visualLength = Mathf.Max(boltHit.length - hitSkinOffset, 0.05f);
            return;
        }

        visualOrigin = tipOrigin + forward * rayStartOffset;
        if (boltHit.didHit)
        {
            visualLength = Mathf.Max(boltHit.length - rayStartOffset - hitSkinOffset, 0.05f);
            return;
        }

        visualLength = Mathf.Max(maxBeamLength - rayStartOffset, 0.05f);
    }

    BoltHitInfo GetBoltHit(Vector3 origin, Vector3 direction, float maxLength)
    {
        direction.Normalize();
        var hits = Physics.RaycastAll(origin, direction, maxLength, hitMask, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (var hit in hits)
        {
            if (IsIgnoredCollider(hit.collider.transform))
                continue;

            var length = Mathf.Clamp(hit.distance - hitSkinOffset, 0.05f, maxLength);
            return new BoltHitInfo
            {
                length = length,
                hitPoint = hit.point,
                didHit = true,
                hitCollider = hit.collider
            };
        }

        return new BoltHitInfo
        {
            length = maxLength,
            hitPoint = origin + direction * maxLength,
            didHit = false,
            hitCollider = null
        };
    }

    bool IsIgnoredCollider(Transform target)
    {
        if (target == null)
            return false;

        if (target == transform || target.IsChildOf(transform))
            return true;

        if (target.GetComponentInParent<OVRHand>() != null)
            return true;

        if (target.GetComponentInParent<OVRSkeleton>() != null)
            return true;

        return false;
    }

    IEnumerator LightningBoltRoutine(Vector3 origin, Vector3 direction, float length, BoltHitInfo boltHit,
        System.Action<int, string> result)
    {
        _activeBoltCount++;
        try
        {
            yield return LightningBoltRoutineInternal(origin, direction, length, boltHit, result: result);
        }
        finally
        {
            _activeBoltCount--;
        }
    }

    IEnumerator LightningBoltRoutineInternal(Vector3 origin, Vector3 direction, float length, BoltHitInfo boltHit,
        System.Action<int, string> result = null)
    {
        direction.Normalize();
        var right = Vector3.Cross(direction, Vector3.up);
        if (right.sqrMagnitude < 1e-4f)
            right = Vector3.Cross(direction, Vector3.right);
        right.Normalize();
        var up = Vector3.Cross(right, direction).normalized;

        var segmentCount = Mathf.Clamp(Mathf.RoundToInt(length * 0.45f), jagSegments, 28);

        var go = new GameObject("PokeLightning");
        go.transform.SetParent(null);

        var core = CreateBoltLine(go.transform, "Core", coreWidth, coreColor, 1);
        var halo = CreateBoltLine(go.transform, "Halo", haloWidth, haloColor, 0);

        EnsureBoltMaterials();
        core.sharedMaterial = _coreBoltMat;
        halo.sharedMaterial = _haloBoltMat;

        SpawnTipFlash(penTip != null ? penTip.position : origin, direction);

        var headDistance = 0f;
        var travelDone = false;
        var hitSoundPlayed = false;
        var fadeElapsed = 0f;
        var wobblePhase = Random.Range(0f, 100f);
        var previousHead = 0f;

        while (true)
        {
            wobblePhase += Time.deltaTime * wobbleSpeed;
            var path = BuildJaggedPath(origin, direction, right, up, length, segmentCount, jagAmount, wobblePhase);

            if (!travelDone)
            {
                headDistance += boltTravelSpeed * Time.deltaTime;
                if (headDistance >= length)
                {
                    headDistance = length;
                    travelDone = true;
                    if (!boltHit.didHit)
                        result?.Invoke(0, "no_surface_hit");
                }

                if (boltHit.didHit && !hitSoundPlayed && previousHead < length && headDistance >= length)
                {
                    PlayHitSound(boltHit.hitPoint, length);
                    bool hitSpider = TryDamageSpider(boltHit.hitCollider, boltHit.hitPoint);
                    result?.Invoke(hitSpider ? 1 : 0, hitSpider ? "spider_hit" : "no_live_spider_at_contact");
                    hitSoundPlayed = true;
                }

                previousHead = headDistance;
                UpdateBoltLine(core, path, headDistance, coreWidth, coreColor, 1f);
                UpdateBoltLine(halo, path, headDistance, haloWidth, haloColor, 1f);
                yield return null;
                continue;
            }

            fadeElapsed += Time.deltaTime;
            if (fadeElapsed >= connectFadeDuration)
                break;

            var intensity = 1f - fadeElapsed / connectFadeDuration;
            UpdateBoltLine(core, path, length, coreWidth * intensity, coreColor, intensity);
            UpdateBoltLine(halo, path, length, haloWidth * intensity, haloColor, intensity);
            yield return null;
        }

        Destroy(go);
    }

    void EnsureBoltMaterials()
    {
        if (_coreBoltMat == null)
        {
            _coreBoltMat = StaffQuestVfxUtil.CreateSolidBoltLineMaterial(new Color(2f, 3.2f, 4.5f, 1f));
        }

        if (_haloBoltMat == null)
        {
            _haloBoltMat = StaffQuestVfxUtil.CreateSolidBoltLineMaterial(new Color(0.7f, 1.2f, 2f, 0.35f));
        }

        if (_tipFlashMat == null)
            _tipFlashMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(2f, 3f, 5f, 1f), additive: true);
    }

    void EnsureTipFlash()
    {
        if (_tipFlashPs != null || penTip == null)
            return;

        EnsureBoltMaterials();

        var go = new GameObject("LightningTipFlash");
        go.transform.SetParent(penTip, false);

        _tipFlashPs = go.AddComponent<ParticleSystem>();
        _tipFlashPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _tipFlashPs.main;
        main.duration = 0.12f;
        main.loop = false;
        main.startLifetime = 0.06f;
        main.startSpeed = 1.2f;
        main.startSize = 0.012f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 12;
        main.playOnAwake = false;

        var emission = _tipFlashPs.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 5) });

        var shape = _tipFlashPs.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 18f;
        shape.radius = 0.004f;

        var colorOverLifetime = _tipFlashPs.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(new Color(0.8f, 0.95f, 1f), 0f), new GradientColorKey(new Color(0.3f, 0.65f, 1f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(_tipFlashPs, _tipFlashMat, additive: true);
    }

    void PlayHitSound(Vector3 position, float boltLength)
    {
        if (hitClips == null || hitClips.Length == 0)
            return;

        AudioClip clip = null;
        for (var attempt = 0; attempt < hitClips.Length; attempt++)
        {
            var candidate = hitClips[Random.Range(0, hitClips.Length)];
            if (candidate != null)
            {
                clip = candidate;
                break;
            }
        }

        if (clip == null)
            return;

        var lengthT = Mathf.InverseLerp(0.05f, maxBeamLength, boltLength);
        var volume = Mathf.Lerp(minHitVolume, maxHitVolume, lengthT);

        StaffSpatialSfxPool.TryPlay(
            clip,
            position,
            volume,
            hitMinDistance,
            hitAudibleRange,
            new Vector2(0.94f, 1.06f),
            StaffSpatialSfxPool.Category.Combat);
    }

    static bool TryDamageSpider(Collider hitCollider, Vector3 hitPoint)
    {
        if (hitCollider == null)
            return false;

        var spider = hitCollider.GetComponentInParent<SpiderEnemy>();
        if (spider == null)
            return false;

        bool wasAlive = !spider.IsDead;
        spider.TakeBeamDamage(hitPoint);
        return wasAlive;
    }

    void EnsureFireAudio()
    {
        if (_fireAudio != null)
            return;

        _fireAudio = gameObject.AddComponent<AudioSource>();
        _fireAudio.playOnAwake = false;
        _fireAudio.spatialBlend = 0f;
        _fireAudio.dopplerLevel = 0f;
    }

    void PlayFireSound()
    {
        if (fireClips == null || fireClips.Length == 0)
            return;

        AudioClip clip = null;
        for (var attempt = 0; attempt < fireClips.Length; attempt++)
        {
            var candidate = fireClips[Random.Range(0, fireClips.Length)];
            if (candidate != null)
            {
                clip = candidate;
                break;
            }
        }

        if (clip == null)
            return;

        EnsureFireAudio();
        _fireAudio.PlayOneShot(clip, fireVolume);
    }

    static Vector3[] BuildJaggedPath(
        Vector3 origin,
        Vector3 direction,
        Vector3 right,
        Vector3 up,
        float length,
        int segments,
        float jagAmount,
        float wobblePhase)
    {
        segments = Mathf.Max(segments, 3);
        var path = new Vector3[segments + 1];

        for (var i = 0; i <= segments; i++)
        {
            var t = i / (float)segments;
            var point = origin + direction * (length * t);
            if (i > 0 && i < segments)
            {
                var wave = Mathf.Sin((i * 2.17f) * 1.9f + wobblePhase);
                var wave2 = Mathf.Cos((i * 1.31f) * 2.4f + wobblePhase * 1.35f);
                var falloff = Mathf.Sin(t * Mathf.PI);
                point += (right * wave + up * wave2) * (jagAmount * falloff);
            }

            path[i] = point;
        }

        return path;
    }

    static LineRenderer CreateBoltLine(Transform parent, string name, float width, Color color, int sortingOrder)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent, false);

        var line = child.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.numCapVertices = 2;
        line.numCornerVertices = 1;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.widthMultiplier = width;
        line.sortingOrder = sortingOrder;
        line.startColor = color;
        line.endColor = color;
        line.positionCount = 2;
        return line;
    }

    static void UpdateBoltLine(
        LineRenderer line,
        Vector3[] path,
        float headDistance,
        float width,
        Color color,
        float alpha)
    {
        if (path == null || path.Length < 2)
            return;

        if (headDistance <= 1e-5f)
        {
            line.positionCount = 2;
            line.SetPosition(0, path[0]);
            line.SetPosition(1, path[0]);
            return;
        }

        var count = 1;
        var travelled = 0f;
        for (var i = 1; i < path.Length; i++)
        {
            var seg = Vector3.Distance(path[i - 1], path[i]);
            if (travelled + seg >= headDistance)
            {
                var segT = (headDistance - travelled) / Mathf.Max(seg, 1e-5f);
                line.positionCount = count + 1;
                for (var p = 0; p < count; p++)
                    line.SetPosition(p, path[p]);
                line.SetPosition(count, Vector3.Lerp(path[i - 1], path[i], segT));
                break;
            }

            travelled += seg;
            count = i + 1;
            if (i == path.Length - 1)
            {
                line.positionCount = count;
                for (var p = 0; p < count; p++)
                    line.SetPosition(p, path[p]);
            }
        }

        line.widthMultiplier = width;
        var c = new Color(color.r, color.g, color.b, color.a * alpha);
        line.startColor = c;
        line.endColor = new Color(c.r, c.g, c.b, c.a * 0.15f);
    }

    void SpawnTipFlash(Vector3 origin, Vector3 direction)
    {
        if (_tipFlashPs == null)
            return;

        _tipFlashPs.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(direction));
        _tipFlashPs.Clear(true);
        _tipFlashPs.Play(true);
    }

    static Material CreateFallbackBeamMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var material = new Material(shader);
        ApplyBloomFriendlyMaterial(material, new Color(1.8f, 3.2f, 5.5f, 1f));
        return material;
    }

    static void ApplyBloomFriendlyMaterial(Material material, Color hdrColor)
    {
        if (material == null)
            return;

        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 1f);
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", hdrColor);
        else if (material.HasProperty("_Color"))
            material.SetColor("_Color", hdrColor);
    }
}
