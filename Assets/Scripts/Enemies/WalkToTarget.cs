using UnityEngine;

/// <summary>Moves this transform toward a goal on the XZ plane. Put on the spider root.</summary>
[DefaultExecutionOrder(10)]
public class WalkToTarget : MonoBehaviour
{
    [SerializeField] Transform target;
    [SerializeField] float speed = 1f;

    bool _reachedGoal;

    public bool HasReachedGoal => _reachedGoal;
    public event System.Action OnReachedGoal;

    public void SetGoal(Transform goal, float moveSpeed)
    {
        target = goal;
        speed = moveSpeed;
        _reachedGoal = false;
    }

    void Update()
    {
        if (target == null || speed <= 0f)
            return;

        var pos = transform.position;
        var goal = target.position;
        goal.y = pos.y;

        var toGoal = goal - pos;
        toGoal.y = 0f;
        if (toGoal.sqrMagnitude < 0.0004f)
        {
            if (!_reachedGoal)
            {
                _reachedGoal = true;
                OnReachedGoal?.Invoke();
            }

            return;
        }

        transform.position = Vector3.MoveTowards(pos, goal, speed * Time.deltaTime);
        transform.rotation = Quaternion.LookRotation(toGoal.normalized, Vector3.up);
    }
}
