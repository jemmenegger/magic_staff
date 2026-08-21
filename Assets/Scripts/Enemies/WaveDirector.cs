using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Runs one global wave sequence shared by every EnemySpawner in the scene.</summary>
public class WaveDirector : MonoBehaviour
{
    public static WaveDirector Instance { get; private set; }

    [Tooltip("Pause after the last enemy in a wave is dead, before the next global wave begins.")]
    [SerializeField] float delayBetweenWaves = 15f;
    [SerializeField] bool loopWaves;
    [Tooltip("Wait for voice \"begin\" before wave 1 starts.")]
    [SerializeField] bool waitForVoiceBegin = true;

    readonly List<EnemySpawner> _spawners = new();
    readonly HashSet<EnemySpawner> _clearedSpawners = new();
    int _activeWaveIndex = -1;
    bool _wavesStarted;

    public int ActiveWaveIndex => _activeWaveIndex;
    public int WaveCount { get; private set; }
    public bool HasBegun => _wavesStarted;

    public event System.Action<int> WaveStarted;
    public event System.Action WaveSequenceCompleted;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Multiple WaveDirectors in scene; using the first one.", this);
            return;
        }

        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void Start()
    {
        CollectSpawners();
        if (_spawners.Count == 0)
        {
            Debug.LogWarning("WaveDirector found no EnemySpawners with Use Waves enabled.", this);
            return;
        }

        WaveCount = ComputeWaveCount();

        if (!waitForVoiceBegin)
            TryBeginWaves();
    }

    /// <summary>Starts the global wave timeline once (voice "begin" or manual call).</summary>
    public bool TryBeginWaves()
    {
        if (_wavesStarted || WaveCount <= 0 || _spawners.Count == 0)
            return false;

        _wavesStarted = true;
        StartCoroutine(RunWaves());
        return true;
    }

    public void Register(EnemySpawner spawner)
    {
        if (spawner == null || _spawners.Contains(spawner))
            return;

        _spawners.Add(spawner);
    }

    public void NotifySpawnerWaveCleared(EnemySpawner spawner, int waveIndex)
    {
        if (waveIndex != _activeWaveIndex)
            return;

        _clearedSpawners.Add(spawner);
    }

    void CollectSpawners()
    {
        foreach (var spawner in FindObjectsByType<EnemySpawner>())
        {
            if (spawner.UseWaves)
                Register(spawner);
        }
    }

    int ComputeWaveCount()
    {
        var max = 0;
        foreach (var spawner in _spawners)
            max = Mathf.Max(max, spawner.WaveSlotCount);

        return max;
    }

    IEnumerator RunWaves()
    {
        do
        {
            for (var waveIndex = 0; waveIndex < WaveCount; waveIndex++)
            {
                _activeWaveIndex = waveIndex;
                _clearedSpawners.Clear();

                WaveStarted?.Invoke(waveIndex);

                foreach (var spawner in _spawners)
                    spawner.BeginWave(waveIndex);

                while (_clearedSpawners.Count < _spawners.Count)
                    yield return null;

                if (delayBetweenWaves > 0f && waveIndex < WaveCount - 1)
                    yield return new WaitForSeconds(delayBetweenWaves);
            }

            _activeWaveIndex = -1;

            if (!loopWaves)
            {
                WaveSequenceCompleted?.Invoke();
                yield break;
            }

            if (delayBetweenWaves > 0f)
                yield return new WaitForSeconds(delayBetweenWaves);
        }
        while (loopWaves);

        WaveSequenceCompleted?.Invoke();
    }
}
