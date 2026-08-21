using UnityEngine;

/// <summary>Moves along a <see cref="SpiderWalkPath"/> spline on the floor.</summary>
[DefaultExecutionOrder(10)]
public class WalkAlongPath : MonoBehaviour
{
    [SerializeField] SpiderWalkPath path;
    [SerializeField] float speed = 0.8f;
    [SerializeField] bool loop = true;
    [SerializeField] bool startAtClosestPoint = true;
    [SerializeField] float lookAheadDistance = 0.45f;
    [Tooltip("Seconds to ease into new facing. Higher = smoother turns.")]
    [SerializeField] float rotationSmoothTime = 0.28f;

    [Header("Path Variation")]
    [SerializeField] bool useLateralVariation = true;
    [Tooltip("Max random left/right offset from the path centerline, per spider.")]
    [SerializeField] float maxLateralOffset = 0.32f;
    [Tooltip("Extra slow left/right wobble while walking.")]
    [SerializeField] float lateralNoiseAmount = 0.1f;
    [SerializeField] float lateralNoiseSpeed = 0.22f;
    [SerializeField] float lateralNoiseScale = 0.18f;

    float _distanceAlongPath;
    float _lateralOffset;
    float _lateralNoiseSeed;
    bool _lateralOffsetAssigned;
    bool _movementSuspended;
    bool _reachedEnd;
    float _queueHoldFromEnd;

    public bool IsMovementSuspended => _movementSuspended;
    public bool HasReachedEnd => _reachedEnd;
    public float QueueHoldFromEnd => _queueHoldFromEnd;
    public event System.Action OnReachedEnd;
    public event System.Action OnQueueHoldReduced;

    public void SetQueueHoldFromEnd(float holdFromEnd)
    {
        var previous = _queueHoldFromEnd;
        _queueHoldFromEnd = Mathf.Max(0f, holdFromEnd);

        if (_queueHoldFromEnd + 0.05f < previous)
        {
            _reachedEnd = false;
            _movementSuspended = false;
            OnQueueHoldReduced?.Invoke();
        }
    }

    public void SetMovementSuspended(bool suspended)
    {
        _movementSuspended = suspended;
    }

    public void SyncDistanceToCurrentPosition()
    {
        if (path == null)
            return;

        path.RebuildSamples();
        _distanceAlongPath = path.GetClosestDistance(transform.position);
    }

    public float GetDistanceAlongPath() => _distanceAlongPath;

    public void SetDistanceAlongPath(float distance)
    {
        if (path == null)
            return;

        path.RebuildSamples();
        if (loop)
            _distanceAlongPath = WrapDistance(distance);
        else
            _distanceAlongPath = Mathf.Clamp(distance, 0f, GetMaxAllowedDistance());
    }

    public void Configure(SpiderWalkPath walkPath, float moveSpeed, bool shouldLoop)
    {
        path = walkPath;
        speed = moveSpeed;
        loop = shouldLoop;
        _reachedEnd = false;
        AssignLateralVariation();
        ResetDistanceAlongPath();
    }

    void Awake()
    {
        EnsureLateralVariation();
    }

    void OnEnable()
    {
        ResetDistanceAlongPath();
    }

    void ResetDistanceAlongPath()
    {
        if (path == null)
            return;

        path.RebuildSamples();
        _distanceAlongPath = startAtClosestPoint
            ? path.GetClosestDistance(transform.position)
            : 0f;

        SnapRotationToPath();
    }

    void SnapRotationToPath()
    {
        if (path == null || path.Length <= 1e-5f)
            return;

        var dir = path.GetDirectionAtDistance(_distanceAlongPath, lookAheadDistance);
        if (dir.sqrMagnitude > 1e-6f)
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
    }

    void Update()
    {
        if (_movementSuspended || path == null || speed <= 0f || path.Length <= 1e-5f)
            return;

        _distanceAlongPath += speed * Time.deltaTime * SpellDrawSlowMotion.Scale;

        if (loop)
            _distanceAlongPath = WrapDistance(_distanceAlongPath);
        else
        {
            var maxDistance = GetMaxAllowedDistance();
            _distanceAlongPath = Mathf.Min(_distanceAlongPath, maxDistance);
            if (!_reachedEnd && _distanceAlongPath >= maxDistance - 0.02f)
                NotifyReachedEnd();
        }

        var pos = path.GetPointAtDistance(_distanceAlongPath);
        var dir = path.GetDirectionAtDistance(_distanceAlongPath, lookAheadDistance);
        if (dir.sqrMagnitude > 1e-6f)
            pos = ApplyLateralOffset(pos, dir, GetCurrentLateralOffset());

        transform.position = pos;
        if (dir.sqrMagnitude > 1e-6f)
        {
            var targetRotation = Quaternion.LookRotation(dir, Vector3.up);
            var blend = rotationSmoothTime <= 1e-5f
                ? 1f
                : 1f - Mathf.Exp(-Time.deltaTime * SpellDrawSlowMotion.Scale / rotationSmoothTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, blend);
        }
    }

    void NotifyReachedEnd()
    {
        _reachedEnd = true;
        OnReachedEnd?.Invoke();
    }

    float GetMaxAllowedDistance()
    {
        if (path == null)
            return 0f;

        return Mathf.Max(0f, path.Length - _queueHoldFromEnd);
    }

    float WrapDistance(float distance)
    {
        var length = path.Length;
        if (length <= 1e-5f)
            return 0f;

        distance %= length;
        if (distance < 0f)
            distance += length;
        return distance;
    }

    void EnsureLateralVariation()
    {
        if (!_lateralOffsetAssigned)
            AssignLateralVariation();
    }

    void AssignLateralVariation()
    {
        _lateralOffsetAssigned = true;
        if (!useLateralVariation || maxLateralOffset <= 1e-5f)
        {
            _lateralOffset = 0f;
            _lateralNoiseSeed = 0f;
            return;
        }

        _lateralOffset = Random.Range(-maxLateralOffset, maxLateralOffset);
        _lateralNoiseSeed = Random.Range(0f, 100f);
    }

    float GetCurrentLateralOffset()
    {
        if (!useLateralVariation)
            return 0f;

        if (lateralNoiseAmount <= 1e-5f)
            return _lateralOffset;

        var noiseInput = _distanceAlongPath * lateralNoiseScale
            + Time.time * lateralNoiseSpeed * SpellDrawSlowMotion.Scale;
        var noise = (Mathf.PerlinNoise(_lateralNoiseSeed, noiseInput) * 2f - 1f) * lateralNoiseAmount;
        return _lateralOffset + noise;
    }

    static Vector3 ApplyLateralOffset(Vector3 pathPosition, Vector3 forward, float lateralOffset)
    {
        if (Mathf.Abs(lateralOffset) <= 1e-5f)
            return pathPosition;

        var right = Vector3.Cross(Vector3.up, forward).normalized;
        return pathPosition + right * lateralOffset;
    }
}
