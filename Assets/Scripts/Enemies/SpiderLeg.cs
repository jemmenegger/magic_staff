using System;
using UnityEngine;

/// <summary>
/// Runtime state for one procedurally stepped leg. Driven by <see cref="SpiderLegController"/>.
/// </summary>
public sealed class SpiderLeg
{
    public enum LegState
    {
        Planted,
        Stepping
    }

    readonly Transform _home;
    readonly Transform _target;
    readonly float _raycastHeight;
    readonly float _raycastDistance;
    readonly LayerMask _groundLayer;
    readonly float _velocityMin;

    float _stepDistance;
    float _stepHeight;
    float _stepDuration;
    float _landingForwardOffset;
    float _stepCooldown;
    float _cooldownRemaining;

    LegState _state = LegState.Planted;
    Vector3 _plantedWorldPosition;
    Vector3 _stepStart;
    Vector3 _stepEnd;
    float _stepElapsed;
    bool _hasGroundHit;
    float _dragDistance;
    Vector3 _bodyVelocity;
    Vector3 _stepLanding;
    Action<Vector3> _onStepLanded;

    public string LegId { get; }
    public SpiderLegController.LegRow Row { get; }
    public bool IsStepping => _state == LegState.Stepping;
    public float DragDistance => _dragDistance;

    public SpiderLeg(
        string legId,
        SpiderLegController.LegRow row,
        Transform home,
        Transform target,
        float raycastHeight,
        float raycastDistance,
        LayerMask groundLayer,
        float velocityMin)
    {
        LegId = legId;
        Row = row;
        _home = home;
        _target = target;
        _raycastHeight = raycastHeight;
        _raycastDistance = raycastDistance;
        _groundLayer = groundLayer;
        _velocityMin = velocityMin;
    }

    public void ApplySettings(SpiderLegController.LegGroupSettings settings)
    {
        _stepDistance = settings.stepDistance;
        _stepHeight = settings.stepHeight;
        _stepDuration = Mathf.Max(settings.stepDuration, 0.01f);
        _landingForwardOffset = settings.landingForwardOffset;
        _stepCooldown = Mathf.Max(settings.stepCooldown, 0f);
    }

    public void SetBodyVelocity(Vector3 bodyVelocity)
    {
        _bodyVelocity = bodyVelocity;
        _bodyVelocity.y = 0f;
    }

    public void SetStepLandedCallback(Action<Vector3> onStepLanded)
    {
        _onStepLanded = onStepLanded;
    }

    public void Initialize()
    {
        if (_home == null || _target == null)
            return;

        if (TryGetDesiredGroundPosition(out var ground))
        {
            _plantedWorldPosition = ground;
            SetTargetWorldPosition(ground);
        }
        else
        {
            _plantedWorldPosition = _target.position;
        }

        _state = LegState.Planted;
        _stepElapsed = 0f;
        _dragDistance = 0f;
        _cooldownRemaining = 0f;
    }

    public void Tick(float deltaTime)
    {
        if (_home == null || _target == null)
            return;

        if (_state == LegState.Stepping)
        {
            TickStepping(deltaTime);
            return;
        }

        if (_cooldownRemaining > 0f)
            _cooldownRemaining = Mathf.Max(0f, _cooldownRemaining - deltaTime);

        SetTargetWorldPosition(_plantedWorldPosition);
        UpdateDragDistance();
    }

    public bool WantsToStep =>
        _state == LegState.Planted
        && _cooldownRemaining <= 0f
        && _dragDistance > _stepDistance;

    public bool TryBeginStep()
    {
        if (!WantsToStep)
            return false;

        if (!TryGetDesiredGroundPosition(out var desiredGround))
            return false;

        BeginStep(ComputeStepLanding(desiredGround));
        return true;
    }

    Vector3 ComputeStepLanding(Vector3 desiredGround)
    {
        if (!TryGetWalkDirection(out var stepDir))
        {
            _stepLanding = desiredGround;
            return desiredGround;
        }

        var forwardReach = _stepDistance + _landingForwardOffset;
        _stepLanding = RaycastGroundAt(desiredGround + stepDir * forwardReach, desiredGround.y);
        return _stepLanding;
    }

    bool TryGetWalkDirection(out Vector3 stepDir)
    {
        if (_bodyVelocity.sqrMagnitude > _velocityMin * _velocityMin)
        {
            stepDir = _bodyVelocity.normalized;
            return true;
        }

        if (!RaycastGroundAtPoint(_home.position, out var homeGround))
        {
            stepDir = default;
            return false;
        }

        var drift = homeGround - _plantedWorldPosition;
        drift.y = 0f;
        if (drift.sqrMagnitude < 1e-6f)
        {
            stepDir = default;
            return false;
        }

        stepDir = drift.normalized;
        return true;
    }

    bool RaycastGroundAtPoint(Vector3 samplePoint, out Vector3 groundPoint)
    {
        groundPoint = samplePoint;
        var origin = samplePoint + Vector3.up * _raycastHeight;
        if (Physics.Raycast(
                origin,
                Vector3.down,
                out var hit,
                _raycastHeight + _raycastDistance,
                _groundLayer,
                QueryTriggerInteraction.Ignore))
        {
            groundPoint = hit.point;
            return true;
        }

        return false;
    }

    Vector3 RaycastGroundAt(Vector3 horizontalPoint, float fallbackY)
    {
        var origin = horizontalPoint + Vector3.up * _raycastHeight;
        if (Physics.Raycast(
                origin,
                Vector3.down,
                out var hit,
                _raycastHeight + _raycastDistance,
                _groundLayer,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point;
        }

        horizontalPoint.y = fallbackY;
        return horizontalPoint;
    }

    void UpdateDragDistance()
    {
        if (!TryGetDesiredGroundPosition(out var desiredGround))
        {
            _dragDistance = 0f;
            return;
        }

        _dragDistance = HorizontalDistance(_plantedWorldPosition, desiredGround);
        _stepLanding = WantsToStep ? ComputeStepLanding(desiredGround) : desiredGround;
    }

    void BeginStep(Vector3 destination)
    {
        _state = LegState.Stepping;
        _stepStart = _plantedWorldPosition;
        _stepEnd = destination;
        _stepElapsed = 0f;
        SetTargetWorldPosition(_stepStart);
    }

    void TickStepping(float deltaTime)
    {
        _stepElapsed += deltaTime;
        var t = Mathf.Clamp01(_stepElapsed / _stepDuration);
        var flat = Vector3.Lerp(_stepStart, _stepEnd, t);
        var height = Mathf.Sin(t * Mathf.PI) * _stepHeight;
        SetTargetWorldPosition(flat + Vector3.up * height);

        if (t < 1f)
            return;

        _plantedWorldPosition = _stepEnd;
        SetTargetWorldPosition(_plantedWorldPosition);
        _state = LegState.Planted;
        _stepElapsed = 0f;
        _cooldownRemaining = _stepCooldown;
        UpdateDragDistance();
        _onStepLanded?.Invoke(_plantedWorldPosition);
    }

    void SetTargetWorldPosition(Vector3 worldPosition)
    {
        _target.position = worldPosition;
    }

    public bool TryGetDesiredGroundPosition(out Vector3 groundPoint)
    {
        groundPoint = _home.position;
        _hasGroundHit = false;

        if (_home == null)
            return false;

        if (!RaycastGroundAtPoint(_home.position, out groundPoint))
            return false;

        _hasGroundHit = true;
        return true;
    }

    static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    public SpiderLegGizmoData GetGizmoData()
    {
        TryGetDesiredGroundPosition(out var desired);
        return new SpiderLegGizmoData
        {
            LegId = LegId,
            HomePosition = _home != null ? _home.position : Vector3.zero,
            DesiredGround = desired,
            PlantedPosition = _plantedWorldPosition,
            TargetPosition = _target != null ? _target.position : Vector3.zero,
            StepDistance = _stepDistance,
            LandingForwardOffset = _landingForwardOffset,
            DragDistance = _dragDistance,
            StepLanding = _stepLanding,
            Stepping = _state == LegState.Stepping,
            HasGroundHit = _hasGroundHit
        };
    }
}

public struct SpiderLegGizmoData
{
    public string LegId;
    public Vector3 HomePosition;
    public Vector3 DesiredGround;
    public Vector3 PlantedPosition;
    public Vector3 TargetPosition;
    public float StepDistance;
    public float LandingForwardOffset;
    public float DragDistance;
    public Vector3 StepLanding;
    public bool Stepping;
    public bool HasGroundHit;
}
