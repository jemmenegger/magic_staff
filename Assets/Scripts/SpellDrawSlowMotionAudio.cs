using UnityEngine;

/// <summary>
/// Echo / distortion / low-pass for one-shot sounds while the spell draw window is open.
/// Matches <see cref="StaffAmbientAudio"/> draw-window settings when present.
/// </summary>
public static class SpellDrawSlowMotionAudio
{
    const float DefaultDistortion = 0.32f;
    const float DefaultEchoDelayMs = 340f;
    const float DefaultEchoDecay = 0.38f;
    const float DefaultEchoWetMix = 0.48f;
    const float DefaultLowPassHz = 2400f;
    const float DefaultDrawPitch = 0.88f;

    static StaffAmbientAudio _ambient;

    static StaffAmbientAudio Ambient
    {
        get
        {
            if (_ambient == null)
                _ambient = Object.FindFirstObjectByType<StaffAmbientAudio>();

            return _ambient;
        }
    }

    public static float ConfigureSpatialOneShot(GameObject host, AudioSource source, Vector2 pitchRange)
    {
        var pitch = Random.Range(pitchRange.x, pitchRange.y);
        if (!SpellDrawSlowMotion.IsActive)
        {
            source.pitch = pitch;
            return pitch;
        }

        var drawPitch = Ambient != null ? Ambient.DrawWindowPitch : DefaultDrawPitch;
        pitch *= drawPitch * SpellDrawSlowMotion.Scale;
        source.pitch = pitch;
        ApplyDrawFilters(host);
        return pitch;
    }

    static void ApplyDrawFilters(GameObject host)
    {
        var distortionLevel = Ambient != null ? Ambient.DrawWindowDistortion : DefaultDistortion;
        var echoDelayMs = Ambient != null ? Ambient.DrawWindowEchoDelayMs : DefaultEchoDelayMs;
        var echoDecay = Ambient != null ? Ambient.DrawWindowEchoDecay : DefaultEchoDecay;
        var echoWetMix = Ambient != null ? Ambient.DrawWindowEchoWetMix : DefaultEchoWetMix;
        var lowPassHz = Ambient != null ? Ambient.DrawWindowLowPassHz : DefaultLowPassHz;

        var distortion = host.AddComponent<AudioDistortionFilter>();
        distortion.distortionLevel = distortionLevel;

        var echo = host.AddComponent<AudioEchoFilter>();
        echo.delay = echoDelayMs;
        echo.decayRatio = echoDecay;
        echo.dryMix = 0.72f;
        echo.wetMix = echoWetMix;

        var lowPass = host.AddComponent<AudioLowPassFilter>();
        lowPass.cutoffFrequency = lowPassHz;
        lowPass.lowpassResonanceQ = 1f;
    }

    public static float OneShotLifetime(AudioClip clip, float pitch, float paddingSeconds = 0.05f)
    {
        return Mathf.Max(clip.length, 0.25f) / Mathf.Max(pitch, 0.01f) + paddingSeconds;
    }
}
