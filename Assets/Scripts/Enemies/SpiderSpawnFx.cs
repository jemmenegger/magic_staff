using System.Collections;
using UnityEngine;

/// <summary>
/// Summon burst when a spider appears: random whoosh, green crystal flash light, and a small smoke puff.
/// </summary>
public class SpiderSpawnFx : MonoBehaviour
{
    public static SpiderSpawnFx Instance { get; private set; }

    [Header("Audio")]
    [SerializeField] AudioClip[] summonClips;
    [SerializeField] float volume = 0.74f;
    [Tooltip("Full volume within this radius; falls off to silent at Max Distance.")]
    [SerializeField] float minDistance = 2f;
    [SerializeField] float maxDistance = 52f;
    [Tooltip("Extra volume multiplier at max range so distant spawners stay audible.")]
    [SerializeField] float farVolumeBoost = 1.65f;
    [SerializeField] float bigEnemyVolumeBoost = 1.32f;

    [Header("Light flash")]
    [SerializeField] Color tintColor = new(0.48f, 0.96f, 0.82f, 1f);
    [SerializeField] float lightPeakIntensity = 5.5f;
    [SerializeField] float lightRange = 6f;
    [SerializeField] float lightFadeSeconds = 0.62f;

    [Header("Smoke puff")]
    [SerializeField] float smokeScale = 0.85f;
    [SerializeField] float smokeLifetime = 1.1f;

    Material _smokeMaterialTemplate;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        PreloadClips();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void Play(Vector3 position, float enemyScale = 1f)
    {
        PlaySound(position, enemyScale);
        StartCoroutine(PlayRoutine(position, Mathf.Max(enemyScale, 0.5f)));
    }

    IEnumerator PlayRoutine(Vector3 position, float scale)
    {
        var root = new GameObject("SpiderSpawnBurst");
        root.transform.position = position;

        var lightGo = new GameObject("FlashLight");
        lightGo.transform.SetParent(root.transform, false);
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = LightColorFromTint(tintColor);
        light.intensity = lightPeakIntensity * scale;
        light.range = lightRange * scale;
        light.shadows = LightShadows.None;

        var smokeRoot = new GameObject("SmokePuff");
        smokeRoot.transform.SetParent(root.transform, false);
        CreateSmokePuff(smokeRoot.transform, scale);
        foreach (var ps in smokeRoot.GetComponentsInChildren<ParticleSystem>())
            ps.Play(true);

        var peak = lightPeakIntensity * scale;
        var elapsed = 0f;
        var fadeDuration = Mathf.Max(lightFadeSeconds, 0.05f);
        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / fadeDuration;
            light.intensity = Mathf.Lerp(peak, 0f, t * t);
            yield return null;
        }

        light.intensity = 0f;
        Destroy(root, smokeLifetime + 0.15f);
    }

    void CreateSmokePuff(Transform parent, float scale)
    {
        var puffScale = smokeScale * scale;
        var go = new GameObject("SummonSmoke");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.35f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.28f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.28f * puffScale, 0.58f * puffScale);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.04f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.RoundToInt(24f * puffScale);
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, Mathf.Max(8, Mathf.RoundToInt(14f * puffScale))),
            new ParticleSystem.Burst(0.07f, Mathf.Max(4, Mathf.RoundToInt(6f * puffScale)))
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.22f * puffScale;
        shape.arc = 360f;
        shape.randomDirectionAmount = 0.4f;
        shape.sphericalDirectionAmount = 0.3f;

        var velocityOverLifetime = ps.velocityOverLifetime;
        velocityOverLifetime.enabled = true;
        velocityOverLifetime.space = ParticleSystemSimulationSpace.World;
        var drift = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);
        velocityOverLifetime.x = drift;
        velocityOverLifetime.y = new ParticleSystem.MinMaxCurve(0.12f, 0.34f);
        velocityOverLifetime.z = drift;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.45f),
            new Keyframe(0.2f, 1f),
            new Keyframe(0.55f, 1.25f),
            new Keyframe(1f, 1.6f)));

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var core = new Color(tintColor.r, tintColor.g, tintColor.b, 1f);
        var mid = Color.Lerp(core, Color.white, 0.35f);
        var fade = new Color(core.r * 0.65f, core.g * 0.65f, core.b * 0.65f, 1f);
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(core * 1.35f, 0f),
                new GradientColorKey(mid, 0.35f),
                new GradientColorKey(fade, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.78f, 0f),
                new GradientAlphaKey(0.52f, 0.4f),
                new GradientAlphaKey(0.18f, 0.75f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, GetSmokeMaterial());
    }

    Material GetSmokeMaterial()
    {
        if (_smokeMaterialTemplate == null)
        {
            var hdr = new Color(tintColor.r * 2.2f, tintColor.g * 2.2f, tintColor.b * 2.2f, 0.88f);
            _smokeMaterialTemplate = StaffQuestVfxUtil.CreateParticleMaterial(hdr);
            StaffQuestVfxUtil.EnsureTransparentParticleMaterial(_smokeMaterialTemplate);
            StaffQuestVfxUtil.BindSoftDotTexture(_smokeMaterialTemplate);
        }

        return new Material(_smokeMaterialTemplate);
    }

    static Color LightColorFromTint(Color tint)
    {
        var max = Mathf.Max(tint.r, tint.g, tint.b, 0.001f);
        return new Color(tint.r / max, tint.g / max, tint.b / max, 1f);
    }

    void PlaySound(Vector3 position, float enemyScale = 1f)
    {
        var clip = PickRandomClip(summonClips);
        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        var go = new GameObject("SpiderSummonSfx");
        go.transform.position = position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = ComputeSpawnVolume(position, enemyScale);
        source.pitch = Random.Range(0.94f, 1.06f);
        source.spatialBlend = 1f;
        source.spatialize = true;
        source.spread = 18f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;
        source.Play();

        var lifetime = Mathf.Max(clip.length, 0.35f) / Mathf.Max(source.pitch, 0.01f) + 0.15f;
        Destroy(go, lifetime);
    }

    float ComputeSpawnVolume(Vector3 position, float enemyScale)
    {
        var listener = ResolveListenerTransform();
        var scaleMul = Mathf.Lerp(1f, bigEnemyVolumeBoost, Mathf.InverseLerp(0.85f, 2.2f, enemyScale));
        if (listener == null)
            return volume * scaleMul;

        var dist = Vector3.Distance(position, listener.position);
        var distanceMul = Mathf.Lerp(1f, farVolumeBoost, Mathf.InverseLerp(minDistance, maxDistance, dist));
        return volume * distanceMul * scaleMul;
    }

    static Transform ResolveListenerTransform()
    {
        var rig = Object.FindAnyObjectByType<OVRCameraRig>();
        if (rig != null && rig.centerEyeAnchor != null)
            return rig.centerEyeAnchor;

        var listener = Object.FindAnyObjectByType<AudioListener>();
        return listener != null ? listener.transform : null;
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
