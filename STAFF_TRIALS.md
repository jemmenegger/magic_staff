# Staff comparison on Quest 3

| Branch | Physical staff | Gameplay |
| --- | --- | --- |
| `codex/staff-trial-v2-current` | V2 | Current tutorial and trial, based on `a02b052` |
| `codex/staff-trial-v1-current` | V1 | Same current gameplay, with the historical V1 controller-to-staff calibration |
| `codex/staff-trial-v1-legacy` | V1 | Historical build from `ee18a65`, immediately before the V2 change |

Build the normal Android scene with the existing local Wit configuration. Name the three APK files after their variants. All three use the same Android package. Install successive APKs over the previous one with `adb install -r <apk>` and use the same signing key. Uninstalling or clearing app storage can remove the saved runs. If you need to uninstall, pull the runs first.

The recorder opens a new run when the app starts. It checkpoints every five seconds, after each wave, and when the headset pauses or the app quits. The last narration line closes the run automatically. Quit and relaunch the app for the next run. Each file identifies the branch variant, game baseline and start time. Runs closed early remain available and are marked incomplete. Force-closing the app can lose events after the latest checkpoint. The recorder saves numeric measurements and game events locally without microphone audio, transcriptions or raw movement.

Collect the runs after the headset reconnects with USB debugging enabled. With Android Platform Tools available, run:

```sh
python3 tools/export_staff_trials.py ~/Desktop/MageStaffVR-Trials --pull
```

The command copies the raw JSONL logs and exports one CSV row per run and phase. Omitting `--pull` exports previously copied logs. The on-device files live under Unity's [persistent data path](https://docs.unity.com/en-us/engine/6000.5/script-reference/unityengine/application-persistentdatapath). The logs stay on the Quest after export.

## What to compare

- **V2 current vs. V1 current.** This is the hardware comparison. Both builds share the same game logic, arena, tutorial and waves. The virtual staff uses the appropriate controller and shaft alignment for each mount.
- **V1 current vs. V1 legacy.** This shows the combined effect of the software changes with the physical staff held constant. The historical build also changed onboarding, enemy/spell behavior and feedback, so the result cannot identify an individual spell setting as the cause. Use the `trial` rows for this comparison since the older build has no playable tutorial.
- **Repeat the runs.** Keep the Quest, right controller, play area, lighting and grip consistent. Switch which variant goes first on successive repeats. Try the same set of quick strikes, Eclipse casts and Astral casts in each trial. A single run per build is a useful check of the setup.

## How counts are defined

- **Tracking.** A dropout starts when the right controller's usable pose disappears after it has first tracked. Count episodes lasting at least 200 ms. Compare dropouts per measured minute, percentage of measured time without a controller pose, hand fallback, frozen pose and recovery time. The separate device-disconnection field counts transitions reported by the SDK. These transitions do not establish a Bluetooth fault.
- **Casting.** A quick attempt starts when a forward thrust passes the game's threshold. It succeeds when a beam fires and fails if the retract is never detected in time. Spider impacts are counted separately from beam firing. A ritual attempt starts when the game opens a drawing or combo window. It succeeds when the spell releases and fails if the game rejects it or the window expires. Ritual voice and shape events help identify what happened. The game cannot count a motion or command it never registers. Interrupted and unresolved attempts stay outside the success-rate denominator.
- **Target accuracy.** For each spell, divide releases that affect at least one live spider by releases with a known hit or miss. Quick Lightning needs to hit a live spider. Eclipse needs to hit at least one live spider in its impact area. Astral needs to catch at least one live spider when the pull starts, which works for both game versions. A wall strike, empty area or projectile that reaches its range limit counts as a miss. Interrupted deliveries and releases still in flight stay separate. Use the trial rows to compare combat accuracy.
- **Spell effectiveness.** Compare total spiders affected, mean spiders affected per hit, release-to-impact time and the miss and interruption reasons in the raw events. The CSV keeps recognition success separate from accuracy. Earlier logs still export with the new accuracy columns blank.
- **Timing and phases.** Use spell times, waves cleared and trial completion alongside the success rate. The CSV includes the full launch, the period before waves, and the wave trial. Cast outcomes belong to the phase where the attempt began. An incomplete session can still contribute observations if it is identified as incomplete.
