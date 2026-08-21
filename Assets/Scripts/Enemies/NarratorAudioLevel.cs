using UnityEngine;

/// <summary>
/// Shared smoothed narrator speech level for reactive visuals.
/// </summary>
[RequireComponent(typeof(WaveStoryVoiceLines))]
public class NarratorAudioLevel : MonoBehaviour
{
    [SerializeField] WaveStoryVoiceLines voiceLines;
    [SerializeField] float sensitivity = 42f;
    [SerializeField] float attackSpeed = 16f;
    [SerializeField] float releaseSpeed = 5f;

    readonly float[] _samples = new float[256];
    float _level;

    public float Level => _level;
    public bool IsSpeaking => _speaking;

    bool _speaking;
    float _speakingTime;

    void Awake()
    {
        voiceLines ??= GetComponent<WaveStoryVoiceLines>();
    }

    void Update()
    {
        var source = voiceLines != null ? voiceLines.NarratorSource : null;
        _speaking = source != null && source.isPlaying;
        if (_speaking)
            _speakingTime += Time.deltaTime;
        else
            _speakingTime = 0f;

        var target = 0f;
        if (_speaking)
        {
            target = SampleAudioLevel(source);
            if (target < 0.12f)
                target = SpeechFallbackLevel();
        }

        var speed = target > _level ? attackSpeed : releaseSpeed;
        _level = Mathf.Lerp(_level, target, Time.deltaTime * speed);
    }

    float SampleAudioLevel(AudioSource source)
    {
        source.GetOutputData(_samples, 0);
        var sum = 0f;
        for (var i = 0; i < _samples.Length; i++)
        {
            var sample = _samples[i];
            sum += sample * sample;
        }

        var rms = Mathf.Sqrt(sum / _samples.Length);
        return Mathf.Clamp01(rms * sensitivity * 12f);
    }

    float SpeechFallbackLevel()
    {
        var wobble = 0.5f + 0.5f * Mathf.Sin(_speakingTime * 11.5f);
        var breath = 0.55f + 0.45f * Mathf.PerlinNoise(_speakingTime * 2.6f, 0.35f);
        return Mathf.Clamp01(0.38f + 0.52f * wobble * breath);
    }
}
