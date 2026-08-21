using System.Collections;
using UnityEngine;

/// <summary>
/// Occasionally plays spatial hisses/crawls so spiders feel alive — never loops nonstop.
/// </summary>
[RequireComponent(typeof(SpiderEnemy))]
public class SpiderIdleVocals : MonoBehaviour
{
    [Header("Clips")]
    [SerializeField] AudioClip[] vocalClips;

    [Header("Timing")]
    [Tooltip("Random wait between vocal attempts.")]
    [SerializeField] float minInterval = 5f;
    [SerializeField] float maxInterval = 12f;
    [Tooltip("Chance each interval actually plays (0–1).")]
    [Range(0f, 1f)]
    [SerializeField] float playChance = 0.85f;
    [SerializeField] Vector2 startDelayRange = new(0.8f, 4f);

    [Header("Audio")]
    [SerializeField] float volume = 0.55f;
    [SerializeField] float minDistance = 0.9f;
    [SerializeField] float maxDistance = 20f;
    [SerializeField] Vector2 pitchRange = new(0.92f, 1.08f);
    [Tooltip("Optional multiplier for bigger spiders.")]
    [SerializeField] float volumeScale = 1f;

    SpiderEnemy _spider;
    Coroutine _loop;

    void Awake()
    {
        _spider = GetComponent<SpiderEnemy>();
        PreloadClips();
    }

    void Start()
    {
        BeginLoop();
    }

    void OnEnable()
    {
        BeginLoop();
    }

    void OnDisable()
    {
        if (_loop != null)
        {
            StopCoroutine(_loop);
            _loop = null;
        }
    }

    void BeginLoop()
    {
        if (!isActiveAndEnabled || vocalClips == null || vocalClips.Length == 0)
            return;

        if (_loop != null)
            return;

        _loop = StartCoroutine(VocalLoop());
    }

    IEnumerator VocalLoop()
    {
        yield return new WaitForSeconds(Random.Range(startDelayRange.x, startDelayRange.y));

        while (enabled && _spider != null && !_spider.IsDead)
        {
            if (Random.value <= playChance)
                PlayVocal();

            yield return new WaitForSeconds(Random.Range(minInterval, maxInterval));
        }

        _loop = null;
    }

    void PlayVocal()
    {
        var clip = PickRandomClip(vocalClips);
        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        var scale = Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z, 0.5f);
        var loudness = volume * volumeScale * Mathf.Lerp(0.9f, 1.2f, Mathf.InverseLerp(0.5f, 2.5f, scale));

        var go = new GameObject("SpiderIdleVocalSfx");
        go.transform.position = transform.position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = loudness;
        source.spatialBlend = 1f;
        source.spatialize = true;
        source.spread = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;

        var pitch = SpellDrawSlowMotionAudio.ConfigureSpatialOneShot(go, source, pitchRange);
        source.Play();

        Destroy(go, SpellDrawSlowMotionAudio.OneShotLifetime(clip, pitch, 0.12f));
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
        if (vocalClips == null)
            return;

        for (var i = 0; i < vocalClips.Length; i++)
        {
            var clip = vocalClips[i];
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }
}
