using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>Spawns enemies in configurable waves, optionally synced with other spawners.</summary>
public class EnemySpawner : MonoBehaviour
{
    public enum WaveStartMode
    {
        AfterPreviousWave = 0,
        WhenOtherSpawnerWaveClears = 1,
        WhenOtherSpawnerWaveStarts = 2
    }

    [System.Serializable]
    public struct SpawnWave
    {
        [Min(0)]
        public int count;
        public WaveStartMode startMode;
        [Tooltip("Other spawner to watch for this wave's start rule.")]
        public EnemySpawner otherSpawner;
        [Min(0)]
        public int otherWaveIndex;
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
    [SerializeField] SpawnWave[] waves =
    {
        new() { count = 3, startMode = WaveStartMode.AfterPreviousWave }
    };
    [Tooltip("Seconds between each spider spawned in the same wave.")]
    [FormerlySerializedAs("spawnStagger")]
    [SerializeField] float spawnDelayInWave = 5f;
    [Tooltip("Pause after a wave is cleared before the next wave on this spawner.")]
    [SerializeField] float delayBetweenWaves = 0.75f;
    [SerializeField] bool loopWaves;

    [Header("Interval spawn (when Use Waves is off)")]
    [SerializeField] float interval = 3f;
    [SerializeField] int countPerSpawn = 1;
    [SerializeField] int maxAlive = 12;

    float _timer;
    int _aliveThisWave;
    readonly HashSet<int> _startedWaves = new();
    readonly HashSet<int> _clearedWaves = new();

    public bool HasStartedWave(int waveIndex) => _startedWaves.Contains(waveIndex);
    public bool HasClearedWave(int waveIndex) => _clearedWaves.Contains(waveIndex);

    void Start()
    {
        if (useWaves)
            StartCoroutine(WaveRoutine());
        else
            _timer = interval;
    }

    void OnDisable()
    {
        _startedWaves.Clear();
        _clearedWaves.Clear();
    }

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

    IEnumerator WaveRoutine()
    {
        if (waves == null || waves.Length == 0)
            yield break;

        do
        {
            for (var waveIndex = 0; waveIndex < waves.Length; waveIndex++)
            {
                var wave = waves[waveIndex];
                yield return WaitForWaveStartCondition(waveIndex, wave);

                MarkWaveStarted(waveIndex);

                if (wave.count <= 0)
                {
                    MarkWaveCleared(waveIndex);
                    continue;
                }

                _aliveThisWave = 0;
                for (var i = 0; i < wave.count; i++)
                {
                    if (SpawnTracked() && spawnDelayInWave > 0f && i < wave.count - 1)
                        yield return new WaitForSeconds(spawnDelayInWave);
                }

                while (_aliveThisWave > 0)
                    yield return null;

                MarkWaveCleared(waveIndex);

                var hasNextWave = waveIndex < waves.Length - 1 || loopWaves;
                if (hasNextWave && delayBetweenWaves > 0f)
                    yield return new WaitForSeconds(delayBetweenWaves);
            }
        }
        while (loopWaves);
    }

    IEnumerator WaitForWaveStartCondition(int waveIndex, SpawnWave wave)
    {
        switch (wave.startMode)
        {
            case WaveStartMode.AfterPreviousWave:
                yield break;

            case WaveStartMode.WhenOtherSpawnerWaveClears:
                if (wave.otherSpawner == null)
                    yield break;

                while (!wave.otherSpawner.HasClearedWave(wave.otherWaveIndex))
                    yield return null;
                yield break;

            case WaveStartMode.WhenOtherSpawnerWaveStarts:
                if (wave.otherSpawner == null)
                    yield break;

                while (!wave.otherSpawner.HasStartedWave(wave.otherWaveIndex))
                    yield return null;
                yield break;
        }
    }

    void MarkWaveStarted(int waveIndex)
    {
        _startedWaves.Add(waveIndex);
    }

    void MarkWaveCleared(int waveIndex)
    {
        _clearedWaves.Add(waveIndex);
    }

    bool SpawnTracked()
    {
        var enemy = SpawnInternal();
        if (enemy == null)
            return false;

        var spider = enemy.GetComponent<SpiderEnemy>();
        if (spider != null)
            spider.BindSpawner(this);

        _aliveThisWave++;
        return true;
    }

    public void NotifyEnemyKilled(SpiderEnemy enemy)
    {
        if (!useWaves)
            return;

        _aliveThisWave = Mathf.Max(0, _aliveThisWave - 1);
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
        return enemy;
    }

    void ConfigureGoalSpit(GameObject enemy, WalkAlongPath walk, WalkToTarget straightWalk)
    {
        if (loopPath && walkPath != null)
            return;

        var spit = enemy.GetComponent<SpiderGoalSpit>();
        if (spit == null)
            spit = enemy.AddComponent<SpiderGoalSpit>();

        spit.Configure(walk, straightWalk, ResolveSpitTargetPoint());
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
