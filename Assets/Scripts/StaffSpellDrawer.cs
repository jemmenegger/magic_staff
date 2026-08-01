using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Records a fading trail from the crystal tip when voice-armed, then recognizes circles.
/// </summary>
[DefaultExecutionOrder(250)]
public class StaffSpellDrawer : MonoBehaviour
{
    struct TrailPoint
    {
        public Vector3 Position;
        public float Time;
    }

    [Header("Pen")]
    [SerializeField] Transform penTip;
    [SerializeField] float minPointSpacing = 0.006f;

    [Header("Trail")]
    [SerializeField] float trailLifetime = 3f;
    [SerializeField] float trailWidth = 0.025f;
    [SerializeField] Material trailMaterial;
    [SerializeField] Color trailColor = new(0.3f, 0.9f, 1f, 1f);
    [SerializeField] bool requireVoiceArm = true;

    [Header("Circle detection")]
    [SerializeField] int minPoints = 18;
    [SerializeField] float minRadius = 0.05f;
    [SerializeField] float maxRadius = 0.5f;
    [SerializeField] float closeDistance = 0.12f;
    [SerializeField] float maxRadiusError = 0.28f;
    [SerializeField] float minCoverageDegrees = 270f;
    [SerializeField] float recognizeCooldown = 1.5f;

    [Header("Spawn")]
    [SerializeField] GameObject spawnPrefab;
    [SerializeField] Material spawnMaterial;
    [SerializeField] float spawnLifetime = 5f;

    readonly List<TrailPoint> _points = new();
    TrailRenderer _trail;
    float _lastRecognizeTime = -999f;
    float _armedUntil;
    string _status = "Say \"summon\"";

    public bool IsDrawingArmed => !requireVoiceArm || Time.time < _armedUntil;

    public string DiagnosticLines
    {
        get
        {
            if (requireVoiceArm && !IsDrawingArmed)
                return $"Spell: {_status}";

            var remaining = requireVoiceArm ? Mathf.Max(0f, _armedUntil - Time.time) : 0f;
            var timer = requireVoiceArm ? $" ({remaining:F1}s)" : "";
            return $"Spell: {_status}{timer}\nTrail pts: {_points.Count}/{minPoints}";
        }
    }

    void Awake()
    {
        if (penTip == null)
            penTip = FindPenTip();

        _trail = CreateTrailRenderer();
        SetTrailEmitting(false);
    }

    public void ArmDrawing(float seconds)
    {
        _armedUntil = Time.time + seconds;
        _status = "Draw!";
        _points.Clear();
        if (_trail != null)
        {
            _trail.Clear();
            SetTrailEmitting(true);
        }
    }

    Transform FindPenTip()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name is "CrystalTip" or "StaffTop")
                return t;
        }

        return transform;
    }

    TrailRenderer CreateTrailRenderer()
    {
        if (penTip == null)
            return null;

        var go = new GameObject("SpellTrail");
        go.transform.SetParent(penTip, false);
        go.transform.localPosition = Vector3.zero;

        var trail = go.AddComponent<TrailRenderer>();
        trail.time = trailLifetime;
        trail.minVertexDistance = minPointSpacing;
        trail.autodestruct = false;
        trail.numCapVertices = 4;
        trail.numCornerVertices = 4;
        trail.widthMultiplier = trailWidth;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.generateLightingData = false;

        var mat = trailMaterial != null
            ? new Material(trailMaterial)
            : CreateFallbackTrailMaterial();
        mat.color = trailColor;
        trail.material = mat;
        trail.startColor = trailColor;
        trail.endColor = new Color(trailColor.r, trailColor.g, trailColor.b, 0.05f);
        trail.Clear();
        return trail;
    }

    void SetTrailEmitting(bool emitting)
    {
        if (_trail != null)
            _trail.emitting = emitting;
    }

    static Material CreateFallbackTrailMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", Color.white);
        return mat;
    }

    void LateUpdate()
    {
        if (penTip == null)
            return;

        if (requireVoiceArm && !IsDrawingArmed)
        {
            _status = "Say \"summon\"";
            SetTrailEmitting(false);
            return;
        }

        RecordPoint(penTip.position);
        CullOldPoints();
        TryRecognizeCircle();
    }

    void RecordPoint(Vector3 world)
    {
        if (_points.Count > 0 && Vector3.Distance(_points[^1].Position, world) < minPointSpacing)
            return;

        _points.Add(new TrailPoint { Position = world, Time = Time.time });
    }

    void CullOldPoints()
    {
        var cutoff = Time.time - trailLifetime;
        var removeCount = 0;
        while (removeCount < _points.Count && _points[removeCount].Time < cutoff)
            removeCount++;

        if (removeCount > 0)
            _points.RemoveRange(0, removeCount);
    }

    void TryRecognizeCircle()
    {
        if (_points.Count < minPoints || Time.time - _lastRecognizeTime < recognizeCooldown)
            return;

        var positions = new List<Vector3>(_points.Count);
        foreach (var p in _points)
            positions.Add(p.Position);

        if (!TryDetectCircle(positions, out var center, out var radius, out var normal))
            return;

        SpawnEffect(center, radius, normal);
        _points.Clear();
        if (_trail != null)
            _trail.Clear();
        _lastRecognizeTime = Time.time;
        _status = "Circle cast!";
        _armedUntil = 0f;
        SetTrailEmitting(false);
        Debug.Log($"StaffSpellDrawer: circle recognized at {center}, radius {radius:F2}m", this);
    }

    bool TryDetectCircle(List<Vector3> points, out Vector3 center, out float radius, out Vector3 normal)
    {
        center = default;
        radius = 0f;
        normal = Vector3.up;

        if (Vector3.Distance(points[0], points[^1]) > closeDistance)
            return false;

        center = Vector3.zero;
        foreach (var p in points)
            center += p;
        center /= points.Count;

        normal = ComputePlaneNormal(points, center);
        if (normal.sqrMagnitude < 1e-6f)
            return false;
        normal.Normalize();

        var sum = 0f;
        var radii = new float[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            radii[i] = Vector3.Distance(points[i], center);
            sum += radii[i];
        }

        radius = sum / points.Count;
        if (radius < minRadius || radius > maxRadius)
            return false;

        var err = 0f;
        foreach (var r in radii)
        {
            var d = r - radius;
            err += d * d;
        }

        err = Mathf.Sqrt(err / points.Count) / radius;
        if (err > maxRadiusError)
            return false;

        return HasEnoughAngularCoverage(points, center, normal, minCoverageDegrees);
    }

    static Vector3 ComputePlaneNormal(List<Vector3> points, Vector3 center)
    {
        var n = Vector3.zero;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i] - center;
            var b = points[(i + 1) % points.Count] - center;
            n += Vector3.Cross(a, b);
        }

        return n;
    }

    static bool HasEnoughAngularCoverage(List<Vector3> points, Vector3 center, Vector3 normal, float minDegrees)
    {
        var total = 0f;
        var prev = ProjectToPlane(points[0] - center, normal);
        if (prev.sqrMagnitude < 1e-6f)
            return false;
        prev.Normalize();

        for (var i = 1; i < points.Count; i++)
        {
            var curr = ProjectToPlane(points[i] - center, normal);
            if (curr.sqrMagnitude < 1e-6f)
                continue;
            curr.Normalize();

            total += Vector3.SignedAngle(prev, curr, normal);
            prev = curr;
        }

        return Mathf.Abs(total) >= minDegrees;
    }

    static Vector3 ProjectToPlane(Vector3 v, Vector3 normal)
    {
        return v - normal * Vector3.Dot(v, normal);
    }

    void SpawnEffect(Vector3 center, float radius, Vector3 normal)
    {
        GameObject spawned;
        if (spawnPrefab != null)
        {
            spawned = Instantiate(spawnPrefab, center, Quaternion.LookRotation(normal));
        }
        else
        {
            spawned = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            spawned.name = "SpellCircleSpawn";
            spawned.transform.SetPositionAndRotation(center, Quaternion.LookRotation(normal));
            spawned.transform.localScale = Vector3.one * Mathf.Max(radius * 2f, 0.12f);

            var renderer = spawned.GetComponent<Renderer>();
            if (renderer != null)
            {
                if (spawnMaterial != null)
                    renderer.sharedMaterial = spawnMaterial;
                else
                    renderer.material.color = new Color(0.2f, 0.95f, 0.45f, 0.9f);
            }

            var collider = spawned.GetComponent<Collider>();
            if (collider != null)
                Destroy(collider);
        }

        Destroy(spawned, spawnLifetime);
    }
}
