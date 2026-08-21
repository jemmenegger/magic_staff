using UnityEngine;

/// <summary>Moves this transform toward a goal on the XZ plane. Put on the spider root.</summary>
[DefaultExecutionOrder(10)]
public class WalkToTarget : MonoBehaviour
{
    [SerializeField] Transform target;
    [SerializeField] float speed = 1f;

    bool _reachedGoal;
    bool _movementSuspended;
    float _queueHoldFromGoal;

    public bool HasReachedGoal => _reachedGoal;
    public float QueueHoldFromGoal => _queueHoldFromGoal;
    public event System.Action OnReachedGoal;
    public event System.Action OnQueueHoldReduced;

    public void SetMovementSuspended(bool suspended)
    {
        _movementSuspended = suspended;
    }

    public void SetQueueHoldFromGoal(float holdFromGoal)
    {
        var previous = _queueHoldFromGoal;
        _queueHoldFromGoal = Mathf.Max(0f, holdFromGoal);

        if (_queueHoldFromGoal + 0.05f < previous)
        {
            _reachedGoal = false;
            OnQueueHoldReduced?.Invoke();
        }
    }

    public void SetGoal(Transform goal, float moveSpeed)
    {
        target = goal;
        speed = moveSpeed;
        _reachedGoal = false;
    }

    void Update()
    {
        if (_movementSuspended || target == null || speed <= 0f)
            return;

        var pos = transform.position;
        var goal = target.position;
        goal.y = pos.y;

        var toGoal = goal - pos;
        toGoal.y = 0f;
        var distance = toGoal.magnitude;
        if (distance < 1e-6f)
        {
            NotifyReachedGoal();
            return;
        }

        if (distance <= _queueHoldFromGoal + 0.02f)
        {
            NotifyReachedGoal();
            return;
        }

        var direction = toGoal / distance;
        var stopDistance = Mathf.Max(0f, distance - _queueHoldFromGoal);
        var step = speed * Time.deltaTime * SpellDrawSlowMotion.Scale;
        transform.position = pos + direction * Mathf.Min(step, stopDistance);
        transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
    }

    void NotifyReachedGoal()
    {
        if (_reachedGoal)
            return;

        _reachedGoal = true;
        OnReachedGoal?.Invoke();
    }
}
