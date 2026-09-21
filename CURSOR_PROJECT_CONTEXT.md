# Magic Staff — Cursor / AI context (portable handoff)

Use this file on a **new machine or new Cursor chat** with no prior history. In Cursor: `@CURSOR_PROJECT_CONTEXT.md` plus `@README.md` when starting work.

**Repo:** https://github.com/jemmenegger/magic_staff  
**Owner:** jemmenegger  
**Primary scene:** `Assets/StaffTrackingTest.unity`  
**Unity:** **6000.5.5f1** (exact version in `ProjectSettings/ProjectVersion.txt`)

---

## 1. What this project is

Standalone **Meta Quest 3** VR game using a **real physical magic staff**:

- A **Touch Plus controller** is rigidly mounted on the staff (not held in the hand). Its 6DoF pose drives the staff mesh in VR.
- **Both hands** are tracked optically. The player grips the shaft with two hands.
- **Combat:** quick **poke lightning beam** (always available) + **voice + gesture rituals** (Eclipse lightning strike, Astral implosion).
- **Enemies:** procedural **spiders** on paths; **wave spawner**; narrator voicelines + music.

**Design rule for AI:** Do not replace the XR rig, Meta SDK setup, or staff tracking architecture unless the user explicitly asks. Prefer small, focused diffs. Match existing script style.

---

## 2. MacBook / second machine setup

### Clone and LFS (required)

```bash
git clone https://github.com/jemmenegger/magic_staff.git
cd magic_staff
git lfs install
git lfs pull
```

Large assets (FBX, WAV, PNG, `.unity`, etc.) are **Git LFS**. Without `git lfs pull`, scenes and audio will be broken.

### Unity

1. Install **Unity 6000.5.5f1** via Unity Hub (same patch as Windows).
2. Open project folder in Hub.
3. First open may take a while (Library import).

### Android / Quest builds from Mac

- Install **Android Build Support** + **Android SDK & NDK** in Unity Hub for this editor version.
- Build target: **Android**, texture compression **ASTC**.
- Quest testing: USB debugging or Meta Quest Developer Hub / Link as you already use on Windows.

### Secrets (usually NOT in git)

Copy or recreate on the Mac:

| Asset | Purpose |
|--------|---------|
| `Assets/Voice/MagicStaffWitConfiguration.asset` | Wit.ai server access token + app config for voice |
| `Assets/Resources/DevAgentSettings.asset` | Optional dev/debug (see `.example` if present) |

If voice config is missing, duplicate from any `.example` in `Assets/Voice/` or export from Wit.ai dashboard. Intents/keywords must match `StaffVoiceSummon` (see §6).

### Cursor on Mac

- Open the cloned repo as workspace.
- Start chats with: *“Read CURSOR_PROJECT_CONTEXT.md first. Main scene StaffTrackingTest.unity. Quest VR project.”*
- Do **not** assume Windows paths; project uses `Assets/...` relative paths.

---

## 3. Tech stack

| Layer | Choice |
|--------|--------|
| Engine | Unity **6000.5.5f1** |
| XR | **OpenXR** + **Meta XR SDK All** (`com.meta.xr.sdk.all` **205.0.0**) |
| Rendering | **URP** 17.x (`Mobile_RPAsset` for Quest / Android) |
| Input | **OVRInput** (Quest haptics/controllers) + **Input System** package |
| Voice | **Meta Voice SDK** / **Wit.ai** via `AppVoiceExperience` |
| Audio spatialization | **Meta XR Audio** (Project Settings → Audio → Spatializer Plugin) |
| Animation | **Animation Rigging** (spider setup); spider **locomotion is procedural** in C# (`SpiderLegController`), not clip-based |
| VCS | Git + **Git LFS** |

Key packages: see `Packages/manifest.json`.

---

## 4. Scene architecture (`StaffTrackingTest.unity`)

### Staff rig (critical)

| Object | Role |
|--------|------|
| **`StaffTrackingOffset`** | Parent of staff logic components (see below). Child of runtime **`StaffVisualRoot`**. |
| **`StaffPoseDriver`** | Creates `StaffVisualRoot`, binds OVR hands, drives staff from **RTouch** or **closest hand on shaft** when controller lost. |
| **Shaft line markers** | `ShaftGrip_Upper` / `ShaftGrip_Handle` (or assigned `shaftLineStart` / `shaftLineEnd`) — grip line for hand fallback. |
| **`CrystalTip`** | Pen tip for spell drawing and poke beam origin. |

**`StaffPoseDriver` execution order:** 200. **`StaffSpellDrawer`:** 250. **`StaffPokeBeam`:** 251.

### Components on `StaffTrackingOffset` (typical)

- `StaffPoseDriver`, `StaffSpellDrawer`, `StaffVoiceSummon`, `StaffCrystalSpell`
- `StaffMarkerProjectile`, `StaffEclipseLightningStrike`, `StaffAstralImplosion`
- `StaffPokeBeam`, `StaffGloveGemCooldown` ×2 (Eclipse right / Astral left)
- `StaffInputDebug`, `StaffAmbientAudio`, etc.

### Wave / combat world

| Object | Scripts |
|--------|---------|
| **`WaveDirector`** | `WaveDirector`, `WaveSpawnPrewarm`, `WaveBackgroundMusic`, `WaveStoryVoiceLines` |
| **Enemy spawners** | `EnemySpawner` (Use Waves = true), references spider prefabs |
| **Paths / goals** | `SpiderWalkPath`, goal empties, `SpiderGoalLine`, `SpiderGoalSpit` |
| **Global Volume** | URP post-processing; `StaffLightningPostFX` for bloom pulse on lightning |

### Prewarm

`WaveSpawnPrewarm.IsReady` must be true before wave 1 (`WaveDirector.BeginWhenReady`). Reduces first-spawn / first-spell hitches on Quest.

---

## 5. Gameplay systems (scripts)

All under `Assets/Scripts/` unless noted.

### Staff tracking

- **`StaffPoseDriver.cs`** — Staff pose; optical hands independent of controller anchor; single active hand on shaft when controller occluded.

### Instant attack

- **`StaffPokeBeam.cs`** — Forward-back poke → raycast lightning from crystal; kills/damages `SpiderEnemy`.

### Spell drawing

- **`StaffSpellDrawer.cs`** — Trail from crystal; detects **∞** and **spiral**; slow-mo on enemies while draw window open; **combo window** (~10 s) pairs shape + voice in **either order**.
- **`StaffSummonKind.cs`** — `InfinityEclipse`, `SpiralAstral` (enhanced casts used in practice).

### Voice

- **`StaffVoiceSummon.cs`** — Continuous listen; **Begin** → start waves + music; **Unveil** → arm drawing; **eclipse** / **astral|astro** → queue spell side of combo (can auto-open draw window).

### Crystal feedback

- **`StaffCrystalSpell.cs`** — Material/light tint (Eclipse blue, Astral red); **ding** on successful enhanced cast (`Assets/Test/Ding.wav`, volume ~0.5); cancel flicker on fizzle.

### Projectiles / big spells

- **`StaffMarkerProjectile.cs`** — After success: **charge sound** (~2.3 s) + haptics, then spherecast from crystal; on hit calls strike or implosion.
- **`StaffEclipseLightningStrike.cs`** — Sky bolt VFX + spider kill radius; strike audio from `Assets/lightningStrike/Lightning05_*.wav`, volume ~0.3, at bolt start (clips have ~0.3–0.5 s leading silence).
- **`StaffAstralImplosion.cs`** — Violet sphere + red ground ring; pull/hold/return spiders; global outer-space audio; long effect timing (1.5× extended pull/hold).

### Glove gems

- **`StaffGloveGemCooldown.cs`** — Per-hand cooldown (**20 s**), emission pulse when ready; **Sapphire** = Eclipse (right), **ruby** = Astral (left); `useSpellEmissionColor` forces blue/red.

### Enemies

- **`SpiderEnemy.cs`** — Health, lightning death, smoke, floor splash.
- **`SpiderLeg.cs` / `SpiderLegController.cs`** — Procedural 6-leg IK stepping (Blender-exported armature: L1–L3, R1–R3 chains with `*_End` bones).
- **`WalkAlongPath.cs` / `WalkToTarget.cs`** — Path following.
- **`EnemySpawner.cs`** — Waves, prewarm at spawn points.
- **`SpiderSpawnFx.cs`** — Pooled smoke + light flash on spawn.
- **`WaveDirector.cs`** — Global wave state.

### VFX / audio utilities

- **`StaffQuestVfxUtil.cs`** — Quest-safe particles/lines (soft dot texture).
- **`StaffSpatialSfxPool.cs`** — Pooled 3D one-shots.
- **`StaffLightningPostFX.cs`** — Bloom pulse singleton.
- **`MagicalAmbientVolume.cs`**, **`FloatingMagicRune.cs`**, **`SpellDrawSlowMotion.cs`**

---

## 6. Voice commands (current, not README legacy names)

Configured in **`StaffVoiceSummon`** (also keyword fallback on transcription):

| Player says | Effect |
|-------------|--------|
| **begin** | Start wave 1 + background music (once) |
| **unveil** (mishears: available/unavailable/invoke) | Open draw window (~8 s) |
| **eclipse** (or full “eclipse of the seven skies”) | Eclipse half of combo; can open draw if closed |
| **astral**, **astro**, “astral/astro implosion” | Astral half of combo |

**Successful cast requires:** matching **shape + phrase** within **combo window** (~10 s), any order. Wrong pairing fizzles (`cancel_spell.wav`).

**Quest controller tests** (when enabled on `StaffVoiceSummon`): Left X = Unveil, Right Y = Eclipse, Left Y = Astral, Right X = Begin.

Wit intents should align with serialized `*Intents` strings on `StaffVoiceSummon` in the scene.

---

## 7. Art & asset pipeline

- **Spider:** Modeled/rigged in **Blender** (6 legs, no Blender animation); FBX under `Assets/Spider/` (S/M/L prefabs).
- **Crystals / gloves:** `Assets/Test/HandsCustom/` — materials **gemstoneInnerblue**, **Saphire**, **ruby**; inner crystal tint driven at runtime.
- **Runes:** `Assets/Runes/` — Meshy/exported FBX + prefabs `RuneAstral`, `RuneExlipse`.
- **Environment:** `Assets/Environment/`, `Assets/Stones/`, sky `Assets/Environment/Sky/MagicStaffSky`.
- **Audio:** `Assets/Voicelines/`, `Assets/Fantasy DSL03_27.wav` (music), `Assets/Outer Space.wav` (astral), `Assets/SummonsSound/` (charge), `Assets/lightningStrike/`, spider sounds in `Assets/SpiderSounds/`.

No `.blend` files are required in repo for Unity to run; LFS tracks `.blend` if added.

---

## 8. Quest performance conventions (do not regress lightly)

- **Pool** spawn FX and astral aura where possible; **prewarm** audio and first spider spawn (`WaveSpawnPrewarm`, `Warmup()` on spells).
- Avoid creating heavy **ParticleSystem** / materials **per cast** without pooling.
- **`SpiderEnemy.AllActive`** used for implosion gather (not `FindObjectsByType` every frame).
- Particle renderers: use **`StaffQuestVfxUtil.ConfigureParticleRenderer`** + soft dot material (avoid default square particles).
- MSAA / bloom kept modest for Mobile RP.

---

## 9. Recent tuning snapshot (as of Aug–Sep 2026)

Values live in scene on `StaffTrackingOffset` / `WaveDirector`; verify in Inspector if unsure.

| Setting | Approx. value |
|---------|----------------|
| Eclipse glove cooldown | 20 s |
| Astral glove cooldown | 20 s |
| Combo window | 10 s (`StaffSpellDrawer.comboWindowSeconds`) |
| Draw window (Unveil) | 8 s |
| Eclipse strike volume | 0.3 |
| Crystal ding volume | 0.5 |
| Charge volume | 0.85 (overlaps ding on cast) |
| Astral pull/hold | ~3.15 s / ~4.65 s (+ return up to 12 s) |

---

## 10. What AI should avoid unless asked

- Force-push git, change git config, commit without explicit user request.
- Replace OVRCameraRig / Meta XR setup wholesale.
- Reintroduce removed VFX iterations (stripped astral pooled variants, green spider spawn burst, etc.) without user approval.
- Play eclipse **impact** clips on ground hit only — strike sound is tied to **bolt start**.
- Require voice phrase **only while drawing** — combo system allows before or after shape.

---

## 11. Useful paths quick reference

```
Assets/StaffTrackingTest.unity          # Main scene
Assets/Scripts/StaffPoseDriver.cs
Assets/Scripts/StaffSpellDrawer.cs
Assets/Scripts/StaffVoiceSummon.cs
Assets/Scripts/StaffEclipseLightningStrike.cs
Assets/Scripts/StaffAstralImplosion.cs
Assets/Scripts/Enemies/WaveDirector.cs
Assets/Scripts/Enemies/WaveSpawnPrewarm.cs
Assets/Voice/                             # Wit configuration
ProjectSettings/ProjectVersion.txt
Packages/manifest.json
README.md                                 # Clone/LFS basics (some voice names outdated)
```

---

## 12. Suggested first message on new laptop

```text
I'm continuing the Magic Staff Quest 3 VR project. Read @CURSOR_PROJECT_CONTEXT.md and @README.md.
Main scene: Assets/StaffTrackingTest.unity.
Target: Meta Quest 3 Android build. Preserve StaffPoseDriver and Meta XR setup.
[Then describe your task.]
```

---

*Generated for cross-machine handoff. Update this file when major architecture or voice flow changes.*
