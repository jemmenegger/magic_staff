using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Spider that can be zapped by the staff lightning beam. Dies in a soft steam puff.</summary>
public class SpiderEnemy : MonoBehaviour
{
    [SerializeField] Transform puffOrigin;
    [SerializeField] Material smokeMaterial;
    [Header("Health")]
    [SerializeField] int maxHealth = 1;

    [Header("Hit feedback")]
    [SerializeField] AudioClip[] hitClips;
    [SerializeField] float hitVolume = 0.95f;
    [SerializeField] float hitMinDistance = 1f;
    [SerializeField] float hitMaxDistance = 22f;
    [SerializeField] float audioVolumeScale = 1f;
    [SerializeField] bool spawnHitSmoke = true;

    [Header("Death")]
    [SerializeField] AudioClip[] squishClips;
    [SerializeField] float squishVolume = 1.05f;
    [SerializeField] float squishMinDistance = 1f;
    [SerializeField] float squishMaxDistance = 24f;
    [SerializeField] float hideDelay = 0.06f;
    [SerializeField] float puffLifetime = 1.65f;
    [SerializeField] float deathPuffScale = 1f;

    [Header("Floor splash")]
    [SerializeField] Color floorSplashColor = new(0.48f, 0.96f, 0.82f, 0.52f);
    [SerializeField] float floorSplashRadius = 0.78f;
    [SerializeField] float floorSplashLifetime = 26f;

    static Material _smokeMaterialTemplate;
    static readonly List<SpiderEnemy> ActiveSpiders = new();

    public static IReadOnlyList<SpiderEnemy> AllActive => ActiveSpiders;

    bool _dead;
    float _health;
    EnemySpawner _spawner;
    int _spawnWaveIndex = -1;

    public bool IsDead => _dead;
    public int CurrentHealth => Mathf.CeilToInt(_health);
    public int MaxHealth => Mathf.Max(1, maxHealth);

    public void BindSpawner(EnemySpawner spawner, int waveIndex = -1)
    {
        _spawner = spawner;
        _spawnWaveIndex = waveIndex;
    }

    void OnEnable()
    {
        if (!ActiveSpiders.Contains(this))
            ActiveSpiders.Add(this);
    }

    void OnDisable()
    {
        ActiveSpiders.Remove(this);
    }

    void OnDestroy()
    {
        if (!_dead && _spawner != null && _spawnWaveIndex >= 0)
            _spawner.NotifyEnemyKilled(this, _spawnWaveIndex);
    }

    void Awake()
    {
        _health = MaxHealth;
        PreloadClips(hitClips);
        PreloadClips(squishClips);
    }

    /// <summary>Normal staff poke/lightning beam — respects health (big spiders need multiple hits).</summary>
    public void TakeBeamDamage(Vector3 hitPoint)
    {
        TakeDamage(1f, hitPoint);
    }

    public void TakeDamage(float damage, Vector3 hitPoint)
    {
        if (_dead || damage <= 0f)
            return;

        _health = Mathf.Max(0f, _health - damage);
        if (_health <= 0)
        {
            DieFromLightning(hitPoint);
            return;
        }

        PlayHitSound(hitPoint);
        if (spawnHitSmoke)
            SpawnHitSmoke(hitPoint);
    }

    /// <summary>Eclipse sky strike and other finishers — always instant kill.</summary>
    public void DieFromLightning(Vector3 hitPoint)
    {
        if (_dead)
            return;

        _dead = true;
        _spawner?.NotifyEnemyKilled(this, _spawnWaveIndex >= 0 ? _spawnWaveIndex : 0);
        StartCoroutine(DeathRoutine(hitPoint));
    }

    IEnumerator DeathRoutine(Vector3 hitPoint)
    {
        var origin = GetPuffPosition(hitPoint);
        PlaySquishSound(origin);
        var splashAnchor = transform.position;
        splashAnchor.y = origin.y;
        SpiderDeathFloorSplash.Spawn(splashAnchor, floorSplashColor, floorSplashRadius, floorSplashLifetime);

        if (hideDelay > 0f)
            yield return new WaitForSeconds(hideDelay);

        HideSpider();
        var puffRoot = SpawnDeathPuff(origin);
        foreach (var ps in puffRoot.GetComponentsInChildren<ParticleSystem>())
            ps.Play(true);

        yield return new WaitForSeconds(puffLifetime);
        if (puffRoot != null)
            Destroy(puffRoot);

        Destroy(gameObject);
    }

    float GetFeedbackScale()
    {
        if (deathPuffScale > 0f)
            return deathPuffScale;

        var scale = transform.lossyScale;
        return Mathf.Clamp(Mathf.Max(scale.x, scale.y, scale.z), 1f, 6f);
    }

    void SpawnHitSmoke(Vector3 position)
    {
        var root = new GameObject("SpiderHitPuff");
        root.transform.position = position;
        CreateSmokeFogPuff(root.transform, GetFeedbackScale(), lightHit: true);

        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>())
            ps.Play(true);

        Destroy(root, 1.05f);
    }

    Vector3 GetPuffPosition(Vector3 hitPoint)
    {
        if (puffOrigin != null)
            return puffOrigin.position;

        var renderers = GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return hitPoint;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds.center;
    }

    void HideSpider()
    {
        foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            renderer.enabled = false;

        foreach (var collider in GetComponentsInChildren<Collider>(true))
            collider.enabled = false;

        foreach (var behaviour in GetComponents<MonoBehaviour>())
        {
            if (behaviour != null && behaviour != this)
                behaviour.enabled = false;
        }
    }

    GameObject SpawnDeathPuff(Vector3 position)
    {
        var root = new GameObject("SpiderDeathPuff");
        root.transform.position = position;
        CreateSmokeFogPuff(root.transform, GetFeedbackScale(), lightHit: false);
        return root;
    }

    void CreateSmokeFogPuff(Transform parent, float feedbackScale, bool lightHit)
    {
        var scale = Mathf.Max(feedbackScale, 0.25f);
        var puffScale = lightHit ? scale * 0.34f : scale;

        var go = new GameObject(lightHit ? "HitSmoke" : "SmokeFog");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = lightHit ? 0.28f : 0.45f;
        main.loop = false;
        main.startLifetime = lightHit
            ? new ParticleSystem.MinMaxCurve(0.55f, 0.95f)
            : new ParticleSystem.MinMaxCurve(1.15f, 1.95f);
        main.startSpeed = lightHit
            ? new ParticleSystem.MinMaxCurve(0.04f, 0.16f)
            : new ParticleSystem.MinMaxCurve(0.05f, 0.28f);
        main.startSize = lightHit
            ? new ParticleSystem.MinMaxCurve(0.34f * puffScale, 0.62f * puffScale)
            : new ParticleSystem.MinMaxCurve(0.72f * puffScale, 1.28f * puffScale);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.02f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = lightHit ? 20 : Mathf.RoundToInt(42f * puffScale);
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        if (lightHit)
        {
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, Mathf.Max(6, Mathf.RoundToInt(10f * puffScale))),
                new ParticleSystem.Burst(0.08f, Mathf.Max(3, Mathf.RoundToInt(5f * puffScale)))
            });
        }
        else
        {
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, Mathf.Max(18, Mathf.RoundToInt(28f * puffScale))),
                new ParticleSystem.Burst(0.1f, Mathf.Max(10, Mathf.RoundToInt(14f * puffScale)))
            });
        }

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = (lightHit ? 0.26f : 0.48f) * puffScale;
        shape.arc = 360f;
        shape.randomDirectionAmount = 0.35f;
        shape.sphericalDirectionAmount = 0.25f;

        var velocityOverLifetime = ps.velocityOverLifetime;
        velocityOverLifetime.enabled = true;
        velocityOverLifetime.space = ParticleSystemSimulationSpace.World;
        var drift = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        velocityOverLifetime.x = drift;
        velocityOverLifetime.y = new ParticleSystem.MinMaxCurve(0.05f, 0.22f);
        velocityOverLifetime.z = drift;

        var limitVelocity = ps.limitVelocityOverLifetime;
        limitVelocity.enabled = true;
        limitVelocity.drag = 0.45f;
        limitVelocity.dampen = 0.12f;

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.28f;
        noise.frequency = 0.55f;
        noise.scrollSpeed = 0.25f;
        noise.damping = true;
        noise.quality = ParticleSystemNoiseQuality.Medium;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f),
            new Keyframe(0.18f, 1f),
            new Keyframe(0.5f, 1.35f),
            new Keyframe(1f, 1.75f)));

        var rotationOverLifetime = ps.rotationOverLifetime;
        rotationOverLifetime.enabled = true;
        rotationOverLifetime.z = new ParticleSystem.MinMaxCurve(-45f, 45f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.97f, 0.98f, 1f), 0f),
                new GradientColorKey(new Color(0.92f, 0.93f, 0.96f), 0.45f),
                new GradientColorKey(new Color(0.82f, 0.84f, 0.88f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.82f, 0f),
                new GradientAlphaKey(0.58f, 0.35f),
                new GradientAlphaKey(0.28f, 0.72f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, GetSmokeMaterial());
    }

    Material GetSmokeMaterial()
    {
        if (smokeMaterial != null)
        {
            var mat = new Material(smokeMaterial);
            StaffQuestVfxUtil.EnsureTransparentParticleMaterial(mat);
            StaffQuestVfxUtil.BindSoftDotTexture(mat);
            return mat;
        }

        if (_smokeMaterialTemplate == null)
            _smokeMaterialTemplate = StaffQuestVfxUtil.CreateParticleMaterial(new Color(0.98f, 0.99f, 1f, 0.92f));

        return new Material(_smokeMaterialTemplate);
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

    static AudioClip PickRandomClip(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0)
            return null;

        var start = Random.Range(0, clips.Length);
        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[(start + i) % clips.Length];
            if (clip != null)
                return clip;
        }

        return null;
    }

    void PlayHitSound(Vector3 position)
    {
        PlaySpatialClip(
            PickRandomClip(hitClips),
            position,
            hitVolume * audioVolumeScale,
            hitMinDistance,
            hitMaxDistance,
            Random.Range(0.94f, 1.06f),
            "SpiderHitSfx");
    }

    void PlaySquishSound(Vector3 position)
    {
        PlaySpatialClip(
            PickRandomClip(squishClips),
            position,
            squishVolume * audioVolumeScale,
            squishMinDistance,
            squishMaxDistance,
            Random.Range(0.92f, 1.08f),
            "SpiderSquishSfx");
    }

    static void PlaySpatialClip(
        AudioClip clip,
        Vector3 position,
        float volume,
        float minDistance,
        float maxDistance,
        float pitch,
        string objectName)
    {
        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        StaffSpatialSfxPool.TryPlay(
            clip,
            position,
            volume,
            minDistance,
            maxDistance,
            new Vector2(pitch, pitch),
            StaffSpatialSfxPool.Category.Combat);
    }
}
