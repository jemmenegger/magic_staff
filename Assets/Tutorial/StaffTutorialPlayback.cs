using System;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class StaffTutorialPlayback : MonoBehaviour
{
    const float SpellReleaseBeat = 1.68f;
    const float SpellRestBeat = 1.35f;
    const float SpectralImplosionDuration = 1.8f;

    [Serializable]
    public struct TrackedPose
    {
        public bool tracked;
        public Vector3 position;
        public Quaternion rotation;
    }

    [Serializable]
    public struct Sample
    {
        public float time;
        public TrackedPose staff;
        public Vector3 tip;
    }

    [Serializable]
    public sealed class Take
    {
        public int version;
        public float cueTime;
        public float[] cueTimes;
        public float trailStartTime;
        public Sample[] samples;
    }

    Transform _staff;
    Vector3 _drawingYawPivot;
    static readonly Quaternion DrawingYaw = Quaternion.Euler(0f, -8f, 0f);
    Transform _target;
    GameObject _wizard;
    SkinnedMeshRenderer[] _wizardRenderers;
    StaffTutorialWizard _rig;
    StaffSpellDrawer _drawer;
    Transform _drawingTip;
    TrailRenderer _trail;
    ParticleSystem _sparkles;
    StaffPokeBeam _beam;
    StaffEclipseLightningStrike _eclipse;
    StaffAstralImplosion _astral;
    Vector3 _lastSparklePoint;
    Take _take;
    float _duration;
    float _loopDuration;
    float _started;
    int _sample;
    int _cue;
    float _trailStartTime;
    float _sparkleSpacingSquared;
    int _lesson;
    float[] _cues;

    public void Configure(Transform liveStaff, GameObject wizard, Transform target, Material material, float sizeMultiplier,
        StaffTutorialWizard.GripPose gripPose)
    {
        _target = target;
        _beam = liveStaff.GetComponent<StaffPokeBeam>();
        _eclipse = liveStaff.GetComponent<StaffEclipseLightningStrike>();
        _astral = liveStaff.GetComponent<StaffAstralImplosion>();
        _staff = new GameObject("Demo Staff").transform;
        _staff.SetParent(transform, false);
        // Recorded takes and the authored grip use the staff's original local frame.
        var replayReference = liveStaff.Find("Staff Replay Reference") ?? liveStaff;
        foreach (var source in liveStaff.GetComponentsInChildren<MeshFilter>())
        {
            if (source.sharedMesh == null || source.GetComponent<MeshRenderer>() == null)
                continue;

            var mesh = new GameObject(source.name);
            mesh.transform.SetParent(_staff, false);
            mesh.transform.localPosition = replayReference.InverseTransformPoint(source.transform.position);
            mesh.transform.localRotation = Quaternion.Inverse(replayReference.rotation) * source.transform.rotation;
            var scale = replayReference.lossyScale;
            var sourceScale = source.transform.lossyScale;
            mesh.transform.localScale = new Vector3(sourceScale.x / scale.x, sourceScale.y / scale.y, sourceScale.z / scale.z);
            mesh.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
            ApplyMaterial(mesh.AddComponent<MeshRenderer>(), material, source.sharedMesh.subMeshCount);
        }

        CreateWizard(wizard, material, gripPose);
        _rig?.BindStaff(_staff, gripPose);
        _drawingYawPivot = gripPose != null ? gripPose.staffPosition : Vector3.zero;
        transform.localScale = Vector3.one * sizeMultiplier;
        _staff.gameObject.SetActive(false);
        _drawer = liveStaff.GetComponent<StaffSpellDrawer>();
        if (_drawer != null)
        {
            _drawingTip = new GameObject("Spectral Drawing Tip").transform;
            _drawingTip.SetParent(transform, false);
            (_trail, _sparkles) = _drawer.CreateSpectralDrawing(_drawingTip, sizeMultiplier);
            float spacing = _drawer.DrawingPointSpacing * sizeMultiplier;
            _sparkleSpacingSquared = spacing * spacing;
        }
    }

    void CreateWizard(GameObject model, Material material, StaffTutorialWizard.GripPose gripPose)
    {
        _wizard = Instantiate(model, transform, false);
        foreach (var animator in _wizard.GetComponentsInChildren<Animator>())
            animator.enabled = false;
        StaffTutorialWizard.AlignModelForward(_wizard.transform, transform.forward);
        var renderers = _wizard.GetComponentsInChildren<SkinnedMeshRenderer>();
        if (renderers.Length == 0)
        {
            Destroy(_wizard);
            _wizard = null;
            return;
        }

        var bounds = renderers[0].bounds;
        foreach (var renderer in renderers)
        {
            bounds.Encapsulate(renderer.bounds);
            ApplyMaterial(renderer, material, renderer.sharedMaterials.Length);
        }

        if (bounds.size.y > 0.01f)
        {
            _wizard.transform.localScale *= 1.72f / bounds.size.y;
            bounds = renderers[0].bounds;
            foreach (var renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            var feet = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            _wizard.transform.position += transform.position - feet;
        }

        _rig = new StaffTutorialWizard(transform, _wizard.transform, gripPose);
        if (!_rig.IsReady)
        {
            Debug.LogWarning("Tutorial wizard could not apply the authored staff grip to its rig.", this);
            Destroy(_wizard);
            _wizard = null;
            _rig = null;
            return;
        }

        _wizardRenderers = renderers;
        _wizard.SetActive(false);
    }

    void PlaySpecterPuff()
    {
        if (_wizardRenderers is not { Length: > 0 })
            return;

        var bounds = _wizardRenderers[0].bounds;
        foreach (var renderer in _wizardRenderers)
            bounds.Encapsulate(renderer.bounds);

        var extent = bounds.size;
        float size = Mathf.Max(extent.y, Mathf.Max(extent.x, extent.z)) * 0.92f;
        var center = bounds.center;
        if (SpiderGroundQuery.TrySampleTerrainHeight(center, out var ground))
            center.y = Mathf.Max(center.y, ground.y + bounds.extents.y * 0.35f);

        SpiderSpawnFx.Instance?.PlaySpectralPuff(center, size, 0.78f);
    }

    static void ApplyMaterial(Renderer renderer, Material material, int count)
    {
        var materials = new Material[count];
        Array.Fill(materials, material);
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    public void Play(Take take, int lesson)
    {
        _take = take;
        _lesson = lesson;
        _duration = take.samples[^1].time;
        if (lesson > 0)
        {
            _duration = Mathf.Min(_duration, take.cueTime + 1.6f);
            _trailStartTime = take.trailStartTime > 0f ? take.trailStartTime : lesson == 2 ? 1.8f : 2.5f;
            _cues = new[] { take.cueTime + SpellReleaseBeat };
            float effectEnd = _cues[0] + (lesson == 2 ? SpectralImplosionDuration : 0.8f);
            _loopDuration = Mathf.Max(_duration + SpellRestBeat, effectEnd + 0.65f);
        }
        else
        {
            _cues = take.cueTimes is { Length: > 0 } ? take.cueTimes : new[] { take.cueTime };
            _loopDuration = _duration + 0.8f;
        }

        if (_wizard != null)
        {
            _wizard.SetActive(true);
            PlaySpecterPuff();
        }
        Restart();
    }

    public void HideDemo()
    {
        _take = null;
        _staff.gameObject.SetActive(false);
        if (_wizard != null && _wizard.activeSelf)
        {
            PlaySpecterPuff();
            _wizard.SetActive(false);
        }
        ClearTrail();
    }

    void Restart()
    {
        _started = Time.unscaledTime;
        _sample = 0;
        _cue = 0;
        ClearTrail();
    }

    void Update()
    {
        if (_take == null)
            return;

        float time = Time.unscaledTime - _started;
        if (time >= _loopDuration)
        {
            Restart();
            time = 0f;
        }

        var samples = _take.samples;
        while (_sample + 1 < samples.Length && samples[_sample + 1].time <= Mathf.Min(time, _duration))
            _sample++;

        var first = samples[_sample];
        var next = samples[Mathf.Min(_sample + 1, samples.Length - 1)];
        float t = Mathf.InverseLerp(first.time, next.time, Mathf.Min(time, _duration));
        if (_lesson > 0 && time > _duration)
        {
            // Settle back into the opener so the restart doesn't snap the arms into place.
            first = new Sample { staff = InterpolatePose(first.staff, next.staff, t), tip = Vector3.Lerp(first.tip, next.tip, t) };
            next = samples[0];
            t = Mathf.SmoothStep(0f, 1f, (time - _duration) / SpellRestBeat);
        }

        SetPose(_staff, first.staff, next.staff, t);
        var localTip = Vector3.Lerp(first.tip, next.tip, t);
        if (_lesson > 0 && first.staff.tracked)
        {
            _staff.SetLocalPositionAndRotation(
                _drawingYawPivot + DrawingYaw * (_staff.localPosition - _drawingYawPivot),
                DrawingYaw * _staff.localRotation);
            localTip = _drawingYawPivot + DrawingYaw * (localTip - _drawingYawPivot);
        }
        Vector3 tipOffset = first.staff.tracked && _rig != null
            ? _rig.Move(Time.unscaledDeltaTime, Time.unscaledTime, _lesson > 0 && time > _take.cueTime)
            : Vector3.zero;

        var tip = transform.TransformPoint(localTip) + tipOffset;
        UpdateDrawing(tip, first.staff.tracked && _lesson > 0 && time >= _trailStartTime && time <= _take.cueTime);

        while (_cue < _cues.Length && time >= _cues[_cue])
        {
            _cue++;
            if (_lesson == 0)
                _beam.PlaySpectralBolt(tip, _target.position + Vector3.up * 1.1f);
            else if (_lesson == 1)
                _eclipse?.PlaySpectralStrike(_target.position);
            else
                _astral?.PlaySpectralImplosion(_target.position, SpectralImplosionDuration);
        }
    }

    void UpdateDrawing(Vector3 point, bool drawing)
    {
        if (_trail == null)
            return;

        _drawingTip.position = point;
        if (!drawing)
        {
            if (_trail.emitting)
            {
                _trail.emitting = false;
                _sparkles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
            return;
        }

        if (!_trail.emitting)
        {
            _trail.Clear();
            _trail.emitting = true;
            _sparkles.Play();
        }
        else if ((point - _lastSparklePoint).sqrMagnitude < _sparkleSpacingSquared)
            return;

        _lastSparklePoint = point;
        _drawer.EmitDrawingSparkle(_sparkles);
    }

    void ClearTrail()
    {
        if (_trail != null)
        {
            _trail.emitting = false;
            _trail.Clear();
        }
        _sparkles?.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    static void SetPose(Transform target, TrackedPose from, TrackedPose to, float t)
    {
        target.gameObject.SetActive(from.tracked);
        if (!from.tracked)
            return;
        var pose = InterpolatePose(from, to, t);
        target.SetLocalPositionAndRotation(pose.position, pose.rotation);
    }

    static TrackedPose InterpolatePose(TrackedPose from, TrackedPose to, float t)
    {
        if (!from.tracked || !to.tracked)
            return from;

        return new TrackedPose
        {
            tracked = true,
            position = Vector3.Lerp(from.position, to.position, t),
            rotation = Quaternion.Slerp(from.rotation, to.rotation, t)
        };
    }

}
