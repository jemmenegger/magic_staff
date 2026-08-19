using System.Collections;
using UnityEngine;

/// <summary>Spider that can be zapped by the staff lightning beam. Dies in a soft steam puff.</summary>
public class SpiderEnemy : MonoBehaviour
{
    [SerializeField] Transform puffOrigin;
    [SerializeField] Material smokeMaterial;
    [SerializeField] AudioClip[] squishClips;
    [SerializeField] float squishVolume = 1.05f;
    [SerializeField] float squishMinDistance = 1f;
    [SerializeField] float squishMaxDistance = 24f;
    [SerializeField] float hideDelay = 0.06f;
    [SerializeField] float puffLifetime = 1.65f;

    [Header("Floor splash")]
    [SerializeField] Color floorSplashColor = new(0.48f, 0.96f, 0.82f, 0.52f);
    [SerializeField] float floorSplashRadius = 0.78f;
    [SerializeField] float floorSplashLifetime = 26f;

    static Material _smokeMaterialTemplate;

    bool _dead;
    EnemySpawner _spawner;

    public bool IsDead => _dead;

    public void BindSpawner(EnemySpawner spawner)
    {
        _spawner = spawner;
    }

    void Awake()
    {
        PreloadSquishClips();
    }

    public void DieFromLightning(Vector3 hitPoint)
    {
        if (_dead)
            return;

        _dead = true;
        _spawner?.NotifyEnemyKilled(this);
        StartCoroutine(DeathRoutine(hitPoint));
    }

    IEnumerator DeathRoutine(Vector3 hitPoint)
    {
        var origin = GetPuffPosition(hitPoint);
        PlaySquishSound(origin);
        SpiderDeathFloorSplash.Spawn(origin, floorSplashColor, floorSplashRadius, floorSplashLifetime);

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
        CreateSmokeFogPuff(root.transform);
        return root;
    }

    void CreateSmokeFogPuff(Transform parent)
    {
        var go = new GameObject("SmokeFog");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.45f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.15f, 1.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.28f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.72f, 1.28f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.02f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 42;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, 28),
            new ParticleSystem.Burst(0.1f, 14)
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.48f;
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

    void PreloadSquishClips()
    {
        if (squishClips == null)
            return;

        for (var i = 0; i < squishClips.Length; i++)
        {
            var clip = squishClips[i];
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }

    AudioClip PickRandomSquishClip()
    {
        if (squishClips == null || squishClips.Length == 0)
            return null;

        var start = Random.Range(0, squishClips.Length);
        for (var i = 0; i < squishClips.Length; i++)
        {
            var clip = squishClips[(start + i) % squishClips.Length];
            if (clip != null)
                return clip;
        }

        return null;
    }

    void PlaySquishSound(Vector3 position)
    {
        var clip = PickRandomSquishClip();
        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        var go = new GameObject("SpiderSquishSfx");
        go.transform.position = position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = squishVolume;
        source.pitch = Random.Range(0.92f, 1.08f);
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = squishMinDistance;
        source.maxDistance = squishMaxDistance;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;
        source.Play();

        var lifetime = Mathf.Max(clip.length, 0.35f) / Mathf.Max(source.pitch, 0.01f) + 0.15f;
        Destroy(go, lifetime);
    }
}
