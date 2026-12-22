using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pulls nearby spiders inward and damages them over the pull and hold phases.
/// </summary>
public class StaffAstralImplosion : MonoBehaviour
{
    const float DamageTickInterval = 1f;
    const float MaxHealthDamagePerTick = 0.334f;

    struct PulledSpider
    {
        public SpiderEnemy Enemy;
        public Transform Transform;
        public WalkAlongPath PathWalk;
        public WalkToTarget TargetWalk;
        public SpiderLegController Legs;
        public SpiderIdleBoneWiggle IdleWiggle;
        public bool LegsWereEnabled;
        public bool WiggleWasEnabled;
        public Vector3 PullStartPosition;
        public float PathDistanceAtPull;
        public bool HasPathDistance;
        public Vector3 HoldPoint;
        public float OrbitPhase;
        public float OrbitSpeed;
        public bool ReturnComplete;
    }

    [Header("Area")]
    [SerializeField] float effectRadius = 10f;
    [SerializeField] bool useHorizontalRadius = true;
    [SerializeField] float orbitRadius = 0.72f;
    [SerializeField] float groundOffset = 0.02f;

    [Header("Timing")]
    [SerializeField] float pullDuration = 1f;
    [SerializeField] float holdDuration = 3f;
    [SerializeField] int maxConcurrentEffects = 1;

    [Header("Motion")]
    [SerializeField] float pullSpeed = 12f;
    [SerializeField] float holdWobbleRadius = 0.08f;
    [SerializeField] float holdWobbleSpeed = 1.35f;
    [SerializeField] float returnWalkSpeed = 5.4f;
    [SerializeField] float returnArrivalRadius = 0.14f;
    [SerializeField] float maxReturnWalkSeconds = 12f;

    [Header("Spider perf")]
    [SerializeField] bool disableSpiderLegsDuringEffect = true;

    [Header("Aura")]
    [SerializeField] float auraVisualRadius = 6.8f;
    [SerializeField] float coreVoidRadius = 1.35f;
    [SerializeField] float accretionRingRadius = 4.2f;
    [SerializeField] float auraLifetime = 4f;
    [SerializeField] Color auraColor = new(0.03f, 0.02f, 0.08f, 0.88f);
    [SerializeField] Color accretionColor = new(3.2f, 0.75f, 0.35f, 1f);
    [SerializeField] float darkLightIntensity = 5.5f;
    [SerializeField] float darkLightRange = 18f;
    [SerializeField] float rimLightIntensity = 12f;
    [SerializeField] float rimLightRange = 14f;

    [Header("Audio")]
    [SerializeField] AudioClip[] damageTickClips = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 1f)] float damageTickVolume = 0.325f;
    [SerializeField] AudioClip outerSpaceClip;
    [SerializeField] [Range(0f, 1f)] float outerSpaceVolume = 0.275f;
    [SerializeField] float outerSpaceFadeInSeconds = 1.1f;
    [SerializeField] float outerSpaceFadeOutSeconds = 1.35f;
    [SerializeField] float outerSpaceMinDistance = 2f;
    [SerializeField] float outerSpaceMaxDistance = 24f;

    Material _auraMat;
    Material _rimMat;
    Material _voidMat;
    AudioSource _outerSpaceSource;
    Coroutine _outerSpaceRoutine;
    bool _outerSpaceHoldActive;
    int _activeEffects;
    bool _warmedUp;

    void Awake()
    {
        Warmup();
    }

    void OnDestroy()
    {
        if (_outerSpaceSource != null)
            Destroy(_outerSpaceSource.gameObject);
    }

    public void Warmup()
    {
        if (_warmedUp)
            return;

        EnsureMaterials();
        PreloadAudio();
        _warmedUp = true;
    }

    /// <summary>Hidden dry-run so the first real cast does not hitch on Quest.</summary>
    public void PrewarmEffect(Vector3 hiddenPosition)
    {
        Warmup();

        // Ground snapping would pull this warm-up back into the visible level.
        var auraRoot = CreateAuraVisual(hiddenPosition, auraLifetime);
        if (auraRoot != null)
            Destroy(auraRoot, 0.2f);

        if (outerSpaceClip != null)
        {
            EnsureOuterSpaceAudio();
            _outerSpaceSource.transform.position = hiddenPosition;
            _outerSpaceSource.clip = outerSpaceClip;
            _outerSpaceSource.volume = 0f;
            _outerSpaceSource.Play();
            _outerSpaceSource.Stop();
        }

    }

    public void PlayImplosion(Vector3 center, bool impactHeightResolved = false, System.Action<int, string> result = null)
    {
        if (_activeEffects >= maxConcurrentEffects)
        {
            result?.Invoke(-1, "astral_effect_limit");
            return;
        }

        Warmup();
        StartCoroutine(ImplosionRoutine(center, impactHeightResolved, result));
    }

    public void PlaySpectralImplosion(Vector3 center, float duration)
    {
        var aura = CreateAuraVisual(SnapToGround(center), duration);
        StaffQuestVfxUtil.TintSpectral(aura);
        Destroy(aura, duration);
    }

    IEnumerator ImplosionRoutine(Vector3 center, bool impactHeightResolved, System.Action<int, string> result)
    {
        _activeEffects++;
        GameObject auraRoot = null;
        try
        {
            center = impactHeightResolved ? center + Vector3.up * groundOffset : SnapToGround(center);
            yield return null;

            auraRoot = CreateAuraVisual(center, auraLifetime);
            PlayOuterSpaceAudio(center);

            var pulled = GatherSpiders(center);
            SuspendSpiders(pulled);
            result?.Invoke(pulled.Count, "astral_initial_pull");
            AssignHoldPoints(center, pulled);

            var pullTime = Mathf.Max(0f, pullDuration);
            var duration = pullTime + Mathf.Max(0f, holdDuration);
            var nextTickTime = DamageTickInterval;
            var elapsed = 0f;
            while (elapsed < duration)
            {
                yield return null;
                elapsed = Mathf.Min(elapsed + Time.deltaTime, duration);

                if (elapsed <= pullTime)
                {
                    var progress = Mathf.SmoothStep(0f, 1f, elapsed / Mathf.Max(pullTime, 0.01f));
                    UpdatePull(pulled, center, progress);
                }
                else
                {
                    UpdateHold(pulled, elapsed - pullTime);
                }

                while (nextTickTime <= elapsed)
                {
                    ApplyDamageTick(center);
                    nextTickTime += DamageTickInterval;
                }
            }

            Destroy(auraRoot);
            auraRoot = null;
            ReleaseOuterSpaceAudio();
            BeginReturnWalk(pulled);

            elapsed = 0f;
            while (elapsed < maxReturnWalkSeconds && !AllReturnsComplete(pulled))
            {
                elapsed += Time.deltaTime;
                UpdateReturnWalk(pulled);
                yield return null;
            }

            CompleteReturnWalk(pulled);
        }
        finally
        {
            if (auraRoot != null)
                Destroy(auraRoot);

            ReleaseOuterSpaceAudio();
            _activeEffects--;
        }
    }

    void ApplyDamageTick(Vector3 center)
    {
        SpiderSpawnFx.Instance?.PlayGroundDust(center, auraVisualRadius * 0.47f);
        var spiders = SpiderEnemy.AllActive;
        for (int i = 0; i < spiders.Count; i++)
        {
            var spider = spiders[i];
            if (spider == null || spider.IsDead)
                continue;

            var position = spider.transform.position;
            if (IsInEffectArea(position, center))
                spider.TakeDamage(spider.MaxHealth * MaxHealthDamagePerTick, position);
        }

        if (damageTickClips.Length > 0)
        {
            var clip = damageTickClips[Random.Range(0, damageTickClips.Length)];
            StaffSpatialSfxPool.TryPlay(clip, center, damageTickVolume, outerSpaceMinDistance,
                outerSpaceMaxDistance, Vector2.one, StaffSpatialSfxPool.Category.Combat, rolloff: AudioRolloffMode.Linear);
        }
    }

    bool IsInEffectArea(Vector3 position, Vector3 center)
    {
        var offset = position - center;
        if (useHorizontalRadius)
            offset.y = 0f;

        return offset.sqrMagnitude <= effectRadius * effectRadius;
    }

    Vector3 SnapToGround(Vector3 point)
    {
        if (SpiderGroundQuery.TrySampleTerrainHeight(point, out var ground))
            return ground + Vector3.up * groundOffset;

        var origin = point + Vector3.up * 2f;
        if (Physics.Raycast(origin, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point + Vector3.up * groundOffset;

        point.y = groundOffset;
        return point;
    }

    List<PulledSpider> GatherSpiders(Vector3 center)
    {
        var results = new List<PulledSpider>(8);
        var spiders = SpiderEnemy.AllActive;

        for (var i = 0; i < spiders.Count; i++)
        {
            var spider = spiders[i];
            if (spider == null || spider.IsDead)
                continue;

            if (!IsInEffectArea(spider.transform.position, center))
                continue;

            var spiderTransform = spider.transform;
            var pathWalk = spider.GetComponent<WalkAlongPath>();
            results.Add(new PulledSpider
            {
                Enemy = spider,
                Transform = spiderTransform,
                PathWalk = pathWalk,
                TargetWalk = spider.GetComponent<WalkToTarget>(),
                Legs = spider.GetComponent<SpiderLegController>(),
                IdleWiggle = spider.GetComponent<SpiderIdleBoneWiggle>(),
                PullStartPosition = spiderTransform.position,
                PathDistanceAtPull = pathWalk != null ? pathWalk.GetDistanceAlongPath() : 0f,
                HasPathDistance = pathWalk != null,
                OrbitPhase = Random.Range(0f, Mathf.PI * 2f),
                OrbitSpeed = Random.Range(0.8f, 1.4f)
            });
        }

        return results;
    }

    void SuspendSpiders(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.PathWalk != null)
                entry.PathWalk.SetMovementSuspended(true);
            if (entry.TargetWalk != null)
                entry.TargetWalk.enabled = false;

            if (!disableSpiderLegsDuringEffect)
            {
                spiders[i] = entry;
                continue;
            }

            if (entry.Legs != null)
            {
                entry.LegsWereEnabled = entry.Legs.enabled;
                entry.Legs.enabled = false;
            }

            if (entry.IdleWiggle != null)
            {
                entry.WiggleWasEnabled = entry.IdleWiggle.enabled;
                entry.IdleWiggle.enabled = false;
            }

            spiders[i] = entry;
        }
    }

    void AssignHoldPoints(Vector3 center, List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            var angle = (i / (float)Mathf.Max(spiders.Count, 1)) * Mathf.PI * 2f + Random.Range(-0.35f, 0.35f);
            var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * orbitRadius;
            entry.HoldPoint = center + offset;
            entry.HoldPoint.y = entry.Transform.position.y;
            spiders[i] = entry;
        }
    }

    void UpdatePull(List<PulledSpider> spiders, Vector3 center, float t)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Enemy == null || entry.Enemy.IsDead)
                continue;

            var speed = pullSpeed * Mathf.Lerp(0.55f, 1f, t);
            entry.Transform.position = Vector3.MoveTowards(
                entry.Transform.position,
                entry.HoldPoint,
                speed * Time.deltaTime);

            FaceCenter(entry.Transform, center);
        }
    }

    void UpdateHold(List<PulledSpider> spiders, float elapsed)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Enemy == null || entry.Enemy.IsDead)
                continue;

            var wobble = new Vector3(
                Mathf.Cos(elapsed * holdWobbleSpeed * entry.OrbitSpeed + entry.OrbitPhase),
                0f,
                Mathf.Sin(elapsed * holdWobbleSpeed * entry.OrbitSpeed + entry.OrbitPhase)) * holdWobbleRadius;

            entry.Transform.position = entry.HoldPoint + wobble;
        }
    }

    void BeginReturnWalk(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Enemy == null || entry.Enemy.IsDead)
                continue;

            entry.ReturnComplete = false;

            if (disableSpiderLegsDuringEffect)
            {
                if (entry.Legs != null && entry.LegsWereEnabled)
                {
                    entry.Legs.enabled = true;
                    entry.Legs.SnapFeetAfterExternalMove();
                }

                if (entry.IdleWiggle != null && entry.WiggleWasEnabled)
                    entry.IdleWiggle.enabled = true;
            }

            spiders[i] = entry;
        }
    }

    void UpdateReturnWalk(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Enemy == null || entry.Enemy.IsDead || entry.ReturnComplete)
                continue;

            var current = entry.Transform.position;
            var target = entry.PullStartPosition;
            target.y = current.y;

            var delta = target - current;
            delta.y = 0f;
            if (delta.sqrMagnitude <= returnArrivalRadius * returnArrivalRadius)
            {
                entry.Transform.position = target;
                entry.ReturnComplete = true;
                spiders[i] = entry;
                continue;
            }

            var next = Vector3.MoveTowards(current, target, returnWalkSpeed * Time.deltaTime);
            next.y = current.y;
            entry.Transform.position = next;

            if (delta.sqrMagnitude > 1e-6f)
            {
                var facing = Quaternion.LookRotation(delta.normalized, Vector3.up);
                entry.Transform.rotation = Quaternion.Slerp(entry.Transform.rotation, facing, 10f * Time.deltaTime);
            }

            spiders[i] = entry;
        }
    }

    static bool AllReturnsComplete(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Enemy != null && !entry.Enemy.IsDead && !entry.ReturnComplete)
                return false;
        }

        return true;
    }

    void CompleteReturnWalk(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Enemy == null || entry.Enemy.IsDead)
                continue;

            var target = entry.PullStartPosition;
            target.y = entry.Transform.position.y;
            entry.Transform.position = target;
            entry.ReturnComplete = true;
            ResumePathFollowing(entry);
            spiders[i] = entry;
        }
    }

    static void ResumePathFollowing(PulledSpider entry)
    {
        if (entry.PathWalk != null)
        {
            if (entry.HasPathDistance)
                entry.PathWalk.SetDistanceAlongPath(entry.PathDistanceAtPull);
            else
                entry.PathWalk.SyncDistanceToCurrentPosition();

            entry.PathWalk.SetMovementSuspended(false);
        }

        if (entry.TargetWalk != null)
            entry.TargetWalk.enabled = true;

        if (entry.Legs != null && entry.Legs.enabled)
            entry.Legs.SnapFeetAfterExternalMove();
    }

    static void FaceCenter(Transform target, Vector3 center)
    {
        var flat = center - target.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        target.rotation = Quaternion.Slerp(
            target.rotation,
            Quaternion.LookRotation(flat.normalized, Vector3.up),
            8f * Time.deltaTime);
    }

    GameObject CreateAuraVisual(Vector3 center, float duration)
    {
        EnsureMaterials();

        var root = new GameObject("AstralImplosion");
        root.transform.position = center;

        CreateCoreVoid(root.transform);

        var darkLightGo = new GameObject("DarkCoreLight");
        darkLightGo.transform.SetParent(root.transform, false);
        darkLightGo.transform.localPosition = Vector3.up * 0.55f;
        var darkLight = darkLightGo.AddComponent<Light>();
        darkLight.type = LightType.Point;
        darkLight.color = new Color(0.18f, 0.08f, 0.32f, 1f);
        darkLight.intensity = darkLightIntensity;
        darkLight.range = darkLightRange;
        darkLight.shadows = LightShadows.None;

        var rimLightGo = new GameObject("MagicRimLight");
        rimLightGo.transform.SetParent(root.transform, false);
        rimLightGo.transform.localPosition = Vector3.up * 0.25f;
        var rimLight = rimLightGo.AddComponent<Light>();
        rimLight.type = LightType.Point;
        rimLight.color = new Color(0.62f, 0.38f, 1f, 1f);
        rimLight.intensity = rimLightIntensity;
        rimLight.range = rimLightRange;
        rimLight.shadows = LightShadows.None;

        CreateAuraParticles(root.transform, duration);
        CreateAccretionRing(root.transform, duration);
        CreateMagicSparks(root.transform);
        StartCoroutine(FadeLightsRoutine(darkLight, rimLight, duration));
        return root;
    }

    void CreateCoreVoid(Transform parent)
    {
        EnsureMaterials();

        var pit = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pit.name = "VoidPit";
        pit.transform.SetParent(parent, false);
        pit.transform.localPosition = new Vector3(0f, 0.004f, 0f);
        pit.transform.localScale = new Vector3(coreVoidRadius * 2f, 0.01f, coreVoidRadius * 2f);
        DestroyCollider(pit);
        ConfigureVoidRenderer(pit.GetComponent<Renderer>(), _voidMat);

        var rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rim.name = "VoidMagicRim";
        rim.transform.SetParent(parent, false);
        rim.transform.localPosition = new Vector3(0f, 0.008f, 0f);
        rim.transform.localScale = new Vector3(coreVoidRadius * 2.55f, 0.004f, coreVoidRadius * 2.55f);
        DestroyCollider(rim);
        ConfigureVoidRenderer(rim.GetComponent<Renderer>(), _rimMat);

        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "VoidDepth";
        sphere.transform.SetParent(parent, false);
        sphere.transform.localPosition = new Vector3(0f, coreVoidRadius * 0.55f, 0f);
        sphere.transform.localScale = Vector3.one * (coreVoidRadius * 1.15f);
        DestroyCollider(sphere);
        ConfigureVoidRenderer(sphere.GetComponent<Renderer>(), _voidMat);
    }

    static void DestroyCollider(GameObject go)
    {
        var collider = go.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
    }

    static void ConfigureVoidRenderer(Renderer renderer, Material mat)
    {
        if (renderer == null || mat == null)
            return;

        renderer.material = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void CreateAccretionRing(Transform parent, float duration)
    {
        EnsureMaterials();

        var go = new GameObject("AccretionRing");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.06f;
        go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = duration;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.55f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 64;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 38f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = accretionRingRadius;
        shape.radiusThickness = 0.08f;

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.orbitalZ = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
        velocity.radial = new ParticleSystem.MinMaxCurve(-0.35f, 0.15f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.42f, 0.18f), 0f),
                new GradientColorKey(new Color(0.55f, 0.12f, 0.05f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.55f, 0.5f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.85f, 1f, 0.2f));

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _rimMat, additive: true);
        ps.Play(true);
    }

    void CreateMagicSparks(Transform parent)
    {
        EnsureMaterials();

        var go = new GameObject("MagicSparks");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.12f;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.35f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.1f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = accretionRingRadius * 0.92f;
        shape.radiusThickness = 0.12f;
        shape.rotation = new Vector3(90f, 0f, 0f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.55f, 0.22f), 0f),
                new GradientColorKey(new Color(0.65f, 0.15f, 0.08f), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _rimMat, additive: true);
        ps.Play(true);
        Destroy(go, 1.4f);
    }

    void CreateAuraParticles(Transform parent, float duration)
    {
        EnsureMaterials();

        var go = new GameObject("BlackAura");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = duration;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.42f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.35f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 88;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 32f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = auraVisualRadius;
        shape.radiusThickness = 0.78f;

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.radial = new ParticleSystem.MinMaxCurve(-3.4f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.42f, 0.18f, 0.72f), 0f),
                new GradientColorKey(new Color(0.04f, 0.02f, 0.08f), 0.55f),
                new GradientColorKey(new Color(0.01f, 0.005f, 0.02f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.88f, 0f),
                new GradientAlphaKey(0.42f, 0.55f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.3f));

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _auraMat);
        ps.Play(true);
    }

    void EnsureMaterials()
    {
        if (_auraMat == null)
            _auraMat = StaffQuestVfxUtil.CreateParticleMaterial(auraColor);

        if (_rimMat == null)
            _rimMat = StaffQuestVfxUtil.CreateParticleMaterial(accretionColor, additive: true);

        if (_voidMat == null)
            _voidMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(0.008f, 0.004f, 0.018f, 0.96f), alphaBlend: true);
    }

    IEnumerator FadeLightsRoutine(Light darkLight, Light rimLight, float duration)
    {
        var darkStart = darkLight != null ? darkLight.intensity : 0f;
        var rimStart = rimLight != null ? rimLight.intensity : 0f;
        var elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / duration;
            var fade = 1f - t * t;

            if (darkLight != null)
                darkLight.intensity = darkStart * fade;

            if (rimLight != null)
                rimLight.intensity = rimStart * fade;

            yield return null;
        }

        if (darkLight != null)
            darkLight.intensity = 0f;

        if (rimLight != null)
            rimLight.intensity = 0f;
    }

    void EnsureOuterSpaceAudio()
    {
        if (_outerSpaceSource != null)
            return;

        _outerSpaceSource = new GameObject("Astral Ground Rumble").AddComponent<AudioSource>();
        _outerSpaceSource.playOnAwake = false;
        _outerSpaceSource.loop = true;
        _outerSpaceSource.priority = 32;
        _outerSpaceSource.dopplerLevel = 0f;

        _outerSpaceSource.spatialBlend = 1f;
        _outerSpaceSource.spatialize = true;
        _outerSpaceSource.rolloffMode = AudioRolloffMode.Linear;
        _outerSpaceSource.minDistance = outerSpaceMinDistance;
        _outerSpaceSource.maxDistance = outerSpaceMaxDistance;
    }

    void PreloadAudio()
    {
        if (outerSpaceClip != null && outerSpaceClip.loadState != AudioDataLoadState.Loaded)
            outerSpaceClip.LoadAudioData();

        foreach (var clip in damageTickClips)
        {
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }

    void PlayOuterSpaceAudio(Vector3 center)
    {
        if (outerSpaceClip == null)
            return;

        EnsureOuterSpaceAudio();
        _outerSpaceSource.transform.position = center;

        if (_outerSpaceRoutine != null)
            StopCoroutine(_outerSpaceRoutine);

        _outerSpaceHoldActive = true;
        _outerSpaceRoutine = StartCoroutine(OuterSpaceAudioRoutine());
    }

    void ReleaseOuterSpaceAudio()
    {
        _outerSpaceHoldActive = false;
    }

    IEnumerator OuterSpaceAudioRoutine()
    {
        _outerSpaceSource.clip = outerSpaceClip;
        _outerSpaceSource.volume = 0f;
        _outerSpaceSource.Play();

        var fadeIn = Mathf.Max(outerSpaceFadeInSeconds, 0.01f);
        var elapsed = 0f;
        while (elapsed < fadeIn)
        {
            elapsed += Time.deltaTime;
            _outerSpaceSource.volume = outerSpaceVolume * Mathf.SmoothStep(0f, 1f, elapsed / fadeIn);
            yield return null;
        }

        _outerSpaceSource.volume = outerSpaceVolume;

        while (_outerSpaceHoldActive)
            yield return null;

        var fadeOut = Mathf.Max(outerSpaceFadeOutSeconds, 0.01f);
        elapsed = 0f;
        while (elapsed < fadeOut)
        {
            elapsed += Time.deltaTime;
            _outerSpaceSource.volume = outerSpaceVolume * (1f - Mathf.SmoothStep(0f, 1f, elapsed / fadeOut));
            yield return null;
        }

        _outerSpaceSource.Stop();
        _outerSpaceSource.volume = 0f;
        _outerSpaceRoutine = null;
    }
}
