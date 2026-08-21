using System.Collections;
using UnityEngine;

/// <summary>
/// Looping background bed — full volume during combat waves, ducked between waves, silent after all waves.
/// </summary>
[RequireComponent(typeof(WaveDirector))]
public class WaveBackgroundMusic : MonoBehaviour
{
    [SerializeField] WaveDirector waveDirector;
    [SerializeField] AudioClip track;
    [SerializeField] float volume = 0.11f;
    [Tooltip("Volume while waiting between waves.")]
    [SerializeField] float betweenWavesVolume = 0.028f;
    [SerializeField] float fadeInSeconds = 2.8f;
    [SerializeField] float waveRestoreFadeSeconds = 2.2f;
    [SerializeField] float waveDuckFadeSeconds = 1.8f;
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
        waveDirector.WaveCleared += HandleWaveCleared;
        waveDirector.WaveSequenceCompleted += HandleWaveSequenceCompleted;
    }

    void OnDisable()
    {
        if (waveDirector == null)
            return;

        waveDirector.WaveStarted -= HandleWaveStarted;
        waveDirector.WaveCleared -= HandleWaveCleared;
        waveDirector.WaveSequenceCompleted -= HandleWaveSequenceCompleted;
    }

    void HandleWaveStarted(int waveIndex)
    {
        if (track == null)
            return;

        EnsureSource();

        if (!_started)
        {
            _started = true;
            _source.volume = 0f;
            _source.Play();
            FadeToVolume(volume, waveIndex == 0 ? fadeInSeconds : waveRestoreFadeSeconds);
            return;
        }

        if (_source.isPlaying)
            FadeToVolume(volume, waveRestoreFadeSeconds);
    }

    void HandleWaveCleared(int waveIndex)
    {
        if (!_started || _source == null || !_source.isPlaying || waveDirector == null)
            return;

        if (waveIndex >= waveDirector.WaveCount - 1)
            return;

        FadeToVolume(betweenWavesVolume, waveDuckFadeSeconds);
    }

    void HandleWaveSequenceCompleted()
    {
        if (!_started || _source == null || !_source.isPlaying)
            return;

        FadeToVolume(0f, fadeOutSeconds, stopWhenDone: true);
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

        if (track != null && track.loadState != AudioDataLoadState.Loaded)
            track.LoadAudioData();
    }

    /// <summary>Decode audio and create the AudioSource before wave 1 — avoids a hitch on "begin".</summary>
    public void Warmup()
    {
        if (track == null)
            return;

        EnsureSource();
        if (!_source.isPlaying)
        {
            _source.volume = 0f;
            _source.Play();
            _source.Stop();
        }
    }

    void FadeToVolume(float targetVolume, float duration, bool stopWhenDone = false)
    {
        if (_fadeRoutine != null)
            StopCoroutine(_fadeRoutine);

        _fadeRoutine = StartCoroutine(FadeToVolumeRoutine(targetVolume, duration, stopWhenDone));
    }

    IEnumerator FadeToVolumeRoutine(float targetVolume, float duration, bool stopWhenDone)
    {
        if (_source == null)
        {
            _fadeRoutine = null;
            yield break;
        }

        var startVolume = _source.volume;
        var elapsed = 0f;
        duration = Mathf.Max(duration, 0.05f);

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            if (_source != null)
                _source.volume = Mathf.Lerp(startVolume, targetVolume, elapsed / duration);
            yield return null;
        }

        if (_source != null)
            _source.volume = targetVolume;

        if (stopWhenDone && _source != null)
        {
            _source.Stop();
            _started = false;
        }

        _fadeRoutine = null;
    }
}
