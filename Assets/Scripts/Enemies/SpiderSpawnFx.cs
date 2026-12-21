using System.Collections;
using UnityEngine;

/// <summary>
/// Spawn feedback: whoosh + green point-light flash (fades out) + large smoke puff (fades out).
/// Burst VFX is pre-built once and reused to avoid first-spawn hitches on Quest.
/// </summary>
public class SpiderSpawnFx : MonoBehaviour
{
    static readonly Color SpectralBlue = new(0.18f, 0.8f, 1f, 1f);

    sealed class SpectralBurst
    {
        public ParticleSystem Smoke;
        public Light Light;
        public Coroutine Fade;
    }

    public static SpiderSpawnFx Instance { get; private set; }

    [Header("Audio")]
    [SerializeField] AudioClip[] summonClips;
    [SerializeField] float volume = 0.74f;
    [SerializeField] float minDistance = 2f;
    [SerializeField] float maxDistance = 52f;
    [SerializeField] float farVolumeBoost = 1.65f;
    [SerializeField] float bigEnemyVolumeBoost = 1.32f;

    [Header("Light flash")]
    [SerializeField] Color tintColor = SpiderDeathFloorSplash.DefaultCrystalColor;
    [SerializeField] float lightPeakIntensity = 10f;
    [SerializeField] float lightRange = 10f;
    [SerializeField] float lightFadeSeconds = 0.65f;

    [Header("Smoke")]
    [SerializeField] float smokeScale = 3.5f;
    [SerializeField] float smokeLifetime = 1.6f;

    Material _smokeMat;
    Material _spectralSmokeMat;
    Material _dustMat;
    readonly SpectralBurst[] _spectralBursts = new SpectralBurst[4];
    ParticleSystem _groundDust;
    int _nextSpectralBurst;
    GameObject _burstRoot;
    Light _flashLight;
    Transform _smokeRoot;
    ParticleSystem _smokePs;
    Coroutine _flashRoutine;
    Coroutine _releaseRoutine;
    bool _warmedUp;

    void Awake()
    {
        Instance = this;
        Warmup();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (_smokeMat != null)
            Destroy(_smokeMat);
        if (_spectralSmokeMat != null)
            Destroy(_spectralSmokeMat);
        if (_dustMat != null)
            Destroy(_dustMat);
    }

    public void Warmup()
    {
        if (_warmedUp)
            return;
        PreloadClips();
        EnsureBurstPool();
        PrepareExtraSmoke();
        _warmedUp = true;
    }

    /// <summary>Fire one hidden burst so GPU/shaders compile before the first real spawn.</summary>
    public void PrewarmBurst(Vector3 hiddenPosition)
    {
        Warmup();
        if (_burstRoot == null)
            return;

        ActivateBurst(hiddenPosition, 1f, playSound: false);
        if (_flashRoutine != null)
            StopCoroutine(_flashRoutine);
        if (_releaseRoutine != null)
            StopCoroutine(_releaseRoutine);

        _flashRoutine = null;
        _releaseRoutine = null;
        _flashLight.intensity = 0f;
        _smokePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        _burstRoot.SetActive(false);
    }

    public void Play(Vector3 position, float enemyScale = 1f, bool playSound = true)
    {
        if (!_warmedUp)
            Warmup();

        var scale = Mathf.Max(enemyScale, 0.5f);
        var ground = SnapToGround(position);
        ActivateBurst(ground, scale, playSound);
    }

    public void PlaySpectralPuff(Vector3 center, float size, float strength)
    {
        Warmup();
        var burst = _spectralBursts[_nextSpectralBurst];
        _nextSpectralBurst = (_nextSpectralBurst + 1) % _spectralBursts.Length;
        if (burst.Fade != null)
            StopCoroutine(burst.Fade);

        burst.Smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        burst.Smoke.transform.position = center;
        float drift = Mathf.Min(1f, size);
        var main = burst.Smoke.main;
        main.startColor = new Color(1f, 1f, 1f, strength);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f * size, 1.1f * size);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f * drift, 0.35f * drift);
        main.gravityModifier = -0.03f * drift;
        var shape = burst.Smoke.shape;
        shape.radius = 0.42f * size;
        var velocity = burst.Smoke.velocityOverLifetime;
        velocity.x = velocity.z = new ParticleSystem.MinMaxCurve(-0.12f * drift, 0.12f * drift);
        velocity.y = new ParticleSystem.MinMaxCurve(0.15f * drift, 0.45f * drift);
        burst.Light.range = 2.5f * size;
        burst.Fade = StartCoroutine(FadeLight(burst.Light, lightPeakIntensity * strength * drift * 0.45f));
        burst.Smoke.Play();
    }

    public void PlayGroundDust(Vector3 center, float radius)
    {
        Warmup();
        _groundDust.transform.position = center;
        if (!_groundDust.isPlaying)
            _groundDust.Play();

        var terrains = Terrain.activeTerrains;
        float angle = Random.Range(0f, Mathf.PI * 2f);
        const int puffCount = 8;
        for (int i = 0; i < puffCount; i++)
        {
            float distance = radius * (i % 2 == 0 ? 0.78f : 0.50f);
            var position = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
            if (SpiderGroundQuery.TrySampleTerrainHeight(position, terrains, out var ground))
                position = ground;

            _groundDust.Emit(new ParticleSystem.EmitParams
            {
                position = position + Vector3.up * 0.36f,
                startSize = radius * Random.Range(0.58f, 0.74f)
            }, 1);
            angle += Mathf.PI * 2f / puffCount;
        }
    }

    void PrepareExtraSmoke()
    {
        _spectralSmokeMat = StaffQuestVfxUtil.CreateParticleMaterial(SpectralBlue);
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(_spectralSmokeMat);
        for (int i = 0; i < _spectralBursts.Length; i++)
        {
            var root = new GameObject("Spectral Puff");
            root.transform.SetParent(transform, false);
            var smoke = BuildSmokeParticle(root.transform, 1f, SpectralBlue, _spectralSmokeMat);
            var flash = root.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.shadows = LightShadows.None;
            flash.color = SpectralBlue;
            flash.intensity = 0f;
            _spectralBursts[i] = new SpectralBurst { Smoke = smoke, Light = flash };
        }

        var dust = new GameObject("Astral Ground Dust");
        dust.transform.SetParent(transform, false);
        var dustColor = new Color(0.30f, 0.30f, 0.30f);
        _dustMat = StaffQuestVfxUtil.CreateParticleMaterial(Color.white);
        _groundDust = BuildSmokeParticle(dust.transform, 0.46f, dustColor, _dustMat);
        var main = _groundDust.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.48f, 0.9f);
        main.startColor = new Color(0.75f, 0.75f, 0.75f, 0.58f);
        main.maxParticles = 48;
        var emission = _groundDust.emission;
        emission.enabled = false;
        var shape = _groundDust.shape;
        shape.enabled = false;
    }

    void ActivateBurst(Vector3 groundPoint, float scale, bool playSound)
    {
        EnsureBurstPool();

        if (_flashRoutine != null)
            StopCoroutine(_flashRoutine);
        if (_releaseRoutine != null)
            StopCoroutine(_releaseRoutine);

        _burstRoot.transform.position = groundPoint;
        _burstRoot.transform.localScale = Vector3.one * scale;
        _burstRoot.SetActive(true);

        _flashLight.range = lightRange * scale;
        _flashLight.intensity = lightPeakIntensity * scale;

        _smokeRoot.localScale = Vector3.one;

        RestartParticle(_smokePs);

        if (playSound)
            PlaySound(groundPoint, scale);

        _flashRoutine = StartCoroutine(FlashLightRoutine(scale));
        _releaseRoutine = StartCoroutine(ReleaseBurstRoutine());
    }

    IEnumerator FlashLightRoutine(float scale)
    {
        yield return FadeLight(_flashLight, lightPeakIntensity * scale);
        _flashRoutine = null;
    }

    IEnumerator FadeLight(Light light, float peak)
    {
        var fadeDuration = Mathf.Max(lightFadeSeconds, 0.05f);
        var elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / fadeDuration;
            if (light == null)
                yield break;
            light.intensity = Mathf.Lerp(peak, 0f, t * t);
            yield return null;
        }

        if (light != null)
            light.intensity = 0f;
    }

    IEnumerator ReleaseBurstRoutine()
    {
        yield return new WaitForSeconds(smokeLifetime + 0.15f);

        if (_smokePs != null)
            _smokePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        if (_burstRoot != null)
            _burstRoot.SetActive(false);

        _releaseRoutine = null;
    }

    void EnsureBurstPool()
    {
        if (_burstRoot != null)
            return;

        EnsureSmokeMaterial();

        _burstRoot = new GameObject("SpiderSpawnBurstPool");
        _burstRoot.transform.SetParent(transform, false);
        _burstRoot.SetActive(false);

        var lightGo = new GameObject("FlashLight");
        lightGo.transform.SetParent(_burstRoot.transform, false);
        lightGo.transform.localPosition = Vector3.up * 0.35f;

        _flashLight = lightGo.AddComponent<Light>();
        _flashLight.type = LightType.Point;
        _flashLight.color = LightColorFromTint(tintColor);
        _flashLight.shadows = LightShadows.None;

        _smokeRoot = new GameObject("SpiderSpawnSmoke").transform;
        _smokeRoot.SetParent(_burstRoot.transform, false);
        _smokeRoot.localPosition = Vector3.up * 0.12f;
        _smokePs = BuildSmokeParticle(_smokeRoot, smokeScale, tintColor, _smokeMat);
    }

    ParticleSystem BuildSmokeParticle(Transform parent, float puffScale, Color tint, Material material)
    {
        var ps = parent.gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var driftScale = Mathf.Min(1f, puffScale);
        var main = ps.main;
        main.duration = 0.35f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, smokeLifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f * driftScale, 0.35f * driftScale);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f * puffScale, 1.1f * puffScale);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.03f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 64;
        main.playOnAwake = false;

        var smokeTint = Color.Lerp(tint, Color.white, 0.3f);
        smokeTint.a = 0.85f;
        var startColor = main.startColor;
        startColor.mode = ParticleSystemGradientMode.Color;
        startColor.color = new Color(smokeTint.r * 1.6f, smokeTint.g * 1.6f, smokeTint.b * 1.6f, smokeTint.a);

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, 16),
            new ParticleSystem.Burst(0.06f, 8)
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.42f * puffScale;
        shape.arc = 360f;
        shape.randomDirectionAmount = 0.45f;
        shape.sphericalDirectionAmount = 0.35f;

        var velocityOverLifetime = ps.velocityOverLifetime;
        velocityOverLifetime.enabled = true;
        velocityOverLifetime.space = ParticleSystemSimulationSpace.World;
        var drift = new ParticleSystem.MinMaxCurve(-0.12f * driftScale, 0.12f * driftScale);
        velocityOverLifetime.x = drift;
        velocityOverLifetime.y = new ParticleSystem.MinMaxCurve(0.15f * driftScale, 0.45f * driftScale);
        velocityOverLifetime.z = drift;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f),
            new Keyframe(0.2f, 1f),
            new Keyframe(0.55f, 1.3f),
            new Keyframe(1f, 1.5f)));

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var core = new Color(tint.r * 1.5f, tint.g * 1.5f, tint.b * 1.5f, 1f);
        var mid = Color.Lerp(core, Color.white, 0.4f);
        var fade = new Color(core.r * 0.6f, core.g * 0.6f, core.b * 0.6f, 1f);
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(core, 0f),
                new GradientColorKey(mid, 0.3f),
                new GradientColorKey(fade, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.9f, 0f),
                new GradientAlphaKey(0.55f, 0.35f),
                new GradientAlphaKey(0.2f, 0.65f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, material, additive: false);
        return ps;
    }

    static void RestartParticle(ParticleSystem ps)
    {
        if (ps == null)
            return;

        ps.Clear(true);
        ps.Play(true);
    }

    void EnsureSmokeMaterial()
    {
        if (_smokeMat != null)
            return;

        var hdr = new Color(tintColor.r * 2.4f, tintColor.g * 2.4f, tintColor.b * 2.4f, 0.9f);
        _smokeMat = StaffQuestVfxUtil.CreateParticleMaterial(hdr);
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(_smokeMat);
        StaffQuestVfxUtil.BindSoftDotTexture(_smokeMat);
    }

    static Vector3 SnapToGround(Vector3 position)
    {
        if (SpiderGroundQuery.TrySampleTerrainHeight(position, out var ground))
            return ground + Vector3.up * 0.05f;

        var rayOrigin = position + Vector3.up * 8f;
        return Physics.Raycast(rayOrigin, Vector3.down, out var hit, 24f, ~0, QueryTriggerInteraction.Ignore)
            ? hit.point + Vector3.up * 0.05f
            : position;
    }

    static Color LightColorFromTint(Color tint)
    {
        var max = Mathf.Max(tint.r, tint.g, tint.b, 0.001f);
        return new Color(tint.r / max, tint.g / max, tint.b / max, 1f);
    }

    void PlaySound(Vector3 position, float enemyScale)
    {
        var clip = PickRandomClip(summonClips);
        if (clip == null)
            return;

        StaffSpatialSfxPool.TryPlay(
            clip,
            position,
            ComputeSpawnVolume(position, enemyScale),
            minDistance,
            maxDistance,
            new Vector2(0.94f, 1.06f),
            StaffSpatialSfxPool.Category.General);
    }

    float ComputeSpawnVolume(Vector3 position, float enemyScale)
    {
        var listener = StaffListenerCache.Listener;
        var scaleMul = Mathf.Lerp(1f, bigEnemyVolumeBoost, Mathf.InverseLerp(0.85f, 2.2f, enemyScale));
        if (listener == null)
            return volume * scaleMul;

        var dist = Vector3.Distance(position, listener.position);
        var distanceMul = Mathf.Lerp(1f, farVolumeBoost, Mathf.InverseLerp(minDistance, maxDistance, dist));
        return volume * distanceMul * scaleMul;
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

    void PreloadClips()
    {
        if (summonClips == null)
            return;

        for (var i = 0; i < summonClips.Length; i++)
        {
            var clip = summonClips[i];
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }
}
