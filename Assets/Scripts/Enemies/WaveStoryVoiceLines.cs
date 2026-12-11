using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays narrative voicelines tied to level start, "begin", and wave progression.
/// </summary>
[RequireComponent(typeof(WaveDirector))]
public class WaveStoryVoiceLines : MonoBehaviour
{
    [SerializeField] WaveDirector waveDirector;
    [Tooltip("Seconds after level load before voiceline 1 plays.")]
    [SerializeField] float introDelaySeconds = 10f;
    [Tooltip("Seconds of silence before the next reminder while waiting for begin.")]
    [SerializeField, Min(0f)] float introReminderDelaySeconds = 7f;
    [SerializeField] AudioClip[] introReminderClips = System.Array.Empty<AudioClip>();
    [Tooltip("Pause after \"begin\" before voiceline 2.")]
    [SerializeField] float beginDelaySeconds = 4f;
    [Tooltip("Pause after a wave ends before the next story line.")]
    [SerializeField] float postWaveDelaySeconds = 5f;
    [SerializeField] AudioClip voiceline1;
    [SerializeField] AudioClip voiceline2;
    [SerializeField] AudioClip voiceline3;
    [SerializeField] AudioClip voiceline4;
    [SerializeField] AudioClip voiceline5;
    [SerializeField] AudioClip voiceline6;
    [SerializeField] AudioClip voiceline7;
    [SerializeField] float volume = 1f;
    [SerializeField] float gapBetweenLines = 0.35f;

    [Header("Spatial voice")]
    [Tooltip("World-space height above the player's head.")]
    [SerializeField] float heightAbovePlayer = 12f;
    [SerializeField] float minDistance = 10f;
    [SerializeField] float maxDistance = 80f;
    [Tooltip("Wider spread so the voice feels like it fills the sky.")]
    [SerializeField] float spread = 48f;

    [Header("Voice reverb")]
    [Tooltip("Runtime reverb on the narrator. Tune here instead of re-exporting voicelines.")]
    [SerializeField] bool enableReverb = true;
    [SerializeField] AudioReverbPreset reverbPreset = AudioReverbPreset.User;
    [SerializeField] float reverbDecaySeconds = 5.8f;
    [SerializeField] float reverbMixMillibels = -140f;
    [SerializeField] float reverbRoomMillibels = -1200f;
    [SerializeField] float reverbRoomHfMillibels = -650f;
    [SerializeField] float reflectionsLevelMillibels = -900f;
    [SerializeField] float reflectionsDelaySeconds = 0.055f;
    [SerializeField] float reverbDelaySeconds = 0.072f;
    [SerializeField] float reverbDiffusion = 92f;
    [SerializeField] float reverbDensity = 78f;

    Transform _narratorAnchor;
    AudioSource _source;
    AudioReverbFilter _reverbFilter;
    readonly Queue<AudioClip> _queue = new();
    bool _isPlayingQueue;

    public AudioSource NarratorSource
    {
        get
        {
            EnsureSource();
            return _source;
        }
    }

    public float NarratorHeightAbovePlayer => heightAbovePlayer;

    void Awake()
    {
        waveDirector ??= GetComponent<WaveDirector>();
    }

    void OnEnable()
    {
        if (waveDirector == null)
            return;

        waveDirector.WavesBegun += HandleWavesBegun;
        waveDirector.WaveCleared += HandleWaveCleared;
        waveDirector.WaveSequenceCompleted += HandleWaveSequenceCompleted;
    }

    void OnDisable()
    {
        if (waveDirector == null)
            return;

        waveDirector.WavesBegun -= HandleWavesBegun;
        waveDirector.WaveCleared -= HandleWaveCleared;
        waveDirector.WaveSequenceCompleted -= HandleWaveSequenceCompleted;
    }

    void Start()
    {
        StartCoroutine(IntroRoutine());
    }

    IEnumerator IntroRoutine()
    {
        if (introDelaySeconds > 0f)
            yield return new WaitForSeconds(introDelaySeconds);

        if (waveDirector.HasBegun)
            yield break;

        EnqueueLine(voiceline1);

        if (introReminderClips.Length == 0)
            yield break;

        var reminderDelay = new WaitForSeconds(introReminderDelaySeconds);
        int nextReminder = 0;
        while (!waveDirector.HasBegun)
        {
            while (_isPlayingQueue && !waveDirector.HasBegun)
                yield return null;

            if (waveDirector.HasBegun)
                yield break;

            yield return reminderDelay;

            if (waveDirector.HasBegun)
                yield break;

            EnqueueLine(introReminderClips[nextReminder]);
            nextReminder = (nextReminder + 1) % introReminderClips.Length;
        }
    }

    void HandleWavesBegun()
    {
        EnqueueLineDelayed(voiceline2, beginDelaySeconds);
    }

    void HandleWaveCleared(int waveIndex)
    {
        if (waveDirector == null)
            return;

        AudioClip clip = null;
        if (waveIndex == 0)
            clip = voiceline3;
        else if (waveIndex == 1)
            clip = voiceline4;
        else if (waveIndex == 2)
            clip = voiceline5;
        else if (waveIndex == waveDirector.WaveCount - 2)
            clip = voiceline6;

        EnqueueLineDelayed(clip, postWaveDelaySeconds);
    }

    void HandleWaveSequenceCompleted()
    {
        EnqueueLineDelayed(voiceline7, postWaveDelaySeconds);
    }

    void EnqueueLineDelayed(AudioClip clip, float delaySeconds)
    {
        if (clip == null)
            return;

        StartCoroutine(EnqueueLineDelayedRoutine(clip, delaySeconds));
    }

    IEnumerator EnqueueLineDelayedRoutine(AudioClip clip, float delaySeconds)
    {
        if (delaySeconds > 0f)
            yield return new WaitForSeconds(delaySeconds);

        EnqueueLine(clip);
    }

    void EnqueueLine(AudioClip clip)
    {
        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        _queue.Enqueue(clip);

        if (!_isPlayingQueue)
            StartCoroutine(PlayQueueRoutine());
    }

    IEnumerator PlayQueueRoutine()
    {
        _isPlayingQueue = true;
        EnsureSource();

        while (_queue.Count > 0)
        {
            var clip = _queue.Dequeue();
            if (clip == null || _source == null)
                continue;

            _source.clip = clip;
            _source.volume = volume;
            UpdateNarratorPosition();
            _source.Play();

            while (_source.isPlaying)
                yield return null;

            if (gapBetweenLines > 0f && _queue.Count > 0)
                yield return new WaitForSeconds(gapBetweenLines);
        }

        _isPlayingQueue = false;
    }

    void LateUpdate()
    {
        UpdateNarratorPosition();
    }

    void UpdateNarratorPosition()
    {
        EnsureSource();

        var listener = StaffListenerCache.Listener;
        if (listener == null || _narratorAnchor == null)
            return;

        _narratorAnchor.position = listener.position + Vector3.up * heightAbovePlayer;
    }

    void EnsureSource()
    {
        if (_source != null)
            return;

        var anchorGo = new GameObject("NarratorVoiceAnchor");
        anchorGo.transform.SetParent(transform, false);
        _narratorAnchor = anchorGo.transform;

        _source = anchorGo.AddComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.loop = false;
        _source.spatialBlend = 1f;
        _source.spatialize = true;
        _source.spread = spread;
        _source.rolloffMode = AudioRolloffMode.Logarithmic;
        _source.minDistance = minDistance;
        _source.maxDistance = maxDistance;
        _source.priority = 64;
        _source.dopplerLevel = 0f;

        if (enableReverb)
        {
            _reverbFilter = anchorGo.AddComponent<AudioReverbFilter>();
            ApplyReverbSettings();
        }
    }

    void ApplyReverbSettings()
    {
        if (_reverbFilter == null)
            return;

        if (reverbPreset != AudioReverbPreset.User)
        {
            _reverbFilter.reverbPreset = reverbPreset;
            return;
        }

        _reverbFilter.reverbPreset = AudioReverbPreset.User;
        _reverbFilter.room = reverbRoomMillibels;
        _reverbFilter.roomHF = reverbRoomHfMillibels;
        _reverbFilter.roomLF = 0f;
        _reverbFilter.decayTime = reverbDecaySeconds;
        _reverbFilter.decayHFRatio = 0.58f;
        _reverbFilter.reflectionsLevel = reflectionsLevelMillibels;
        _reverbFilter.reflectionsDelay = reflectionsDelaySeconds;
        _reverbFilter.reverbLevel = reverbMixMillibels;
        _reverbFilter.reverbDelay = reverbDelaySeconds;
        _reverbFilter.diffusion = reverbDiffusion;
        _reverbFilter.density = reverbDensity;
        _reverbFilter.hfReference = 4200f;
        _reverbFilter.lfReference = 180f;
    }
}
