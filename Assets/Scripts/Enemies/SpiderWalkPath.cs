using System.Collections.Generic;
using UnityEngine;

/// <summary>Waypoint path on the floor. Spiders can follow the rounded spline through all points.</summary>
public class SpiderWalkPath : MonoBehaviour
{
    [SerializeField] Transform waypointsRoot;
    [SerializeField] Transform[] waypoints;
    [SerializeField] bool loop;
    [SerializeField] int segmentsPerCurve = 20;
    [SerializeField] bool snapSamplesToGround = true;
    [Tooltip("When ground snap is on, ignore tiny height differences between samples (stops bobbing on flat floors).")]
    [SerializeField] bool flattenSmallHeightSteps = true;
    [SerializeField] float flatHeightThreshold = 0.04f;
    [SerializeField] float raycastHeight = 1f;
    [SerializeField] float raycastDistance = 4f;
    [SerializeField] LayerMask groundLayer = ~0;

    [Header("Gizmos")]
    [SerializeField] bool drawPath = true;
    [SerializeField] Color pathColor = new(0.2f, 1f, 0.45f, 0.95f);
    [SerializeField] Color waypointColor = new(1f, 0.85f, 0.2f, 0.95f);
    [SerializeField] float waypointRadius = 0.18f;

    readonly List<Vector3> _sampledPoints = new();
    readonly List<float> _sampleDistances = new();
    float _totalLength;

    public bool Loop => loop;
    public float Length => _totalLength;
    public IReadOnlyList<Transform> Waypoints => waypoints;

    void OnValidate()
    {
        if (waypointsRoot == null)
        {
            var existing = transform.Find("Waypoints");
            if (existing != null)
                waypointsRoot = existing;
        }

        CollectWaypoints();
        RebuildSamples();
    }

    void Awake()
    {
        CollectWaypoints();
        RebuildSamples();
    }

    [ContextMenu("Collect Waypoints From Children")]
    public void CollectWaypoints()
    {
        if (waypointsRoot == null)
            return;

        var list = new List<Transform>();
        for (var i = 0; i < waypointsRoot.childCount; i++)
            list.Add(waypointsRoot.GetChild(i));

        waypoints = list.ToArray();
    }

    [ContextMenu("Create Waypoints Root")]
    void CreateWaypointsRoot()
    {
        if (waypointsRoot != null)
            return;

        var go = new GameObject("Waypoints");
        go.transform.SetParent(transform, false);
        waypointsRoot = go.transform;
    }

    [ContextMenu("Add Waypoint")]
    void AddWaypoint()
    {
        CreateWaypointsRoot();
        var index = waypointsRoot.childCount;
        var go = new GameObject($"Waypoint_{index:00}");
        go.transform.SetParent(waypointsRoot, false);

        if (index == 0)
            go.transform.localPosition = Vector3.zero;
        else
            go.transform.position = waypointsRoot.GetChild(index - 1).position + transform.forward * 1.5f;

        CollectWaypoints();
    }

    public void RebuildSamples()
    {
        _sampledPoints.Clear();
        _sampleDistances.Clear();
        _totalLength = 0f;

        if (waypoints == null || waypoints.Length < 2)
            return;

        var count = loop ? waypoints.Length : waypoints.Length - 1;
        for (var i = 0; i < count; i++)
        {
            var p0 = GetWaypointPosition(i - 1);
            var p1 = GetWaypointPosition(i);
            var p2 = GetWaypointPosition(i + 1);
            var p3 = GetWaypointPosition(i + 2);

            var segmentCount = i == count - 1 && !loop ? segmentsPerCurve : segmentsPerCurve;
            for (var s = 0; s <= segmentCount; s++)
            {
                if (i > 0 && s == 0)
                    continue;

                var t = s / (float)segmentCount;
                AddSample(CatmullRom(p0, p1, p2, p3, t));
            }
        }
    }

    void AddSample(Vector3 point)
    {
        if (snapSamplesToGround)
            point = SnapToGround(point);

        if (_sampledPoints.Count > 0 && flattenSmallHeightSteps)
        {
            var previousY = _sampledPoints[^1].y;
            if (Mathf.Abs(point.y - previousY) <= flatHeightThreshold)
                point.y = previousY;
        }

        if (_sampledPoints.Count > 0)
            _totalLength += Vector3.Distance(_sampledPoints[^1], point);

        _sampledPoints.Add(point);
        _sampleDistances.Add(_totalLength);
    }

    Vector3 SnapToGround(Vector3 point)
    {
        return SpiderGroundQuery.SnapToGround(point, raycastHeight, raycastDistance, groundLayer);
    }

    Vector3 GetWaypointPosition(int index)
    {
        if (waypoints == null || waypoints.Length == 0)
            return transform.position;

        if (loop)
        {
            var wrapped = ((index % waypoints.Length) + waypoints.Length) % waypoints.Length;
            return waypoints[wrapped].position;
        }

        return waypoints[Mathf.Clamp(index, 0, waypoints.Length - 1)].position;
    }

    public Vector3 GetPointAtDistance(float distance)
    {
        if (_sampledPoints.Count == 0)
            RebuildSamples();

        if (_sampledPoints.Count == 0)
            return transform.position;

        if (_sampledPoints.Count == 1)
            return _sampledPoints[0];

        distance = Mathf.Clamp(distance, 0f, _totalLength);
        return SampleAtDistance(distance);
    }

    public Vector3 GetDirectionAtDistance(float distance, float lookAhead = 0.45f)
    {
        if (_sampledPoints.Count == 0)
            RebuildSamples();

        if (_sampledPoints.Count < 2)
            return transform.forward;

        lookAhead = Mathf.Max(lookAhead, 0.05f);
        var wrappedDistance = WrapPathDistance(distance);
        var wrappedLookAhead = WrapPathDistance(distance + lookAhead);

        var a = SampleAtDistance(wrappedDistance);
        var b = SampleAtDistance(wrappedLookAhead);
        var dir = b - a;
        dir.y = 0f;
        return dir.sqrMagnitude > 1e-6f ? dir.normalized : transform.forward;
    }

    float WrapPathDistance(float distance)
    {
        if (_totalLength <= 1e-5f)
            return 0f;

        if (!loop)
            return Mathf.Clamp(distance, 0f, _totalLength);

        distance %= _totalLength;
        if (distance < 0f)
            distance += _totalLength;
        return distance;
    }

    public Vector3 GetEndPoint()
    {
        if (_sampledPoints.Count == 0)
            RebuildSamples();

        return _sampledPoints.Count > 0 ? _sampledPoints[^1] : transform.position;
    }

    public float GetClosestDistance(Vector3 worldPosition)
    {
        if (_sampledPoints.Count == 0)
            RebuildSamples();

        if (_sampledPoints.Count < 2)
            return 0f;

        var bestDistance = 0f;
        var bestSqr = float.MaxValue;
        for (var i = 1; i < _sampledPoints.Count; i++)
        {
            var a = _sampledPoints[i - 1];
            var b = _sampledPoints[i];
            var projected = ClosestPointOnSegment(worldPosition, a, b, out var t);
            var sqr = (projected - worldPosition).sqrMagnitude;
            if (sqr >= bestSqr)
                continue;

            bestSqr = sqr;
            bestDistance = Mathf.Lerp(_sampleDistances[i - 1], _sampleDistances[i], t);
        }

        return bestDistance;
    }

    Vector3 SampleAtDistance(float distance)
    {
        for (var i = 1; i < _sampleDistances.Count; i++)
        {
            if (_sampleDistances[i] < distance)
                continue;

            var span = _sampleDistances[i] - _sampleDistances[i - 1];
            var t = span > 1e-5f ? (distance - _sampleDistances[i - 1]) / span : 0f;
            return Vector3.Lerp(_sampledPoints[i - 1], _sampledPoints[i], t);
        }

        return _sampledPoints[^1];
    }

    static Vector3 ClosestPointOnSegment(Vector3 point, Vector3 a, Vector3 b, out float t)
    {
        var ab = b - a;
        var lenSq = ab.sqrMagnitude;
        if (lenSq < 1e-6f)
        {
            t = 0f;
            return a;
        }

        t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lenSq);
        return a + ab * t;
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return 0.5f * (
            2f * p1 +
            (-p0 + p2) * t +
            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
            (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    void OnDrawGizmos()
    {
        if (!drawPath || Application.isPlaying)
            return;

        DrawPathGizmos();
    }

    void DrawPathGizmos()
    {
        if (waypoints != null)
        {
            for (var i = 0; i < waypoints.Length; i++)
            {
                if (waypoints[i] == null)
                    continue;

                Gizmos.color = waypointColor;
                Gizmos.DrawWireSphere(waypoints[i].position, waypointRadius);
                Gizmos.DrawSphere(waypoints[i].position, waypointRadius * 0.35f);
            }
        }

        RebuildSamples();
        if (_sampledPoints.Count < 2)
            return;

        Gizmos.color = pathColor;
        for (var i = 1; i < _sampledPoints.Count; i++)
            Gizmos.DrawLine(_sampledPoints[i - 1], _sampledPoints[i]);
    }
}
