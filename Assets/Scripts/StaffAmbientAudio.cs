using UnityEngine;

/// <summary>
/// Loops a subtle ambient bed for the scene.
/// </summary>
public class StaffAmbientAudio : MonoBehaviour
{
    [SerializeField] AudioClip ambientClip;
    [SerializeField] [Range(0f, 1f)] float volume = 0.1f;

    AudioSource _source;

    void Awake()
    {
        if (ambientClip == null)
            return;

        _source = gameObject.AddComponent<AudioSource>();
        _source.clip = ambientClip;
        _source.loop = true;
        _source.volume = volume;
        _source.spatialBlend = 0f;
        _source.playOnAwake = true;
        _source.priority = 128;
        _source.Play();
    }
}
