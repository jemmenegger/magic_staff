using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Quest-friendly bloom pulse when lightning / poke beams fire.
/// Attach to the scene Global Volume that uses MagicStaffPostProcessProfile.
/// </summary>
public class StaffLightningPostFX : MonoBehaviour
{
    static StaffLightningPostFX _instance;

    [SerializeField] Volume volume;
    [SerializeField] float baseBloomIntensity = 0.62f;
    [SerializeField] float pulseBloomIntensity = 1.35f;
    [SerializeField] float pulseDuration = 0.22f;

    Bloom _bloom;
    Coroutine _pulse;

    public static StaffLightningPostFX Instance => _instance;

    void Awake()
    {
        _instance = this;

        if (volume == null)
            volume = GetComponent<Volume>();

        if (volume != null && volume.profile != null)
            volume.profile.TryGet(out _bloom);
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    public void PulseLightning()
    {
        if (_bloom == null)
            return;

        if (_pulse != null)
            StopCoroutine(_pulse);

        _pulse = StartCoroutine(PulseRoutine());
    }

    IEnumerator PulseRoutine()
    {
        var elapsed = 0f;
        while (elapsed < pulseDuration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / pulseDuration;
            _bloom.intensity.Override(Mathf.Lerp(pulseBloomIntensity, baseBloomIntensity, t * t));
            yield return null;
        }

        _bloom.intensity.Override(baseBloomIntensity);
        _pulse = null;
    }
}
