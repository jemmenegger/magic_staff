using System.Collections;
using UnityEngine;

/// <summary>
/// Quiet looping background bed that starts when the first combat wave begins.
/// </summary>
[RequireComponent(typeof(WaveDirector))]
public class WaveBackgroundMusic : MonoBehaviour
{
    [SerializeField] WaveDirector waveDirector;
    [SerializeField] AudioClip track;
    [SerializeField] float volume = 0.11f;
    [SerializeField] float fadeInSeconds = 2.8f;
    [SerializeField] float fadeOutSeconds = 3.4f;

    AudioSource _source;
    Coroutine _fadeRoutine;
    bool _started;

    void Awake()
    {
        waveDirector ??= GetComponent<WaveDirector>();
    }

    void OnEnable()
    {
        if (waveDirector == null)
            return;

        waveDirector.WaveStarted += HandleWaveStarted;
        waveDirector.WaveSequenceCompleted += HandleWaveSequenceCompleted;
    }

    void OnDisable()
    {
        if (waveDirector == null)
            return;

        waveDirector.WaveStarted -= HandleWaveStarted;
        waveDirector.WaveSequenceCompleted -= HandleWaveSequenceCompleted;
    }

    void HandleWaveStarted(int waveIndex)
    {
        if (_started || waveIndex != 0 || track == null)
            return;

        _started = true;
        EnsureSource();
        StartTrack();
    }

    void EnsureSource()
    {
        if (_source != null)
            return;

        _source = gameObject.AddComponent<AudioSource>();
        _source.clip = track;
        _source.loop = true;
        _source.volume = 0f;
        _source.spatialBlend = 0f;
        _source.playOnAwake = false;
        _source.priority = 160;
        _source.dopplerLevel = 0f;

        if (track.loadState != AudioDataLoadState.Loaded)
            track.LoadAudioData();
    }

    void StartTrack()
    {
        EnsureSource();
        if (_source.isPlaying)
            return;

        _source.Play();

        if (_fadeRoutine != null)
            StopCoroutine(_fadeRoutine);

        _fadeRoutine = StartCoroutine(FadeInRoutine());
    }

    void HandleWaveSequenceCompleted()
    {
        if (!_started || _source == null || !_source.isPlaying)
            return;

        if (_fadeRoutine != null)
            StopCoroutine(_fadeRoutine);

        _fadeRoutine = StartCoroutine(FadeOutRoutine());
    }

    IEnumerator FadeOutRoutine()
    {
        var duration = Mathf.Max(fadeOutSeconds, 0.05f);
        var startVolume = _source != null ? _source.volume : 0f;
        var elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            if (_source != null)
                _source.volume = Mathf.Lerp(startVolume, 0f, elapsed / duration);
            yield return null;
        }

        if (_source != null)
        {
            _source.volume = 0f;
            _source.Stop();
        }

        _started = false;
        _fadeRoutine = null;
    }

    IEnumerator FadeInRoutine()
    {
        var duration = Mathf.Max(fadeInSeconds, 0.05f);
        var elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            if (_source != null)
                _source.volume = Mathf.Lerp(0f, volume, elapsed / duration);
            yield return null;
        }

        if (_source != null)
            _source.volume = volume;

        _fadeRoutine = null;
    }
}
