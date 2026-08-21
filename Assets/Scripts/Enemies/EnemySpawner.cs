using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>Spawns enemies on the shared global wave timeline driven by WaveDirector.</summary>
public class EnemySpawner : MonoBehaviour
{
    [Serializable]
    public struct SpawnGroup
    {
        [Tooltip("How many enemies spawn in this group.")]
        [Min(1)]
        public int count;
    }

    /// <summary>What this spawner does on one global wave.</summary>
    [Serializable]
    public struct SpawnerWave
    {
        [Tooltip("Spawn groups for this wave. Leave empty and this spawner sits out.")]
        public SpawnGroup[] groups;

        [Tooltip("Pause after a group finishes spawning, before the next group in this wave.")]
        [Min(0f)]
        public float delayBetweenGroups;
    }

    // Legacy migration from the old step-based layout.
    [Serializable]
    struct LegacyWaveStep
    {
        public int spawnCount;
        public float pauseAfter;
    }

    [Serializable]
    struct LegacyWaveSlot
    {
        public LegacyWaveStep[] steps;
    }

    [Header("References")]
    [SerializeField] GameObject enemyPrefab;
    [SerializeField] Transform spawnPoint;
    [SerializeField] Transform goal;
    [SerializeField] Transform spitTarget;
    [SerializeField] SpiderWalkPath walkPath;
    [SerializeField] bool loopPath = true;
    [SerializeField] float walkSpeed = 0.8f;
    [Tooltip("When no spit target or goal is set, aim this far past the path end.")]
    [SerializeField] float spitTargetForwardDistance = 5f;

    [Header("Waves")]
    [SerializeField] bool useWaves = true;
    [Tooltip("One entry per global wave. Empty Groups = this spawner does nothing that wave.")]
    [FormerlySerializedAs("waveSlots")]
    [SerializeField] SpawnerWave[] waves =
    {
        new()
        {
            groups = new[] { new SpawnGroup { count = 3 } },
            delayBetweenGroups = 0f
        }
    };
    [Tooltip("Pause between each enemy inside the same group.")]
    [FormerlySerializedAs("spawnStagger")]
    [FormerlySerializedAs("spawnDelayInWave")]
    [SerializeField] float delayBetweenSpawns = 5f;

    [Header("Interval spawn (when Use Waves is off)")]
    [SerializeField] float interval = 3f;
    [SerializeField] int countPerSpawn = 1;
    [SerializeField] int maxAlive = 12;

    [Header("Spawn feedback")]
    [SerializeField] SpiderSpawnFx spawnFx;

    SpiderGoalLine _goalLine;

    [HideInInspector] [SerializeField] LegacyWaveSlot[] waveSlots;

    float _timer;
    readonly Dictionary<int, int> _waveAliveCounts = new();
    Coroutine _waveRoutine;

    public bool UseWaves => useWaves;
    public int WaveSlotCount => waves != null ? waves.Length : 0;

    void Awake()
    {
        if (spawnFx == null)
            spawnFx = SpiderSpawnFx.Instance ?? FindAnyObjectByType<SpiderSpawnFx>();

        if (!loopPath && walkPath != null)
        {
            _goalLine = GetComponent<SpiderGoalLine>();
            if (_goalLine == null)
                _goalLine = gameObject.AddComponent<SpiderGoalLine>();
        }

        if (useWaves)
            WaveDirector.Instance?.Register(this);
    }

    void Start()
    {
        if (useWaves)
        {
            WaveDirector.Instance?.Register(this);
            return;
        }

        _timer = interval;
    }

    void OnDisable()
    {
        if (_waveRoutine != null)
        {
            StopCoroutine(_waveRoutine);
            _waveRoutine = null;
        }

        _waveAliveCounts.Clear();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        MigrateLegacySteps();
    }
#endif

    void Update()
    {
        if (useWaves)
            return;

        _timer -= Time.deltaTime;
        if (_timer > 0f)
            return;

        _timer = interval;
        for (var i = 0; i < countPerSpawn; i++)
            Spawn();
    }

    public void BeginWave(int waveIndex)
    {
        if (!useWaves)
            return;

        if (_waveRoutine != null)
            StopCoroutine(_waveRoutine);

        _waveRoutine = StartCoroutine(RunWave(waveIndex));
    }

    IEnumerator RunWave(int waveIndex)
    {
        if (!TryGetWave(waveIndex, out var wave) || wave.groups == null || wave.groups.Length == 0)
        {
            ReportWaveCleared(waveIndex);
            yield break;
        }

        _waveAliveCounts[waveIndex] = 0;

        for (var groupIndex = 0; groupIndex < wave.groups.Length; groupIndex++)
        {
            var group = wave.groups[groupIndex];
            if (group.count <= 0)
                continue;

            for (var i = 0; i < group.count; i++)
            {
                if (SpawnTracked(waveIndex) && delayBetweenSpawns > 0f && i < group.count - 1)
                    yield return new WaitForSeconds(delayBetweenSpawns);
            }

            if (groupIndex < wave.groups.Length - 1 && wave.delayBetweenGroups > 0f)
                yield return new WaitForSeconds(wave.delayBetweenGroups);
        }

        while (GetWaveAliveCount(waveIndex) > 0)
            yield return null;

        ReportWaveCleared(waveIndex);
    }

    bool TryGetWave(int waveIndex, out SpawnerWave wave)
    {
        wave = default;
        if (waves == null || waveIndex < 0 || waveIndex >= waves.Length)
            return false;

        wave = waves[waveIndex];
        return true;
    }

    void MigrateLegacySteps()
    {
        if (waveSlots == null || waveSlots.Length == 0)
            return;

        if (waves == null || waves.Length == 0)
            waves = new SpawnerWave[waveSlots.Length];

        for (var i = 0; i < waveSlots.Length; i++)
        {
            var legacy = waveSlots[i].steps;
            if (legacy == null || legacy.Length == 0)
                continue;

            if (i >= waves.Length)
                Array.Resize(ref waves, i + 1);

            if (waves[i].groups != null && waves[i].groups.Length > 0)
                continue;

            var groups = new SpawnGroup[legacy.Length];
            for (var g = 0; g < legacy.Length; g++)
                groups[g] = new SpawnGroup { count = Mathf.Max(1, legacy[g].spawnCount) };

            var delayBetweenGroups = 0f;
            for (var g = 0; g < legacy.Length - 1; g++)
            {
                if (legacy[g].pauseAfter > 0f)
                {
                    delayBetweenGroups = legacy[g].pauseAfter;
                    break;
                }
            }

            waves[i] = new SpawnerWave
            {
                groups = groups,
                delayBetweenGroups = delayBetweenGroups
            };
        }

        waveSlots = null;
    }

    void ReportWaveCleared(int waveIndex)
    {
        WaveDirector.Instance?.NotifySpawnerWaveCleared(this, waveIndex);
    }

    int GetWaveAliveCount(int waveIndex)
    {
        return _waveAliveCounts.TryGetValue(waveIndex, out var count) ? count : 0;
    }

    bool SpawnTracked(int waveIndex)
    {
        var enemy = SpawnInternal();
        if (enemy == null)
            return false;

        var spider = enemy.GetComponent<SpiderEnemy>();
        if (spider != null)
            spider.BindSpawner(this, waveIndex);

        _waveAliveCounts[waveIndex] = GetWaveAliveCount(waveIndex) + 1;
        return true;
    }

    public void NotifyEnemyKilled(SpiderEnemy enemy, int waveIndex)
    {
        if (!useWaves)
            return;

        if (!_waveAliveCounts.ContainsKey(waveIndex))
            return;

        _waveAliveCounts[waveIndex] = Mathf.Max(0, GetWaveAliveCount(waveIndex) - 1);
    }

    GameObject SpawnInternal()
    {
        if (enemyPrefab == null)
            return null;

        if (walkPath == null && goal == null)
            return null;

        if (!useWaves && maxAlive > 0 && CountAlive() >= maxAlive)
            return null;

        var point = spawnPoint != null ? spawnPoint : transform;
        var enemy = Instantiate(enemyPrefab, point.position, point.rotation);

        WalkAlongPath walk = null;
        WalkToTarget straightWalk = null;

        if (walkPath != null)
        {
            walk = enemy.GetComponent<WalkAlongPath>();
            if (walk == null)
                walk = enemy.AddComponent<WalkAlongPath>();
            walk.Configure(walkPath, walkSpeed, loopPath);
        }
        else
        {
            straightWalk = enemy.GetComponent<WalkToTarget>();
            if (straightWalk == null)
                straightWalk = enemy.AddComponent<WalkToTarget>();
            straightWalk.SetGoal(goal, walkSpeed);
        }

        ConfigureGoalSpit(enemy, walk, straightWalk);
        PlaySpawnFeedback(enemy, point.position);
        return enemy;
    }

    void PlaySpawnFeedback(GameObject enemy, Vector3 spawnPosition)
    {
        if (enemy.GetComponent<SpiderEnemy>() == null)
            return;

        var fx = spawnFx != null ? spawnFx : SpiderSpawnFx.Instance;
        if (fx == null)
            return;

        var scale = enemy.transform.lossyScale;
        var enemyScale = Mathf.Max(scale.x, scale.y, scale.z, 0.5f);
        fx.Play(spawnPosition, enemyScale);
    }

    void ConfigureGoalSpit(GameObject enemy, WalkAlongPath walk, WalkToTarget straightWalk)
    {
        if (loopPath && walkPath != null)
            return;

        var spit = enemy.GetComponent<SpiderGoalSpit>();
        if (spit == null)
            spit = enemy.AddComponent<SpiderGoalSpit>();

        spit.Configure(walk, straightWalk, ResolveSpitTargetPoint(), _goalLine);
    }

    Vector3 ResolveSpitTargetPoint()
    {
        if (spitTarget != null)
            return spitTarget.position;

        if (goal != null)
            return goal.position;

        if (walkPath != null)
        {
            walkPath.RebuildSamples();
            var end = walkPath.GetEndPoint();
            var forward = walkPath.GetDirectionAtDistance(walkPath.Length, 0.5f);
            if (forward.sqrMagnitude < 1e-6f)
                forward = walkPath.transform.forward;

            forward.y = 0f;
            if (forward.sqrMagnitude > 1e-6f)
                forward.Normalize();

            return end + forward * spitTargetForwardDistance;
        }

        var spawn = spawnPoint != null ? spawnPoint.position : transform.position;
        return spawn + transform.forward * spitTargetForwardDistance;
    }

    void Spawn()
    {
        SpawnInternal();
    }

    int CountAlive()
    {
        return FindObjectsByType<WalkAlongPath>().Length
            + FindObjectsByType<WalkToTarget>().Length;
    }

    void OnDrawGizmosSelected()
    {
        var point = spawnPoint != null ? spawnPoint.position : transform.position;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(point, 0.2f);

        if (goal != null)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(goal.position, 0.25f);
            Gizmos.DrawLine(point, goal.position);
        }

        if (spitTarget != null)
        {
            Gizmos.color = new Color(0.45f, 0.95f, 0.25f, 0.95f);
            Gizmos.DrawWireSphere(spitTarget.position, 0.22f);
            if (goal != null)
                Gizmos.DrawLine(goal.position, spitTarget.position);
        }
        else if (walkPath != null && !loopPath)
        {
            var resolvedSpit = ResolveSpitTargetPoint();
            Gizmos.color = new Color(0.45f, 0.95f, 0.25f, 0.95f);
            Gizmos.DrawWireSphere(resolvedSpit, 0.22f);
        }
    }
}
