using System.Collections;
using UnityEngine;

/// <summary>
/// Detects a quick forward-then-back poke along the staff axis and fires a short beam
/// from the crystal tip. Ignores fast left/right swipes.
/// </summary>
[DefaultExecutionOrder(251)]
public class StaffPokeBeam : MonoBehaviour
{
    enum PokePhase { Idle, ThrustForward }

    [Header("References")]
    [SerializeField] Transform penTip;
    [SerializeField] Transform shaftBase;
    [SerializeField] Material beamMaterial;

    [Header("Poke detection")]
    [SerializeField] float forwardSpeedThreshold = 1.1f;
    [SerializeField] float backwardSpeedThreshold = 0.85f;
    [SerializeField] float pokeWindow = 0.35f;
    [SerializeField] float maxLateralRatio = 0.55f;
    [SerializeField] float minAxialDominance = 1.4f;
    [SerializeField] float pokeCooldown = 0.55f;

    [Header("Beam")]
    [SerializeField] float minBeamLength = 0.35f;
    [SerializeField] float maxBeamLength = 2.5f;
    [SerializeField] float beamSpeedScale = 0.45f;
    [SerializeField] float beamWidth = 0.04f;
    [SerializeField] float beamDuration = 0.18f;
    [SerializeField] Color beamColor = new(0.55f, 0.85f, 1f, 0.95f);

    PokePhase _phase;
    float _forwardPhaseStart;
    float _peakForwardSpeed;
    Vector3 _lastTipPos;
    bool _hasLastTipPos;
    float _lastPokeTime = -999f;
    float _lastAxialSpeed;
    string _status = "Ready";

    public string DiagnosticLines => $"Poke: {_status}  axial:{_lastAxialSpeed:F1} m/s";

    void Awake()
    {
        if (penTip == null)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name is "CrystalTip" or "StaffTop")
                {
                    penTip = t;
                    break;
                }
            }
        }
    }

    void LateUpdate()
    {
        if (penTip == null)
            return;

        var pos = penTip.position;
        if (!_hasLastTipPos)
        {
            _lastTipPos = pos;
            _hasLastTipPos = true;
            return;
        }

        var dt = Mathf.Max(Time.deltaTime, 1e-4f);
        var velocity = (pos - _lastTipPos) / dt;
        _lastTipPos = pos;

        var forward = GetStaffForward();
        if (forward.sqrMagnitude < 1e-6f)
            return;

        var axial = Vector3.Dot(velocity, forward);
        var lateral = Vector3.ProjectOnPlane(velocity, forward).magnitude;
        _lastAxialSpeed = axial;

        if (Time.time - _lastPokeTime < pokeCooldown)
        {
            _status = "Cooldown";
            return;
        }

        if (!IsAxialDominant(axial, lateral))
        {
            if (_phase == PokePhase.Idle)
                _status = "Ready";
            return;
        }

        switch (_phase)
        {
            case PokePhase.Idle:
                if (axial >= forwardSpeedThreshold)
                {
                    _phase = PokePhase.ThrustForward;
                    _forwardPhaseStart = Time.time;
                    _peakForwardSpeed = axial;
                    _status = "Thrust…";
                }
                else
                {
                    _status = "Ready";
                }
                break;

            case PokePhase.ThrustForward:
                if (axial > _peakForwardSpeed)
                    _peakForwardSpeed = axial;

                if (Time.time - _forwardPhaseStart > pokeWindow)
                {
                    _phase = PokePhase.Idle;
                    _status = "Ready";
                    break;
                }

                if (axial <= -backwardSpeedThreshold)
                {
                    FireBeam(forward, _peakForwardSpeed);
                    _phase = PokePhase.Idle;
                    _lastPokeTime = Time.time;
                    _status = "Beam!";
                }

                break;
        }
    }

    bool IsAxialDominant(float axial, float lateral)
    {
        var axialMag = Mathf.Abs(axial);
        if (axialMag < 0.15f)
            return lateral <= maxLateralRatio;

        return lateral <= axialMag * maxLateralRatio
            && axialMag >= lateral * minAxialDominance;
    }

    Vector3 GetStaffForward()
    {
        if (penTip != null && shaftBase != null)
        {
            var dir = penTip.position - shaftBase.position;
            if (dir.sqrMagnitude > 1e-6f)
                return dir.normalized;
        }

        return penTip != null ? penTip.forward : transform.forward;
    }

    void FireBeam(Vector3 forward, float peakForwardSpeed)
    {
        var speedExcess = Mathf.Max(0f, peakForwardSpeed - forwardSpeedThreshold);
        var length = Mathf.Clamp(minBeamLength + speedExcess * beamSpeedScale, minBeamLength, maxBeamLength);
        StartCoroutine(BeamRoutine(penTip.position, forward, length));
        Debug.Log($"StaffPokeBeam: poke beam length {length:F2}m (peak {peakForwardSpeed:F1} m/s)", this);
    }

    IEnumerator BeamRoutine(Vector3 origin, Vector3 direction, float length)
    {
        var go = new GameObject("PokeBeam");
        go.transform.SetParent(null);

        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.SetPosition(0, origin);
        line.SetPosition(1, origin + direction * length);
        line.widthMultiplier = beamWidth;
        line.numCapVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.material = beamMaterial != null
            ? new Material(beamMaterial)
            : CreateFallbackBeamMaterial();
        line.startColor = beamColor;
        line.endColor = new Color(beamColor.r, beamColor.g, beamColor.b, 0.15f);

        var elapsed = 0f;
        var startWidth = beamWidth;
        while (elapsed < beamDuration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / beamDuration;
            line.widthMultiplier = Mathf.Lerp(startWidth, 0f, t);
            var fade = 1f - t;
            line.startColor = new Color(beamColor.r, beamColor.g, beamColor.b, beamColor.a * fade);
            line.endColor = new Color(beamColor.r, beamColor.g, beamColor.b, 0.05f * fade);
            yield return null;
        }

        Destroy(go);
    }

    static Material CreateFallbackBeamMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        return new Material(shader);
    }
}
