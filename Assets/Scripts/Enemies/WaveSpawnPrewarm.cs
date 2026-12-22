using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hides first-wave and first-spell hitches by preloading audio, prefabs at real spawn points,
/// spawn FX, and spell systems after level load.
/// </summary>
[RequireComponent(typeof(WaveDirector))]
public class WaveSpawnPrewarm : MonoBehaviour
{
    public static bool IsReady { get; private set; }

    [SerializeField] WaveDirector waveDirector;
    [SerializeField] WaveBackgroundMusic backgroundMusic;
    [Tooltip("Optional pause after load before heavy prefab warm-up.")]
    [SerializeField] float startDelaySeconds = 0.35f;
    [SerializeField] Vector3 hiddenEffectPosition = new(0f, -80f, 0f);
    [SerializeField] int livePrewarmFrames = 8;

    void Awake()
    {
        waveDirector ??= GetComponent<WaveDirector>();
        backgroundMusic ??= GetComponent<WaveBackgroundMusic>();
        IsReady = false;
        EnemySpawner.ArmFirstSpawnGate();
        RunImmediateWarmup();
    }

    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        StartCoroutine(AlignStartingView());
#endif
        StartCoroutine(PrewarmRoutine());
    }

    IEnumerator AlignStartingView()
    {
        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig == null)
            yield break;

        var forward = Vector3.ProjectOnPlane(rig.transform.forward, Vector3.up);
        do
        {
            yield return null;
        } while (rig != null && (!OVRPlugin.GetNodeOrientationTracked(OVRPlugin.Node.Head) ||
                                 !OVRPlugin.GetNodePositionTracked(OVRPlugin.Node.Head)));

        // Allow the floor/stage origin to settle before reading the initial head height.
        yield return new WaitForSecondsRealtime(0.25f);

        if (rig == null || rig.centerEyeAnchor == null)
            yield break;

        float headHeight = rig.centerEyeAnchor.position.y - rig.transform.position.y;
        // A near-zero tracked head height indicates an eye-relative pose without usable floor height.
        if (headHeight < 0.65f)
            rig.transform.position += Vector3.up * (1.4f - headHeight);

        var headsetForward = Vector3.ProjectOnPlane(rig.centerEyeAnchor.forward, Vector3.up);
        if (headsetForward.sqrMagnitude >= 0.001f)
        {
            float yaw = Vector3.SignedAngle(headsetForward, forward, Vector3.up);
            rig.transform.rotation = Quaternion.AngleAxis(yaw, Vector3.up) * rig.transform.rotation;
        }
    }

    void RunImmediateWarmup()
    {
        SpiderSpawnFx.Instance?.Warmup();
        StaffQuestVfxUtil.GetSoftDotTexture();
        backgroundMusic?.Warmup();

        foreach (var strike in FindObjectsByType<StaffEclipseLightningStrike>())
            strike.Warmup();

        foreach (var implosion in FindObjectsByType<StaffAstralImplosion>())
            implosion.Warmup();
    }

    IEnumerator PrewarmRoutine()
    {
        if (startDelaySeconds > 0f)
            yield return new WaitForSeconds(startDelaySeconds);

        var prefabs = new HashSet<GameObject>();
        var spawners = FindObjectsByType<EnemySpawner>();
        Vector3? firstSpawnPoint = null;

        for (var i = 0; i < spawners.Length; i++)
        {
            var spawner = spawners[i];
            if (!spawner.UseWaves)
                continue;

            spawner.PrewarmForSpawn();
            spawner.PrewarmSpawnPath(hiddenEffectPosition);

            spawner.GetSpawnPose(out var spawnPosition, out _);
            if (!firstSpawnPoint.HasValue)
                firstSpawnPoint = spawnPosition;

            var live = spawner.PrewarmLiveAtSpawnPoint();
            if (live != null)
            {
                for (var frame = 0; frame < livePrewarmFrames; frame++)
                    yield return null;

                Destroy(live);
            }

            var prefab = spawner.EnemyPrefab;
            if (prefab != null)
                prefabs.Add(prefab);
        }

        SpiderSpawnFx.Instance?.PrewarmBurst(firstSpawnPoint ?? hiddenEffectPosition);
        StaffSpatialSfxPool.Warmup();

        foreach (var implosion in FindObjectsByType<StaffAstralImplosion>())
            implosion.PrewarmEffect(hiddenEffectPosition);

        yield return null;
        EnemySpawner.ResetFirstSpawnGateForPrewarm();
        IsReady = true;
    }
}
