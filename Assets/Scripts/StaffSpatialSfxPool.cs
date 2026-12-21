using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Reuses AudioSources for short spatial one-shots and caps concurrent voices to reduce crackling on Quest.
/// </summary>
public static class StaffSpatialSfxPool
{
    public enum Category
    {
        General,
        Footstep,
        Vocal,
        Impact,
        Combat,
        ImpactTail
    }

    struct ActiveVoice
    {
        public AudioSource Source;
        public Category Category;
        public float ReleaseAt;
    }

    const int PoolSize = 16;
    const int MaxConcurrent = 12;
    const int MaxFootsteps = 4;
    const int MaxVocals = 2;
    const int MaxImpacts = 3;
    const int MaxImpactTails = 3;
    const float ImpactMinGap = 0.09f;

    static Transform _root;
    static readonly Queue<AudioSource> _idle = new();
    static readonly List<ActiveVoice> _active = new();
    static float _lastImpactTime = -999f;

    public static bool TryPlay(
        AudioClip clip,
        Vector3 position,
        float volume,
        float minDistance,
        float maxDistance,
        Vector2 pitchRange,
        Category category = Category.General,
        bool spatialize = true,
        float spatialBlend = 1f,
        AudioRolloffMode rolloff = AudioRolloffMode.Logarithmic,
        float spread = 0f,
        float playbackGain = 1f)
    {
        if (clip == null || volume <= 0.001f || playbackGain <= 0f)
            return false;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        PurgeFinished();
        if (!CanPlayCategory(category))
            return false;

        var source = RentSource();
        if (source == null)
            return false;

        source.transform.position = position;
        source.clip = clip;
        source.volume = volume;
        source.spatialBlend = spatialBlend;
        source.spatialize = spatialize && spatialBlend >= 0.99f;
        source.spread = spread;
        source.rolloffMode = rolloff;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;
        source.dopplerLevel = 0f;
        source.loop = false;
        source.playOnAwake = false;

        var pitch = SpellDrawSlowMotionAudio.ConfigureSpatialOneShot(source.gameObject, source, pitchRange);
        if (Mathf.Approximately(playbackGain, 1f))
            source.Play();
        else
            source.PlayOneShot(clip, playbackGain);

        var lifetime = SpellDrawSlowMotionAudio.OneShotLifetime(clip, pitch, category == Category.Impact ? 0.1f : 0.05f);
        _active.Add(new ActiveVoice
        {
            Source = source,
            Category = category,
            ReleaseAt = Time.unscaledTime + lifetime
        });

        if (category == Category.Impact)
            _lastImpactTime = Time.unscaledTime;

        return true;
    }

    static bool CanPlayCategory(Category category)
    {
        if (_active.Count >= MaxConcurrent)
            return false;

        var footsteps = 0;
        var vocals = 0;
        var impacts = 0;
        var impactTails = 0;
        for (var i = 0; i < _active.Count; i++)
        {
            switch (_active[i].Category)
            {
                case Category.Footstep: footsteps++; break;
                case Category.Vocal: vocals++; break;
                case Category.Impact: impacts++; break;
                case Category.ImpactTail: impactTails++; break;
            }
        }

        return category switch
        {
            Category.Footstep => footsteps < MaxFootsteps,
            Category.Vocal => vocals < MaxVocals,
            Category.Impact => impacts < MaxImpacts && Time.unscaledTime - _lastImpactTime >= ImpactMinGap,
            Category.ImpactTail => impactTails < MaxImpactTails,
            _ => true
        };
    }

    static void PurgeFinished()
    {
        var now = Time.unscaledTime;
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var voice = _active[i];
            if (voice.Source == null || now >= voice.ReleaseAt || !voice.Source.isPlaying)
            {
                ReleaseSource(voice.Source);
                _active.RemoveAt(i);
            }
        }
    }

    static AudioSource RentSource()
    {
        EnsureRoot();

        if (_idle.Count > 0)
            return _idle.Dequeue();

        if (_active.Count + _idle.Count >= PoolSize)
            return null;

        var go = new GameObject($"SpatialSfx_{_active.Count + _idle.Count}");
        go.transform.SetParent(_root, false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        return source;
    }

    static void ReleaseSource(AudioSource source)
    {
        if (source == null)
            return;

        source.Stop();
        source.clip = null;
        _idle.Enqueue(source);
    }

    static void EnsureRoot()
    {
        if (_root != null)
            return;

        var go = new GameObject("StaffSpatialSfxPool");
        Object.DontDestroyOnLoad(go);
        _root = go.transform;
    }

    public static void Warmup()
    {
        EnsureRoot();
        while (_idle.Count < 4 && _active.Count + _idle.Count < PoolSize)
        {
            var go = new GameObject($"SpatialSfx_{_active.Count + _idle.Count}");
            go.transform.SetParent(_root, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            _idle.Enqueue(source);
        }
    }
}
