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
    [SerializeField] Vector2 introReminderDelayRange = new(15f, 20f);
    [SerializeField] AudioClip[] introReminderClips = System.Array.Empty<AudioClip>();
    [Tooltip("Pause after \"begin\" before voiceline 2.")]
    [SerializeField] float beginDelaySeconds = 1f;
    [Tooltip("Pause after a wave ends before the next story line.")]
    [SerializeField] float postWaveDelaySeconds = 1f;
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
    [SerializeField] float minDistance = 12f;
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
    AudioDistortionFilter _drawDistortion;
    AudioLowPassFilter _drawLowPass;
    AudioEchoFilter _drawEcho;
    float _drawBlend;
    float _drawPitch;
    float _drawDistortionLevel;
    float _drawLowPassHz;
    float _drawEchoWetMix;
    readonly Queue<AudioClip> _queue = new();
    bool _isPlayingQueue;
    float _narratorEchoUntil;
    float _nextResponseTime;
    AudioClip _openingLine;
    AudioClip _fadingReminder;

    public AudioSource NarratorSource
    {
        get
        {
            EnsureSource();
            return _source;
        }
    }

    public bool IsPlaying => _isPlayingQueue;
    public bool ShouldFilterVoiceEcho => IsPlaying || Time.unscaledTime < _narratorEchoUntil;

    public void QueueTutorialLine(AudioClip clip) => EnqueueLine(clip);

    public void DeferAfterInteraction() => _nextResponseTime = Time.unscaledTime + 1f;

    public void FadeOpeningPrompt() => FadeLine(_openingLine);

    public void FadeLine(AudioClip clip)
    {
        if (clip == null || _source == null || !_source.isPlaying || _source.clip != clip || _fadingReminder == clip)
            return;

        _fadingReminder = clip;
        StartCoroutine(FadeReminderRoutine(clip));
    }

    IEnumerator FadeReminderRoutine(AudioClip clip)
    {
        var initialVolume = _source.volume;
        const float duration = 0.24f;
        float elapsed = 0f;
        while (_source.isPlaying && _source.clip == clip && elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            _source.volume = Mathf.Lerp(initialVolume, 0f, elapsed / duration);
            yield return null;
        }

        if (_source.clip == clip)
            _source.Stop();
        _fadingReminder = null;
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
        StartCoroutine(PreloadStoryVoice());
        StartCoroutine(IntroRoutine());
    }

    IEnumerator PreloadStoryVoice()
    {
        foreach (var clip in new[] { voiceline1, voiceline2, voiceline3, voiceline4, voiceline5, voiceline6, voiceline7 })
        {
            RequestAudioData(clip);
            yield return null;
        }
        foreach (var clip in introReminderClips)
        {
            RequestAudioData(clip);
            yield return null;
        }
    }

    static void RequestAudioData(AudioClip clip)
    {
        if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
            clip.LoadAudioData();
    }

    IEnumerator IntroRoutine()
    {
        if (introDelaySeconds > 0f)
            yield return new WaitForSeconds(introDelaySeconds);

        if (waveDirector.HasEnteredExperience)
            yield break;

        _openingLine = voiceline1;
        EnqueueLine(_openingLine);

        var reminders = new List<AudioClip>();
        foreach (var clip in introReminderClips)
            if (clip != null && !reminders.Contains(clip))
                reminders.Add(clip);
        if (reminders.Count == 0)
            yield break;

        int lastReminder = -1;
        while (!waveDirector.HasEnteredExperience)
        {
            while (_isPlayingQueue && !waveDirector.HasEnteredExperience)
                yield return null;

            if (waveDirector.HasEnteredExperience)
                yield break;

            yield return new WaitForSecondsRealtime(Random.Range(introReminderDelayRange.x, introReminderDelayRange.y));

            if (waveDirector.HasEnteredExperience)
                yield break;

            lastReminder = ChooseReminder(reminders.Count, lastReminder);
            _openingLine = reminders[lastReminder];
            EnqueueLine(_openingLine);
        }
    }

    internal static int ChooseReminder(int count, int previous)
    {
        if (count <= 1)
            return 0;
        if (previous < 0)
            return Random.Range(0, count);

        int choice = Random.Range(0, count - 1);
        return choice >= previous ? choice + 1 : choice;
    }

    void HandleWavesBegun()
    {
        DeferAfterInteraction();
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
        if (voiceline7 == null)
            StaffTrialTelemetry.FinishTrial(finalVoicePlayed: false);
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
            yield return new WaitForSecondsRealtime(delaySeconds);

        EnqueueLine(clip);
    }

    void EnqueueLine(AudioClip clip)
    {
        if (clip == null)
            return;

        RequestAudioData(clip);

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

            while (Time.unscaledTime < _nextResponseTime || clip.loadState == AudioDataLoadState.Loading)
                yield return null;

            if (clip.loadState == AudioDataLoadState.Failed)
            {
                if (clip == voiceline7)
                    StaffTrialTelemetry.FinishTrial(finalVoicePlayed: false);
                continue;
            }

            _source.clip = clip;
            _source.volume = volume;
            UpdateNarratorPosition();
            _source.Play();
            bool finalVoiceStarted = clip == voiceline7 && _source.isPlaying;

            while (_source.isPlaying)
                yield return null;

            if (clip == voiceline7)
                StaffTrialTelemetry.FinishTrial(finalVoiceStarted);

            _narratorEchoUntil = Time.unscaledTime + 0.45f;
            if (gapBetweenLines > 0f && _queue.Count > 0)
                yield return new WaitForSeconds(gapBetweenLines);
        }

        _isPlayingQueue = false;
    }

    void LateUpdate()
    {
        UpdateNarratorPosition();
        UpdateDrawAudio(Time.unscaledDeltaTime);
    }

    void UpdateDrawAudio(float deltaTime)
    {
        const float blendSeconds = 0.25f;
        float target = SpellDrawSlowMotion.IsActive ? 1f : 0f;
        if (_drawBlend == target)
            return;

        _drawBlend = Mathf.MoveTowards(_drawBlend, target, deltaTime / blendSeconds);
        ApplyDrawAudio(_drawBlend);
    }

    void ApplyDrawAudio(float blend)
    {
        _source.pitch = Mathf.Lerp(1f, _drawPitch, blend);
        _drawDistortion.distortionLevel = _drawDistortionLevel * blend;
        _drawLowPass.cutoffFrequency = Mathf.Lerp(22000f, _drawLowPassHz, blend);
        _drawEcho.wetMix = _drawEchoWetMix * blend;
        bool enabled = blend > 0f;
        if (_drawEcho.enabled != enabled)
        {
            _drawDistortion.enabled = enabled;
            _drawLowPass.enabled = enabled;
            _drawEcho.enabled = enabled;
        }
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

        var ambient = FindAnyObjectByType<StaffAmbientAudio>();
        _drawPitch = ambient != null ? ambient.DrawWindowPitch : 0.88f;
        _drawDistortionLevel = (ambient != null ? ambient.DrawWindowDistortion : 0.32f) * 0.5f;
        _drawLowPassHz = ambient != null ? Mathf.Max(4200f, ambient.DrawWindowLowPassHz) : 4200f;
        _drawEchoWetMix = (ambient != null ? ambient.DrawWindowEchoWetMix : 0.48f) * 0.35f;
        _drawDistortion = anchorGo.AddComponent<AudioDistortionFilter>();
        _drawLowPass = anchorGo.AddComponent<AudioLowPassFilter>();
        _drawEcho = anchorGo.AddComponent<AudioEchoFilter>();
        _drawEcho.delay = ambient != null ? ambient.DrawWindowEchoDelayMs : 340f;
        _drawEcho.decayRatio = ambient != null ? ambient.DrawWindowEchoDecay : 0.38f;
        _drawEcho.dryMix = 1f;
        ApplyDrawAudio(0f);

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
