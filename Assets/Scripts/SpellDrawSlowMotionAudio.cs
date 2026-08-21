using UnityEngine;

/// <summary>
/// Echo / distortion / low-pass for one-shot sounds while the spell draw window is open.
/// Matches <see cref="StaffAmbientAudio"/> draw-window settings when present.
/// </summary>
public static class SpellDrawSlowMotionAudio
{
    const float DefaultDrawPitch = 0.88f;

    static StaffAmbientAudio _ambient;

    static StaffAmbientAudio Ambient
    {
        get
        {
            if (_ambient == null)
                _ambient = Object.FindAnyObjectByType<StaffAmbientAudio>();

            return _ambient;
        }
    }

    public static float ConfigureSpatialOneShot(GameObject _, AudioSource source, Vector2 pitchRange)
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
        return pitch;
    }

    public static float OneShotLifetime(AudioClip clip, float pitch, float paddingSeconds = 0.05f)
    {
        return Mathf.Max(clip.length, 0.25f) / Mathf.Max(pitch, 0.01f) + paddingSeconds;
    }
}
