# JunkLite Architecture Refactor Handoff

> **Agents: before reading this file, check for `graphify-out/graph.json`.** If it exists, read `GRAPHIFY_WORKFLOW.md` and use `graphify explain` / `graphify path` / `graphify query --seed` to locate code before you grep or open files. If it does not exist, say so to the user and continue with grep/Read.
>
> **For Ajas and anyone working on architecture: please install graphify** (free for code, optional, nothing breaks without it). It lets your agent find the right files without reading the whole repo.
> 1. `pip install graphifyy` (two y's: the official package)
> 2. `graphify install --platform claude` (other tools: `graphify --help` lists platforms; any agent that can run shell commands can call the `graphify` CLI directly)
> 3. In the repo root: `graphify update .` (code only, no tokens)
>
> After architecture changes, run `graphify update .` again so the next developer and agent get accurate answers. Details are in `GRAPHIFY_WORKFLOW.md`. The graph covers C# and `.md` files only and does not replace this document.

### Videos re-encoded to VP8 for Linux / Steam Deck (2026-12-10)
- Videos didn't play on the Steam Deck. Unity's Linux player can't decode H.264 or .mov, and Proton often fails on them too.
- All three clips now re-encode to VP8 on import (default target settings, no per-platform override): `Movies/CMA loading with audio.mp4` and `Movies/Slyas Kruz Intro.mp4` (Simulation cinematic), and `COMPLETED! vfx.mov` (loading screen). VP8 plays on Windows, Mac and Linux. Imported sizes: 2.7 MB, 13 MB and 0.06 MB.
- New clips must use VP8 too (Video Clip importer: Transcode on, Codec VP8), or they won't play on Linux.
- First Linux build: Mono, x86_64, `PLAYTEST 5 Linux`. Compiling the Vulkan shaders the first time took about 60 minutes; later builds use the cache. Not yet tested on a Deck.

### Pixelate World renderer feature: retro world, crisp characters (2026-12-08)
- **Code:** `Scripts/Rendering/PixelateWorldFeature.cs` (URP Render Graph feature), `PixelateWorldVolume.cs` (Volume override **JunkLite > Pixelate World**, off by default) and `Shaders/PixelateWorld.shader`.
- **What it does:**
  - The world, fog and VFX are box-downsampled to `targetHeight` rows.
  - They're posterized in HDR (luminance only, Bayer dither, highlights above the threshold untouched) and given a depth-edge pixel outline.
  - Block size is a whole number of source pixels (`round(height / targetHeight)`).
  - The result is point-upscaled at BeforeRenderingPostProcessing ±1.
  - URP Bloom and grading run after it at full res, so light stays smooth over the chunky world.
- **Pass order:**
  - The CQF volumetric fog also runs at BeforeRenderingPostProcessing. With `pixelateVolumetricFog` on (event +1), fog is pixelated with the world. Off (-1) keeps it smooth.
  - The Analog/Digital glitch features run at AfterTransparents, so they are pixelated too.
- **Wired:** first feature in `High_PipelineAsset_ForwardRenderer` (the only renderer used by URP_Medium/High/Ultra), shader assigned and saved. List position no longer matters: it does not depend on `Depth Override`.
- **Character mask:**
  - Renderers on the feature's `characterLayers` (default `Enemies` + `Player`, all render queues) are re-drawn into a full-res R8 mask with `PixelateWorld.shader` pass 3 (`CharacterMask`) as `DrawingSettings.overrideShader`.
  - The override keeps each renderer's own material properties: alpha = `_MainTex` × `_BaseMap` × vertex alpha, clipped at 0.5. Pixels behind world geometry in `_CameraDepthTexture` are discarded, so characters behind pillars stay pixelated.
  - Works for opaque (Cassidy, Spine Sprite URP, queue 2450) and transparent (`URP_Unlit_DamageFlash`) characters, and for shaders with no depth pass (built-in `Spine/Skeleton` Hyena variants).
  - Not used: an earlier depth-copy-before-`Depth Override` mask, which missed every opaque character.
- **Keep-crisp opt-in (`PixelateKeepCrisp`, rendering layers):**
  - Anything not on a character layer opts in through the rendering layers `PixelCrisp` (alpha coverage), `PixelCrispAdditive` (brightness coverage, for additive glows) and `PixelCrispSolid` (full coverage, opaque meshes), in Tags & Layers > Rendering Layers. Rendering layers only affect drawing, so physics/gameplay layers stay as they are.
  - `Scripts/Rendering/PixelateKeepCrisp.cs` sets the bit on its renderers (children too) in Awake. `Auto` picks per material: additive (`_DstBlend` = One, or "Additive" in the shader name) → Additive, render queue < 2450 → Solid, else Alpha. Renderers parented later need `Apply()`.
  - The crisp mask passes (shader passes 4–6) write soft coverage with `BlendOp Max`, so glows fade from crisp to pixelated.
  - Renderers whose rendering layer mask is exactly "Everything" (an old particle default) would match every filter, so those passes reject that value. The component turns "Everything" into "Everything minus the other crisp bits".
  - On the component (2026-12-09): `Drone`, `InteractableCyberBox`, `HealPickup`, `sword prefab (2)`, the three `Prefabs/Mods` pickups and `Scripts/Mods/Active Mods/Energy Wave`, plus every enemy prefab (Brute Boss, Grunt, Hyena ×4, Dummy, Flying/Patrol Dummy, Robot). The Spine bodies of Brute, Grunt and the Hyenas are on `Default`, not `Enemies`, so the character layers alone missed them.
  - Also on the component: every combat/mod VFX prefab referenced by the player, mods, ScriptableObjects or SANDBOX (`Prefabs/Effects/*`, `Prefabs/Mods/Mod visuals/*`, `Scripts/Mods/Active Mods/*` VFX, and the `VFX ALL` pack prefabs they spawn: sparks, slashes, impacts, smoke, auras, portal, teleport). Sparks variants inherit it from their base.
  - Mask texture gotcha: under `overrideShader`, a texture the material doesn't declare binds Unity's grey default (0.5), not the mask shader's "white". Spine/DamageFlash have only `_MainTex`, URP particles only `_BaseMap`, so coverage was halved and enemies came out half pixelated. `MissingAsWhite` in the shader treats that exact grey as white.
  - Not covered: the CQF volumetric fog is a fullscreen pass, not a renderer. Turn the feature's `pixelateVolumetricFog` off to keep it smooth. Do **not** tag full-screen fog cards: the mask is per pixel, so a screen-wide card switches pixelation off everywhere. Put them on the `PixelSmooth` layer instead (below).
  - Particles on character layers (e.g. Cassidy's "Smoke puff") are masked only where their alpha is above 0.5.
- **`PixelateWorldFeature` gotcha:** `ShaderTagId` can't be built in a ScriptableObject static or field initializer (Unity throws "TagToID is not allowed", the type initializer fails and the feature deserializes inactive). The tag list is filled in `Create()`.
- The feature skips overlay cameras and cameras with post-processing off.
- **`PixelSmooth` layer (22, the feature's `smoothOverlayLayers`, 2026-12-09):** transparent renderers on it are drawn full res and depth-tested right after the pixelated composite (`LayerDrawPass`, same event as the pixelate pass, enqueued after it), so they stay smooth over the pixel world. The renderer's Opaque/Transparent Layer Masks only cover layers 0–16, so the main passes already skip it. When pixelation is off (other levels, cameras without post), the same pass draws PixelVFX + PixelSmooth at AfterRenderingTransparents, so they never vanish; that fallback runs on every Game/Scene camera, not just post-enabled base cameras. On it now: `FogMainFG` and `FogMainBG` in `Scenes/Level 1/Cameras .prefab`. Being drawn after all other transparents, they sort over VFX in front of them.
- **Optional `PixelVFX` layers** (the feature's `pixelVfxLayers`):
  - Combat VFX on those layers are drawn low-res on top of characters.
  - Remove the layers from the renderer's Transparent Layer Mask.
  - When pixelation is off, the feature draws them normally, so they never vanish.
  - Soft particles and screen-UV depth fades sample wrong in that low-res target. Keep those effects off PixelVFX.
- **Medium quality:** at 0.85 render scale, the upscaler (filter 3) softens the pixel grid. If pixelation is on, consider point upscaling or render scale 1. That is a pipeline-asset change, so ask first.
- **Status (2026-12-08, crisp opt-in 2026-12-09):** verified in SANDBOX Play mode (drone, interactables, crystals, CyberBoxes and enemies in the mask view): the shader compiles (4 passes, no errors), the mask covers Cassidy and the dummies with no halo, the world/fog are pixelated, and bloom stays smooth. Profile `Assets/Game/Settings/PixelateWorld_Default.asset` on a scene-local `Pixelate World Volume` in SANDBOX. Not yet done: GPU cost measured, the PixelVFX layer, other levels. PixelSmooth verified in SANDBOX with pixelation on (fog smooth over pixel world) and off (fog still drawn).

### Brute: new Spine clips (Charge, ChargeAttack, Hurt, Walk) + death sparks (2026-11-23)
- `BruteAnimationPresenter`: ChargeState plays `Charge` once and holds its last frame; DashState blends into `ChargeAttack` (`chargeAttackMix`, 0.15 s), which holds its last frame. ParriedState and StunnedState (incl. the parried-dash slide; not the knockdown) play `Hurt` and hold. DeadState plays `Hurt` and holds until `EnemyCharacter.deathLinger` tears the body down. Idle/Chase poll `EnemyMovement.IsMoving` each frame: `Walk` while moving, `1_Idle` otherwise. `chargeHold` (Land_SmashGround) is gone; the Grab+Attack dash chain too.
- `BruteEnemy.deathSparks` (ParticleSystem[]) plays from `HandleDeath`. The prefab's `Death Sparks` child (copied from the slide's Scrape Sparks: `Point.mat`, URP Particles/Unlit with HDR base colour ~6.3, so it blooms) loops at chest height with bursts until the body deactivates.

### Brute: grab fixes, red unparryable tell, exact parry slide, no touch grab (2026-11-19)
- **Grab damage without the grab:** `BruteGrabState.BeginReach` activated the hitbox before `SetPhase(Reach)`; `Hitbox.Activate` queries at once, so a player already inside took `grabDamage` and `HandleCaught` dropped the catch (phase was still Warning). Now phase, then lunge, then hitbox. A first-frame catch keeps the reach clip instead of `PlayGrabHold`.
- **Unparryable tell:** `AttackTellView.Play(seconds, unparryable)` tints every sprite in the sign (`unparryableTint`) and shakes it (`shakeAmplitude`, `shakeHz`); `EnemyCharacter.ShowAttackWarningImmediate(seconds, unparryable)` passes it. The grab warning uses it.
- **Parried dash slide:** `ApplyPushOverTime` adds force on top of leftover dash velocity, so a full-speed parry kept him sliding forward first. The heavy parry now uses `EnemyMovement.SlideOverTime` (clears lane speed, eases over an exact distance): `BruteEnemy.parriedDashSlideDistance` (6 m) replaces `parriedDashPushForce`. Slide particles get `parrySlideBurst` (20) and `parrySlideEmissionMultiplier` (2.5x, restored after).
- **Touch grab off, longer wind-up:** the touch grab had no warning by design; the Brute Boss prefab now has `grabOnTouch` off (code default too), so every grab is warned. `warningTime` 0.4 → 0.8 s (prefab and default). The touch-grab code path stays for re-enabling.

### Controller pass: inventory pick-and-place, mod slots 3/4, drag icon leak (2026-11-17)

- **Inventory on a pad (`InventoryScreen`, package edit, keep when re-importing):** on the mods tab `UIToolkitGamepadInput` no longer sends A as a submit. A calls `GamepadPrimary` (stored mod: pick up and jump to its best slot; slot: place the picked-up mod, or pick up the slot's own mod to move it; A on the picked-up mod drops it), X calls `GamepadSecondary` (stored mod: quick equip; slot: unequip). B still goes through `HandleBack`, which now returns focus to the dropped mod. Keyboard Enter is unchanged (quick equip).
- **Focus:** `InventoryScreen.FocusCurrent` moves focus onto the highlighted mod/slot before every pad press. Mouse hover moved the highlight without focus, and a click on empty space cleared focus, after which pad events went to the document root and never reached the screen.
- **Prompts:** `InventoryScreen.GamepadPrompts` (set from `GameInputManager.IsUsingGamepad`) swaps the base callout and the empty-detail hint to pad wording. No new elements.
- **Bindings (`InputSystem_Actions.inputactions` and the wrapper `.cs`, edited together):** D-pad left/right moved from the unused `Previous`/`Next` to `ModActivate3`/`ModActivate4` (they had no pad binding). The gamepad A binding on `UI/Click` is removed: the UI module routed it into the mouse pointer, so A also clicked whatever the cursor was over. uGUI still gets A through `UI/Submit`.
- **Drag icon leak:** legacy `ModSlotUI` let a right-button drag start on top of a left one and overwrite the shared static `dragIcon`, orphaning the first copy. Only the left button drags or clicks now, one drag at a time. `InventoryScreen` drags are cancelled by any other mouse button, a lost left release (`pressedButtons`), `PointerCancelEvent`, and disable.
- **Not run:** Play Mode with a pad, and the package's EditMode tests (the Editor was not reachable from the agent).

### Pause QUIT TO TITLE left the UI action map on (2026-11-17)
- Symptom: after Pause → QUIT TO TITLE and starting a level again, dialogue could be clicked (E/LB are also bound in the UI map) but she couldn't move once it ended. Found with a temporary Player.log trace: `move=False ui=True` from the pause onward.
- Cause: `PauseMenu` (Junklite package) calls `SetClosed()` before raising QUIT TO TITLE, so `PauseScreenBridge.Close` saw `!menu.IsOpen` and returned before `SwitchToPlayerActionMap`. `GameInputManager` is persistent, so the UI map carried into every later scene.
- Fix: `PauseScreenBridge` tracks `ownsUIMap` and always hands the Player map back on close. Safety net: `GameManager.InitializeForNewScene` calls `SwitchToPlayerActionMap()` on every level load. Verified in Play Mode (pause → quit to title mid-dialogue → Service Floor → dialogue → moves).
- Leftover, not changed: Service Floor's Game Root instance has a Timeline `SignalReceiver` calling `SetGameplayInputEnabled` on the scene's own `GameInputManager`, which is the removed duplicate whenever the Menu's root exists.

### Camera emphasis: FOV kick and final-kill slow motion (2026-11-16)

- **FOV kick:** `HitFeel.fovKick` (degrees, 0 = none; no `WeaponManager` default). `WeaponManager.PlayHitFeedback` calls `CameraManager.DoFovKick(fovKick * FeedbackManager.ShakeIntensity)`, so the shake comfort scalar covers it. The kick narrows the live camera's FOV and eases back in real time (`fovKickInDuration` 0.04 s, `fovKickOutDuration` 0.2 s on `CameraManager`), so it shows through the hit-stop.
- **One zoom owner:** a kick does not start while `zoomCoroutine` runs or a parry effect is active (`parryEffectsRunning`). `RequestZoomOut`, `RequestZoomBackIn`, `DoParryCameraEffect` and a live-camera change all call `EndFovKick()` first, which puts the lens back on its base so the next zoom captures a clean default. A second kick restarts from the same base; kicks never stack. Orthographic cameras are skipped.
- **Authored on `Fist (Cass)` and `Sword (Cass)`:** side hit 3 = 1.5°, air hit 3 (spike) = 2°, up launch = 1°. Everything else is 0.
- **Final-kill slow motion:** `EncounterController.HandleEnemyDied` calls `FeedbackManager.DoSlowMotion(finalKillSlowMoScale, finalKillSlowMoDuration)` when the last living enemy of the last wave dies (defaults 0.3x for 0.4 s real; duration 0 turns it off per encounter). It runs alongside the killing blow's hit-stop, which wins while it lasts, so the visible slow motion is the duration minus that hit-stop. Existing scene encounters pick up the defaults; no scene was edited.
- **Not verified:** compiled with `dotnet build` only (0 errors). Nothing was run in Play Mode; the weapon assets were edited as YAML with the Editor closed.

### Hit feel tiers, directional shake, gamepad rumble (2026-11-15)

- **Per-step weight:** `MeleeComboStep.feel` (`HitFeel`: `hitstop`, `shakeForce`, `rumbleLow`, `rumbleHigh`, `rumbleDuration`). Any field left at 0 uses the `WeaponManager` default (`enemyHitHitstopDuration`, `enemyHitShakeForce`, `enemyHitRumble*`; the up attack keeps `upLaunchHitstop`). `WeaponAttackExecutor` passes the landed step to `WeaponManager.PlayHitFeedback(step)`, and the lunge freeze (`motion.ApplyHitstop`) uses the same step value.
- **Authored on `Fist (Cass)` and `Sword (Cass)`:** side and air hits 1–2 are light (hit-stop 0.06, shake 0.5, rumble 0.15/0.35 for 0.08 s); side hit 3 is heavy (0.16, 1.2, 0.6/0.5 for 0.18 s); air hit 3 (spike) 0.14, 1.2; up launch keeps its 0.05 hit-stop with shake 1 and rumble 0.5/0.4 for 0.14 s; down attack is all defaults. `Fist` and `Sword` (non-Cass) are untouched and use the defaults.
- **Directional shake:** `FeedbackManager.DoCameraShake(source, direction, force)` kicks along the swing (lane axis times facing, or up/down) at the source's `DefaultVelocity` strength. The old scalar overloads are unchanged; only player melee hits use the new one.
- **Rumble:** `FeedbackManager.DoRumble(low, high, seconds)` is the only place that writes gamepad motors. Real-time timer; the stronger request and later end win; it stops on timeout, pause, focus loss, disable and pad removal, and does nothing unless `GameInputManager.IsUsingGamepad`. Callers: melee hits, `PlayerCharacter` on applied damage (`hurtRumble*`), `ParryHandler` on a successful parry (`parryRumble*`).
- **Comfort scalars:** `FeedbackManager.ShakeIntensity` and `RumbleIntensity` (0..1, serialized) scale every shake and rumble. No settings UI drives them yet.
- **Not verified:** nothing was run in Play Mode (no Editor was open; the two weapon assets were edited as YAML). The values are first guesses and need tuning with a pad in hand.

### Dash ghost boxes again after Cass moved to Spine URP Sprite (2026-11-23)
- Cass's `Cas_*_Material` now use `Universal Render Pipeline/Spine/Sprite`, which keeps the texture in `_MainTex`. `JunkLite/SkeletonGhostURP` only read `_BaseMap`, which builds strip, so the ghost drew boxes in builds only.
- The ghost shader now declares both `_BaseMap` and `_MainTex` and samples whichever is larger (`_TexelSize.z`). Unity's default textures are tiny, so this works with Lit and Spine materials. Not yet checked in a build.

### Title TRAINING (practice) option (2026-11-18)
- `TitleCommand.Training` sits between Rooftop and Calibrate. The UXML item `menu-training` (04, "TRAINING / PRACTICE") is the button, and `ButtonNames` keeps the same order as the enum.
- `MainMenuController.OnTraining` loads `sandboxScene` (SANDBOX) with the current profile, like Sandbox. The old `V2.5.unity` was deleted in `4b4695842`, so SANDBOX is the training level.
- Brute: no new button. Use the dev console Spawn tab (`BRUTE (BOSS)`, Editor F10, or the pause-menu switch in builds).
- Not play-tested. `TitleScreenTests` runs as 0/0 with the name filters tried, so it is unverified.

### Dash ghost shader, Rooftop out of the build (2026-11-14)
- Dash after-images drew as solid boxes in builds only. Spine's `SkeletonGhost` clones the skeleton material and swaps in its ghost shader, which samples `_MainTex`; Cass's materials are URP Complex Lit (`_BaseMap`), so `_MainTex` only existed as a stale editor property and was stripped in builds. `Player_Cass` / `Player_2.2` ghosts now use first-party `Assets/Game/Shaders/SkeletonGhostURP.shader` (same look, samples `_BaseMap`). Spine Examples is untouched.
- Rooftop v3 (about 2.4 GB) is out of the build list. `MainMenuController.Start` hides ROOFTOP when `rooftopScene` can't be loaded (`TitleScreenController.SetCommandVisible` skips it in navigation and renumbers), so re-adding the scene brings the option back.
- Gameplay HUD is back on: `New Player UI 2` has `hideGameplayHud` off again (the toggle stays for future clean-screen builds).
- The Mac build is now about 557 MB (was 4.1 GB): Rooftop out, plus LZ4HC. The `unity` CLI build ignores the Editor's compression setting; build through `BuildPipeline.BuildPlayer` with `BuildOptions.CompressWithLz4HC` (or the Build window) to keep compression.

### Demo build pass: clean HUD, Brute intro dash, parry shove fix, Rooftop on the title (2026-11-13)

- **Clean HUD:** `PlayerUI.hideGameplayHud` + `gameplayHudElements` (applied in `OnEnable`). On in `New Player UI 2.prefab` with Health, Mod Combat UI and Objective Tracker HUD: they stay bound but inactive. The I-menu, dialogue, prompts and pause still show. `StatBarUI.AnimateTo` and `HealthIcon_Damaged.TriggerHitPulse` skip coroutines while inactive. **Untick Hide Gameplay Hud on the prefab to bring the HUD back.**
- **Brute intro (Service Floor `Story & Objectives/BruteIntro`):** trigger moved z 246 → 254 (Brute stands at 268). Steps: lock, `BruteIntroCam` (blend out 0, released under the black), music, wait, dialogue, new **Story/Brute Intro Dash** (`BruteBrain.PlayIntroDash`: faces her, taunt/point clip 1.2 s, then `DashTo` along the lane at his dash speed with `9_Throw` fitted to the dash, stops 3.5 m short, no damage), new **UI/Screen Fade** cut to black (`FaderCanvas/Image`, canvas now override sorting 90), wait 0.5, unlock, wait 0.3, fade in 0.6, then `BruteBrain.Engage()` (normal move roll) instead of `OpenWithCharge`. `introScripted` blocks `TickBrain`/`EvaluateNextAction` from `PlayIntroDash` until `Engage`/`OpenWithCharge` (cleared in `OnDisable`). Verified in Play Mode (dialogue advanced by script).
- **Parried dash shove:** `ParryHandler` pushes along enemy − player, and a fast dash can carry the Brute's centre past hers, so he slid behind her. `BruteEnemy.OnParryStunned` now stores the reverse of his dash facing while still in `DashState`, and `ApplyParryPush` uses it for a heavy parry. Not play-tested.
- **Title screen:** `ROOFTOP` item (03, `menu-rooftop`, `TitleCommand.Rooftop`, inserted before Calibrate, so the enum order still matches the buttons) → `MainMenuController.OnRooftop` (`Rooftop Scene v2`, current profile). Package edit: keep when re-importing `Assets/Junklite`.

### Cass materials on the Spine URP Sprite shader (2026-11-23)

- **Setup:** `Cas_R/L/F/B_Material` now use `Universal Render Pipeline/Spine/Sprite` (Lit Universal), set through Spine's own `SpineSpriteShaderGUI` methods:
  - PMA Vertex + straight texture.
  - Z write on, cutoff 0.5, alpha-test queue.
  - Fixed view-space normals.
- **Verified:** she renders lit in Service Floor, and the dash ghost (`SkeletonGhostURP`) still finds her texture through `_MainTex`. Enemies are unchanged; their damage flash needs `URP_Unlit_DamageFlash`.
- **Watch:** the Spine shader has no MotionVectors pass, so her motion-blur exclusion may be lost (see `SpineAnimationController.md`). Some old keywords from ComplexLit are still set on the materials (`_ADD_PRECOMPUTED_VELOCITY`, `_RECEIVE_SHADOWS_OFF`, `_SPECULARHIGHLIGHTS_OFF`). `_RECEIVE_SHADOWS_OFF` means she doesn't receive shadows.

### Player knockdown clip (2026-11-13)

- `SpineAnimationController.knockdown` (default `Death_New`) is the clip `PlayKnockdown` plays when she is knocked down (grab throw, big hit). A rig without it falls back to `death`. `TryGetKnockdownDuration` sets how long she lies down. `Death_New` is only in `Cas_R` so far: facing left (and on the front/back rigs) she still plays `Death` until those rigs are exported with it.

### Don't Blink mod: lands behind the enemy, gated (2026-11-13)

- **Bugs:**
  - The ground ray missed floors on the Default layer, so she appeared at the enemy's chest height and fell (Jump/Land).
  - `SetVisible` only hides sprite renderers, so the Spine body never vanished.
  - The strike clip `Attack_3_Dash` doesn't exist on the new Cass, so she stayed in idle.
  - Nothing stopped a blink through walls, doors or a `CameraSwitchTrigger`.
- **Now (all inside `DontBlinkMod`):**
  - `TryGetBlinkTarget` picks the spot behind the enemy's back, judged from `EnemyMovement` facing (else the far side). The spot stays on her lane line (the enemy's depth in free roam), on the floor found with the mod's ground mask plus the controller's.
  - `IsBlinkPathClear` is the hard gate. It rejects a `blockerLayerMask` hit (Default | Ground | Wall) on the line at `gateCheckHeight`, any `CameraSwitchTrigger` collider on that line, and a landing spot inside geometry. Enemy search only accepts gate-valid targets, and the gate runs again after the vanish.
  - Her renderers are hidden during the vanish. She is placed through the Rigidbody, faces the enemy, and plays `strikeAnimationName` = `Attack_Punch_Mantis_2`.
- **Verified:** grunt facing her → she lands at his far side facing back; grunt facing away → she lands at his back; feet on the floor; strike clip plays; refused across the corner and through the closed entry door; allowed on the same side of the corner.

### Time scale has one owner (2026-11-10)

- **Bug:** hit-stop (`FeedbackManager`) and parry slow-mo (`CameraManager.CoParryEffect`) each saved `Time.timeScale` and restored it later. A slow-mo starting inside a hit-stop saved 0 and restored 0, which froze the game (pause/unpause fixed it, because `GameManager` sets 1). The slow-mo also saved an already-shrunk `fixedDeltaTime`.
- **Now:** `FeedbackManager` owns gameplay time effects. `DoHitstop(duration)` and `DoSlowMotion(scale, realtime)` set real-time timers, and the scale is rebuilt from them every frame: a hit-stop gives 0, else the slowest active slow-mo, else 1 and the base `fixedDeltaTime` once the last effect ends. It never writes while `GameManager` is Paused. `CameraManager` only asks for the slow-mo. Never write `Time.timeScale` for a combat effect anywhere else.
- **Verified:** a parry with 8 incoming hits and three stacked hit-stops returned to scale 1 and `fixedDeltaTime` 0.02 within 0.9 s.

### Depth movement only in Z zones; checkpoint respawn on the lane (2026-11-10)

- **Bug:**
  - `LaneEntryTrigger.HandlePlayerSpawned` turned free roam on at every spawn, assuming she always respawns in the free-move room. After a checkpoint past the service door she could walk in Z on the lane.
  - A checkpoint spawn was also never snapped to the lane path.
- **Now:**
  - `Character2D5Controller.ResetToSpawnOrientation` starts every spawn lane-locked.
  - Only `ZMovementZone` turns free roam on. `LaneEntryTrigger` no longer does.
  - `PlayerLifecycle.SpawnPlayer` snaps a checkpoint spawn onto the closest `LanePath`, within 4 m (`SnapToNearestLane`). It keeps the checkpoint yaw when that runs along the lane axis.
  - `PlayerLifecycle.SpawnedAtCheckpoint` makes a `ZMovementZone` the player spawned inside wait until she walks out and back in (`waitForExit`). The ServiceDoor and Hall3 checkpoints sit inside the Room0 and Room3 zone boxes.
- **Verified:** all 7 Service Floor checkpoints respawn on the lane (0.00 m off), with free roam off and no depth movement on up input. The primary spawn still free-roams in Room0.

### Loading screen: honest bar, settle behind the screen, shader warm-up (2026-11-10)

- **What it was doing:** `GameManager.LoadLevelWithScreen` really loads async (activation held at 0.9), but the bar showed only Unity's stream stage, so it hit 100% early (instantly in the Editor) and then sat there while the loading video played out. Activation (all `Awake`/`Start`, ~0.76 s on Service Floor in the Editor) ran under the screen, but the reveal came 2 frames later, so first-render work (GPU uploads, shader programs, Spine meshes, late Start work, asset unload) could hitch in the first visible frames (102 ms first frame measured). Scene intros started in `Start`, behind the screen.
- **Now:** the bar is `0.85 × min(scene stream, video progress)` (`LoadingScreenUI.PresentationProgress` → `GameUIManager.LoadingPresentationProgress`), then fills 85→100% during activation + **settle**: `GameManager.SettleBehindLoadingScreen` keeps the screen up, gameplay time frozen (`timeScale` 0, restored by `RestoreSettleTimeScale`, also on an interrupting level change) and gameplay input locked, until `settledFramesRequired` (8) consecutive frames under `settledFrameMilliseconds` (40 ms), at least `minSettleSeconds` (0.35) and at most `maxSettleSeconds` (3). Measured after: the 213 ms post-activation frame is hidden, first visible frame 17 ms, two frames > 25 ms in the next 17 s.
- **`GameManager.IsRevealPending` / `LevelRevealed`:** true from a loading-screen level change until the screen hides. `ServiceFloorIntro` waits for it before the glitch-in and dialogue. New scene intros should do the same. The `PreloadLevel`/`ActivatePreloadedLevel` path (story video, no loading screen) never sets it.
- **Shader warm-up (optional, not set up yet):** `GameManager.shaderWarmup` (ShaderVariantCollection[]) is warmed progressively (`shaderVariantsPerFrame`) during the first loading screen; activation waits for it. To fill it: play through the levels in a build-like setup, then Project Settings > Graphics > Shader Loading > Save to asset, and assign the asset on the Game Root's `GameManager`. This matters most in builds; the Editor caches compiled shaders.
- **Not a loading bug:** the heavy tearing right after Service Floor appears is `ServiceFloorIntro`'s authored 3.6 s glitch + 1.6 s calm.

### UI Toolkit title screen and inventory from the Junklite UI package (2026-11-10)

- **Package:** `Assets/Junklite/` (from `JunkliteUI.unitypackage`; notes in `Assets/PIPELINE.md`). UI Toolkit (UXML/USS) screens: TitleScreen, Inventory (+ Missions tab), Pause. Own asmdefs (`Junklite.Shared/TitleScreen/Inventory/Pause`, auto-referenced by Assembly-CSharp), own fonts. These screens are an approved exception to the TMP/uGUI rule in `AGENTS.md`. The first import skipped `Inventory/Scripts` and `Inventory/Mods`; they were restored from the package with their original GUIDs. Built for 6000.6: `FindObjectsByType<T>()` calls were given `FindObjectsSortMode.None` for 6000.3.
- **Package edits (small, keep when re-importing):** `ModInventory` has runtime slot locks (`IsLocked`/`SetLocked`, `EquipResult.SlotLocked`; locked slots refuse equip/unequip/move and are skipped by first-free-slot). `InventoryScreen` shows them (`socket--locked`, "LOCKED / UPGRADE TO UNLOCK", shake + callout) and `Inventory.uss` styles them.
- **Main menu:** `Menu.unity` → `Title Screen` (TitleScreen prefab instance; its `SceneLink` is disabled). `MainMenuController` moved onto it (scene names and `gameRootPrefab` copied) and listens to `TitleScreenController.CommandExecuted`: BEGIN PROCEDURE = new run (`ResetProfile` + play scene), RESUME SUBJECT = Service Floor (`serviceFloorScene`, skips the tutorial) with the current profile, TERMINATE SESSION = quit after the power-off, CALIBRATE = nothing yet. The legacy uGUI `Canvas` (old menu + level select) is disabled, not deleted; its button fields are optional and the level methods are public for dev wiring.
- **Inventory:** `Prefabs/UI/Inventory Screen.prefab` = variant of the package `Inventory` prefab + `ModInventory` + **`InventoryScreenBridge`** (`Scripts/UI`), using `Inventory Screen Panel Settings` (sort order 95: above every gameplay overlay — HUD 10, loading 20, tutorial prompts 60, dialogue bubbles and the Service Floor glitch overlay 70 — and under the pause menu and level results at 100; UI Toolkit panels and overlay canvases sort together. Keep new gameplay overlays below 95). It is nested inactive in `New Player UI 2` and assigned to `PlayerUI.inventoryScreen`. The game still owns the data: on open the bridge mirrors `InventoryComponent` (storage) and `ModManager` (Z X C V = active 0–3, Passive 1/2 = passive 0–1, locks from unlocked counts) into `ModInventory`; every player edit is pushed back through `ModManager.UnequipMod/EquipModAt` and `InventoryComponent`, so install/remove hooks run as before, and game-side changes while open re-sync the screen. Display `ModDefinition`s are runtime-only (one per `ModInstance`, `HideFlags.DontSave`). Optional per-mod 512 px icons from the package via `iconOverrides`. Esc/back goes through `PlayerUI.CloseInventoryOrBack` (also used by `GameUIManager.TryClosePlayerInventory`) so the screen can drop a picked-up mod first.
- **Upgrades tab (added 2026-11-10):** the new screen has an UPGRADES tab (between INVENTORY and MISSIONS). `PlayerUI.OpenUpgrades` (level-up toast, LevelEvent `Open Upgrades`, dev tools) now opens the new screen on it; the old `InventoryUI` upgrades page is used only when `inventoryScreen` is unassigned. See the entry below. With `inventoryScreen` unassigned, `PlayerUI` falls back to the old panel. Mod durability is not shown on the new screen. The package Pause menu is not used in game.
- **Verified in Play Mode (SANDBOX):** open/close, equip, swap, locked-slot refusal, unequip and game-side equip sync; title renders in Menu. Not run: real mouse/keyboard/gamepad pass, a Windows build.

### Combat feel pass: tell, parry, shove, heavy punches (2026-11-09)

- **One attack warning for every enemy:** `Prefabs/Effects/Attack Tell.prefab` (a variant of the third-party Warning Sign, plus `AttackTellView`) replaced the old sign on Grunt, the four Hyenas and the Brute (`ReplacePrefabAssetOfPrefabInstance`; position and the `attackWarningVfx` reference kept). No prefab uses the old sign directly now. `attackNotifyLead` defaults to 0.45. `ShowAttackWarningImmediate(secondsToHit)` lets a charge (`ChargeTime`) and the Brute grab (`WarningTime`) close the ring on their own hit. Measured: ring at the hit moment is 1.00 (Hyena, Brute melee), 1.06 (Grunt), and 1.00 at the end of the Brute charge.

- **Player parry clips play alone:**
  - **Before:** Parry_1 blended in on the base track, and Parry_2 played on the overlay track and was never cleared. Its last frame stayed on top of idle and run, which broke the torso.
  - **Now:** both play on the base track with the overlay cleared, `SetBonesToSetupPose`, mix 0, and no wind-up (`IsParryClip`). The next clip cuts in with mix 0 (`SnapAfterParryClip`).
  - **Wind-up scope:** `SetAttackWindup` takes the clip it belongs to, so other one-off clips (push, parry) never pick up the last punch's pause.

- **Two systems.** The shove (`EnemyContactDamage`) and the attack (`MeleeAttackState`) stay separate. The shove has no warning: `EnemyAnimationPresenter.PlayShove` plays the attack clip as a one-shot on track 3 (Spine), then `LandShove` sends an unparryable `DamageRequest` (`shoveDamage` 3) and `ApplyBodyPush`. This replaces "push only, no damage" below.
- **Attack tell:**
  - **Timing:** `EnemyCharacter.attackNotifyLead` (Grunt 0.45 s) shows the warning that long before the hitbox opens (wind-up + `attackDuration * hitStartNormalized`).
  - **Sign:** `AttackTellView` on the warning object animates the authored sign. It pops in, and its outer ring closes onto the hit moment.
  - **Body:** `PlayAttackTell` can pulse `tellTintSlots` red until the hit. It is off on the Grunt (empty list), because the user did not want the head flashing.
  - **Burst:** `attackTellBurstPrefab` adds a red spark burst.
  - **Stop:** `HideAttackWarning` stops the tint.
- **Charge hold bug (fixed):** Spine pools `TrackEntry` objects, so the held charge entry was reused for the next clip (Hurt) and the hold froze Hurt at 0.13 s. `chargeEntry` is now cleared on the entry's `End` event. Never keep a `TrackEntry` reference past its `End` without this.
- **Charge hold:** `EnemySpineAnimationController.windupChargePose` (Grunt 0.14) runs the attack clip to its pulled-back pose during the wind-up and holds it. `PlayMeleeAttack` then releases the same track entry. The Grunt's wind-up is now 0.45 s, and its hit window is 0.12–0.42 to match the swing.
- **Parry:**
  - **Feedback:** `ParryHandler.impactDelay` (0.05 s) and `parryImpactBurstPrefab` (Parry Impact Sparks).
  - **Camera:** `parryShakeForce`, plus overrides passed to `CameraManager.DoParryCameraEffect(zoom, scale, hold, startDelay)`.
  - **Slow-mo:** 0.4x for 0.35 s real. It slows time; it never stops it.
  - **Zoom:** slight, FOV about 29 → 26 (`zoomTarget` 26). It runs in real time (`parryZoomInRealtimeMax` 0.15 s); in scaled time it never showed under slow-mo.
- **Hurt never holds its last frame:** `EnemySpineAnimationController.HandleHurtComplete` hands Hurt over to the stun or parry loop, to `launchAirLoop` (Grunt: Float) while launched and airborne, or to idle. The launch impact (`PlayLaunched`, `PlayLaunchBounce`) uses the same handler. Before this, a launched Grunt froze on Hurt's last frame for the whole flight. Safety net: `UpdateFinishedReactionClip` checks every frame for a finished, unreplaced Hurt, launch-impact or OnParried clip, and for a frozen attack charge pose outside `MeleeAttackState`, and hands it over the same way.
  - **Push:** `pushForce` 16, `pushDuration` 0.4.
- **Heavy punches:**
  - **Pause:** `MeleeComboStep.windupAt` gives clips with no Hold event a timed pause (`SpineAnimationController.SetAttackWindup`, `timedHoldAt`). After it, the clip runs at `attackReleaseSpeed` (now 1.6).
  - **Lunge:** `GetWindupReleaseTime` feeds `WeaponAttackExecutionRequest.WindupRelease`, so the lunge waits for the release.
  - **Fist:** holds 0.09/0.09/0.14 s.
  - **Mantis:** holds 0.11/0.11/0.16 s.
  - **Hitbox:** hit radii are 0.6/0.9/0.75.
  - **Hit-stop:** `enemyHitHitstopDuration` 0.16, launch 0.18.
- **Slide:** `MeleeComboStep.lungeDistanceScale` (0 or 1 = usual) scales the focus slide (no target: `noTargetLungeDistance`; focused: closer, never under 0.3 m from the body). Hits 1 and 2 of Fist and Mantis use 1.1. The wind-up started the lunge late and the swing's end cut it off mid-speed (about half the distance). `WeaponAttackExecutionRequest.ClipDuration` (`SpineAnimationController.GetAttackRealDuration`) now squeezes a lunge into the time the swing has left.
- **Focused slide:** `MeleeComboStep.focusedSlide` (m, 0 = off) applies only with a focus target. The lunge goes at least that far (times `LungeScale`) even when already in reach. Its live stop is 0.3 m from the body (`MinLungeStopGap`), so it keeps going as the hit knocks the enemy back. A landed hit on such a step skips `hitRecoil`, which used to end the lunge and throw her back about 0.47 m. Fist hits 1–2: 0.4. Mantis hits 1–2: 0.35. Hit 3 is unchanged.
- **Gold sparks:** `CombatEffectsManager.enemyHitSparksPrefab` (Hit Sparks Gold) spawns with every enemy hit VFX.
- **Jump after the launch:** `WeaponManager.upLaunchHitstop` (0.05 s) replaces the normal hit-stop on the up attack, both the time freeze and the motion one. `PlayerCharacter` keeps a jump pressed during the up attack for `UpAttackJumpBufferTime` (0.7 s, `WeaponManager.IsUpAttacking`), so a press in the wind-up fires as soon as the launch lands. Measured: jump leaves the ground 0.02 s after a press (was 0.16 s); an early press fires 0.10 s after the launch (was dropped).
- **Up attack:** wind-up 0.15 s, dash 22 for 0.2 s (2.2 m). `WeaponManager.upAttackCooldown` (1 s) turns up + attack into a side swing while the cooldown runs.

### Up attack: ground only, wind-up then dash (2026-11-09)

- **Ground only:** `WeaponManager.ResolveAttackDirection` only returns Up when grounded; up in the air is a normal air attack. It lunges like a side swing: `ResolveFocusLunge` warps it to the focused enemy, and with no target it steps its authored dash (`forwardImpulse` 20 for 0.25 s, about 2.5 m).
- **Wind-up:** `MeleeComboStep.windupHold` (0 = off) sets how long the clip pauses at its `Hold` event (`SpineAnimationController.SetAttackHoldOverride`, set per swing in `StartAttack`). When it is set and the clip holds at frame 0, `WeaponAttackMotion.ApplyPush` keeps her planted on the lane axis for that pause (`startDelay`) and the lunge fires on release. Cass up attack: 0.3 s. Finishers that also hold at frame 0 (Punch/Mantis 3) keep their old timing because they leave `windupHold` at 0.
- **Run legs under punches:** tried and removed at the user's request.

### Enemy body contact: push only, no damage (2026-11-09)

- **Replaces the 11-04 and 11-07 contact notes below.** `EnemyContactDamage` deals no damage and no longer stuns or plays Hurt (`PlayerCharacter.ApplyBodyPush`; `Character2D5Controller.ApplyExternalShove` holds the lane speed for `hitstun` seconds). `ApplyBodyShove` with its stun stays for the Brute roar.
- **When:** she holds a direction into the body and moves that way at `pushSpeedFraction` (0.95) of run speed, or has run for `pushRunTime` (1.5 s). She reaches run speed at once, so a full-stick run pushes straight away. Above 1, the fraction leaves only the run time. Attack lunges never count. `shoveCooldown` and the facing rule stay.
- **Pass through:** dash and roll always; stunned or parried bodies always. Either one lasts until the overlap ends (`freePass`). The Brute's touch grab already skips a dash.
- **Prefabs:** Hyena Blue, Green and EASY now have the component with Hyena's values.

### Run reversal slide (2026-11-09)

- **Owner:** `Character2D5Controller.TryTurnSlide`. Reversing after `turnSlideMinRunTime` (0.5 s) of one unbroken hold, or half that at `turnSlideMinSpeed` (12, above the base run speed of 10), keeps the old direction and facing for `turnSlideDuration` (0.195 s), eased to a stop (about 0.95 u at run speed). Dash is blocked during it (`CanDash`). Up to `turnSlideInputGrace` (0.12 s) of no input counts as the same run, so holding both keys for a moment still slides. Facing then flips. Pressing the old direction again cancels it, and each reversal resets the run time, so spam never slides. Taps and spam never slide and never play `RunToIdle`: `turnStopMinRunTime` is 0.5 s, and only an unbroken hold counts toward it.
- **Animation:** `SpineAnimationController` plays `RunToIdle` at 1.2x (`turnSlideClipTimeScale`) on the old facing during the slide (`IsTurnSliding`) and blends into Run at the flip. Front and back runs skip the stop clip and go straight to Idle.

### Jump restored to the pre-11-07 values (2026-11-09)

- **Decision (Rashid):** Ajas's jump tuning (2026-11-07 and 11-08) is dropped. `Player Stats.asset` `jumpForce` 12.5 → 13; `Player_Cass.prefab` `jumpForce` 12.5 → 12 (the stats asset overrides it at runtime), `doubleJumpForce` 13.4 → 11.34, `doubleJumpRiseGravity` 2.1 → 3. These are the values at `264b6060`. The gravity code in `Character2D5Controller.ApplyGravityFixed` was already the same, so the "Jump heights lowered" note below no longer applies.
- **Clips:** `Jump_1_Start` plays on the jump and holds its last frame through the rise. `Jump_2_Air` plays when upward speed reaches `jumpAirApexSpeed` (1.05), not after the start clip. Double jump and landing are unchanged.

### Combat update: Cass animations, air combo, stun reactions, push (2026-11-09)

- **Run stop (`SpineAnimationController`, `Character2D5Controller`):** releasing input plays `RunToIdle` at 1.6x and fades into Idle over 0.3 s, starting 60% through the clip (`runStopFadeStart`). `groundStopSlideDuration` (0.15 s) eases lane speed to zero. A direction flip plays part of the clip, then blends back to Run; `ShouldPlayTurnClip` (min run 0.15 s, cooldown 0.35 s) keeps spam from restarting it.
- **Attack feel:** `attackToAttackBlend` is 0.067 s (read as 2 frames at 30 fps). The `Hold` Spine event freezes the entry for `attackHoldDuration` (0.12 s), `Release` runs at `attackReleaseSpeed` (1.35x), and `AttackHoldTiming` shifts the hit window so the hit stays on the visual.
- **New clips:** Hurt on every applied hit (overlay during attack, dash, wall slide), `Grabbed` loop while `PlayerCharacter.IsHeldByGrabber`, `Interact` via `GameInputManager.OnInteractionPerformed`, parry clip names on `ParryHandler`.
- **Weapons:** `Fist (Cass)` and `Sword (Cass)` both have `upAttack` (Attack_Up, Launch) and a three-step air combo (Attack_Air_Combo_1/2/3, step 3 is Spike). `Sword (Cass)` side combo uses Attack_Punch_Mantis_1/2/3. `Player_Cass` `upAttack` anchor moved from above her head to in front of her (it could not reach a grounded enemy). `ComboState`: air steps now always run in order from the first; the ground-to-air index continuation is gone, because it could open a jump on the spike.
- **Launch arc:** new pure `LaunchArc`. Gravity is a continuous function of vertical speed, applied the same way up and down, so the top is soft and symmetric. Grunt and Hyena time to apex 0.30 s to 0.35 s. New `juggleApexHeadroom`, `juggleLiftBlendSeconds`.
- **Enemy hit reactions:** Grunt and Hyena restart Hurt and stagger back on every applied hit in `ParriedState` and `StunnedState` (`ReactsToHitsWhileStunned`, `PlayHitReaction`). The parry timer is not extended.
- **Enemy behaviour:** Hyena damage about 15% lower. Grunt `vaultCooldown` 2, `vaultMaxStartDistance` 9, and a grunt behind a stunned ally may vault. Grunt leap holds Jump_End instead of Float (`ILeapAirPose`). Staggered bodies now count as lane neighbours; Hyena has lane spacing; Grunt `contactGap` 0.3. Hyena `QueuedVaultOpen` lets her vault when another enemy stands between her and the player.
- **Push:** `PlayerPush` on `Player_Cass`. SpecialAttack (X, gamepad RB; the RT binding clashed with Parry) shoves enemies in front through `ApplyParryPush`, no damage, plays `Attack_Punch_Combo_1`.
- **Wall jump opt-in:** `Character2D5Controller.requireWallJumpSurface` (true) only accepts colliders with a `WallJumpSurface`. Marked in Service Floor: `Wall_Pit_West`, `Wall_Chimney_Rim`, `Broken_Slab_Collider`, `Wall_Pit_Wing2_North/South`. **No other scene is marked, so wall jump is off there.**
- **Mantis box:** `Sword CyberBox` moved to Room 1 (12, 0, 0.56), rotation Y 180.
- **Verified in Play Mode (scripted input, Service Floor):** run stop, turn, Hurt, Interact, Attack_Up launch, three air hits, Mantis clips, push, stun restart and stagger on Grunt. **Not verified:** Hyena changes, Grunt vault animation, line spacing, Grabbed, wall jump with markers, hand feel.
- **Tests:** EditMode 290 of 310 pass. The 20 failures are in Encounter, EnemyArchitecture, PlayerProgression and SingleTargetSword tests. No baseline was run on the previous commit.

### UI reverted to the 2026-11-08 state (2026-11-09)

- **Decision (Rashid):** the HUD and I-menu changes pushed after `76d3bfe7` are dropped. Five files are back to that commit: `New Player UI 2.prefab`, `Objective Tracker HUD.prefab`, `CombatModSlotUI.cs`, `InventoryUI.cs`, `ModCombatUI.cs`.
- **Removed:** `Editor/ActiveModsBarUISetup.cs` (the Build Active Mods Bar tool) and `Tests/Editor/ActiveModsBarTests.cs`.
- **Effect:** the notes below on the authored Active Mods Bar, the bumper tab hints (including the `tabHintTemplate` item in the 2026-11-09 review fixes) and the shrunk objective tracker no longer describe the game. `ModCombatUI` builds its bar in code again, as legacy UI. Do not extend it.
- **Not reverted:** older UI edits that came with the combat focus, brute and checkpoint work (before `76d3bfe7`).

### Review fixes: gap jump cut mid-air, Hyena armor flag, code-built tab hints (2026-11-09)

- **Gap jump cut by a status stun (was: enemy dropped into the pit).** `ApplyStatusEffectSnapshot` only deferred the stun for `LaunchedState`; a shock/stun status tick over the gap entered `StunnedState` directly, `GapJumpState.Exit` restored the dynamic body over the hole and the fall kill removed the enemy. Now `GapJumpState.CanBeInterrupted` is false only while airborne (`finished || phase == Land`: the body is dynamic again at `BeginLand`), and both the status path and `ReceiveDamage` treat an airborne `GapJumpState` like a launch: the status stun waits, knockback is dropped (it would bend the kinematic arc), and a hit stagger is stored (`hasPendingAirHitstun`, latest hit wins). `EnemyCharacter.ApplyDeferredAirReactions()` applies the stored stagger (`ApplyHitstun`, through the status handler when there is one) and enters `StunnedState` for a deferred crowd-control status; it returns true when the enemy is stunned. `OnLaunchFinished` uses it too (same behaviour as before for launches). `EnemyBrain.OnGapJumpFinished(true)` calls it after `DropLastKnownPositionBehind` and skips `EvaluateNextAction` when stunned (StunnedState's end hands back); `OnGapJumpFinished(false)` discards the stored hit. Hits during the 0.1 s Land phase react normally.
- **Hyena armored charge flag leaked.** `counterCharging` was set by `StartCounterDash` and cleared only by the charge/dash completion handlers and `OnDisable`; a charge cut any other way (status stun, forced state, target loss) left it set and the next opener `StartDash` ran armored. `StartDash` now clears it, and `MeleeChaserBrain` got a `protected virtual OnStateChanged(from, to)` hook (called from its existing `HandleStateChanged` subscription) that `HyenaBrain` overrides: leaving `ChargeState` to anything but `DashState` clears the flag.
- **I-menu bumper chips are no longer drawn in code.** `InventoryUI.CreateTabHint` (code-built 40×46 chip with border, colour and auto-sized label) is gone. `InventoryUI` has a new `tabHintTemplate` (GameObject): an authored, inactive chip that `PlaceTabHint` instantiates twice under the frame at the ends of the tab row (`Place` with the template's own size; the slot is the only thing set in code, like the tabs beside it), finds its `TMP_Text` child, and `RefreshTabHints` shows/sets as before. No template, no hints. **Wiring needed:** author the chip in the Editor as an inactive child of the Inventory UI root (outside `panel`, which the builder clears): an `Image` ~40×46 plus a child `TextMeshProUGUI` (Satoshi via `UIFonts.ApplyHudBody`, centred, auto-size), and assign it to `tabHintTemplate` on the `InventoryUI` in `New UI/Prefabs/New/New Player UI 2.prefab` (and any other Player UI prefab in use). Until then the tab row shows no bumper badges; the footer hint text still names the bumpers.
- **Status:** `Assembly-CSharp` compiles (offline dotnet check). Not verified in Play Mode. To check: shock a grunt mid gap-jump → it lands and then staggers, never falls; hit it mid-arc → stagger on landing, no knockback; Hyena: stun her during a counter charge, then let her open with a charge → that charge takes hitstun; I menu on a pad shows the authored chips once wired.

### Hyena: vault over the player (2026-11-08)

- **Ask:** give the Hyena the "jump over to the other side" move the Grunt has. Her through-dodge already lands behind the player, but only as a reaction to a swing and as a low hop; this is a deliberate flank.
- **`HyenaBrain : ILeaper`** reuses `LeapState` (registered in her state machine; `IsDecisionLocked` and `CanDodgeNow` know it; `EnemyEngagementDirector.IsAirborne` already treats it; the Spine presenter plays her `Jump_Start` / `Float` / `Jump_End`). `TryVault` (from `TickBrain`, after the opener roll): in `ChaseState` or `WaitForOpeningState`, grounded, every `vaultRetry` (0.8 s) while `HyenaTactics.VaultOpen` holds (player facing her, grounded, not rolling, axis distance in `vaultMinRange`–`vaultMaxRange` 1.5–5), landing valid (clear segment on `dodgeObstacleLayers`, ground under it, no enemy body there), `vaultChance` (0.4), `TryReserveLeap(groupLeapCooldown 1 s)` → releases the attack lease and enters `LeapState`; `vaultCooldown` 5 s. Landing = player centre + `vaultLandBehind` (1.4, inside bite range) on her far side at take-off height and her lane depth; re-aimed during the crouch and tracked at 6 u/s in the air (`LeapMaxCorrectionSpeed`). Arc `vaultHeight` 2.2 at `vaultSpeed` 12, crouch `vaultTelegraph` 0.12 s, `vaultHasIFrames` on (airborne only, like her dodge). `ShouldAbortLeap`: target lost, player rolled or jumped, or moved `vaultAbortDistance` (1.5) from where the crouch started → `OnLeapAborted` (retry allowed after 1 s). A hit during the crouch → `OnLeapCancelled` releases the group window (retry after 1 s).
- **Landing:** `OnLeapComplete` bites at once when the player is in bite range (`vaultBiteChance` 0.9, attack lease required), otherwise `EvaluateNextAction(true)`. The player is facing the wrong way at that moment, so it is her payoff move; the crouch and the arc are the tell.
- **Not changed:** the reactive through-dodge (`throughDodgeChance`) and the retreat hops stay as they were. All new fields take code defaults on every Hyena prefab (no prefab edit).
- **Tests:** `HyenaTacticsTests.VaultOpensOnlyForAPlantedPlayerFacingHerInsideTheBand`.
- **Status:** game and editor assemblies compile (offline dotnet check). Not verified in Play Mode. To check: stand still facing her at 2–4 u: within a few seconds she crouches briefly and arcs over you, lands behind and bites; roll or jump during the crouch and she calls it off; she never vaults into a wall or onto another enemy; two Hyenas never leap within a second of each other; hits during the arc are rejected, a hit during the crouch stuns her and she retries later.

### HUD: authored Active Mods Bar, controller tab switching and hints in the I menu (2026-11-08)

- **Why:** the active-mods bar read as a big card with small icons (the code-built 400×144 frame + card + borders around 46 px icons), the user could not switch I-menu tabs with the bumpers on a pad, and there was no on-screen cue that the bumpers switch tabs.
- **Active Mods Bar is authored UI now.** New tool `Tools > JunkLite > UI > Build Active Mods Bar Prefab` (`Editor/ActiveModsBarUISetup.cs`, same pattern as the Upgrades/Missions builders; `Rebuild…` replaces an edited one after a confirm) writes `New UI/Prefabs/New/Active Mods Bar.prefab`: a 560×112 strip anchored bottom-centre 22 px up, the lead's `Action Bar Gradient` as the backdrop (navy tint), a 1 px top hairline, the `HUD PINK LINE` accent along the bottom, a small "MODS" label and a centred `HorizontalLayoutGroup` of 84×84 slots. Each slot (inactive `Slot Template` child with `CombatModSlotUI`) is the lead's `MOD HOLDER` frame, a 58 px icon (≈70 % of the slot), a 3 px durability bar under the icon, a 34×18 key chip on the top-right corner (cyan border, auto-sized text) and an inactive `Unlock Flash` image. Fonts via `UIFonts.ApplyHudBody`. The tool nests the bar in `New Player UI 2`, points `PlayerUI.modCombatUI` at it and **disables** the legacy `Mod Combat UI` object (renamed "(legacy, unused)"; its authored children were destroyed at runtime by the old code anyway, and its weapon slots are obsolete since weapons are arm upgrades). The lead can delete it.
- **What the HUD shows without running the tool (user test, same day):** with the drawing code gone, the legacy `Mod Combat UI` object's authored children were visible for the first time: the lead's gradient `BG`, pink `Bottom Lines`, the `Mod Section` slot row **and two `Weapon 1` / `Weapon 2` slot groups** from before weapons became arm upgrades ("we don't have weapon slots"). `New Player UI 2.prefab` was edited (YAML, no Editor reachable): `Weapon 1` and `Weapon 2` set inactive (kept for the lead to delete), the bar root 794 → 560 wide, `Bottom Lines` 736 → 520, `Mod Section` 467 → 400 wide at scale 1.2 (so the authored `Combat mod ui` 66 px slots read as ~79 px) with spacing 14 and no forced width expansion (slots cluster in the centre instead of spreading across the row). Its `ModCombatUI` already pointed at `Panel`, `Mod Section` and the `Combat mod ui` slot prefab (icon, durability, cooldown radial sprite and key text wired), so the mods show at once with the lead's authored look. The builder tool above is now optional: run it for the larger 84 px redesign with the corner key chips; it disables this cleaned-up bar.
- **`ModCombatUI` is bind-only** (`Scripts/UI/ModCombatUI.cs`): copies `slotTemplate` (or the `modSlotPrefab` fallback) once per unlocked slot under `activeModParent`, binds mods and input hints, shows/hides `panel`, flashes new slots. All drawing code, `interfaceScale`, `bottomMargin` and `bodyFont` are gone; with nothing authored it logs one warning naming the tool. `CombatModSlotUI` gained an authored `unlockFlash` image (fades the authored object; a slot without one still gets the old created overlay). The radial cooldown is still `ModCooldownUI` (code-created overlay, unchanged; next conversion candidate).
- **I-menu tabs on a pad (`InventoryUI`):** the UI action map's `PreviousTab`/`NextTab` events (`<Gamepad>/leftShoulder` / `rightShoulder`, Q / R) were already wired through `GameInputManager.OnUIPreviousTab/NextTab` → `CycleTab`, yet the user's pad did not switch tabs. No static cause was found, so `InventoryUI.Update` now also reads `Gamepad.current.leftShoulder/rightShoulder.wasPressedThisFrame` while the panel is open (`PollTabBumpers`); `CycleTab` has a `Time.frameCount` guard so the event and the poll never switch twice on one press. If the events turn out to work, the poll is harmless.
- **Bumper badges:** `BuildHeader` places two copies of the authored `tabHintTemplate` chip (`PlaceTabHint`: `Previous Tab Hint` at x 664, `Next Tab Hint` at x 1354; the four tabs moved 48 px left to 712/872/1002/1162; 2026-11-09: the chip was first drawn in code, now only its slot is set here, see that entry) with the bumper's name from `GetBindingHint("UI/PreviousTab"|"UI/NextTab")` (LB/RB on Xbox, L1/R1 on PlayStation), shown only while `IsUsingGamepad` (`RefreshTabHints`, called from `RefreshInputHints` and on device change). This extends the legacy code-built inventory header (the whole I-menu frame is still code-built, the documented next conversion candidate); the badges are the only place they can live until that conversion.
- **Pad navigation inside tabs:** Inventory keeps its own stick navigation (`HandleUINavigate`). Upgrades uses automatic `Button` navigation through the EventSystem (`GameRoot` creates one with `InputSystemUIInputModule` and its default actions); `UpgradesPageView.SelectDefault` already focuses the first affordable node on enable with a pad, and `InventoryUI` now also calls it (`EnsureUpgradesFocus`) when the stick moves with nothing selected on that tab or the device switches to a pad there, so navigation never dead-ends after a mouse click cleared the selection. Codex and Missions have nothing focusable.
- **Tests:** `ActiveModsBarTests` (wiring, template contents and proportions, approved fonts, single strip).
- **Status:** game and editor assemblies compile (offline dotnet check). **Not run in the Editor:** the HUD shows the cleaned-up authored bar without any tool; `Tools > JunkLite > UI > Build Active Mods Bar Prefab` is optional and edits `New Player UI 2.prefab`. Not verified in Play Mode. To check: bar at the bottom centre with big icons on the holder frames and the pink line, key chips on the corners, cooldown radial over the icon, a bought Mod Slot upgrade flashes the new slot; in the I menu on a pad, LB/RB (L1/R1) cycle Inventory → Codex → Missions → Upgrades → Inventory and the two badges show beside the tabs with the right names, hidden again on mouse/keyboard; on the Upgrades tab the stick moves between nodes and the BUY button, A buys.

### Hyena: swing hitbox matches the slash, stagger break, every hop dashes back (2026-11-08)

- **Symptom 1 (swings that visibly connect but miss):** `Attack_1_2` (0.467 s, played at clip speed: `fitMeleeAnimationsToGameplayDuration` is off) draws its slash FX from 0.183 s to 0.35 s over x −2.5 … +3.8 u and y 0.5 … 3.3 u (feet-relative, skeleton scale 0.02 × root 1.42), while the melee hitbox was active for 50 ms (`hitStartNormalized` 0.45 → 0.55 of the 0.5 s attack: 0.225–0.275 s, two or three physics queries) and reached only −0.22 … 1.95 u forward. `Hyena Blue/Green` were worse: their box started 0.81 u in front of the body, so a point-blank player was never hit.
- **Fix (all four Hyena prefabs, YAML edit, no Editor was reachable):** hit window 0.36 → 0.7 (0.18–0.35 s: the whole visible slash; `hitOnce` keeps it one hit), and the `hitbox` child reset to identity (pos 0, scale 1) with the box authored in root-local space: centre (0.9, 0.2, 0), size (2.55, 2.05, 0.96). World reach: x −0.53 … 3.09 u from her centre (the solid part of the slash arc; the faint tip goes to 3.8), y 0.3 … 3.2 u above her feet. Her `attackRange`/`chaseStopDistance` (2) are unchanged, so she still starts the swing from 2 u; the box just covers what the swing shows. The `Dashhitbox` is untouched.
- **Symptom 2 (stun-lock):** every applied hit called `ApplyHitstun` → `StatusEffectHandler.ApplyHitstun` (RefreshDuration), so a player swinging faster than the 0.5 s stagger kept her in `StunnedState` for ever; the retreat hop only ran from the stagger's completion, which never came.
- **Stagger break (`HyenaBrain.TryBreakStagger`, from `TickBrain`, which still ticks in `StunnedState`):** in `StunnedState` (not a parry stun, not a `ForcedStunDuration` whiff stun), with `breakStaggerHits` (2) hits inside `pressureWindow` and the player within `dodgeCheckRange`, off `breakStaggerCooldown` (1 s): clears the pressure window and hops (`StartDodge(Retreat, preferAway)`; the dodge has i-frames, so the next swing is rejected as `Invulnerable`). `LeaveStagger` runs first: `EnemyMovement.CancelKnockback` while `StunnedState` is still current (its end callback is a no-op there) and `StatusEffects.Remove(Hitstun)`, so the next hit after the hop staggers her normally instead of refreshing a status she escaped (a refresh of a live hitstun never re-enters `StunnedState`: `ApplyStatusEffectSnapshot` is edge-triggered). The break adds normal dodge fatigue.
- **Every hop ends in the dash (`TryCounterAfterDodge` → `StartCounterDash`, from `HandleDodgeCompleted` for every dodge purpose):** two earlier cuts gated the counter (player still mid-swing, `dashChance`, the 4 s `dashCooldown`, the group's attack lease) and in the user's hands she read a swing, hopped and walked straight back into the combo. Now the moment a dodge lands with the player inside `maxCounterDashRange` (8) she counters: `ChargeState` for `charge.chargeTime` (0.5 s: the warning and the charge pose, the player's window to react; a cut with no wind-up at all was "too instant" in the user's test) and then `DashState`. No lease wait (`TryAcquireAttack(Actor, false)` is taken when free, never waited for), no cooldown, `counterChance` (1 = always). The whole beat is uninterruptible while still taking damage: the dodge has i-frames, the counter's wind-up is armored through the new optional capability `IChargeArmor` (`ChargeIsArmored`, implemented by `HyenaBrain` as "a counter charge is current"; `ChargeState.CanBeInterrupted` reads it, enemies without it keep an interruptible charge; the Hyena's opener charge stays interruptible), and `dash.canBeInterrupted` is 0 on all four prefabs. A knockback that outlived the hop is cancelled so `EnemyMovement.DashTo` cannot refuse the run; `DashState` strikes in place when already in reach. The whiff stun (1.5 s, fatigue 1) remains the punish window, and dodge fatigue is what stops the hop itself from looping. `dashChance` is gone (removed from the prefabs); `dashCooldown` now only gates the opener. `HyenaTactics.ChooseRetreatCounter` and its tests were removed with it.
- **Dodge rate nudged up (user request after testing):** `Hyena.prefab` `dodgeChance` 0.6 → 0.7, `dodgeCooldown` 0.8 → 0.7; code default `dodgeFatiguePerDodge` 0.35 → 0.3 (so the second and third dodge in a row keep more of their chance: 0.7 → 0.49 → 0.28 instead of 0.6 → 0.39 → 0.18). Recovery unchanged (4 s). The colour prefabs keep their own serialized `dodgeChance` (EASY 0, Blue/Green 1).
- **`logDecisions`** (Hyena - Debug, off): logs stagger breaks, retreat hops, what each dodge ended in (counter dash, out of range, roll failed) and dash whiffs. Turn it on in the prefab to see which path fires.
- **Resulting loop under button-mashing:** hit, hit → hop (i-frames) → charge/dash or bite. Hits during the 1 s break cooldown (she is interruptible while charging) stagger her until the cooldown passes and the next hit breaks it again, so a lock lasts at most about a second; a stagger that completes under pressure still ends in the end-of-stagger retreat hop (`retreatPressure`, `retreatCooldown` 5 s), which counters the same way.
- **Tests:** `HyenaTacticsTests` gained `StaggerBreaksAtTheHitCountAndNeverWhenDisabled`.
- **Status:** game and editor assemblies compile (offline dotnet check). Not verified in Play Mode. To check: stand inside her slash arc at 2–3 u and get hit each time the slash passes; stand point-blank against a Blue/Green Hyena and get hit; mash attack into her: the third swing whiffs on her hop, she holds the charge pose with the warning for half a second and then dashes (with `logDecisions` on, the console shows `stagger broken` then `counter dash`); swing at her once so she reads it: she hops, winds up and dashes every time; your hits during the hop are rejected, and during the wind-up and the dash they deal damage but never stagger her; the opener charge from range can still be interrupted; parry her and the parry stun lasts its full length; let her whiff a dash and the 1.5 s stun is not broken by your hits.

### Gameplay HUD shrunk: objective tracker and active-mods bar (2026-11-08)

- **Objective tracker** (`New UI/Prefabs/New/Objective Tracker HUD.prefab`, nested in `New Player UI 2.prefab`): 540×132 at (40, −40) → 378×92 at (28, −28), children scaled ~0.7 (title 40 → 28 pt, header/tags 20 → 14, body 20 → 15, accent 6 → 4 px). The nested instance in `New Player UI 2` overrides the root's size and position, so those overrides were updated too; the tracker is still authored UI, `ObjectiveTrackerView` only binds text.
- **Active-mods bar** is still the legacy code-built interface: `ModCombatUI.Awake` → `BuildInterface()` destroys the authored `Panel` children in the HUD prefab and builds the 400×144 frame, card and slots in code, so prefab edits to `Mod Combat UI` have no effect at runtime. Rather than extend that code, it now takes two serialized knobs: `interfaceScale` (0.7; scales the whole built layout from the root, 1 = original) and `bottomMargin` (20 reference px kept under the bar). Converting the bar to an authored prefab is still the right end state (UI rule: no UI built in code) and is not done.
- **Not touched:** the health dial (`Health`, 270×270 bottom-left) and the weapon slots authored in the HUD prefab (those are the ones destroyed by `BuildInterface`).
- **Status:** compiles (offline dotnet check). Not viewed in the Editor or Play Mode.

### Service Floor: Wing2 pit shaft walls (2026-11-08)

- **Symptom:** falling into the 5 u gap after `Checkpoint_Wing2` (Floor_Wing_South ends at z 151, Floor_Wing_North starts at z 156, both 1 u thick), the player could drift along the lane under the floors, miss `FallRecovery_Room2A` (y −12..−8, z 148..156) and fall to `Kill Y` at −30.
- **Fix (scene YAML edit, no Editor was reachable):** two box colliders under `Colliders/Walls` (the wing group), layer Wall: `Wall_Pit_Wing2_South` (centre 50, −7.75, 150.75) and `Wall_Pit_Wing2_North` (centre 50, −7.75, 156.25), size 10 × 13.5 × 0.5. Their faces are flush with the floor edges (z 151 / 156) and their tops sit at the floor's underside (y −1), so the enemy gap probe never sees them as floor from above; bottoms at −14.5, under the art `Pit_Bottom` (−14.2). The shaft now funnels straight into the recovery trigger. No pit floor collider on purpose: a missed recovery should still reach Kill Y rather than strand the player.
- **Open:** enemies still do not follow across this gap in the user's test (left for later; see the ledge entry below for the current logic).

### Enemies at ledges: stop, jump the gap, or give up; fall-out-of-world kill (2026-11-08)

- **Why:** every ground enemy walked blindly off any drop while chasing and then fell for ever below the level (the kill-Y slab only kills the player).
- **One guard, in `EnemyMovement.HandleMovement`:** every commanded step (chase, hold, back-off, patrol, dash) goes through `GuardLedge`. Grounded, with gravity, it probes the floor a step ahead along the commanded direction (`ledgeProbeDistance` 0.7 or the body half width + 0.2, from `gapLandingMaxRise` + 0.3 above the feet, down to `ledgeDropTolerance` 0.8 below) on `groundLayers` minus the body layers (Enemies, Player, EnemySensor, Damageable). No floor and no wall at knee height = ledge: the horizontal velocity is zeroed and `LedgeReached(GapProbe)` fires once per edge and direction (`LedgeAhead` stays true while braked). Knockback and launches do not go through here, so the player can still knock an enemy off. `ProbeGap(sign)` (public) walks 0.4 u steps from the near lip (the probe point) out to `maxGapWidth` (9; the width is the clear air from the near lip to the far floor, so it reads like the level) looking for a floor between `gapLandingMaxRise` (1) above and `gapLandingMaxDrop` (2) below the feet with a walkable normal, lands 0.35 u past the lip, checks the flight path (chest line and apex line on `gapObstacleLayers`, default Default/Ground/Wall) and whether an enemy body stands there (`LandingOccupied`). The arc is `gapJumpSpeed` (9 u/s) with height `GapArcHeight(distance)` = clamp(0.28 × distance, `gapJumpHeight` 1.2, 2.5 × that), so long jumps rise more. All tuning is on `EnemyMovement` ("Ledges" header); every prefab takes the code defaults. (2026-11-08, later: the first cut measured the width from the body centre to a point past the far lip, so 4.5 meant a ~3.4 u gap and enemies never jumped gaps the player clears at ~10 u.)
- **Shared decision, in `EnemyBrain`:** it now implements `IGapJumper`, subscribes to `LedgeReached` (OnEnable/OnDisable) and registers the new `GapJumpState` next to `LaunchedState`. Policy in `HandleLedgeReached`: `PatrolState` → `IPatroller.ReverseDirection` + restart (the patrol's own check runs a step behind the guard); `ChaseState` with a crossable gap and somewhere to go → `GapJumpState` (`jumpGaps`, default on). "Somewhere to go" is the player **or the chase's last known position** (`ChaseHasGoal`): the player leaves the sensor while jumping (hyena sensor 7.84 u, grunt/brute 4.12 u; the player runs at 10 u/s, a hyena chases at 7), so nearly every gap jump follows a last known position and the sensor re-acquires on the far side. On landing without a target, a last known position that is now behind the enemy (over the gap it just crossed) is cleared (`DropLastKnownPositionBehind`, new `IChaser.ClearLastKnownPosition`), so the enemy does not walk back to the edge for it; it then re-acquires, searches (grunt) or goes passive. The first cut required a live target, which is why nobody followed the player over the 5 u gap after `Checkpoint_Wing2` in Service Floor (Floor_Wing_South ends at z 151, Floor_Wing_North starts at z 156, same height); landing occupied → wait; otherwise stand at the edge for `ledgeGiveUpDelay` (0.8 s), re-probing the gap every 0.25 s (`UpdateLedge`: an ally may leave the landing, the body may settle) and jumping as soon as it is crossable, then `OnLedgeBlocked()` → `EnemyPerception.ForgetTarget(ledgeIgnoreTargetSeconds = 3)` (new: clears the target and ignores players for that long while keeping tracked colliders, so the validation loop re-acquires afterwards) → each brain's normal lost-target path (grunt: search then patrol; hyena/chaser: `ReturnToPassive`; brute: idle). `MeleeChaserBrain` overrides `OnLedgeBlocked` to clear the chase's last known position first, or it would walk straight back to the edge. Any other state only gets braked. The timer is dropped as soon as the edge clears or the state changes.
- **`GapJumpState`** (`States/GapJumpState.cs`): kinematic arc from `IGapJumper.GapLanding` (lifted by root-to-feet so the feet land on the floor), `gapJumpSpeed` 8 / `gapJumpHeight` 1.2 from `EnemyMovement`, Spine `PlayLeapAir` / `PlayLeapLand` (the grunt/hyena Float and Jump_End clips; the Brute presenter has no leap clips and glides on idle). `CanBeInterrupted` false while airborne (true in the Land phase, once the body is dynamic again): damage applies, knockback is dropped, and a hit stagger or a status stun is deferred to the landing (`EnemyCharacter.ApplyDeferredAirReactions`, see the 2026-11-09 entry). `EnemyBrain.gapJumpInProgress` is true from the decision until `OnGapJumpFinished`, and `ChangeState` / `RestartState` / `IsForcedState` honour it so no brain tick cuts the arc; on landing the brain's `EvaluateNextAction(true)` leaves the state. Airborne bookkeeping: `EnemyEngagementDirector.IsAirborne`, `GruntBrain.UpdateProbe` and the Spine presenter's state handler treat it like `LeapState`.
- **Fall-out-of-world kill:** `EnemyMovement` remembers the Y of the last floor it stood on; below it by `fallKillDepth` (12) or below `fallKillWorldY` (−40) it raises `FellOutOfWorld` once. `EnemyCharacter.HandleFellOutOfWorld`: a live enemy dies through `InstantDeath()` (Forced damage: kill tracking, encounters, `Died`, XP are all normal; `BruteEnemy` armour is bypassed), drops are skipped (`fellOutOfWorld` checked in `HandleDeath`, they would fall for ever too), then `StopAllCoroutines`, sensor off, combat tracker notified, visual + physics disabled, `SetActive(false)` at once. An enemy the pipeline cannot kill (invincible dummy) or a corpse already falling is removed the same way. Flying enemies never stand on a floor, so only the absolute Y applies to them.
- **Not changed:** `DodgeState` (hyena hop) is its own kinematic arc and can still hop off a ledge; the kill plane catches it. `DeathTrigger` still kills only the player. No EditMode test: the probes are physics queries.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: a grunt chasing across a 2–8 u gap jumps it and keeps chasing; across a 10 u gap it stops at the edge, stands ~1 s, turns and patrols, and does not re-aggro for 3 s while the player stands across; a patrol next to a drop turns at the edge; a launched or knocked-back grunt still flies off; an enemy knocked into a bottomless pit disappears ~12 u down and the encounter counts the kill; Rooftop and Service Floor ramps and steps do not read as ledges (if one does, raise `ledgeDropTolerance` on that prefab).

### Grunt vault: earlier, immediate, and it survives a hit (2026-11-08)

- **Symptom:** the second grunt took too long to hop to the player's open side, and a swing that clipped it while crouching stunned it and the hop never came.
- **Why (four stacked waits):** (1) a vault was only considered within 4.5 u; (2) `EvaluateQueued` returned to `HoldPositionState` whenever an ally-hit recoil was pending, which every hit on the front grunt schedules, so the queued grunt flinched instead of vaulting; (3) `vaultChance` 0.85 with a 0.5 s hesitation and a 0.2 s crouch; (4) a hit during the crouch cancelled the `LeapState` but `TryStartVault` had already spent the 3 s `vaultCooldown` and the group's 1 s leap window, so after the stun (`staggerDuration` 1 s) the retry was refused for seconds.
- **Changes (`GruntBrain`):** `TryStartVault` runs before the recoil check and no longer requires `!IsRecoiling`; `StartLeap` clears reactions. New `vaultRetryDelay` (0.1 s) and `vaultRetryPending`: `OnLeapCancelled` (vaults only) sets `nextVaultAllowed` to the retry delay, flags the retry (which skips the chance roll) and calls the new `EnemyEngagementDirector.ReleaseLeap` (frees the group window if this grunt holds it; `Group.LeapHolder`). The flag clears on complete, abort, a new leap and target change. After the stun, `HandleStunCompleted` → `EvaluateNextAction(true)` → `EvaluateQueued` → `TryStartVault` goes straight back into the hop.
- **Tuning (`Grunt Enemy.prefab`, the only GruntBrain prefab; no scene overrides):** `vaultMaxStartDistance` 4.5 → 7, `vaultTelegraph` 0.2 → 0.08, `vaultChance` 0.85 → 1, `vaultRetryDelay` 0.1 (code defaults match). Unchanged: Engage-only (player planted ≥ `engageDelay` 0.35 s), queue index 1 with an empty far side, player grounded and not rolling, clear path and landing, `vaultCooldown` 3 s after a vault that left the ground, `groupLeapCooldown` 1 s.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: two grunts, hit the front one repeatedly: the second hops over within a beat of planting (from up to 7 u); clip the second one mid-crouch: it staggers, then hops as soon as it stands; a hop never repeats within 3 s once airborne.

### Jump heights lowered (2026-11-08)

- **Values:** `Player Stats.asset` `jumpForce` 13.5 → 12.5 (this is what reaches the controller: `PlayerCharacter.UpdateControllerStats` copies it over the prefab field, so `Player_Cass.prefab` `jumpForce` was set to 12.5 too, to match). `Player_Cass.prefab` `doubleJumpForce` 14.5 → 13.4 (controller-only; the stats asset has no double-jump field).
- **Heights (gravity 9.81 × `gravityMultiplier` 2, `heldJumpGravityRamp` 1):** held ground jump 4.64 m → 3.98 m; tap jump (0.1 s min hold, 0.35 cut, 3× low-jump gravity) ≈1.39 m → ≈1.27 m; double jump (rise gravity 2.1×) 2.55 m → 2.18 m above its launch point. Both about 15 % lower.
- **Shared:** `Player_2.2.prefab` uses the same stats asset, so its ground jump drops too; its own `doubleJumpForce` (12.61) is unchanged. Game Root spawns `Player_Cass` (`useNewPlayer`).
- **Status:** data only, no compile needed. Not verified in Play Mode: check every ledge and gap tuned for the old height (Rooftop wall-jump routes, Service Floor pit/room ledges).

### Dev tools: NEXT / PREVIOUS CHECKPOINT (2026-11-08)

- **What:** two buttons in the dev console's ROOMS & CHECKPOINTS tab (`PauseMenuDeveloperTools.JumpToCheckpoint(±1)`). Next makes the checkpoint after the active one (by `Order`, then name; −1 = level spawn) the respawn point and respawns there; Previous steps back, and from the first checkpoint it is Restart Level.
- **How (no teleport shortcut):** the route is built as if walked: every `CameraSwitchTrigger.SyncToLaneSide(yaw)` for the destination's lane yaw, `CutToLaneCamera` on the corner camera that produced, then `Activate()` on every checkpoint up to the destination in order (one-shot, so reached ones are skipped; each snapshots that route), then `PlayerLifecycle.RespawnAtCurrentSpawn()`: the normal death path, so `PlayerSpawned` listeners, the spawn-camera snap and `RestoreRoute` all run, and a later death returns to the same checkpoint. A step back first calls `ResetCheckpointProgress()` (now public) because progress is forward-only.
- **Limit:** the lane camera comes from corners only. A lane whose camera is set solely by a `LaneEntryTrigger` (no corner shares its yaw) keeps whatever lane camera is live; in Service Floor the Wing lane's camera is also the corner's B camera, so every checkpoint there frames correctly. Encounters, doors and objectives between checkpoints are not triggered (the Brute bay door still needs its objective or the ZDoor key).
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: F10 → ROOMS & CHECKPOINTS → NEXT CHECKPOINT seven times reaches `Checkpoint_BruteDoor` facing +Z with `NegXCam`; die there → same checkpoint; PREVIOUS from Wing 1 → Room 11 facing +Z; PREVIOUS from Service Door → Room 0 spawn with every checkpoint re-armed.

### Brute touch grab: reach clip + clutch, throw release on the swing (2026-11-08)

- **Symptom:** running into the Brute threw the player almost instantly (~0.1 s from touch to release): the touch path froze the grab pose, `touchThrowDelay` was 0, and the throw released at 0.15 of `9_Throw`, while he is still hoisting her overhead.
- **Clip facts (Enemy_3.json):** `8_Grab` is 0.3 s and ends on the grab pose; `9_Throw` is 0.7 s, starts from that pose, hoists overhead by 0.05 s, holds until 0.283 s, sweeps down and through by 0.317 s, then recovers. The natural release is the sweep, ≈0.42 normalized.
- **Changes:** `BruteGrabState.HandleCaught` plays `PlayGrabReach` for a touch catch (the clip then holds its last frame) and keeps `PlayGrabHold` for a hitbox catch (the reach clip is already playing). `BruteGrabBehavior.touchThrowDelay` default 0 → 0.55 (counted from the touch: 0.3 s reach + a beat; keep it above 0.3). `throwReleaseNormalized` default 1 → 0.42 and the prefab's 0.15 → 0.42, so **the voluntary grab releases later too**; the Brute Boss prefab now also serializes `touchThrowDelay: 0.55`. Touch grab timeline: touch → 0.55 s clutch → 0.7 s throw, release at 0.29 s into it.
- **Also:** the Service Floor Brute instance carried 12 stale `BruteBrain` overrides from the October level pass (grab/charge cooldowns, throw release, dash speed...), so prefab tuning never reached it; they were removed from the scene, and the instance now reads the prefab like the SANDBOX one. Tune in SANDBOX and apply to the prefab; Inspector edits on the level instance would create overrides again.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: walk into him → he scoops (grab clip), holds half a second, throws, and she leaves his hands as the arms sweep down; the telegraphed grab also releases on the sweep.

### Lane cameras: World Space follow binding (2026-11-07)

- **Symptom:** respawning at a Wing checkpoint (player yaw 270, lane along +Z) framed the wrong side: first the outside world (Hall camera), then, with the right lane camera restored, a view across the lane with the player out of frame.
- **Root cause (scene data, not code):** every lane vcam's `CinemachineFollow` used `BindingMode: LockToTargetOnAssign`. Cinemachine re-latches that frame to the target's rotation whenever the target is assigned **or** `PreviousStateIsValid` is false (`TargetTracking.Tracker.InitStateInfo`), which every cut does (`ResetToSpawnCamera`, `CutToLaneCamera`). In normal play the first latch happens at Room 0 with yaw 0, so the authored offsets behaved like world space and the corner cameras looked right. A cut while the player is yawed 270 rotated `NegXCam`'s offset (28.6, 4, 0) into (0, 4, 28.6): camera down the lane, facing −X. The dev-tool teleport to Room 10 had the same latent bug.
- **Fix:** `PosXCam`, `PosZCam`, `NegXCam`, `NegZCam`, `BasementCam` in Service Floor now use `BindingMode: WorldSpace` (scene YAML edit; offsets unchanged, so normal play is identical). `CameraManager.RegisterCamera` logs a warning for any Follow camera that is not World Space, and *Validate Cameras* reports them.
- **Still yaw-bound (not touched, flagged by the validator):** `Scenes/Level 1/Cameras.prefab`, `Cameras .prefab`, `Rooftop Scene v2/v3.unity` (4 vcams each), `rashid LVL1.unity`. Set each Follow binding to World Space in the Inspector when those levels get checkpoints or teleports.
- **Kept:** the checkpoint route snapshot (lane camera + corner states) from the entry below is still needed, since death resets corners and every spawn snaps to the spawn camera.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: die at `Checkpoint_Wing2` → `NegXCam` from +X, player centred; corner at x 188 turns back to the Hall correctly; Room 0 respawn unchanged; Console has no `[CameraManager]` binding warning in Service Floor.

### Checkpoints: camera and corners restored on respawn (2026-11-07)

- **Why:** a respawn at a Wing checkpoint spawned the player in the right place facing +Z but with the Hall camera: `CameraManager.ConnectToPlayer` snaps to `spawnCamera` on every `PlayerSpawned`, and `CameraSwitchTrigger.HandlePlayerDied` resets every corner to its uncrossed state, so the lane camera was PosX and the corner would have turned the wrong way when walked back.
- **Snapshot, not wiring.** `Checkpoint.CaptureRoute()` runs when the checkpoint is reached: it stores `CameraManager.LaneCamera` (new getter for `layers.Lane`, the camera under any zone or cinematic) and `CaptureRouteState()` of every `CameraSwitchTrigger` (new `RouteState` struct: `UsingFirstState`, `HasSwitched`, `OneWayLocked`, `Hidden`). Because the player physically walked there, the snapshot is exactly the route state for that spot, with any number of corners and no designer fields.
- **Restore.** `PlayerLifecycle` now keeps the `Checkpoint` itself (`ActiveCheckpoint` is a `Checkpoint`; `GetActiveSpawnPoint` uses its `SpawnTransform`). `SpawnPlayer` calls `activeCheckpoint.RestoreRoute()` after `PlayerSpawned` fires, so it runs after the spawn-camera snap and any `CameraZone` re-apply: each corner gets `RestoreRouteState` (state fields, hidden objects via `HideObjects`, `ApplyLockState`) and the manager `CutToLaneCamera`s the stored lane camera (a zone on top stays on top). `ResetProgress` clears the snapshot.
- **Not covered:** `CameraTransition` one-shots re-arm on death as before; encounter and enemy state are still not restored.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: die at `Checkpoint_Wing2` → PosZ camera framing the Wing lane; walk back to the corner → it turns to the Hall correctly; die before any checkpoint → spawn camera as before.

### Checkpoints: forward-only progress (2026-11-07)

- **Why:** the first version kept whichever checkpoint the player touched last, so backtracking to the start re-armed `Checkpoint_ServiceDoor` and a later death sent the player back to Room 0. Standard checkpoint semantics are a monotonic progress marker: a checkpoint fires once, and reaching an earlier one never moves the respawn back.
- **`Checkpoint`:** new `order` (int, 1 = first along the route; `Order`). `Activate` is one-shot (`reached` guards it) and asks `PlayerLifecycle.TryReachCheckpoint(this)`, only marking itself reached (and switching on `reachedVisual`) when that accepts. `ResetProgress()` clears the flag and visual.
- **`PlayerLifecycle`:** `SetCheckpoint` became `TryReachCheckpoint(Checkpoint) : bool`: rejects a checkpoint whose `Order` is below `activeCheckpointOrder` (equal orders, including all-0 unnumbered checkpoints, are accepted, which makes an unnumbered level first-come plus one-shot: still forward-only on a linear route). `ResetCheckpointProgress()` (Restart Level via `RestartAtPrimarySpawn`, and `ConfigureScene`) clears the active checkpoint and calls `ResetProgress` on every registered checkpoint, so a restart in the same scene instance gets fresh checkpoints. `CheckpointReached` now fires only on progress.
- **Service Floor:** the seven checkpoints carry `order` 1–7 in route order (ServiceDoor, Hall3, HallEast, Room11, Wing1, Wing2, BruteDoor), set in the scene YAML.
- **Rule for designers:** number checkpoints along the intended route; a side room that can be entered from either direction can share an order with its neighbour. Backtracking is free: nothing re-triggers.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: reach `Checkpoint_Wing1`, walk back to Room 0 past the Service Door checkpoint, die → respawn at Wing 1; Restart Level → Room 0 and the Service Door checkpoint arms again.

### Checkpoints: respawn at the last reached one (2026-11-07)

- **Why:** `PlayerLifecycle.HandlePlayerDeath` picked the spawn marker nearest the death. Service Floor has two markers, both at the start, so every death (enemies, the kill slab, the Brute) sent the player back to Room 0.
- **`Checkpoint`** (`Scripts/LEVEL/Checkpoint.cs`): trigger box on the lane (`[RequireComponent(Collider)]`, forced to trigger in Awake). `OnTriggerEnter` with the Player tag and a live `PlayerCharacter` calls `Activate` → `PlayerLifecycle.SetCheckpoint(this)`. `spawnPoint` (empty = own transform; its yaw must match the lane, 0 for +X, 270 for +Z) and optional `reachedVisual`. Registers in OnEnable / unregisters in OnDisable.
- **`PlayerLifecycle`:** `activeCheckpoint` (Transform) wins in `GetActiveSpawnPoint`, so `SpawnPlayer` uses its position and yaw. New `SelectRespawnPoint` replaces the nearest-marker call on death: a reached checkpoint, else the primary spawn when the scene has any checkpoint (`HasCheckpoints`, from `RegisterCheckpoint` plus `ResolveCheckpoints` in `ConfigureScene`, since scene objects wake before the lifecycle looks), else the old nearest-marker rule (Rooftop etc. unchanged). `RestartAtPrimarySpawn` (Restart Level), `ConfigureScene` and `PrepareForSceneChange` clear it. Event `CheckpointReached`.
- **Service Floor (scene YAML edit, no Editor reachable):** `Checkpoint_ServiceDoor` (−8, 0.2, 0; yaw 0) got the component and a 2×4×8 trigger box (center y 1.5). New under `[Gameplay]/Spawn & Recovery`: `Checkpoint_Hall3` (50, 0.2, 0; 0), `Checkpoint_HallEast` (152, 0.2, 0; 0), `Checkpoint_Room11` (188, 0.2, 42; 270), `Checkpoint_Wing1` (50, 0.2, 68; 270), `Checkpoint_Wing2` (50, 0.2, 148; 270), `Checkpoint_BruteDoor` (50, 0.2, 236; 270, before the bay door at z 240 and `EncounterStart_Brute` at z 243.5, so the boss trigger is crossed again). The two `SpawnPoint` markers are untouched (the primary is still Room 0). Rooftop has no checkpoints yet.
- **Not handled:** enemies and encounter state are not reset or restored on a checkpoint respawn (they already weren't); a respawn inside a `ZMovementZone` re-enables free roam as before. Gate doors still relock on `PlayerSpawned`, which only matters behind the player.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: walk past `Checkpoint_Wing1`, die to wave 1A → respawn at z 68 facing +Z with the Wing camera; die in Room 1 before any checkpoint → Room 0; Restart Level → Room 0; fall into the kill slab in the Wing → last Wing checkpoint.

### Enemy body contact: one shove per cooldown (2026-11-07)

- **Why:** grunts shoved the player every physics step she stayed pressed in, which read as a volley of pushes.
- **Change (`EnemyContactDamage`):** the push is an ability with a cooldown, not a wall. New `shoveCooldown` (1 s, per enemy, time-based). An overlap while the shove is ready deals the contact damage and shoves (`knockback`, `hitstun`); while it cools down the overlap does nothing at all, so she passes through the body freely. The "can't walk through an enemy" guarantee from the 2026-11-04 entry is therefore gone by design: one bump is one push, and a grunt that has just pushed can be slipped past. Damage intervals are unchanged but can only fire with a shove. Prefabs take the code default.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: run into a grunt: one push; run straight back in within a second and you pass through him; a second push only after the cooldown.

### Brute: point-blank hits, no lunge into the player, more grabs and charges (2026-11-07)

- **Why:** a player overlapping the Brute took no damage from his punches or grabs, and up close he mostly taunted and punched.
- **Hitboxes (`Brute Boss.prefab`, YAML edit):** the root is scaled 1.62, so the Melee Hitbox covered world x 1.19-3.01 u and the Grab Hitbox 1.03-2.86 u in front of his centre while his capsule is 0.97 u wide: an overlapping player (0.35 u capsule) sat behind both. Both `BoxCollider`s now start 0.6 u behind his centre with the same forward reach (Melee center x -1.19, size x 4.728; Grab center x -1.069, size x 4.544, in hitbox-local units of 0.76 u). Transforms unchanged.
- **Lunge stop:** `IMeleeLunge.LungeStopDistance` (new member). `MeleeAttackState` skips the glide when the target is already within it and ends a glide on reaching it. `BruteBrain.lungeStopDistance` (1.5) feeds it through the phase wrapper. Only the Brute implements `IMeleeLunge`.
- **Move mix (`BruteBrain` + prefab):** taunt weight 2 → 1.2, cooldown 2.5 → 3.5; grab weight 1 → 1.5, cooldown 6 → 4 (`BruteGrabBehavior.cooldown` default too); charge weight 1 → 1.2, cooldown 6 → 5; `chargeDashMinDistance` 3.5 → 1.5, so a close charge ends in the existing blast (`blastRange` 2.5) instead of never being rolled. New `avoidRepeatingMove` (on): `RollMove` zeroes the move he just did (`lastMove`, set by taunt, grab incl. touch grab, and charge) when anything else is ready.
- **Touch grab actually fires:** it used to be off for the whole wait after a move *and* `touchGrabDelay` after it, and `ChaseState` hands over to a move at 2 u before the bodies ever meet, so the only touchable moment was a chase longer than 0.6 s: in a close fight, never. Now `TryGrabOnTouch` runs in every Idle (wait included) and Chase tick; the first `touchGrabDelay` (0.6 s) of each wait is safe, and the bodies must stay overlapped for `BruteGrabBehavior.touchHoldTime` (0.15 s, new) so a brush past is free. `touchGrabResumeTime` is gone (`breatherStartTime`, `touchOverlapSince` replace it).
- **Grab is immediate and reaches:** hold 0.8 → 0.15 s, release at 0.3 → 0.15 of the 0.7 s slam, warning 0.6 → 0.4 s, reach window 0.2 → 0.3 s, `grabRange` 2.2 → 2.8, throw (9, 7) → (22, 9). New reach lunge in `BruteGrabState.BeginReach`: `MoveInDirection` toward the player at `BruteGrabBehavior.reachLungeSpeed` (9) until caught, within `reachLungeStopDistance` (1 u), or the reach ends (`EndReachLunge` on catch, miss and `Exit`); the hitbox rides along. Touch grab: `touchHoldTime` 0 (first overlapping frame), `touchGrabDelay` 0.25.
- **Hits in his wait trigger a grab:** `BruteBrain.HandleHitLanded` counts hits per wait (`breatherHits`, reset in `StartBreather`); at `grabAfterHits` (3) with the player inside `grabRange` it ends the wait with `StartGrab` at once, ignoring the grab's own cooldown, once per `punishGrabCooldown` (6 s). So a greedy player who keeps swinging in his face gets grabbed.
- **Escape by mashing jump; attack never releases:** `GrabInfo.EscapePresses` / `OnEscaped` (new). `PlayerGrabController` counts `RegisterEscapePress` (from `PlayerCharacter.PerformJump` while `IsGrabbed`; `HandleAttackInput` returns early while held, and the stun already blocked it) and at the count breaks the hold: locks released, stun cleared, a (6, 5) hop away from the source, then `OnEscaped`. `BruteGrabState.HandleEscaped` (Hold or Throw phase) drops `held`, sets `BruteGrabBehavior.LastGrabEscaped` and finishes; `BruteBrain.HandleGrabCompleted` then puts him in `StunnedState` for `escapeStunDuration` (0.4 s, a beat to get clear) instead of the wait. Tuning on the grab: `escapeJumpPresses` (3, 0 = no escape), `escapeStunDuration`; `holdTime` is back up to 0.9 s so there is a window to mash in (set it to 0.15 again for an instant throw with no escape).
- **Two grabs:** a touch grab (`BruteGrabState.touchGrab`, set when `TakeTouchCatch` returns the catch) holds for `BruteGrabBehavior.touchThrowDelay` (0 = thrown at once) and passes `EscapePresses = 0`, so it can't be broken. The telegraphed grab (rolled, or the punish grab after `grabAfterHits`) holds for `holdTime` (0.9 s) and is broken by `escapeJumpPresses` (3) jump presses.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode. To check: stand inside him and take his punch and grab; stay pressed against him for a moment during his wait and get grabbed; he no longer slides into you on the taunt; charge → blast happens at close range; no two identical moves back to back while another is off cooldown.

### Hyena: threat-aware dodge, gated counter, opener dash, retreat hop (2026-11-06)

- **Why:** the Hyena's dodge was a dice roll on every swing start within 4 u (even swings that couldn't reach it), the counter-dash followed every dodge (dodge → charge → dash, every time), it could dodge forever, and its bite had no wind-up with a 0.4 s cooldown. Smarter reads, with real openings.
- **Threat-aware dodge (`HyenaBrain.CheckForDodgeOpportunity`):** still triggers on the attack-start edge (`PlayerState.IsAttacking`, cached per target) while the player faces it, but only when the swing can reach: axis distance ≤ min(`dodgeCheckRange`, `HyenaTactics.SwingReach(weapon)` + `dodgeReachMargin`). Reach = `MeleeWeaponData.attackRange` + the largest `sideCombo` `hitRadius`, read from the target's `PlayerArmament.Current` and re-read when the weapon changes; `fallbackSwingReach` (1.5) when it isn't melee. A dodge may still cancel its own bite during the wind-up (`MeleeAttackState.IsInWindUp`, new) but never once the swing started.
- **Dodge fatigue:** every dodge adds `dodgeFatiguePerDodge` (0.35); it decays to 0 over `dodgeFatigueRecovery` (4 s) while not dodging; chance = `dodgeChance` × (1 − fatigue) (`HyenaTactics.DodgeChance`/`DecayFatigue`). A whiffed dash sets fatigue to 1 so the whiff stun is a real window.
- **Chosen dodge side:** new optional capability `IDodgeAim` (`DodgeDirectionSign`: +1 through the target, −1 away, 0 = roll `DodgeForwardChance`), consumed by `DodgeState`, which now also measures "away" from the target's actual side rather than the enemy's facing. `HyenaBrain` raycasts both ways on `dodgeObstacleLayers` (empty = Default + Ground + Wall + Enemies) and `HyenaTactics.ChooseDodgeSide` never picks a blocked side while the other is open, takes the roomier one when both are blocked, and rolls `throughDodgeChance` (0.35) when both are open; a through-dodge needs `throughClearance` (1 u) past the player's centre. A retreat always prefers away.
- **Counter-dash is gated:** after a reactive dodge the dash only comes when the player is *still* mid-swing (`dashChance`, 0.6), within `maxCounterDashRange`, off the shared `dashCooldown` (4 s) and with the director's attack permission. Landing through behind a committed player in melee range bites at once instead (`MeleeAttackState`). Otherwise it re-engages normally.
- **Opener dash (`TryOpenerDash`):** while chasing at the front of its queue from `openerDashMinRange` (5) to `maxCounterDashRange`, grounded, every `openerDashRetry` (1.5 s) it rolls `openerDashChance` (0.35) for `ChargeState` → `DashState` (same cooldown, same whiff stun). `ChargeState` shows the attack warning, so the Level 0 parry prompt (first `OnAttackNotifyShown`) still fires.
- **Retreat hop:** `Damageable.OnDamageResolved` feeds a `HitPressureWindow` (`pressureWindow` 2.5 s, `pressureHitsToMax` 3) and `EnemyEngagementDirector.ReportHitTaken`. `EvaluateNextAction(true)` called from a `StunnedState` completion with pressure ≥ `retreatPressure` (0.66) and the player within `dodgeCheckRange` hops away instead (`retreatCooldown` 5 s), then evaluates.
- **Prefab (`Hyena.prefab`, YAML edit, no Editor was reachable):** melee `windUpDuration` 0 → 0.25 (shows idle: the Hyena has no distinct wind-up clip), `attackSpeed` 0.4 → 0.7, `dodgeChance` 0.7 → 0.6, `dodgeCooldown` 0.5 → 0.8, `dashChance` 1 → 0.6, dodge `wallLayer` 0 → Default + Ground + Wall + Enemies (so `DodgeState` clamps the hop). New fields take code defaults. `Hyena EASY/Blue/Green` are separate prefabs and were **not** touched: they keep `dashChance` 1 and 0 wind-up, and get the new opener/retreat defaults.
- **Tests:** `HyenaTacticsTests` (fatigue, swing reach, threat, side choice).
- **Status:** game and editor assemblies compile (offline dotnet check). Not verified in Play Mode. To check: a swing from outside reach gets no dodge; three quick swings get at most two dodges, then hits land; a dodge with a wall behind goes through the player; the dash only follows a dodge when the swing is still going; the opener charge fires from range and is parryable; after a 3-hit combo the stagger ends in a hop away; whiffed dash → 1.5 s stun with no dodge out of it; Level 0 parry prompt still appears on the first charge.

### Brute: wait between moves + knockdown (2026-11-04)

- **Why:** playtesters found the Brute too hard: every move ended in the same 0.6 s `RecoverState`, so the only real opening was a parried dash.
- **Wait between moves (`BruteBrain`):** after each move `StartBreather(seconds)` puts him in `IdleState`, facing the player every tick, until `nextDecisionTime`; `TickBrain` then decides as before. Lengths live in `BruteBrain.breather` (`BruteBreatherSettings`): punch 1, landed grab 1.2, missed grab 1 (after the grab's own 0.6 s miss pose), blast 1.5, dash 2, dash into a wall 2.5 (`DashState.EndedAtWall`, set by the locked dash's stall check), after standing up 1. `RecoverState` (the StandUp clip) now only follows stuns, parries and knockdowns. `grab.postSlamIdleTime` is gone (replaced by `afterGrab`).
- **Hits cut the wait short:** `BruteEnemy.HitLanded` (every applied non-tick hit) → `BruteBrain.HandleHitLanded`, which only acts while idle in a wait: `BruteBreatherSettings.Shorten` takes `cutPerHit` (0.3 s) off the remaining time, never below `minRemaining` (0.3 s) and never raising a shorter one. The touch grab is off during a wait and for `touchGrabDelay` (0.6 s) after it ends, so the move that catches a greedy player always has a warning.
- **Knockdown (`BruteEnemy`):** applied non-tick damage outside a knockdown fills a meter; at `knockdownDamage` (200) it resets, sets `IsKnockedDown`, sets `IStunnable.ForcedStunDuration` to `knockdownDuration` (3 s) and `RestartState<StunnedState>()` (interrupts any move; `BruteGrabState.Exit` frees a held player). While down, hits are multiplied by `downedDamageMultiplier` (1.5) and don't fill the meter; hits blocked by the charge armor never count. Leaving `StunnedState` (to stand up or die) clears the flag. `KnockdownProgress` (0–1) is exposed for a future boss bar. Presenter: `StunnedState` while knocked down holds the `knockedDown` clip (defaults to the stun pose, 5_StandUp frame 0).
- **Get-up roar:** `HandleStunCompleted` notes the knockdown before the StandUp recovery; when it completes, `Roar()` shakes the camera, plays the optional `roarBurst` and, within `roarRadius` (4, axis distance), calls `PlayerCharacter.ApplyBodyShove` (12/4, 0.3 s lock, no damage); then the `afterGetUp` wait.
- **Phase two:** new `BrutePhaseSettings` fields `breatherMultiplier` (0.75), `breatherCutPerHit` (0.4) and `minTauntDuration` (0.45 s floor on the faster punch wind-up).
- **Prefab:** no YAML edit; new fields take their code defaults until the prefab is saved in the Editor.
- **Tests:** `BruteBossTests.HitsCutTheWaitButNeverBelowTheFloor`, `BiggerMovesLeaveLongerOpenings`.
- **Status:** game and editor assemblies compile (offline dotnet check). Not verified in Play Mode; EditMode tests not run.

### Brute: grab on touch + locked dash aim (2026-11-04)

- **Grab on touch:** while the Brute is Idle or Chasing (every decision-locked state is skipped), `BruteBrain.TickBrain` tests his root capsule against the target's root collider with `BodyContact.IsOverlapping` (new shared helper, also used by `EnemyContactDamage`). A touch calls `BruteGrabBehavior.TryCatchOnTouch` (the same catch rules as the reach hitbox: target filter, `CanBeGrabbed`, dash/roll passes through, unparryable grab damage, Applied or Invulnerable catches), then `StartGrab`; `BruteGrabState.Enter` takes the caught target with `TakeTouchCatch` and starts at the hold (no warning, no reach). Tuning on `grab`: `grabOnTouch` (on), `touchCooldown` (1.5 s after any grab state exits, set in `BruteGrabState.Exit`), `touchMinOverlap` (0.05). A touch that catches nothing (dash, shield) retries after 0.3 s. The voluntary grab keeps its own 6 s cooldown, which a touch grab also starts. The Brute still has no `EnemyContactDamage`.
- **Locked dash aim:** new optional capability `ILockedDashAim` (`AimLockNormalized`, `LockedDashDistance`), implemented by the Brute's phase wrapper from `BruteBrain.aimLockNormalized` (0.5) and `lockedDashDistance` (12). `ChargeState` stops facing the target past the lock point; `DashState` then dashes `LockedDashDistance` along the facing, ignores the target's position (no stop at the player, no strike-in-place), ends when it reaches the end or stops gaining ground for 0.15 s (a wall), and closes the hitbox when the run ends. Hyena and Robot don't implement it, so they keep the homing dash unchanged.
- **Unchanged:** the close blast still fires when the player is within `blastRange` (2.5) of him on either side when the charge ends.
- **Prefab:** no YAML edit; the new fields take their code defaults until the prefab is saved in the Editor.
- **Status:** compiles (offline dotnet check). Not verified in Play Mode.

### Enemy body contact: instant shove-back + damage (2026-11-04)

- **Why:** Player (16) and Enemies (14) don't collide in the layer matrix, so the player could walk straight through a grunt for free.
- **Owner:** optional `EnemyContactDamage` component (`New Enemies/EnemyContactDamage.cs`) on the enemy root, tuned per prefab: shove (x lane speed, y min upward speed), hitstun (control lock per shove), damage per bump (0 = shove only), `minBumpInterval` (0.25), `repeatInterval` (0.6), parryable, min overlap, body collider, `dashPassesThrough` (off), `groundedOnly` (on). On `Grunt Enemy.prefab` (shove 9/2, 5 dmg) and `Hyena.prefab` (7/1.5, 3 dmg; the other Hyena colours are separate prefabs and don't have it). No component = no contact (Brute, Robot, dummies).
- **Detection:** each physics step, bounds test against `PlayerLifecycle.Instance.Player`'s root collider, then `Physics.ComputePenetration` only when the bounds meet. No new layers, triggers or registries.
- **Shove is independent of damage:** every overlapping step calls `PlayerCharacter.ApplyBodyShove` (player-owned: hitstun for the lock, then `Character2D5Controller.ApplyExternalShove`, which **replaces** the lane velocity instead of adding to it, so running into the enemy can't cancel it). I-frames and the damage cooldown never open a gap. Only a parry (when `parryable`) skips the shove.
- **Damage, consistent per bump:** one `DamageRequest` with `HitReactionRequest.None` (the shove is the reaction), unparryable by default, `WithoutHitInvulnerability()`, through `DamageReceiverUtility`. Every new contact deals damage at once (at most every `minBumpInterval`); staying pressed in without separating repeats every `repeatInterval`. Applied/Blocked/Parried count as the contact's hit; other rejections retry next step. No damage while the enemy is Stunned/Parried (it still blocks).
- **Damage contract addition:** `DamageRequest.SkipsHitInvulnerability` (builder `WithoutHitInvulnerability`). `PlayerCharacter.ReceiveDamage` then skips granting its post-hit `damageInvulnerability`; i-frames already running (from a punch, parry, dodge mods) still reject the hit. Before this, each bump's 0.5 s i-frames silently swallowed the next bump (shove but no damage or shake).
- **Push side:** the lane side the player was on when the overlap began (dead centre: behind her facing), so getting past the centre still sends her back.
- **Facing rule (2026-11-05):** only a player *facing* the body is blocked. Decided when the overlap begins (`MovementAxis * FacingSign` vs her side): facing away (e.g. shoved backwards into a second grunt) makes the contact pass-through, with no shove and no damage, until the overlap ends. If she turns to face the body while still inside it, off dead centre, it blocks again and pushes her out the side she is on now, never through the body. This stops two flanking grunts ping-ponging her. A sandwiched player usually pops out behind the second grunt. Unknown facing counts as facing (blocks).
- **No shove while:** enemy dead, tutorial-frozen, airborne (`groundedOnly`: vault, leap, launch) or Launched (air combos); player grabbed, or dashing/rolling when `dashPassesThrough` is on.
- **Status:** compiles (offline dotnet check). Prefabs edited as YAML (no Editor CLI on this machine). Not verified in Play Mode.

### Combat focus: soft lock-on and warped side lunges (2026-11-04)

- **Owner:** `PlayerCombatFocus` (player root, both prefabs) owns selection, the lock (hold time) and the marker instance. Scene queries only; the rules are the pure `CombatFocusSelector` (`TryGetGap`, `Choose`). Candidates come from `EnemyCharacter.ActiveEnemies` (no new registry), scanned once per side swing, not per frame.
- **Consumer:** `WeaponManager.StartAttack(dir, horizontalInput)` resolves the side for side swings (live stick wins, buffered presses read the live stick when they fire, so flipping mid-combo works), turns with `FaceForTraversal`, then `ResolveFocusLunge` sets `WeaponAttackExecutionRequest.LungeDistance` / `FocusCollider` / `StopLunge`. Up/down attacks pass -1 (authored motion).
- **Motion:** `WeaponAttackExecutor` warps the authored step with the pure `LungeWarp.Solve` (lower peak for shorter; for longer, higher peak up to `GapCloseMaxSpeed`, then a longer duration capped to arrive by mid hit window). `WeaponAttackMotion.ApplyPush` owns the lane axis even at zero speed (`ownHorizontalAtZero`, so a running start doesn't slide through a still swing) and ends the lunge when `StopLunge` reports arrival or a lost focus. Hit recoil and `lungeStopped` are unchanged.
- **Hits:** `WeaponHitResolver.Detect(..., preferred)` takes the focused collider whenever the sphere overlaps it, else the nearest as before.
- **Data:** `MeleeWeaponData.noTargetLungeDistance` (0.2) and `focusSpacing` (0.7), written explicitly into Fist, Fist (Cass), Sword, Sword (Cass). Stop gap = side anchor offset + `attackRange` + (step `hitRadius` + `sideRadius`) × (1 − spacing).
- **Marker:** `Prefabs/PLAYER/Focus Marker.prefab` (authored, `FocusMarker` only positions/toggles it and faces the camera). One instance per player, created on first focus.
- **Decisions (user):** no-target step 0.2 m; no auto-turn to enemies behind; gap close beyond the authored lunge; simple removable marker; ground and air side attacks only.
- **Verified:** `CombatFocusTests` (12, selection + warp math + prefab wiring); SANDBOX Play Mode with scripted input on the Dummy: no-target 1-2-3 drifts 0.64 m (was ~3 m of authored lunge), gap close 3 m → hit at 24 m/s cap, combo re-closes after recoil, attacking right with the Dummy behind neither turns nor focuses, flip turns immediately, marker shows/follows/hides after 1.5 s, air side attack (blades) closes while floating. Not yet hands-on: two enemies on one side (switch margin), chaining after a kill, lane corners.

### Sword grapple removed; wall slide + wall jump restored (2026-11-04)

- **Removed:** `PlayerSwordGrapple`, `SwordGrappleSettings` (+ `Sword Grapple Settings.asset`), `SwordGrappleTargeting`, `SwordGrappleVisuals`, `Prefabs/PLAYER/Grapple/` (visuals prefab, rope texture/material), `Sword Grapple Lines.mat`, `SwordGrappleTests`, the `GrappleAim`/`GrapplePoint` input actions, `GameInputManager.PrimaryAttackConsumer` and the grapple events, `PlayerState.IsGrappleActive`/`IsWallAttached`/`SetGrappleState`, `PlayerArmament.SetGrappleWeaponHidden`, `WeaponData.enablesSwordGrapple`, `WeaponManager.CancelBufferedAttack`, the grapple gates in `WeaponManager`/`ModManager`, and the controller's `ExternalRepositioned`/`ConfigureWallTraversal`/`JumpFromWall`. Everything is in git history (commit `4729b7e3` added it).
- **Owner:** `Character2D5Controller` (section *Wall Slide & Wall Jump*). `PlayerState.IsWallSliding` is written only by the controller; `PlayerCharacter.HandleWallJumped` (event `OnWallJumped`) sets Jumping. `PlayerAudioHandler` plays `wallSlide`/`wallJump`; `SpineAnimationController` plays the `Jump_Wall` clip ("Wall Slide" field) while sliding.
- **Rules:** airborne, `CanMove`, not dashing/rolling/double-jump stalling, and holding toward a **Wall-layer** wall (`wallLayer`, default layer 12) within `wallCheckDistance`. Walls on other layers only block (`StopPushingIntoWallsFixed` still removes friction). Falling there caps at `wallSlideSpeed`; rising along the wall is not a slide but can still wall-jump. Jump off a wall, or within `wallJumpCoyoteTime` after leaving one, pushes away at `wallJumpHorizontalForce` for `wallJumpDuration` (input can't cancel it), up at `wallJumpForce` with normal jump hold/cut, refreshes the double jump (locked out for `doubleJumpLockoutAfterWallJump`). Dash from a slide goes away from the wall. No attacks while sliding (`PlayerState.CanAttack`).
- **Fixes over the pre-grapple version:** the probe is a box cast along the lane axis on the input side, not the `wallCheck` child sphere (which never flipped for `Player_Cass`'s SkeletonSwap facing, so only one side worked); slide speed sign bug (prefab 2 vs code -2 either clamped rising jumps to -2 or pushed the player up); the slide cap is applied after gravity so it holds; wall jump resets pogo/double-jump arc flags and uses the normal jump-hold gravity; push-off direction follows `MovementAxis` each step and every reposition/rotation/teleport/lane snap clears wall state; facing turns with `FaceForTraversal` so an off-centre capsule isn't flipped into the wall; wall-jump coyote time; dash-into-wall from a slide.
- **Playtest fixes (same day, verified in SANDBOX Play Mode with a scripted input recorder on the `WallJump_Left/Right` chimney):**
  - `StopPushingIntoWallsFixed` used `Rigidbody.SweepTest`, which sweeps every collider on the body **including the `LedgeCheck` trigger** (~0.3 m ahead of the capsule). In the air the player was stopped ~0.3 m short of walls, so wall catches were random (this also affected the pre-grapple wall jump). It now uses `SweepBody` (main collider only, Physics layer matrix mask) and keeps just enough speed to close the gap instead of zeroing it.
  - It also skipped itself while grounded. The ground check accepts ground ~0.18 m below and gravity is off when grounded, so holding into a wall after a slide let friction hold the player in the air beside it: stuck in the fall pose, and ground jumps from there were damped to nothing. It now always runs.
  - `Jump()` checked coyote time before the wall slide, and the slide clears the jump buffer, so a press right after catching a wall did nothing. An active slide now wall-jumps first.
  - `SpineAnimationController.ApplyAnyStateFallbacks`: the "grounded but still in Jump Air / Wall Slide" fix-up sat behind `IsPlayingTransientAnim()`, which lists those clips, so it never ran. It now runs when grounded and not jumping.
  - `SANDBOX` `Level Context` Player Choice = New Player (`Player_Cass`).
- **Unchanged level content (needs a decision):** Service Floor still has the grapple-hook story beat (`GET_GRAPPLE_HOOK`, `Grapple Hook CyberBox`, `ESCAPE_BASEMENT` text "use the grapple hook and wall jumps", Crow lines, and a Show Hint action with `Player/GrappleAim` / "Aim grapple", which now shows no key). The `Grapple Hook` keyring item no longer does anything. The pit climb-outs (`Wall_Pit_West`, chimney `Wall_Chimney_Rim` / `Broken_Slab_Collider`) are on the Wall layer, so they are wall-jumpable.

### Demo flow: story-video preload, per-level music, scripted upgrade beat (2026-10-31)

- **Preload under a video:** `GameManager.PreloadLevel(name, index)` starts `LoadSceneAsync` with activation held and no loading screen (background priority Low); `ActivatePreloadedLevel()` runs the shared `PrepareForLevelChange()` steps and activates it. While a preload is pending, `LoadLevel` is ignored (the async queue belongs to it). `Level0SequenceManager.preloadNextSceneDuringOutro` (on) stops the music and preloads the next scene when the outro video starts, keeps the last video frame up, then activates. Every other transition still uses the loading screen.
- **Per-level music:** `LevelMusicSettings` (`music` SoundEntry, optional one-shot `intro`, `playThroughCombat`) on `LevelContext` and legacy `SceneSettings`. `GameManager.PlayLevelMusic` uses it before the AudioLibrary level track; with `playThroughCombat` the combat track is skipped. `AudioManager.PlayMusic/CrossfadeToMusic(entry, …, intro)` plays the intro on a third `Music Intro` source and `PlayScheduled`s the looping clip at the intro's last sample; the intro follows its owner's volume and stops with it. A resumed track never replays its intro.
- **LevelEvent:** new source **Enemy Died** (`sourceEnemy`, `EnemyCharacter.Died`) and action **Progression/Open Upgrades** (`PlayerUI.OpenUpgrades`: inventory on the UPGRADES tab, optionally waits until closed).

### Per-level player choice (2026-10-31)

- `LevelContext` and the legacy `SceneSettings` have a **Player Choice** (`LevelPlayerChoice`: Game Default / Old Player / New Player). `PlayerLifecycle.LevelPlayerPrefab` applies it at spawn, taking the prefabs from `playerSettingsSource` like `PlayerPrefab`. Game Default keeps the Game Manager prefab's **Use New Player** rule.
- Service Floor's `SceneSettings` is set to **New Player**, so it always spawns `Player_Cass`. Every other scene still follows the global checkbox (off).
- `Sword (Cass).asset` is now **Mantis Blades**: same punch animations as `Fist (Cass)`, base damage 18 instead of 10. It keeps weapon id 2, so the sword pickup and saved profiles map to it.

### Level Results Screen draws over the HUD (2026-10-31)

- **Cause:** `LevelResultsScreen` (legacy code-built UI) builds `ResultsCanvas` at order 100 under its own object. In Rooftop v2/v3 and Service Floor that object is `Canvas/Level Results Screen`, so the results canvas was nested in the scene `Canvas` (order 0). A nested canvas ignores its order unless it overrides sorting, so the persistent gameplay HUD (order 10) drew over the results buttons.
- **Fix:** `ResultsCanvas` sets `overrideSorting`, so order 100 applies. Retry and Continue hide it before loading, so it doesn't cover the loading screen (order 20).

### Kills and timer HUD removed from gameplay (2026-10-31)

- `Canvas/Level HUD` is now **inactive** in Rooftop Scene v2, Rooftop Scene v3 and Service Floor. It holds the code-built `LevelHUD` cards (legacy code-built UI) and their old anchor placeholders. No other prefab or scene uses `LevelHUD`.
- `LevelStatsTracker` still records time and kills for the Level Results Screen.
- To bring the cards back, re-enable that object. A new version should be an authored prefab, per the UI rules.

### Air attacks hang in place (2026-10-31)

- **Before:** only airborne down attacks floated (`downAttackFloatNormalized`). Side and up attacks in the air kept full fall gravity. Their only hang was the after-hit `Air Hit Hang`, so a whiff dropped straight down.
- **Now:** `WeaponManager.airAttackFloatNormalized` (default 1) does the same for side and up attacks started in the air.
  - At the start of the swing, vertical speed is zeroed and gravity is overridden to 0 for that fraction of `lead + hitDelay + open window` (≈0.36 s). Then the player falls normally.
  - The float is set up in `WeaponAttackExecutor.RunMelee` and held by `WeaponAttackMotion.HoldAirAttackFloat` (renamed from `HoldDownAttackFloat`).
  - Execution cleanup clears it, so cancels and interrupts can't leave gravity off.
  - Attacking while rising also stops the rise. Lower the value to soften this; 0 restores the old fall.

### Phantom environment hits on the old player's punch 2 (2026-10-31)

- **Cause:** a melee step reports `AttackHitResult.Environment` when its overlap sphere touches the `Ground`/`Wall` layers. Player_2.2 (root scale 1.1) puts the side anchor at ≈1.48 above the feet, and `Fist.asset` punch 2 uses `hitRadius` 1.5, so the sphere dipped into the floor every swing. That spawned the env-hit particle and hit cross and applied the step's recoil (4) with nothing in front. Punches 1/3 (1.0/1.2) and Cass (`Fist (Cass)` 1.12 at ≈1.83) stay above the floor.
- **Fix:** `WeaponAttackExecutor.TryResolveEnvironmentImpact` now gates environment feedback: the existing impact ray along the swing (facing for side, vertical for up/down) must hit the environment layers within the sphere. The floor under a side or up swing no longer counts; a wall ahead or the floor under a down attack still does. Enemy detection is unchanged. The unused `enemyLayer` argument was removed from the executor constructor.

### Title menu scaling and loading screen (2026-10-31)

- **Menu scaling root cause:** `Menu.unity` → `Canvas` used `CanvasScaler` Scale With Screen Size, 3840×2160, **Match Width (0)**. Matching width keeps the canvas 3840 wide, so any screen wider than 16:9 (ultrawide, or a maximized Free Aspect Game view) shrinks the canvas height below 2160 (2560×1080 → 1620). The layout is authored in fixed pixel offsets from the top (`Title Band` -240, `Menu Column` -880 + 1200 tall) and a 2000-tall bottom-anchored `Character Art`, so the lower buttons, footer and art's head fell outside the frame. 16:10 (Steam Deck) only grew the canvas, so it was fine.
- **Fix:** Screen Match Mode is now **Expand** on the menu canvas and on `LoadingScreenUI.prefab`. The canvas is never smaller than the reference in either axis: 16:9 is unchanged, 16:10 gets extra height, ultrawide gets extra width. Anchors were already edge-correct (column top-left, art bottom-right, footer bottom-left, background stretch), so no RectTransforms changed.
- **Loading flow:** every scene button on the title menu goes through `GameManager.LoadLevel`. On a cold start (no persistent manager yet) `MainMenuController` instantiates its `gameRootPrefab` (`Prefabs/Manager/Game Root.prefab`) first; the level's own Game Manager/Game Root then removes its duplicate components as before. `SceneManager.LoadScene` remains only as a warned fallback when that prefab is unassigned.
- `LoadLevelWithScreen` reports `asyncOp.progress / 0.9` each frame through `GameUIManager.SetLoadingProgress` → `LoadingScreenUI.SetProgress` (authored `Progress/Fill` filled Image + `Progress/Label` Satoshi TMP in the prefab; both optional).
- **Reveal after setup:** `GameUIManager` tracks an active transition. `InitializeForScene` no longer hides the loading screen while one is active; `GameManager` calls `EndSceneTransition` one frame after `InitializeForNewScene` spawns the player, so cameras and HUD rebind behind the loading screen. `CancelSceneTransition` (failed load) still hides it immediately.
- **Console fixes from the first Play test:**
  - *"Can't remove GameUIManager/PlayerLifecycle because GameManager depends on it"*: a level's own Game Manager is now always a duplicate of the persistent one. `GameManager` `[RequireComponent]`s both, so their duplicate branch now only disables itself when a `GameManager` shares the object (that disabled copy unloads with the scene); `Destroy(this)` is kept otherwise.
  - *MissingReferenceException on `AudioManager`*: with domain reload off, `AudioManager.Instance` kept the destroyed manager from the previous Play session, so `GameManager.PlayLevelMusic` (on the menu-spawned root) called into it. `AudioManager` now clears `Instance` in `OnDestroy` and on `SubsystemRegistration`; `GameManager.OnDestroy` also clears its own `Instance`.
  - *"There can be only one active Event System"*: `GameRoot`'s persistent EventSystem is now a **fallback** — built inactive and enabled only when the loaded scene has no active EventSystem of its own (SANDBOX). Scenes with their own (Menu, Sim, Service Floor, Rooftop, EndCard) keep it, instead of the root disabling theirs. A scene without one followed by a scene with one can still log the warning once.
- **Controller navigation:**
  - *D-pad needing several presses:* the menu EventSystem used the package `DefaultInputActions`, whose UI/Navigate is **PassThrough** and binds the D-pad plus both sticks. PassThrough reports whichever bound control changed last, so stick noise (a 0 vector) overwrote a held D-pad press before the module's repeat logic saw it. `InputSystem_Actions` UI/Navigate is now **Value** (the most-actuated control wins; the generated `InputSystem_Actions.cs` JSON was updated to match). The Menu EventSystem now references `InputSystem_Actions` (same action ids as the defaults, so the same reference fileIDs). `InventoryUI` and `PauseMenuUI` read `GameInputManager.OnUINavigate` from the same wrapper and already ignore near-zero vectors.
  - *Selection lost:* `Deselect On Background Click` clears the selection on any empty-space click, and UI navigation only moves from a selected object.
  - **`UINavigationGroup`** (`Scripts/UI/UINavigationGroup.cs`) owns list navigation. It links the active, interactable `Selectable`s under it in hierarchy order with Explicit navigation (Vertical/Horizontal, optional wrap), relinks automatically when the hierarchy or a button's active/interactable state changes, restores selection on Navigate/Submit after a mouse click, moves focus off an entry that becomes disabled, and (optionally) selects on mouse hover so hover and controller focus never show two buttons. `Navigation = None` opts a Selectable out. `MainMenuController` only sets Play as the starting selection.
  - Level scenes' EventSystems and `GameRoot`'s fallback EventSystem still use the package defaults (PassThrough); only module-driven navigation there is affected.
- **Inventory navigation (skipped slots / wrong target):** `InventoryUI.ConfigureSlotNavigation` set slots to Automatic, so each press moved the selection twice: once by the EventSystem's own navigation, once by `InventoryUI.HandleUINavigate` (via `GameInputManager.OnUINavigate`), in either order. Slots and the profile button are now `Navigation.None` (Submit/Select still work), making `HandleUINavigate` the only mover. `TryMoveSelection` snaps the input to its dominant axis and picks the slot ahead with the lowest `ahead + 2 × sideways` distance between rect centres (the old `alignment × 1000 − distance` almost ignored distance and could jump to a far, aligned slot). No per-move allocation.
- **Upgrade tree ungated (design change, requested):** the shipped `Resources/UpgradeTreeConfig.asset` now has no prerequisites and no Blades requirement on any node, so every node is buyable with points in any order. Blade stats are global, so those nodes now help fists too; Honed Edge's text reads "Strikes deal 20% more damage." `UpgradesPageView` draws a node's link line only when it has a prerequisite. `PopulateDefaults` (tests and **Reset Upgrade Tree To Defaults**) still builds the gated tree; the gate logic in `PlayerUpgrades.GetLockReason` is unchanged.

### No wall sticking without Non Slip (2026-10-31)

- **Problem:** pressing into any wall in the air pushed the capsule against it, and friction held the player there. The level `Colliders` used the `Non Slip` physics material to hide this. Only Wall-layer grapple walls were guarded (`TryGetDirectionalWall`).
- **Fix:** `Character2D5Controller.StopPushingIntoWallsFixed` runs after every airborne `FixedUpdate` path (stun, wall kick-off, grapple-wall guard, move and dash). It removes the velocity into any wall (contact normal |y| < 0.7), taking the normal from last step's `OnCollisionEnter/Stay` contacts or a `Rigidbody.SweepTest` along this step's horizontal motion. With no push, friction has nothing to grip, whatever the wall's material. The grapple still holds walls, because it overrides physics.
- **Verified in Play:** the player was dropped against the basement wall (not on the Wall layer) with every level collider at friction 1 / Maximum, holding into the wall. She fell at full gravity.
- **Non Slip** is no longer needed for the player. It is still on 46 Service Floor colliders and in other scenes. Enemies (`EnemyMovement`, launched grunts) do not have this fix yet, so check them before removing the material.
- **Double jump is a fixed, snappy impulse:**
  - When the double-jump stall ends, `isAirJumpArc` is set along with `isPogoBounce`, so holding Jump is ignored and there is no jump cut. The arc has its own gravity: `doubleJumpRiseGravity` (3) on the way up and `doubleJumpFallGravity` (×1.5 on top of the fall gravity) on the way down. The flag clears on landing, a wall kick-off, a pogo or an external bounce.
  - `doubleJumpForce`: Player_Cass 11.34, Player_2.2 12.61. These are ×√3 of 6.55 / 7.28, so the height stays at the −30%/−20% target (about 1.7 m with the +25% upgrade).
  - Measured in Play with a real held input: held and tapped are the same, about 0.5–0.55 s airborne after the double jump (was ~0.70 s), rising for about 0.3 s including the 0.05 s stall.
  - Do not test the hold by calling `SetJumpHeld`: `PlayerCharacter` rewrites it from `GameInputManager.IsJumpHeld` every frame.
- **Also today:** `Character2D5Controller.MoveInput` (read-only accepted input) feeds `SpineAnimationController.HasMoveInput`. Landing while running now plays part of `Jump_3_Land`, then blends into Run (`landIntoRunPortion`, `landToRunBlend`) on the rig for the move direction. `PickSkeleton` lets Land use the front/back rig. `depthRunTimeScale` slows only the front/back run. `EnemySpineAnimationController.locomotionPlaybackSpeed` multiplies the locomotion clip speed.

### One player switch, launch landings on every floor, faster grunt launch (2026-10-27)

- **Player choice:** the Game Root prefab (used by SANDBOX) and the Game Manager prefab (Rooftop v2, Service Floor) each had their own `PlayerLifecycle` **Use New Player**, so unticking it on Game Manager never reached SANDBOX. `PlayerLifecycle.playerSettingsSource` now lets one lifecycle take the player prefabs and the checkbox from another; Game Root points at the Game Manager prefab, so **the Game Manager prefab's Use New Player decides the player in every scene**. It is off: the old `Player_2.2` (old animations) is the playtest player; `Player_Cass` stays as the separate new prefab. `Tools > JunkLite > Systems > Rebuild Game Root` keeps the link.
- **Launch landing bug (Rooftop):** the Grunt and Brute only counted the **Ground** layer as floor (mask 2048) while the player uses Default + Ground + Wall (6145). Most Rooftop floor strips are on **Wall** (some on Default); Rooftop's placed grunts overrode the mask to Ground + Wall, and wave-spawned grunts used the prefab's Ground-only mask. A launched grunt landing on an unseen floor never left the Air phase: it lay on the collider in the 75° flight pose (the visible gap) until **Max Air Time** (4 s) ran out, then went down and got up. Fixes: Grunt, Brute and every Hyena prefab use 6145, Rooftop's 11 `groundLayers` overrides are 6145, and `EnemyMovement.HandleLaunch` treats a contact stop (a fall faster than 2 u/s keeping under 25% of its speed in one physics step) as the landing, so a floor on any layer ends the flight at once.
- **Faster grunt launch:** Grunt `launch.gravityScale` 4 → 6. Apex Height (6.5 u) and the apex hang are unchanged and the launch speed is derived from them: the climb to the hang takes ~0.39 s instead of ~0.46 s and the drop the same, ~1.3 s in the air instead of ~1.5 s.
- **Follow-up (same day): shorter apex float, faster launch.** Grunt `launch`: `apexHangSpeed` 4 → 2.5 and `apexHangGravityScale` 1.5 → 2.5 (the float at the top drops from ~0.55 s to ~0.2 s), `gravityScale` 6 → 9 (climb ~0.35 s, whole flight ~0.9 s instead of ~1.3 s; Apex Height still 6.5 u). Kept the feel of the other phases: `spikeGravityScale` 7 → 13 (a spike must outrun a normal fall), `bounceGravityScale` 8 → 10, `juggleLift` 8 → 12 (about the same lift height under the stronger gravity).
- **Upgrade icons and hexagonal cards (2026-10-27).** SVG import is not available (the project has Unity's built-in vector module, not the SVG importer package), so the 17 node icons plus three hexagon sprites were authored as vector shapes and rasterized to white-on-transparent PNGs by a Node script (`Assets/Game/New UI/Icons/Upgrades/`, named by node id). `Editor/UpgradeIconImporter` (an `AssetPostprocessor`) makes every texture in that folder a single UI sprite on import, so no import settings are hand-written. `UpgradeTreeSetup.AssignIcons` (menu, and called by Install) sets `UpgradeNode.icon` by id. `UpgradesUISetup.BuildNodeTemplate` now builds a 120×100 card: hex fill + icon + cost, state objects each carrying their own hex frame colour (Locked: dim + line, Unaffordable: muted, Available: magenta, Owned: cyan), a larger pale frame for selection; `UpgradeNodeView` shows the name text only when a node has no icon. New menu **Rebuild Upgrades Page Prefab** deletes and rebuilds the prefab (the installer never overwrites). Pending: in the Editor run Assign Upgrade Icons, then Rebuild Upgrades Page Prefab, and check the tab.
- **Only grunts launch; dev spawns stand on the floor.** Every non-grunt enemy already had `canBeLaunched` off, but `EnemyCharacter.ReceiveDamage` then applied the launch's knockback as an ordinary knockback, and a launch's knockback is mostly upward (sword finisher about 20 u/s), so Hyenas, Robots and dummies were thrown into the air. A launch on an enemy that cannot be launched is now treated like a spike on a grounded enemy: a normal hit pushed sideways only. Dev Console spawns: `PauseMenuDeveloperTools` instantiates 4 u above the ground point and then lowered only the Transform; the interpolated Rigidbody kept its spawn pose and the enemy fell. `MoveSpawned` now moves every Rigidbody with the Transform and syncs. Tests: `LaunchOnlyGruntsAndDevSpawnTests`.
- **Single-target sword.** Every sword step except the air kick had `piercing` on, so a swing hit every enemy in its sphere and the finisher launched the grunt standing behind the one in front. All sword steps are now non-piercing (fists already were). Non-piercing hits also changed target choice: `WeaponHitResolver.Detect(..., attacker)` picks the enemy whose bounds are nearest the player, not the one whose centre is nearest the middle of the hit sphere (which could be the back grunt of a pack). Piercing stays a per-step opt-in for future sweep / collateral attacks. The dash strike is deliberately multi-target. Tests: `SingleTargetSwordTests`.
- **Air time is earned, not given (later the same day).** A plain launch has no float: Grunt `apexHangSpeed` 0, so it goes up and comes down fast (~0.38 s each way at gravity 9, ~0.77 s total). Hitting it in the air earns the slow fall instead: a juggle hit calls `EnemyMovement.SetLaunchFallHang(airHitFallGravityScale, airHitHangDuration)` (new `EnemyLaunchSettings` fields, 1.5 for 0.5 s; falling only, rising stays fast; cleared by a bounce, a spike or `EndLaunch`). The player gets the matching slow fall: `WeaponManager` (Air Hit Hang, 0.5 s at 0.22) calls `Character2D5Controller.ApplyAirHang` on any applied hit while airborne except down attacks; it is a separate timed multiplier on the falling gravity, so it never fights the attack motion's gravity override, and landing ends it. Note: the blades' air kick (`Attack_Air`) is a **Spike**, which slams a launched enemy down instead of juggling it, so the enemy only floats after juggle hits (for example an up attack in the air). Tests in `LaunchLandingAndSpawnSetupTests`.
- **Air attack budget.** The side air attack could be spammed: the old `PlayerState` air budget check in `WeaponManager.StartAttack` is commented out (that budget also covers down attacks and the Pogo refund, so it stays off). `CombatState` now counts air side attacks per airtime and refuses more than the weapon's **Air Side Combo** length; `ResetAirChain()` (called by `WeaponManager` when `PlayerState.OnGroundedChanged(true)` fires) restarts the chain at step 1. The sword has one air step, so one air attack per jump; adding steps on the weapon asset gives an air 1-2-3 string with no code. Up and down attacks are not limited. Tests: `AirComboBudgetTests`.
- **Tests:** `LaunchLandingAndSpawnSetupTests` (contact-stop landing, apex and juggle are not landings, enemy floor masks, Game Root follows the Game Manager prefab, settings-source rules).
- **Scene edit (direct YAML, no Editor bridge):** Rooftop v2, the 11 `groundLayers` override values only.

### Combat pass: up-attack launcher, air 1-2-3 (2026-10-29)

- **Why:** the ground finisher launched (only grunts could, so it read as broken on hyenas), bosses could be pushed up, the launch was too high, and air swings floated the player even on a whiff.
- **Changed (data, `Scripts/Weapons/Sword.asset` / `Fist.asset`):** ground step 3 is now Flinch with its own knockback (Sword (16, 2), Fist (8, 1.5)). Sword `upAttack` is the launcher (Launch, override knockback (0.5, 20); height still comes from `EnemyLaunchSettings.apexHeight`). Sword `airSideCombo` is Attack_1, Attack_2 (Flinch (3, 0)) then the existing Attack_Air Spike; every air step has `verticalImpulse` 0, so a whiff falls and only an applied hit gives the float (`WeaponManager` air hit hang + `SetLaunchFallHang` on a launched enemy). The air budget follows the step count (3 per jump). Fists have no up or air attacks (no clips).
- **Changed (code):** `EnemyCharacter.ApplyKnockback` drops the vertical part unless `canBeLaunched`, so only launchable enemies (grunts and hyenas) ever leave the ground; `BruteEnemy` already ignores knockback. All four Hyena prefabs now have `canBeLaunched` on with the Grunt's launch settings (`LaunchOnlyGruntsAndDevSpawnTests.OnlyGruntsAndHyenasCanBeLaunched`).
- **Tuning:** Grunt prefab `launch.apexHeight` 6.5 → 4. Rooftop Scene v2 has three unpacked grunts that still store 6.5.
- **Tests:** `AirComboBudgetTests.ShippedBladesLaunchFromTheUpAttackAndSpikeOnTheThirdAirHit`.

### Enemy hit VFX placement (2026-10-29)

- **Why:** hit VFX spawned on the collider edge (`ClosestPoint`), not on the drawn body, and the old Z-roll was wrong on Z lanes.
- **Changed:** `CombatEffectsManager.BodyHitPoint(collider)` is the one place enemy hit VFX get their position: `EnemyAnimationPresenter.TryGetBodyCenter` (Spine: skeleton mesh bounds center), else the collider's center, pulled 0.3 m toward the camera. Weapon hits, Dash Strike and the Energy Wave / Don't Blink / Social Distance mods use it. `SetupParticle` now lays effects in the camera's view plane, rolled toward the attack. The enemy hit prefab is `Prefabs/Effects/Enemy Hit X.prefab` (two crossing streaks, core flash, star and sparks) built from *Slash Effects FREE* textures with URP materials in `VFX/Slash Effects URP/` (the pack ships Built-in shaders, which render pink in URP); the pack itself is untouched. Each spawn gets a random roll (`enemyHitVFXRandomRoll`) and screen offset (`enemyHitVFXRandomOffset`). `Enemy Hit Slash.prefab` (the earlier arc) is unused but kept.

### Demo ability pass (2026-10-28)

- **Why:** the demo must always have dash and double jump, and parry is never gated. Only the Dash Strike, Afterburner, Thrusters and Blades/Vitality/Mods nodes remain in the tree.
- **Changed:** `dash.unlock` and `jump.double` nodes removed (`UpgradeTreeConfig.PopulateDefaults`); `dash.strike` is now tier 1 with no prerequisite; `jump.thrusters` now needs `jump.spring`. `PlayerCharacter.ApplyUpgrades` always sets `DashEnabled = true` and `MaxAirJumps` to the prefab value; `lockAbilitiesUntilUpgraded` is gone. `PlayerAbility.Dash` and `DoubleJump` remain in the enum but have no node and no consumer (kept so existing asset YAML indices don't shift; remove when the asset is regenerated).
- **New:** `Scripts/UI/DemoAbilityIntro.cs`. Freezes `Time.timeScale` (not `GameManager` pause, which opens the pause menu), disables gameplay input, shows an authored overlay and the shared `TutorialPromptHUD` with the demo message, resumes on `Player/Interact`.
- **Wiring needed:** (1) run **Tools > JunkLite > Progression > Reset Upgrade Tree To Defaults** so `Resources/UpgradeTreeConfig.asset` loses the removed nodes; (2) author a black gradient overlay canvas prefab and assign it plus a `TutorialPromptHUD` to a `DemoAbilityIntro` on the opening level; (3) verify parry in Play Mode.
- **Dash Strike visual:** `PlayerDashStrike.strikeTrail` (optional authored `TrailRenderer`) emits only while dashing with Dash Strike unlocked; code only toggles `emitting`, colour/width/material are authored. `Reset Upgrade Tree To Defaults` now re-assigns icons (it used to leave every node blank).
- **Dash Strike hit slash:** each applied hit spawns `PlayerDashStrike.hitSlashPrefab` at the hit collider's bounds centre: local X along the flattened dash, +Z along the lane view axis, random tilt (`hitSlashTilt`), plus `hitSlashRotationOffset` / `hitSlashScale`, destroyed after `hitSlashLifetime` (Play Mode only). The prefab is `Prefabs/Effects/Dash Strike Slash.prefab`: a first-party wrapper around the third-party Free Slash VFX *Slash Eletric VFX* (nested, unmodified; child at -15° X and +0.4 X so the arc is a horizontal sweep centred on the hit). Pack systems have Play On Awake off, so `SpawnSlash` calls `Play(false)` on each. `hitSlashTilt` is 0 on Player_2.2. Wired on `Player_2.2` (Player_Cass not wired). Earlier attempts (LineRenderer, Electro slash variant, static texture slash) were removed. The earlier LineRenderer slash (`SlashLineVFX`) was removed.
- **Profile reset and points:** tree `startingPoints` is 0 and `maxAvailableTier` is 0 (every tier buyable in prerequisite order). `unavailableBranches` (2026-11-17: Jump, Dash) reports those nodes as `NotInBuild` via `UpgradeTreeConfig.IsAvailable`; each shipped node's `prerequisiteIds` names the node one tier below. Player_2.2 and Player_Cass start with 1 active + 1 passive mod slot (passive was 2, which made Mod Slot II a no-op). `PlayerProgression.ResetProfile()` (XP 0, `PlayerUpgrades.ClearProfile()`, save now) backs the dev tools **RESET PROGRESS** and **Tools > JunkLite > Progression > Reset Saved Progress** (outside Play Mode it deletes `PlayerProgression.SavePath` plus `.bak`/`.tmp`). Dev tools gained **+5 UPGRADE POINTS**.
- **Pending:** Play Mode check of the intro, parry and the slash look; strike trail is optional and unassigned.

### Upgrade tree, upgrade points and the UPGRADES tab: Phases 2–4 of the redesign (2026-10-27)

- **Why:** a level-up now grants one upgrade point and nothing else; every stat, ability and mod-slot gain is bought in a tree. Dash and double jump start locked. Points also come from bosses and one-shot pickups.
- **Data (read-only):** `Scripts/Progression/Upgrades/UpgradeTypes.cs` (`PlayerStat` replaces `ProgressionStat`, values 0–2 unchanged; `PlayerAbility { Dash, DoubleJump, DashStrike }`; `UpgradeBranch`; `UpgradeEffect` struct with a `kind` of StatBonus / UnlockAbility / ModSlot; `UpgradeNode` with string id, tier, cost, `prerequisiteIds`, optional `requiredWeapon`). `UpgradeTreeConfig` (Resources, one asset, nodes embedded so no GUID web) has `pointsPerLevel`, `Find`, `GetBranch`, `Validate` and `PopulateDefaults` (the shipped 17-node tree: Blades ×3 gated on the Sword asset, Vitality ×4, Jump ×3, Dash ×3, Mods ×4 alternating active/passive). **Run `Tools > JunkLite > Progression > Install Upgrade Tree` once** to create `Resources/UpgradeTreeConfig.asset` and put `PlayerUpgrades` on the root prefabs; until then `PlayerUpgrades` uses the same defaults in memory and logs a warning.
- **`PlayerUpgrades`** (Game Root service, `Ensure`d by `GameRoot` and the player): owns owned weapons, purchased node ids, bonus points and collected one-shot source ids. `EarnedPoints = (level−1)·pointsPerLevel + bonus`, `AvailablePoints` clamped at 0 (dev level previews). `GetLockReason` → `UpgradeLockReason { None, Owned, NoPoints, MissingPrerequisite, MissingWeapon, Unknown }`, `TryPurchase`, `AddBonusPoints`, `TryCollectPoints(sourceId, n)` (once per profile), `ResetUpgrades` (dev). Consumer queries: `GetStatBonus(stat)`, `HasAbility`, `ExtraModSlots(kind)`. `Changed` fires on every change and on progression changes.
- **Save v2:** `ProgressionSaveData` gained `bonusUpgradePoints`, `purchasedUpgrades`, `ownedWeapons`, `collectedPointSources`; version 1 files load with empty lists. `PlayerProgression` owns the one file: `AttachUpgrades` hands loaded data over, `MarkDirty` debounces upgrade saves, `Flush` writes both. Shipped `PlayerProgressionConfig.asset` is revision 2 with empty per-level bonuses and no slot schedule (`activeSlotLevels`, `ActiveSlotsAt`, `SlotUnlockLevel` removed; `Generate` defaults to zero growth; per-level bonuses are still supported for designers).
- **Stats:** `PlayerRuntimeStats.Evaluate(stat, base) = (base + Σflat) · (1 + Σ%/100)` over level-table and upgrade bonuses, `Multiplier(stat)`, `HasAbility`, `Refreshed` event; health capacity from a bought node is added as current health; `ModManager.ApplyUnlockedSlots(extraActive, extraPassive)` adds to the prefab's starting slots (`UnlockActiveSlot/PassiveSlot` remain dev overrides; the locked-slot card says to buy a Mod Slot upgrade).
- **Consumers (Phase 3):** `PlayerCharacter.ApplyUpgrades` is the single place upgrades reach the mechanics (on spawn and on `RuntimeStats.Refreshed`): `Character2D5Controller.DashEnabled` (true; demo keeps dash always on), `MaxAirJumps` (prefab value; double jump always on for the demo), `JumpForce`/`DoubleJumpForce`/`DashCooldown`/`MoveSpeed` through `Evaluate`, `WeaponManager.AttackSpeedMultiplier` (clip speed ×, cooldown and combo window ÷) and `FinisherForceMultiplier` (Launch knockback in `WeaponAttackExecutor`), and `PlayerDashStrike.Unlocked`. The ability lock flag (`lockAbilitiesUntilUpgraded`) was removed in the demo-unlock pass. **`PlayerDashStrike`** (`Scripts/Player`, added at runtime when the prefab lacks it) sweeps a capsule between positions each physics step while dashing, one `DamageRequest` per receiver per dash through `WeaponDamageResolver`, reports applied hits via `WeaponManager.ReportExternalHit` so mods charge.
- **Point sources:** `EnemyBase.upgradePointReward` (Brute Boss prefab = 1; granted once per profile per scene object), `UpgradePointPickup` (KeyPickup pattern, once per profile by `sourceId`), `GrantUpgradePointsAction` level-event step (optional `onceId`). Dev tools: **+1 UPGRADE POINT**, **RESET UPGRADES**.
- **UI (Phase 4):** `Scripts/UI/Upgrades/` – `UpgradesPageView` (one authored column per branch, copies an inactive node template, refreshes on `Changed`, gamepad default selection), `UpgradeNodeView` (binds text, toggles Locked/Unaffordable/Available/Owned/Link/Selection children; Focused/Confirmed events), `UpgradeDetailsView` (name, branch • tier, description, effects, status, BUY). The page prefab is authored by **`Tools > JunkLite > UI > Build Upgrades Page Prefab`** (`Editor/UpgradesUISetup.cs`, same pattern as the Missions page) which also wires `InventoryUI.upgradesScreen` on `New Player UI 2`; until it runs the tab shows a placeholder telling you to run it. `InventoryUI` gained the UPGRADES tab (fourth code-built header button; header remains the next conversion candidate) and `OpenUpgradesTab()`. The level-up toast says `+1 UPGRADE POINT — OPEN THE UPGRADES TAB TO SPEND`; `ModCombatUI` flashes slots that appear from a purchase.
- **Tests:** `PlayerUpgradesTests`, `UpgradeMechanicsTests`, `UpgradesPageTests`; `PlayerProgressionTests` updated (no slot schedule, lock text, `PlayerStat`).
- **Pending:** Editor compile + EditMode run, the two installer menu items, Service Floor Play Mode (dash/double jump locked → buy → work; blades branch greyed until the pickup; Brute drops a point; UPGRADES tab visuals).

### Permanent combat and the arm weapon: Phase 1 of the upgrade redesign (2026-10-27)

- **Why:** the redesign removes the Q "mod combat" mode, weapon slots 1/2, the assign-weapon popup and weapon durability. Cassidy is always armed and mods are always live. Weapons are now permanent *arm upgrades*: fists by default, blades once the pickup is taken with E. Later phases add the upgrade tree (points per level, Upgrades tab).
- **`PlayerArmament`** (`Scripts/Weapons/PlayerArmament.cs`, same script guid as the retired `PlayerWeaponLoadout`, so the player prefabs kept their component): `defaultWeapon` (Fist), `upgradePath` (Sword), `heldVisuals` (weapon → authored inactive child of `Weaponsocket`; the prefabs now hold a `Blades Visual` sprite child at the old socket pose), sorting orders. `Current`, `HasUpgradedWeapon`, `TryAcquire`, `Owns`, `RevertToDefault`, `SetGrappleWeaponHidden`, `SetVisible`; events `WeaponChanged` and `WeaponAcquired`. Ownership lives in `PlayerUpgrades` (`Scripts/Progression/PlayerUpgrades.cs`, Game Root service; Phase 2 adds points, purchases and the v2 save) and is restored on enable, so respawns keep the blades. A character can carry its own copy of a weapon in `upgradePath` (same `weaponId`, own animations, e.g. `Sword (Cass).asset` with the punch combo while her blade animations are in production); `TryAcquire` swaps a shared pickup weapon for that copy, and ownership stays keyed by the id.
- **`WeaponManager`** is single-weapon: one `CombatState` rebuilt on `WeaponChanged`, `Attack(moveInput, grounded)`, `CurrentWeapon`, `AttackSpeedMultiplier` (upgrade hook: scales clip speed, divides cooldown/combo window). Removed: `IsModCombat`, `TryToggleCombatMode`, `OnCombatModeChanged`, slots, `PickupWeaponToSlot`/`Drop`/`Swap`, durability, ranged. `WeaponAttackExecutor` is melee-only; `WeaponAttackExecutionRequest` lost `WeaponSlot`/`WeaponInstance`.
- **Deleted:** `WeaponInstance`, `RangedWeaponData`, `Bullet`, `HitscanTracer`, `ProjectileManager`, `WorldWeaponPickup`, `WeaponPickupUI`, `WeaponSlotUI`, `InventoryWeaponSlotUI`, `WeaponUI`, `HorizBotPanelUI`, `CombatModeHint`, `WeaponType`, `Gun.asset`, `Gun Prefab 1`, the duplicate `New Crafting System` weapon assets, `PlayerWeaponLoadoutTests`, `WeaponDurabilityUITests`. The `CombatMode`/`Weapon1Attack`/`Weapon2Attack` input actions and their `GameInputManager` events are gone (the generated wrapper was edited to match; Unity regenerates it on import). `WeaponData` lost durability, rarity, type, attack speed and socket fields.
- **Pickup:** `WeaponUpgradePickup` (`Scripts/INTERACTION`, same guid as the old `WeaponPickupInteractable`) follows the `KeyPickup` pattern: proximity prompt "Take Blades", listens to Interact, calls `TryAcquire`, retires itself; disables itself on Start when the profile already owns the weapon. `sword prefab (2)` was reworked in place (same guid: Service Floor and Rooftop instances kept).
- **Presentation:** `SpineAnimationController` plays the former mod-entry pose/VFX on `WeaponAcquired` and uses `weaponAttackTimeScale` once `HasUpgradedWeapon`; `ScreenGlitchEffect` (renamed `CombatModeScreenGlitch`, same guid) is a one-shot `Play()`.
- **Consumers:** `ModManager` activates on enable (`OnCombatModeEntered/Exited` now mean enabled/disabled; names kept to avoid churn in every mod). `PlayerSwordGrapple` reads `armament.Current.enablesSwordGrapple`. `ModCombatUI` is the always-visible active-mod bar (weapon cards removed). `InventoryUI` lost the weapon slots (PROFILE card 200 wide, STORED MODS widened to 5 columns); `ItemDescriptionUI.ShowWeapon` removed. `PlayerUI` no longer handles Interact. Dev tools: GRANT BLADES / REVERT TO FISTS replace weapon spawns; infinite durability is mods-only. `Level 0 Sequence Manager` (cinematic demo scenes only) skips the combat-mode stage.
- **Prefab/scene edits (hand-authored YAML):** deleted-script components stripped from `New Player UI 2`, `Player UI 1 `, `New Player UI`, `Player UI 2`, `Weapon Slot 1`, `Inventory Weapon slot ui`, `Weapon Inventory Slot ui`, `Horiz Bot Panel`, `Tracer`, `Bullet` and `SANDBOX` (those small prefabs are now inert and can be deleted from the Editor in Phase 5); the Gun instance removed from Rooftop v2; the `CombatModeHint` object (with its `HintPrompt` child) removed from Service Floor.
- **Tests:** new `PlayerArmamentTests` (default fists, permanent acquire, visuals, profile restore, pickup, WeaponManager rebind, prefab wiring). `SwordGrappleTests` equips through `TryAcquire`; `PlayerProgressionTests` hovers a mod instead of a weapon.
- **Pending verification:** Unity compile in the Editor (no CLI here), EditMode run, Service Floor Play Mode (fists → blades pickup → pose/glitch, grapple, mods with Z/X, respawn keeps blades).

### New Cass player: left/right skeletons, no scale flip (2026-10-24)

- **Why:** the new Cass has one orange and one black arm, so mirroring one skeleton by scale would swap the arms. `Prefabs/PLAYER/Player_Cass.prefab` (a full copy of `Player_2.2`) shows `Cass_R` while facing right and `Cass_L` while facing left (`02_CHARACTERS/Cassidy1/`). Neither is ever mirrored.
- **Facing is a value:** `Character2D5Controller.FacingMode.SkeletonSwap` never scales or turns the root for facing. It stores a bool, exposes `FacingSign` (+1/-1) and raises `FacingChanged` only on a real change. `SetFacingDirection` is the single writer for every mode. `ScaleFlip` remains only for the old `Player_2.2` prefab; delete it when that prefab retires.
- **Readers:** never read `localScale.x` for facing. `WeaponManager.Facing`, `EnergyWaveMod`, `DontBlinkMod` (which now turns via `SetFacingDirection` instead of writing scale), `HyenaBrain.IsPlayerFacingMe` and `PetDrone` use the controller (scale fallback kept for non-controller targets).
- **Mirrored children:** `FacingMirror` (Character) negates an authored "facing right" local X and, with Turn On Y, turns a VFX group 180° so child offsets and particles mirror. On the new prefab: attack transforms, LedgeCheck, wallCheck, groundCheck, Feet Ground, Effect Transform, Mod Trackers, BODY SPINE, Bullet Spawn (1), and Character Effects (turned). The capsule is centered (x 0) and every child was shifted by the old -0.175 offset, so facing mirrors about the body. The LedgeCheck box center was baked into its transform. Never put `FacingMirror` on a ScaleFlip player (double mirror) or on a BoneFollower.
- **Skeleton swap:** `SpineAnimationController` (`rightSkeleton`/`leftSkeleton`/`boneFollowers`) polls `IsFacingRight` in `Update`. A swap copies every track (current + queued: animation, loop, time, time scale, alpha, blend), clears the hidden state (End events only, so no Complete/Interrupt runs twice), re-hooks the callbacks this controller relies on (attack finish/interrupt via `HookAttackEntry`, jump-air hold, double-jump flag), re-points the weapon/muzzle `BoneFollower`s (`RightHand` on both rigs) and forces one skeleton update so no frame shows a stale body. Swaps wait while a force override (or knockdown) runs, because its restore callback lives on its entry. Mixes are configured and the Spine event is subscribed on both skeletons; only the shown one updates. Empty fields = old single-skeleton behavior.
- **Other:** `PlayerCharacter` drives every `SkeletonGhost` (one per side; the hidden one is inactive). `PulseBarrierVisual` follows the first visible body mesh under its orientation transform. `PlayerWeaponLoadout.weaponSortingOrderFacingLeft` (-1 on the new prefab; body is 0) draws the weapon behind the body when the right hand is the far arm.
- **Switching players:** `PlayerLifecycle` has `newPlayerPrefab` + `useNewPlayer`; `PlayerPrefab` returns the one the next spawn uses. Both `Game Root.prefab` and the legacy `Game Manager.prefab` (used by the build scenes) point at `Player_Cass` with the toggle on. `rashid LVL1.unity` has its own scene `GameManager` without these values.
- **Art import:** `Cas_R/L_Material` now copy the old `Cas_Material` (URP Complex Lit, cutoff 0.39) with the new textures; texture import settings and skeleton scale (0.02) match the old Cas. The new atlases are exported premultiplied (`pma:true`) while the lit material expects straight alpha; re-export with premultiply off if edges look dark.
- **Validation:** compile clean; `DamagePipelineTests` and `PlayerLifecycleConfigurationTests` pass. 16 encounter/enemy EditMode tests fail independently of this change (missing `ownsSerializedConfiguration` on `MeleeChaserBrain`/`HyenaBrain`, encounter edit-mode `Destroy`); `Tools > JunkLite > Systems > Validate` targets the removed `V2.5.unity`. Service Floor Play Mode: natural spawn of `Player_Cass`, facing swaps (idle, jump start with queued air, jump air, attack whose finish callback still fires after the swap), mirrors, follower retargeting, dash ghosts, zero console errors; the old prefab still flips and attacks. Not yet hands-on: weapon pickup draw order, grapple, mods, Pulse Barrier, Hyena, drone, lane corners, death/respawn.
- **Merge with the grunt redesign:** `HookAttackEntry` now carries its guard (only the current attack entry may finish or interrupt the attack), so both normal attacks and swap re-hooks use it.

### Per-enemy hit reactions and pass-through bodies: Phase 6 (2026-10-24)

Plan: `GRUNT_BEHAVIOR_PLAN.md` section 9. Compiles in both assemblies; not verified in Play Mode.

- **Launch is a per-enemy toggle.** `EnemyCharacter.canBeLaunched` now defaults to **false** (opt-in) and sits under "Launch (heavy hits)" with `EnemyLaunchSettings`. `EnemyBrain.Start` registers `LaunchedState` for every brain (`RegisterSharedReactionStates`), so any enemy with a dynamic Rigidbody under gravity launches once the box is ticked; `GruntBrain` and `HyenaBrain` no longer register it themselves. Robot and Brute ticks already stop on `IsForcedState`, which includes `LaunchedState`. The Grunt prefab has it on; every other prefab is off (the Hyena was launchable by accident before). `Validate Enemies` reports a launchable enemy without a dynamic, gravity-driven Rigidbody.
- **Pass-through bodies.** New `EnemyCharacter.passThroughEnemies` ("Body" header) adds the `Enemies` layer to `excludeLayers` on the enemy's solid colliders at `Awake`; either side of a pair having it on removes the contact. `excludeLayers` affects contacts only, so weapon, mod and sensor queries are unchanged. Launch pass-through (`SetEnemyBodyPassThrough`) now combines with the toggle instead of undoing it on landing. On for Grunt, Dummy, Patrol Dummy and Flying Dummy (so nothing is ever blocked by a dummy); Hyena, Robot and Brute still collide with each other and with grunts only where neither has it on.
- **No stacking among fighting grunts, without physics.** `EnemyEngagementDirector.IsLaneMember` now also requires `IsHoldingPlace`: an enemy that is stunned, parried, launched, idle (get-up recovery), alerting, searching, patrolling or dead is no slot, leader or follower for anyone else, so lane-mates walk through it instead of queueing behind it forever. The asking enemy is always in its own lane (unchanged `BuildLane` rule), so its own queries and the ally-hit ripple still work. The single attack lease still means only one grunt attacks at a time; the spacing solver and `HoldPositionState` separation keep active lane-mates apart. The grunt body-ahead probe now sees walls and door blockers only.
- **Grunt patrol** `wallLayer` is Default + Wall (Enemies removed): patrols pass through other enemies and turn at walls and ledges.
- **Draw order.** `EnemySpineAnimationController.overlapDepthStep` (0.01) offsets each enemy's Spine object along local Z by instance (8 steps) so overlapping bodies keep a stable draw order instead of flickering (all grunts share sorting order 42).
- **Launch hurtbox (playtest after Phase 6).** Air hits that visibly overlapped a launched or downed grunt missed: the drawn body is tilted and offset ~1.4 u from the upright capsule (and the death-fall pose stretches it sideways). `LaunchedState` now turns on `EnemyAnimationPresenter.SetVisualHurtboxActive`; the Spine presenter keeps a child "Launch Hurtbox" `BoxCollider` on the Spine object fitted to the skeleton mesh bounds every `LateUpdate` (`launchHurtbox`, `hurtboxDepth`). It is on the `Damageable` layer (in the player's weapon mask, not in the mods' Enemies masks or any AI query, so area mods that do not deduplicate receivers cannot hit twice) and has `excludeLayers = ~0`, so it has no physical or trigger contact. Weapon hits resolve it to the enemy through `GetComponentInParent`. The sword-grapple mask also includes Damageable.
- **Push follows the swing.** Knockback, launch drift, juggles and the spike pushed away from the attacker's position, which flips once the player passes the enemy's centre while the bodies overlap (common in the air, and the drawn launched body sits ~1.4 u from the capsule). `HitReactionRequest.PushDirection` (zero by default) now carries the melee swing direction (`WeaponAttackExecutor.SwingDirection` = facing axis times facing, passed through `WeaponDamageResolver`); `EnemyCharacter.PushSign` and `ApplyKnockback` use it when present and fall back to away-from-source otherwise, so blasts, ranged hits and enemy attacks are unchanged.
- **Verify in Play Mode:** grunt chases straight through a dummy; a stunned or knocked-down front grunt is passed and the passer attacks; three grunts settle apart after knockback and never attack together; hyenas and robots behave as before; no flicker where bodies overlap; Rooftop and Service Floor encounters play end to end.

### Grunt presence, solid bodies and the launch: Phase 5 (2026-10-23)

Design: `GRUNT_BEHAVIOR_PLAN.md` section 8. Packages A–E are implemented and compile in both assemblies via `dotnet build`. **Not yet run in Play Mode.** The prefab, weapon asset and ProjectSettings edits were made as text with the Editor closed, so the Editor must re-import (six new scripts need `.meta` files) before anything is verified.

- **Sensor layer (A).** New layer 18 `EnemySensor`. Enemy trigger volumes (`EnemyPerception` spheres, enemy-owned `Hitbox` objects) live on it; `EnemySensorLayer.Apply` enforces that from their `Awake`, so prefab layers are a mirror, not the source of truth. Matrix: `EnemySensor` collides with Player and Damageable only; Enemies ↔ Player is off. Enemy bodies stay on `Enemies`, so every existing enemy mask (weapon hit, mods, leap landing, death exclusion) is unchanged, and enemy–enemy collision is unchanged. `EnemyCharacter.TryIgnorePlayerBodyCollision` is gone. Grunt, Hyena and Brute prefabs had their sensor objects moved to layer 18 in the text edit where the object name matched; the Hyena `Detection` and Brute `Hitbox` objects rely on the runtime enforcement until the prefabs are saved from the Editor.
- **Measured locomotion and the body probe (B).** `EnemySpineAnimationController`: in Chase, Patrol, Hold and BackOff the clip follows the measured lane speed (`EnemyMovement.Velocity` along `MovementAxis`, smoothed, `moveStartSpeed` / `moveStopSpeed` hysteresis); `SetLocomotionSpeed01` hints from states are ignored there. `locomotionState` is cleared on every state change before the attack/leap/launch early returns. The Mecanim presenter drives `Speed` from the measured value too. `GruntBrain.UpdateProbe`: one `OverlapBoxNonAlloc` ahead toward the player at `probeInterval` (Enemies plus obstacle layers, airborne and dead bodies skipped) becomes a virtual leader in `ApplySpacing` when nearer than the director's leader (`WithProbeLeader`). `IsBlocked` after `blockedAfter` seconds of commanded-but-not-moving forces an immediate re-evaluation and pokes the idle grunt ahead with `Perception.RefreshOverlap()` (rate-limited).
- **Patrol and idle (C).** `IPatrolRhythm` (grunt): end-of-leg pauses, occasional mid-leg look back. `PatrolState` falls back to the plain loop without it. Idle fidget (`UpdateIdleFidget`) runs from `GruntBrain.TickBrain` outside combat. Grunt prefab: `patrolWhenPassive` on with `patrolDistance` 3 (every grunt patrols unless a scene instance sets 0), `wallLayer` Default | Wall | Enemies, `wallCheckDistance` 1 so the ray reaches past the capsule. `PatrolBehavior.IsLedgeAhead` (new on `IPatroller`) reverses when there is no floor one step ahead (`groundLayer`, empty = Default + Ground + Wall; `ledgeCheckDepth` 1.5), and `Initialize` now snaps the wall/ledge ray axis to the lane instead of world X (pre-existing bug for Z lanes).
- **Noticing (D).** `EnemyPerception` facing cone (`useFacingCone`, `rearRadius`; grunt prefab on, 2 u): a player behind the facing is only a valid target inside the rear radius. `Perception.Alert(seconds)` bypasses the cone, re-checks tracked colliders and re-scans; `EnemyCharacter.ReceiveDamage` calls it on every applied non-tick hit. `AlertState` (`IAlerter`): `GruntBrain.OnTargetChanged` enters it instead of combat on first sight; `OnAlertComplete` re-runs the normal target path (`alertResolving` guards re-entry); a hit during the beat completes it first from `HandleDamageResolved`. `PackAlert` ripples `Perception.Alert` to idle grunts within `packAlertRadius`, nearest first, `packAlertStep` apart, using the new static `EnemyCharacter.ActiveEnemies` registry (enable/disable). `SearchState` (`ISearcher`): after the chase to the last known position, look both ways, then `patrol.Initialize` re-anchors and `ReturnToPassive`; `searchPending` is set when the target is lost in combat and the no-target branches of `TickBrain` / `EvaluateNextAction` route through it.
- **Launch (E).** `HitReactionKind { Flinch, Launch }` on `HitReactionRequest` (default Flinch, every existing call site unchanged); `MeleeComboStep.reactionKind`; Sword `Attack_3_Dash` and Fist step 3 are Launch with knockback (4, 9) and (3.5, 8). `WeaponDamageResolver` / `WeaponAttackExecutor` pass the kind; `WeaponManager.launchHitstopDuration` (0.12) feeds `WeaponAttackExecutionSettings.LaunchHitstopDuration`. Receiver: `EnemyCharacter.canBeLaunched` (Brute prefab 0) and `EnemyLaunchSettings` (gravity 2, one bounce at 0.35, downed 0.5–0.9 s capped at 1.5 s, get-up 0.3 s, 3 juggles, tilt 75/90). `ReceiveDamage` → `TryBeginLaunch` → `LaunchedState` (Air → Bounce → Downed → GetUp). While not interruptible the state owns hits through `OnHitWhileLaunched` (juggle with lift, ground hits extend the lie-down); the get-up is interruptible (normal flinch). `ApplyStatusEffectSnapshot` defers crowd control until `OnLaunchFinished`. A launching kill throws the corpse (`EnemyMovement.Launch(..., endOnLanding: true)`); `DeathSequence` already waits for the ground. `EnemyMovement`: `Launch`, `SetLaunchVelocity`, `TryConsumeLanding` (impact speed from the step before contact), `EndLaunch`, `ReleaseLaunchToPhysics`, `CanBeLaunched`, launch-only gravity scale; knockback and voluntary movement are suspended while launched. Presenter: `PlayLaunched`, `PlayLaunchBounce`, `PlayDowned`, `PlayGetUp`, `SetBodyTilt` (Spine rotates the skeleton object around `tiltPivotHeight`, dropped to the floor when downed; Mecanim no-ops). The director treats launched bodies like leaping ones (`IsAirborne`). `LaunchedState` is registered by `GruntBrain` and `HyenaBrain`; `MeleeChaserBrain.IsDecisionLocked` and `EnemyBrain.IsForcedState` include it.
- **Ground check from the feet (first playtest fix).** Enemy roots sit at the body centre (the grunt root is ~1.3 u above the floor), and `EnemyMovement.CheckGrounded` cast 0.15 u down from the transform, so grunts were never grounded. The launch therefore never saw a landing (it timed out after `maxAirTime` with the tilted body hovering at capsule height) and `DeathSequence` always waited out its 3 s ground timeout. `CheckGrounded` now casts from `GetFeetPosition()` (bottom of the body collider bounds), ignoring triggers. `PatrolBehavior.IsLedgeAhead` and the grunt probe box use the feet / the centre accordingly. The Spine downed pose rests the body centre `tiltGroundClearance` (0.35) above the floor instead of half-sunk.
- **Get-up pacing (second playtest fix).** The lie-down was 0.5 to 0.9 s and the get-up snapped the tilt from 90 to 0 in 0.12 s while turning to face the player, which read as a flip straight to upright. Now `downedDurationRange` is 0.8 to 1.2 s (cap 2 s), `getUpDuration` is 0.45 s and the body rises over the whole get-up (`SetBodyTilt` takes a blend time; the Spine presenter derives a degrees-per-second rate from it), and the enemy turns to the player only once it is standing (`Finish`). `EnemyCharacter.ReceiveDamage` now calls `Perception.Alert()` before the damage resolves, so an unaware grunt acquires its target and `GruntBrain.HandleDamageResolved` can skip the alert beat before the launch starts; previously the alert began after the launch and the grunt never entered combat.
- **Stay horizontal while being hit (third playtest fix).** The user preferred the earlier, accidental behaviour: with landings undetected the grunt stayed in the air phase, every hit reset it as a juggle, and it stayed horizontal for as long as it was hit. With landings working, a hit during the get-up was a normal flinch (`CanBeInterrupted` was true there) and snapped the body upright into `StunnedState`. Now `LaunchedState.CanBeInterrupted` is always false: a hit while rising knocks the grunt back down for `knockDownAgainTime` (0.4 s), sharing the `downedMaxTotal` budget with ground hits; once the budget is spent the get-up has armor (damage, no reaction). Separately, a grunt killed while tilted had the Death clip (pelvis rotates about 95 degrees, it lays the body down by itself) added on top of the 75 to 90 degree tilt, standing the corpse on its head; `EnemySpineAnimationController.PlayDeath` now blends the tilt to 0 over the death clip. `EnemySensorLayer` resets its cached layer index on `SubsystemRegistration` (Unity analyzer UDR0001).
- **Launch tuning (fourth playtest).** The launch was slow and mostly vertical: (4, 9) at gravity 2 peaked ~2 u over ~0.9 s, and the grunt behind stopped it horizontally (enemy bodies collide). Now Sword step 3 is (9, 10) and Fist step 3 is (8, 9) at launch gravity 3.5 (peak ~1.5 u, ~5 u back, ~0.6 s). `EnemyLaunchSettings.passThroughEnemies` (on): `LaunchedState` calls `EnemyCharacter.SetEnemyBodyPassThrough`, which adds the Enemies layer to `excludeLayers` on the body colliders it did not already exclude and removes exactly those on exit (a corpse keeps its death exclusion). The bounce sends 0.55 of the impact speed back up under its own `bounceGravityScale` 2 (`EnemyMovement.SetLaunchGravityScale`), ~0.75 u and ~0.55 s instead of a 0.2 s twitch; a juggle restores the flight gravity, and `juggleLift` is 8. **Testing value:** `Grunt Stats.asset` health is 1000 (was 80); Service Floor grunts use `Grunt Stats Service Floor.asset`, unchanged. Put it back before a build.
- **Vertical launch (fifth playtest).** The user wants the finisher to go up, not sideways: Sword step 3 is now (2.5, 13) and Fist step 3 (2, 12) at launch gravity 3.5 (~2.5 u up, ~2 u back, ~0.75 s).
- **Combo stuck on the first hit (player, pre-existing).** The player attack clips play on the base Spine track (`attackOverwrite` is on in `Player_2.2`). When an attack ended and the locomotion name was unchanged (idle before and after), `PlayLocomotion` skipped, so the finished clip stayed current on the track. The next attack replacing it made Spine fire `Interrupt` for the OLD entry after `attackActive` was already true for the new one; `OnAttackInterrupted` then reported the new swing as interrupted, `WeaponManager.OnAttackInterrupted` cancelled it and `CombatState.OnAttackInterrupted` reset the combo to step 0. Spamming while standing still looped attack 1; moving between hits hid it. `SpineAnimationController` now only honours `Complete` / `Interrupt` from the entry that is `currentAttackEntry` (also stops a clip that is mixing out from ending the next swing early). Also fixed in `CombatState.TryBeginAttack`: `comboActive` was cleared before the air-continuation check read it, so a jump mid-combo always restarted the chain.
- **Fast launch, bounce on contact, patrol pacing (sixth playtest).** Sword step 3 is (2.5, 18), Fist step 3 (2, 17), launch gravity 6 (~2.7 u up, ~0.6 s). The bounce fired before the sprite reached the floor because the flying tilt rotated the sprite around its middle (`tiltPivotHeight`) above the upright capsule; the air tilt now uses the on-ground placement too, so the sprite's lowest point follows the capsule's feet. The bounce is small and quick again (restitution 0.3, `bounceGravityScale` 6, ~0.25 u, ~0.2 s). Patrol: `PatrolState.EndLeg` no longer turns to the next direction before the pause (it read as turn-then-stall); the grunt stops facing forward and turns when it walks off. `patrolEndPauseRange` is 0.4 to 1 s and `patrolLookBackChance` defaults to 0. Scene: the `Gun Prefab 1` instance was removed from `SANDBOX.unity` by a text edit (prefab-instance block and its `SceneRoots` entry; nothing else referenced it); SANDBOX also logs a pre-existing missing prefab, `Grunt Enemy` guid `e277ab05b058b0e4aac949aa5d972516`, not touched.
- **Launch tuning, seventh playtest.** Higher, faster, almost straight up: Sword step 3 (0.5, 25), Fist step 3 (0.4, 24), launch gravity 8 (~4 u up in ~0.32 s, down in ~0.64 s, ~0.3 u sideways). Bounce barely visible: restitution 0.1, horizontal keep 0.2, bounce gravity 8 (~0.04 u). `juggleLift` 12 to suit the heavier gravity. Tall launches can now reach ceilings in indoor rooms; physics stops them there.
- **Landing without a physics rebound (eighth playtest).** At 50 Hz a 25 u/s fall moves 0.5 u per step, so the body ended the step inside the floor and the solver pushed it out at up to `m_DefaultMaxDepenetrationVelocity` (10 u/s), a ~0.6 u rebound before the authored bounce. `EnemyMovement.TryLandThisStep` (launch only) raycasts the floor within this step's travel and sets the vertical velocity so the feet arrive on it, then reports the landing with the real impact speed. Because the authored bounce (~0.04 u) is now lower than the ground check's reach, `LaunchedState` goes Downed once a bounced body is grounded and no longer rising.
- **Ninth playtest: follow-up hits, combo window, flag mismatch.** The "very high bounce" was the player's follow-up hits: in the Air phase after the landing every hit was a juggle (lift was the larger of the hit's own knockback y and `juggleLift` 12, ~0.9 u). Now a hit after the first landing goes straight to Downed, a juggle before it uses a fixed `juggleLift` 6 (~0.25 u) and `juggleHorizontalScale` 0.15. `Player_2.2` `comboWindow` 0.2 to 0.45 s and `bufferDuration` 0.2 to 0.3 s. `SpineAnimationController.PlayAttackAnimation` no longer calls `ForceFinishAttack` when its `attackActive` disagrees with the weapon manager (that reported the NEW attack complete); it drops the stale clip silently. `FeedbackManager` keeps the pre-hit-stop time scale across overlapping hit-stops (a second one used to save 0 and restore 0, freezing the game). The ground/air sample, the empty fist air chain, the up-input threshold and the event-driven design below are unchanged.
- **Tenth playtest: still a big bounce, alert pause.** Not caused by follow-up hits, physics materials (none are bouncy), saved values (none), or other weapon assets (player fists use `Weapons/Fist.asset`, SANDBOX swords use `Weapons/Sword.asset`). `TryLandThisStep` used to leave the body arriving at the floor still moving at up to ~20 u/s downward; it now teleports the feet onto the floor (`rb.position`) with zero vertical speed. `EnemyLaunchSettings` gained `bounceEnabled` (off = straight to Downed), restitution 0.08, and `debugLog`, which logs launch velocity, apex, impact speed, expected and real bounce height per grunt. **If the bounce is still high in Play Mode, turn on Debug Log on the grunt and read the numbers before changing anything else.** Alert: a grunt that spots the player while in `PatrolState` skips `AlertState` and chases at once; idle guards keep a 0.15 to 0.25 s beat; `PackAlert` now runs on every first sighting.
- **Eleventh playtest: floor clipping, launch height.** The tilted sprite was placed with a fixed thickness guess (`tiltGroundClearance`), and the hurt pose is thicker, so it clipped into the floor on landing and while lying. `EnemySpineAnimationController.fitTiltedBodyToFloor` (on) samples the sprite's lowest rendered point relative to the enemy root while standing and grounded, and while tilted on the ground line moves the Spine object so `MeshRenderer.bounds.min.y` sits on that line (feedback form, so it converges whether bounds update immediately or a frame late; fades out below ~30 degrees). The jump had looked lower since the air tilt moved to the feet line (the sprite drew ~1 u lower on the same arc); Sword step 3 is now (0.5, 27) and Fist step 3 (0.4, 26), ~4.6 u.
- **Twelfth playtest: gap under the lying body.** The floor fit used the standing sprite's lowest point as the floor (the grunt's sprite origin sits ~0.05 local above the capsule bottom) and the renderer's box (over-reaches when rotated). Now the floor is the capsule bottom (`EnemyMovement.GetFeetPosition`, sampled relative to the root while standing), the lowest point is the lowest skeleton-mesh vertex in world space (`MeshFilter.sharedMesh.GetVertices` into a reused list, only while tilted), and `lyingFloorInset` (0.05 local, tunable live) lets rectangular image edges dip below the floor so the visible art touches. The lying pose is identical every launch, so one inset value holds.
- **Thirteenth playtest: knockdown on the authored fall.** The gap under the lying body persisted with the measured fit, while the corpse (Death clip, no tilt) lay flat. The collider is not involved: the capsule stays upright under the sprite in both cases and never moves the art. Now `EnemySpineAnimationController.PlayDowned` returns true and plays the Death clip, holding it at `downedHoldTime` (0.4 s: the grunt's bones finish at 0.38 s, the dead-face swap is at 0.48 s); `LaunchedState.EnterLyingPose` then blends the flight tilt to 0 over that fall (the same handover the corpse uses), so the lying pose is the animator's and rests on the floor. `PlayGetUp` drives the same entry's `TrackTime` backward over the get-up, then Idle. Knocked down again while rising falls forward from the current time; dying while down lets the clip run on to the dead face. `downedUsesDeathFall` off restores the tilted Hurt pose and the floor fit (`fitTiltedBodyToFloor`, `lyingFloorInset`), which still covers the flight. `EnemyAnimationPresenter.PlayDowned` now returns bool and gained `DownedFallSeconds`.
- **Fourteenth playtest: step clips, run flash after get-up.** Backward steps (back-off, flinch, shuffling away) played the forward walk because the measured locomotion only looked at speed. `EnemySpineAnimationController` now smooths the signed lane speed, compares it with `EnemyMovement.FacingDirection` (with a `directionSwitchSpeed` dead band), and in Hold / BackOff plays `walkForward` or `walkBackward` (both empty by default: fall back to the old clip; set the names once the clips exist). Dedicated step clips play at 1x at `stepWalkReferenceSpeed` (2.5 u/s, up to 1.5x); measured locomotion ignores knockback slides. After the get-up, `GruntBrain.EvaluateNextAction` (called from inside `LaunchedState`) now puts the grunt in `IdleState` for `getUpRecoverTime` (0.3 s) facing the player before deciding; previously it entered Chase at once and the next hit cut a run that had just started.
- **Fifteenth playtest: room for air attacks.** Higher and floatier: Sword step 3 (0.5, 20), Fist step 3 (0.4, 19.5), launch gravity 4 (~5.1 u peak in ~0.5 s, ~1 s in the air; the player's double jump reaches ~5 u). `juggleLift` 8 (~0.8 u, ~0.4 s more air per pre-landing hit). The bounce keeps its own gravity (8) and stays tiny.
- **Sixteenth playtest: launch cut short.** Every applied damage event while airborne went to `OnHitWhileLaunched`, including damage-over-time ticks (burn, shock from passive mods) and reaction-less hits, and a juggle *set* the vertical speed to `juggleLift` (and over the juggle cap set it to at most 0). A tick during the climb replaced the launch speed (20) with 8 and three of them stopped the climb; lowering `juggleLift` across earlier playtests made the launch look lower each time. Now `EnemyCharacter.ReceiveDamage` routes only non-tick hits with a reaction to the launch, a juggle lifts to `max(current rise, juggleLift)`, and over the cap the arc is left untouched (sideways shove only). Debug Log reports each in-air hit and its source. Launch raised: Sword step 3 (0.5, 22), Fist step 3 (0.4, 21.5), ~6.2 u at gravity 4.
- **Seventeenth playtest: height in units.** `EnemyLaunchSettings.apexHeight` (default 8 u above take-off) now sets the launch's upward speed as `sqrt(2 * g * gravityScale * apexHeight)` for launches and launched corpses; 0 falls back to the hit's upward knockback. The weapons' step-3 knockback y is therefore ignored while Apex Height is set (their x still sets the sideways drift). `debugLog` is on by default for this tuning pass (one line per phase); turn it off before shipping.
- **Eighteenth playtest: air kick spike, attack cancels.** New `HitReactionKind.Spike`: on a launched enemy in the air, `LaunchedState` sets the velocity to the hit's sideways speed (unscaled) plus a downward speed of `|knockback.y|` (never slower than it is already falling) and ends the juggle; on a grounded receiver `EnemyCharacter.ReceiveDamage` zeroes the y and treats it as a normal flinch. Sword `Attack_Air` (the air kick) now deals damage (multiplier 0 to 1: a zero-damage hit is never "applied" and so never reacts), knockback (4, 14), Spike. The fists have no air chain (`airSideCombo` is empty), so they have no air kick yet. Spike and Launch both use `launchHitstopDuration`. Attack cancels: `WeaponManager.TryCancelAttackForMovement` / `IsAttackCancelable`: an attack is committed until it connects (`PlayHitFeedback`) or until lead + `delayBeforeAttack` + `attackOpenWindow` passes, then a jump or dash cancels it (through `OnAttackInterrupted`, which resets the ground combo and clears a queued attack). `PlayerCharacter` buffers a jump or dash pressed earlier for 0.25 s and fires it when the swing becomes cancellable (waiting out hit-stop; a tap released before it fires is a short hop). Before this the attack's input lock dropped every jump press until the swing ended.
- **Nineteenth playtest: air attack never connected.** Sword `Attack_Air` had `hitRadius` 0 and `Player_2.2` `WeaponManager.sideRadius` is 0, so the hit check was a zero-size sphere; its `hitDelay` 0.2 opened the window at ~0.25 s while the 0.417 s clip at `weaponAttackTimeScale` 1.5 completed (and cancelled the execution) at ~0.33 s. Now hitRadius 1.2 and hitDelay 0.1, like the ground steps. Fists still have no air chain. Note the general rule this exposed: `hitDelay` is in gameplay seconds and is not scaled by the clip's time scale, and `OnAttackAnimationComplete` cancels a hit window that is still open.
- **Twentieth playtest: sword air attack reach.** Two more blockers besides the zero radius: the melee hit origin was computed once when the window opened (the air attack lunges at 8 u/s and the player falls, so the check was left behind; `RunMelee` now re-resolves it every iteration, which also helps lunging ground steps), and the 8 u apex sat at the edge of the player's reach (~8.3 u for the sword at the top of a double jump). `EnemyLaunchSettings` gained an apex hang (`apexHangSpeed` 4, `apexHangGravityScale` 1.5: ~0.55 s floating near the top; `EnemyMovement.SetLaunchHang`, off after a bounce or spike, back on after a juggle) and `apexHeight` defaults to 6.5 u; `LaunchUpSpeed` accounts for the hang so the apex stays exact (`LaunchReactionTests.LaunchReachesApexHeightIncludingTheHang`).
- **Stronger air kick.** Sword `Attack_Air` knockback (18, 22) (was 9 in the first pass; still not visible to the user), `spikeSkidKeep` 1.5 (range up to 2): ~4 u sideways in the air plus ~2.4 u of skid. After a spike the body falls under `spikeGravityScale` 7 (~0.22 s from a 6.5 u apex, ~2 u sideways), does not bounce, and on landing skids on with `spikeSkidKeep` (1) of its sideways speed through `EnemyMovement.ApplyKnockback` while the death-fall pose plays (~0.8 u more). `EnemyCharacter.HandleKnockbackEnd` now ignores a knockback that ends inside `LaunchedState`, otherwise the end of the skid ran the stun-complete path and pulled the grunt out of its downed pose.
- **Player jump.** `Player_2.2` `jumpForce` and `doubleJumpForce` 12 to 14 (about 36% higher per jump: roughly 5 u single, 10 u with the double jump, rough figures from the force and gravity multiplier, not measured), so the 6.5 u launch apex is in comfortable reach for air attacks.
- **Combo assessment.** `Player_2.2` had `comboWindow` 0.2 s and `bufferDuration` 0.2 s; the window only opens when the attack clip completes, so a press more than 0.2 s after a swing reset the chain. Structural issues: combo progress is driven by Spine `Complete` / `Interrupt` events and two flags (`WeaponManager.isAttacking`, `SpineAnimationController.attackActive`) kept in sync only by those events (`PlayAttackAnimation` calls `ForceFinishAttack` when they disagree, which completes the NEW attack); the ground/air chain is picked from one grounded sample at attack start (fists have an empty air chain, so an airborne press is dropped); an up input above 0.5 turns a side press into an Up attack, which resets the side chain; any player stun or dash resets the chain.
- **Verify in Play Mode (first pass done by the user: patrol and the launch flight work; the landing, get-up, keep-down, tuning, combo and later playtest changes above not yet seen):** player walks through idle and fighting grunts with no push; enemy hitboxes and perception still fire (sensor layer); grunts behind a blocked ally show Idle and brake; patrol with a scene-set distance pauses and looks back; approach from behind is unnoticed until 2 u, then the alert beat and the pack ripple; losing the player ends in a look-around; the sword finisher launches, bounces once, lies down, gets up, backs off; air hits juggle three times; a finisher kill sends the corpse flying; Brute only shoves. Also run `Validate Enemies`, `LaunchReactionTests` (new, 5 contract checks), `GruntTacticsTests`, `EnemyArchitectureTests`, `DamagePipelineTests`. Tune in the Inspector: tilt direction and `tiltPivotHeight` on the grunt skeleton, `EnemyLaunchSettings`, `rearRadius`, `patrolDistance` per placed grunt. Animator asks (none blocking): Walk, Alert, Knockdown / GetUp clips.

### Grunt group tactics: hold, vault, pressure (2026-10-23)

Design and phase plan: `GRUNT_BEHAVIOR_PLAN.md`. Phases 1–3 are implemented (code compiles in both assemblies via `dotnet build`); the prefab swap and Play Mode verification are pending.

- **`GruntBrain : MeleeChaserBrain`** (`Scripts/New Enemies/Grunt Enemy/GruntBrain.cs`) owns grunt policy the way `HyenaBrain` owns dodge/counter-dash. The base loop, Hyena, Brute, and `WaitForOpeningState` (still used by Robot) are unchanged. `GruntEnemy` now requires `GruntBrain`. `MeleeChaserBrain.IsAtAssignedDestination` became `protected`; nothing else in the base changed.
- **Prefab swap is an Editor step:** `Tools > JunkLite > Enemies > Migrate Grunt Prefab To GruntBrain` (`Editor/GruntBrainMigration.cs`) changes the component's `m_Script` reference in place, so the file id, every serialized value, the hitbox reference, and scene-instance overrides (Service Floor `pursuitRadius` 30) survive. `Migrate Selected To GruntBrain` does the same for selected scene objects with Undo. `EnemyArchitectureTests.GruntPrefabUsesGruntBrainOverTheReusableMeleeChaserLoop` and `Validate Enemies` fail until the migration has run.
- **States** (`Scripts/New Enemies/States/`): `HoldPositionState` (follows the director slot, shuffles within `paceAmplitude`, pauses, feints; replaces the frozen wait for grunts), `LeapState` (telegraph → kinematic arc → land; `CanBeInterrupted` only during the telegraph, a hit there cancels through `ILeaper.OnLeapCancelled`; no i-frames by default), `BackOffState` (backpedal to a brain-chosen distance facing the player, hold, report). New capabilities in `EnemyCapabilities.cs`: `IHoldPositioner`, `ILeaper`, `IBackOff`, all implemented by `GruntBrain` directly.
- **Director additions** (`EnemyEngagementDirector`, all additive): `TryGetLaneSnapshot` (side, queue index, counts on both sides, group pressure, quiet seconds, active attacker), `TryGetLaneNeighbors` (real bodies directly ahead/behind with comfort and hard spacing and their velocities; leaping enemies excluded; O(n), no sort), `NotifyAllyHit` (calls `IAllyHitListener.OnAllyHit(ally, placesBehind)` on every lane-mate behind a hit enemy), `TryGetBackSlot`, `GetBackOffLimit` (clamps a retreat against the next body in line), `SetYielding` (sorts a leaving enemy to the back of its side so the next one is promoted mid-leap), `SetQueueGap` (per-entry spacing; grunts ask for 0.5 so shuffling neighbours never touch; default stays 0.2 for Hyena), `TryReserveLeap` (one airborne grunt per group per `groupLeapCooldown`), `ReportHitTaken` / group `HitPressureWindow`, `SetAttackHandoffDelay`. The lease now also alternates **sides** when a ready attacker waits on the other side. `CanRequestAttack` accepts `HoldPositionState`.
- **Policy:** queue index 1 with an empty far side (`vaultMaxFarSideCount`, default 0 = strictly the second grunt), within `vaultMaxStartDistance`, player grounded and not rolling, clear path and ground and no enemy body at the landing point, per-grunt and group cooldowns, `vaultChance` → vault over the line to the far front slot plus `vaultOvershoot`. Front grunt at ≥ `backOffPressure` (2 hits in 2.5 s) → back off; at full pressure with an ally queued → backward leap with yielding, `fallBackCooldown`. Group pressure ≥ `groupWaryPressure` → shuffle away, hold further, no feints; no hits on the group for `boldAfterQuietSeconds` → shuffle in, hold closer, handoff delay 0.1 s.
- **Presentation:** `EnemyAnimationPresenter` gained virtual `SetLocomotionSpeed01`, `PlayLeapTelegraph`, `PlayLeapAir`, `PlayLeapLand` (no-ops in Mecanim, which already drives speed from `EnemyMovement`). The Spine presenter maps Hold/BackOff to idle and lets the states scale the walk clip (`minLocomotionTimeScale`), and plays `Jump_Start` / `Float` / `Jump_End` for leaps (new serialized names). The grunt skeleton has no Roll, Walk, or Backstep clip; swapping clip names needs no code.
- **Pressure** only counts `DamageResult.WasApplied` hits that are not tick damage (`HitPressureWindow`, ring buffer, no allocations). Per-instance variance (`chaseSpeedVariance`, `rhythmVariance`) and decision jitter live on the brain; `ChaseBehavior.SetSpeedMultiplier` is runtime-only and never touches the authored speed.
- **Playtest fixes (same day, after Sandbox feedback):**
  - *Grunts shoved each other forward.* Queued grunts walked to slots computed from the player, at randomized speeds, into the real body ahead; equal-mass rigidbodies then pushed it. Now every voluntary move in `ChaseState`, `HoldPositionState` and `BackOffState` passes through `ILaneSpacing` (implemented by `GruntBrain`, absent on other enemies so their chase is unchanged). It clamps the destination between "comfort gap behind the leader" and "contact gap in front of the follower" and caps speed at the neighbour's velocity plus `spacingGain` × remaining slack, so followers brake and match speed. The pure math is `LaneSpacingSolver` (EditMode-tested). Enemy–enemy collision stays on as a safety net; `HoldPositionState` also steps out of any overlap (knockback). `EnemyMovement.Velocity` was added for this.
  - *Vault aimed at where the player used to be.* `GruntBrain` now has **Pursue** (player moving along the lane faster than `plantedSpeed`) and **Engage** (planted, attacking or parrying), with `engageDelay` / `pursueDelay` hysteresis. Vaults, shuffling and feints only happen in Engage; in Pursue grunts chase in single file. During the crouch `LeapState` asks `ILeaper.ShouldAbortLeap` (player left Engage, moved `vaultAbortDistance`, rolled or jumped) and re-aims via `RefreshLeapDestination`; airborne, the landing slides toward the re-aimed point at `LeapMaxCorrectionSpeed`. Landing is computed from the player's current position (no slot query), at take-off ground height.
  - *Grunts behind did not react to hits.* A real hit calls `NotifyAllyHit`; each grunt behind schedules a flinch `placesBehind × rippleDelay` later (wave down the line), steps back `recoilDistance`, holds until `RecoilHoldUntil` (extended by every further hit in the combo, no re-flinch), then creeps back at `creepSpeed`. This is a phase of `HoldPositionState`, driven through `IHoldPositioner.TryConsumeRecoil`; a grunt still walking up switches to Hold to flinch. No per-frame cost when nobody is hit.
- **Not done / verify in Play Mode:** vault landing when the player side-swaps mid-arc (physics resolves the overlap), Service Floor doors (blockers are on `Default`, which the default `obstacleLayers` mask includes), the feel of `Run` at low time scale for shuffling, and whether 25 Rooftop grunts keep the director sort cheap at the 0.15 s decision cadence. Phase 4 items (ally-down flinch, parry respect, combo escape, commit check, barks) are not implemented.

### Playtest fixes: kill Y, death animation, renames (2026-10-20)

- **Kill Y:** Service Floor had no `DeathTrigger`. `[Gameplay]/Kill Y` is a 700×20×800 trigger slab (top at y = -30; basement floor is -10.5) that kills anything that clips through the floor. Other levels: add the same slab if they lack one.
- **Death animation:** once `PlayerState.IsAlive` is false, `SpineAnimationController` refuses every non-death play path (attack, forced override, locomotion, jump, landing, wall, double jump), so queued combo hits or late Spine events can no longer replace the death pose. `PlayerLifecycle.CompleteDeathPresentation` waits the death length in scaled time (matching the animation under hit-stop/slow-mo), capped at length + 5 s unscaled.
- **Service Floor basement:** `Wall_Basement_West/East` now reach the upper lane floor (y = 0.5) and are 1.5 thick; the old 1.14-unit gap above them led out of the level. All `Colliders` boxes use `Non Slip`.
  - **Update (2026-10-31):** the pit's west rim (`Crater/Rim_West`, art only) had no collider, so the player walked under the west floor.
  - `Colliders/Basement/Wall_Pit_West` (Wall layer, x 155–156, y -10 to 1.5, top flush with the lane) now closes it and is a grapple anchor, so the player can climb out west.
  - The chimney's east wall `Wall_Chimney_Rim` was already on the Wall layer. From the main pit, `Broken_Slab` hides it.
  - A stray solid box on `Room8_BasementExit` (x 147–155, y 2–9) was removed. It came from the "dressing pass 2" commit, turned on with the exit event after the collapse, and blocked the lane west of the hole on the way back.
- **Names:** player-facing text says "Server Room Key" / "Server Room door" and "KRF Porta Box". The Unity tag `Z Key` (`DoorAccessRule.requiredKeyTag`, `KeyPickup`) and scene object names are unchanged.

### Title menu and playtest build order (2026-10-14)

- Build order: `Menu` (0) → `SimulationCinematicDemo` → `Service Floor` → `EndCard` → `Rooftop Scene v2`. Index 0 is the title, so `GameManager.RestartGame` (pause menu "Return to title") lands on the menu. Index-based fallbacks (`ServiceElevator`, `Level0SequenceManager`) still reach EndCard from Service Floor; Sim → Service Floor and Rooftop/Service Floor → EndCard are set by scene name.
- `Menu.unity` → `Canvas/Main Menu` is an authored layout (CMA "Main menu" board: orange title band, Play + level select, Cassidy art from `New UI/Character/Cassidy_Full.png`). `MainMenuController` only binds the four buttons to scene names, selects Play for gamepad, and always loads through `GameManager.LoadLevel` (it spawns `Game Root` first on a cold start; see "Title menu scaling and loading screen", 2026-10-31). `Scene Settings` keeps `spawnPlayer` off. The old intro (VideoPlayer with a missing clip, `FadeoutSwirtch` any-key loader, `BLACK` fade panel) is disabled, not deleted.
- Terrain Holes is off on every URP asset (only `HIGH ASSET RENDER FEATURES` is used; quality levels have no override). No Terrain objects in build scenes.

### Grapple hook item, gamepad grapple, no interact in combat (2026-10-13)

- The grapple (and its wall jump) needs the `Grapple Hook` keyring item (`PlayerKeyring.GrappleHook`), not a drawn sword or Mod Combat. `PlayerSwordGrapple.HasGrappleHook` replaces `HasUsableSword`; the sword is only used for the thrown visual when one is drawn.
- Gamepad: hold LT (`GrappleAim` binding) to aim, right stick picks the direction (neutral = facing), X (`Attack`) throws, A jumps/kicks off the wall.
- Service Floor: the Brute's `ObjectiveOnDeath.grantKey` gives the hook; its `ObjectiveLink` plays Crow `ServiceFloor_UseGrapple`. `[Gameplay]/Grapple CyberBox` (5A, `requiredKeyTag` = Grapple Hook) holds a heal pickup.
- `PlayerCharacter.IsInCombat` (from `PlayerCombatTracker`) sets `GameInputManager.InteractBlocker`: Interact is ignored and the shared interact prompt hides while in combat.
- `PlayerCharacter.CanInteract` sets `GameInputManager.InteractAllowed` (2026-11-18): while she is airborne, jumping, wall sliding, attacking (`PlayerState` or `WeaponManager`), dashing, rolling, parrying, stunned, grabbed, input-locked or physics-overridden, the whole Interact press is dropped, room-exit doors (`OnProceed`) included. Before, E mid-jump at a `LaneEntryTrigger` froze her in the jump pose. Combat still doesn't block doors (see the room-exit rule below).
- Stale air flags self-heal (2026-11-18): `PlayerCharacter.UpdateAirborneStates` clears `IsJumping`/`IsFalling`/`IsWallSliding` once she is grounded and not rising (0.15 s after a jump starts), and `SpineAnimationController` treats a grounded Jump Start like the other air clips. A jump that never left the ground (into a wall, cut by a lock) never flipped grounded, so `SetGrounded` couldn't clear it and the pose froze.

## Objectives, door locks and keys (2026-10-13)

- **Objectives** are scene-local. `ObjectiveDefinition` (ScriptableObject) is read-only config; per-run completion lives on `ObjectiveTracker` (`[Gameplay]`, static `Instance`, duplicates remove only their own component). `Complete` is idempotent and raises `Changed` once. `ObjectiveLink` is the per-object "OBJECTIVE BASED" switch; producers (`HealPickUp` interact mode, `KeyPickup`, `ServiceElevator`, `ObjectiveOnDeath`) call `TryComplete` and stay silent once complete.
- **Door locks have owners.** `SlidingDoor.AddLock(owner)` / `RemoveLock(owner)`; `Locked` is true while any owner holds a lock. The serialized `locked` flag means "starts locked". `LaneEntryTrigger` and `DoorAccessRule` own separate locks on the same door. `DoorAccessRule` raises `SatisfiedChanged`; a `LaneEntryTrigger` gating that door suppresses its prompt and Interact until the rule is met.
- **Keys** are Unity tags held by `PlayerKeyring` on the player prefab (`Player_2.2`); kept across respawns within the run.
- **Free-move zones:** `ZMovementZone` toggles `Character2D5Controller.SetFreeRoam`. `LaneEntryTrigger.laneCamera` activates a vcam on snap (lane on a different axis). `FallRecoveryZone` returns the player to a lane point and deals damage through `DamageReceiverUtility`.
- **Missions tab:** `MissionsPageView` / `MissionRowView` bind to the tracker; `InventoryUI` uses an authored page when `missionsScreen` has a `MissionsPageView`, else the legacy placeholder. The authored prefab is still to be built.
- `SlidingDoor` opens for the player and for living enemies' non-trigger colliders (tracked per collider, pruned when dead/disabled); locks still win.
- `ObjectiveLink.completedDialogue` plays once on completion; if a dialogue is running it waits on a coroutine hosted by `DialogueManager` (the pickup is usually hidden right away).
- `ServiceElevator` ends a tracked level through `LevelGoal.Trigger()` (results screen → Continue), and loads directly only when no running `LevelStatsTracker`/`LevelGoal` exists. `LevelGoal.countSceneEnemiesForStats` gives non-KillAll levels an enemy total for grading. `EncounterStartTrigger` starts one referenced encounter on player entry. `LevelLaneTools.SnapToLane` snaps to the closest of all scene lane paths.
- `EncounterArchitectureTests`: 9 of 19 fail on 2026-10-13 (camera lock policy, edit-mode `Destroy`, existing-participant completion). These are in code this change did not touch; not yet checked against the previous commit.
- Tests: `ObjectiveSystemTests` (7), plus Damage (7), Lifecycle (4), Progression (28) pass. Play Mode check on Service Floor: health/Door_Entry, Z key, Room 10/12 doors, Z door → wing camera, 2A pit recovery, Brute objective → shaft door, elevator → EndCard.

## Editor spawning and first-contact stutters (2026-10-11)

- Reproduced through the actual F10 buttons and D input in Rooftop Play Mode with Unity's main-thread profiler. The baseline recorded an 81 ms frame around pickup entry (`ProximityRelay.OnTriggerEnter` 72 ms, including `DOTweenComponent.Awake` 67 ms) and a 101 ms frame around enemy detection (`EnemyPerception.OnTriggerEnter` 96 ms, including `SoundManager.LoadFMODSound` 91 ms). The audio source was **combat music**, started by `PlayerCombatTracker` -> `GameManager.OnCombatStarted`, not the attack-warning effect. An isolated experiment loading `nowhere_to_run_battle_theme_v1_KLICKAUD` took 103 ms and removed that detection stall.
- `GameRoot` initializes DOTween before scene load, retaining project settings. `GameManager.PlayLevelMusic` prepares the selected combat/fallback track as level music starts, instead of first decompressing the song from a perception callback. This moves work into startup and retains the existing music crossfade/resume behavior; audio import settings and scene assets are unchanged. A new music profile introduced later still needs preparation before its first combat transition.
- `PauseMenuDeveloperTools` resolves its bounded enemy/weapon/pickup prefab references when the console is built; spawn clicks reuse them. `EditorRuntimeDevToolsPanel` discovers world weapons at 4 Hz and immediately on commands/toggles, while continuing equipped-weapon/mod overrides each frame. No pooling or enemy reset lifecycle was introduced.
- `PerformanceOverlay` records F10 command duration/age, GC collection, audio loading, asset reads, corrected physics/animation/URP markers, and measured log-write time. Unsupported counters are -1. It labels delayed FrameTimingManager CPU/GPU values as context and excludes them from current-hitch attribution; allocation volume and draw-call count alone no longer assert a GC/GPU bottleneck. It no longer blindly skips frames after disk flushes, and consecutive 100 ms+ stalls bypass cooldown. Marker durations can overlap; these are candidates for timeline inspection, not an exhaustive profiler. See [Unity's timing-delay documentation](https://docs.unity3d.com/6000.3/Documentation/Manual/frame-timing-manager.html).
- Final production-code replay: combat track and tween runner were ready before movement; spawns took 0.9–4.1 ms, with training dummy 2.1 ms (baseline 29.7 ms). Editor asset caching also contributes to repeated-run spawn timings, so these are observations, not cold-machine guarantees. Neither original pickup nor music stall reappeared. A separate Timeline graph initialization remains (~19 ms inside a ~32 ms frame). The 0.5–2 second historical CSV outliers were not reproduced or conclusively attributed; Editor work and missing/misaligned old counters prevent treating all those rows as gameplay/GC stalls.
- Captures: `Logs/spawn-probe-before.txt`, `Logs/spawn-probe-after2.txt` (audio still unprepared), `Logs/spawn-probe-music-diagnosis.txt` (isolated music experiment), and `Logs/spawn-probe-final.txt` (production fix, no test preloading). The first `after` experiment over-sampled raw profiler names and caused measurement overhead; do not use its overall frame statistics. Temporary profiling helpers are removed after validation. No full build, scene save, asset-import change, or Inspector wiring is required.
- Regression checks: Unity compilation and all eleven damage/lifecycle EditMode checks pass (`Logs/performance-required-tests.json`). Live F10 checks verified immediate override application and cleanup across five world/equipped weapons; spawned weapons remain covered by the throttled discovery path.
- Logger validation: one explicitly labeled synthetic 80 ms wait inside a spawned enemy's perception callback produced an 89.4 ms frame. The CSV identified `Physics / trigger callbacks candidate`, reported 85.265 ms for physics (matching the raw Unity timeline), and associated the test command with the exact gameplay frame, age zero. This synthetic capture is `Logs/spawn-probe-validation.txt`; it is a diagnostic check, not a naturally occurring stall.

## Damage popup presentation (2026-10-11)

- `EnemyCharacter` forwards successful applied damage, `DamageRequest.Type` and `IsTickDamage` to the existing popup pool. Colors now communicate damage type: physical pale white, fire orange, electric blue, magic violet. Heavy hits retain their element color and grow; tick numbers are smaller and upright. Damage/status rules and health mutation are unchanged.
- `DamagePopup` uses the approved Play font/plain overlay, bold italic direct-hit digits, a subtle vertex-color highlight, a 0.16-second pop/settle, camera-relative rise and lateral separation, an opaque hold through 55% of its lifetime, and a smooth fade. Digit height follows the rendering camera's frustum with bounded world size; active labels continue facing the camera during turns. Fractional applied hits cannot round down to a misleading zero.
- `DamagePopupManager` exposes Damage Type Colors and Damage Typography & Motion settings. Existing serialized lifetime, speed, offsets and heavy-hit thresholds are retained. Runtime styling needs no asset or scene migration. XP labels reset gradient, font style, spacing and scale when reusing the same pool; each label returns to its bound pool owner. Duplicate managers remove only their own component.
- Validation: Unity runtime compilation succeeds; all eleven existing damage/lifecycle EditMode checks passed. Focused checks using the actual popup prefab passed for approved font/material, type colors, heavy-hit color, zoom sizing, facing, fractional ticks and damage/XP/pool reuse. Unity-rendered comparison visually reviewed: `Logs/damage-popup-preview.png`. No full build or scene save. The current Editor bridge forces code execution into Edit Mode, so real enemy hit propagation and animation timing still need an in-game visual check.

## Pulse Barrier arcs (2026-10-11)

- The current `PulseBarrierMod` asset uses `PulseBarrierVisualProfile` instead of its old sphere and explosion prefabs. `PulseBarrierMod` owns activation and cleanup through the existing execution context; shield HP, absorption, duration and cooldown rules remain on the existing systems.
- `PulseBarrierVisual` is a reusable player component. It fits six outer arc segments and two tilted segmented orbits to the player's collider, centers them on the current `BODY SPINE` renderer bounds (not the offset collision capsule), follows body rotation through camera turns, pulses on absorbed hits, and flickers at low shield health. Without a valid body renderer, its fallback center follows the player's local space. Early depletion scatters arcs and sparks; timed expiry contracts them. Cancellation, removal, mode exit, death and disable hide immediately. The brief natural end animation is cosmetic and does not extend the active timer or delay cooldown.
- The amplified presentation uses 0.18-wide ribbons with a broad luminous core, longer arc coverage, brighter cyan, stronger/longer hit pulses and larger sparks. Projected ellipse normals keep the orbit bands consistently thick. Sparks start at the outer ribbon edge, follow activation/hit/break expansion, and travel outward; mesh bounds include their full visible travel. This changes shader coverage and tuning, without adding meshes or render passes.
- One mesh/material draw contains 960 ribbon vertices plus 112 spark vertices. GPU animation uses per-renderer properties; there are no particle systems, extra cameras, screen copies, lights or per-frame geometry uploads. The same mesh and renderer are reused across activations. Materials are referenced by the profile on the mod asset for build inclusion.
- `Tools > JunkLite > VFX > Install Pulse Barrier Arcs` creates missing assets under `Assets/Game/VFX/Pulse Barrier/` and wires the existing mod, preserving authored profile settings. It saves only its material, profile and mod asset; no scene or player prefab wiring is needed.
- Validation: six focused `PulseBarrierVisualTests` and all eleven damage/lifecycle checks passed in the main Unity Editor. Rooftop Play Mode verified real mod activation, absorbed-hit health feedback, cancellation/active-timer cleanup/cooldown, mesh reuse and overflow break presentation. The final cyan ribbons were rendered on Cassidy through the project's URP renderer (`Logs/pulse-arcs-preview.png`); width was tuned for readability. No full build or target-hardware frame-time measurement was performed, and no scene was saved.

## Enemy burn presentation (2026-10-11)

- `EnemyCharacter.Awake` installs/binds `StatusEffectVisuals` on the enemy, using its authored `enemyVisual`. Existing enemy prefabs and scenes need no migration. An explicitly added presenter can override its profile, body renderers, flame anchor and scale.
- Gameplay remains on `StatusEffectHandler`. The presenter observes apply/refresh/remove and successful tick events; it queries `HasEffect(Burn)` on removal so independent burns keep their visuals until the last one ends. No damage timing, stacking or health mutation moved into presentation.
- Binding/enabling the presenter permanently retires the handler's old `burnVFX` for that runtime enemy: it stops and clears its particle hierarchy before the first burn, and prevents later activation. Disabling/removing the presenter does not restore that effect. Missing configuration logs a warning. Poison, electric and bleed visuals remain unchanged.
- A second overlapping effect was traced live in Rooftop to `StunnedState` enabling Grunt's `Debuff (1)` smoke/circles/sparks on hit-stun. The Grunt prefab's `MeleeChaserBrain.stun.stunVFXObject` reference is now empty; the old child remains inactive. Stun mechanics and other archetypes are unchanged. Verified all 14 Rooftop Grunts have no stun-particle reference; in the actual Editor's Play Mode, all 11 active Grunts retained burn presentation and entered StunnedState with zero active/playing particle systems, including after simulation. No scene was saved.
- `BurnRendererOverlay` adds a heat pass over the source SpriteRenderer or Spine MeshRenderer, shares the current animated mesh/atlas texture and never replaces source materials or modifies source property blocks. It follows sprite flips, sorting, visibility, Spine mesh-buffer swaps and submesh/material changes. The shader uses local body coordinates for noise, avoiding separate patterns on Spine atlas regions.
- Automatic burn renderer discovery prefers Spine body meshes and falls back to sprite bodies. `EnemyCharacter` explicitly excludes its attack-warning hierarchy. Emitter selection compares scaled body size, so large texture-space warning icons cannot acquire heat overlays or own/hide the embers. The heat and ember palette has been restored to the earlier orange values after the increased HDR brightness appeared yellow in gameplay; larger ember specks remain for gameplay-camera visibility.
- Follow-up validation in the main Editor: nine focused burn checks (including warning exclusion, scaled emitter choice, zero steady-state allocation and shader imports) and all eleven damage/lifecycle checks passed. Rooftop Play Mode checks confirmed Grunt and Hyena embers remain attached to their active Spine bodies with warnings hidden, and warning hierarchies contain no burn renderers when shown. Inventory player-portrait pointer enter/exit and controller selection also passed. The final live preview capture failed; the latest brighter appearance has not been visually reviewed at the gameplay camera.
- `BurnFlameVisual` reuses one 100-vertex mesh (five optional flame cards, twenty ember cards) per ignited enemy. Embers start throughout the fitted body bounds, drift outward/upward with varied lifetimes, shrink and fade. Motion uses shader time in body space. The default is bright orange body heat plus amber embers; larger flame tongues are disabled. There are no particles to simulate, lights, distortion passes or scene-wide searches. Assets/renderers are created on first ignition and reused until the presenter is destroyed; removal/death/disable hides them immediately. Active presentation uses cached lists and property blocks. This costs an extra heat draw per body submesh plus one shared flame/ember draw. Property blocks belong only to the overlay, preserving the source renderer's existing batching/flash behavior.
- `Assets/Game/Resources/Burn Visual Profile.asset` owns read-only strength, HDR heat color, tick pulse, flame settings and ember color/opacity/size/visibility. Flames and embers can be toggled separately. Its material references keep the shaders reachable in builds. `Tools > JunkLite > VFX > Install Burn Visual Assets` creates missing materials, profile and a 64x64 seamless noise texture via Unity, without editing scenes or enemy prefabs; rerunning retains authored settings.
- The initial scope is burn. Other statuses can add their own presentation to the same event boundary without changing their damage producers.
- Validation: first-party runtime and Editor code compile. All 25 focused cases pass (`StatusEffectVisualsTests`, `DamagePipelineTests`, `PlayerLifecycleConfigurationTests`) in an isolated Unity 6000.3.22f1 project, including refresh/reuse, independent burns, successful-tick-only pulses, legacy particle clearing before first application and suppression through reignition/presenter removal, independent flame/ember visibility, death/disable cleanup, sprite flips, Spine-style mesh/submesh swaps, wide-sprite flame fitting and zero managed allocations across 256 warmed-up presentation updates. The actual Grunt Spine data and dummy sprite were rendered with URP 17.3.0 and both new shaders; the revised orange heat/ember-only preview is `Logs/burn-preview.png`, results: `Logs/burn-tests.xml`. New asset/meta files were originally generated by Unity in that verification project and copied back (the profile's script assembly identifier was adjusted to the main project's `Assembly-CSharp`). No full build, authored scene save or target-level performance measurement was performed. In-level overlap, camera turns and encounter frame time still need Play Mode review.

Last reviewed: 2026-08-29

Reviewed branch: `4.7`

Baseline code commit: `46f3c34e` (`changes to player, enemies and base services`)

The current working tree contains the player/enemy separation, result-based damage pipeline, `WeaponManager` execution/motion extraction, focused mod-runtime cleanup, the explicit `V2.5` infrastructure migration, the focused player/UI lifecycle extractions, the player weapon-loadout extraction, the composed enemy-AI migration, encounter phases 1–4, and the audited unused-script cleanup described below.

## Purpose

This document is the source of truth for the architecture refactor. It records what is implemented, what still needs gameplay verification, and the next safe work order so development can continue from another computer or Codex task.

The goal is better modularity and easier feature development without building a framework larger than this game needs.

## Project Reality and Constraints

- JunkLite is a **single-player game**. Do not design combat, abilities, state, or managers around multiplayer authority or replication.
- The project uses Unity 6000 with URP.
- First-party gameplay code currently lives primarily under `Assets/Game/Scripts/`.
- Refactoring should focus on first-party scripts, prefabs, and ScriptableObject assets; targeted scene edits are allowed when requested by the user.
- Preserve scene layout, visuals, gameplay references, and unrelated overrides. Prefer scene-instance overrides over third-party asset modifications, and report any remaining Inspector work to the user.
- Unity should create `.meta` files where possible.

## Architectural Principles

1. Prefer composition for shared capabilities such as health, damage reception, teams, status effects, and targeting.
2. Keep player input/state and enemy AI/state separate. Their FSMs solve different problems and should remain separate.
3. Use inheritance only for genuine specialization. A small enemy-specific base is acceptable; a universal player/enemy character base is not useful here.
4. Use one authoritative damage entry point: producers submit `DamageRequest`, receivers return `DamageResult`, and producers react to the result.
5. Keep ScriptableObjects as immutable runtime configuration. Mutable cooldowns, charges, durability, VFX references, subscriptions, and execution flags belong to runtime instances/components.
6. Every long-running ability must have one owner and one cleanup path for completion, cancellation, player disable, mode exit, removal, and interruption.
7. Split managers only at concrete responsibility boundaries. Do not replace one large manager with many empty interfaces, service locators, or global event buses.
8. Optimize measured or obvious hotspots with caching, reusable buffers, and receiver deduplication. ECS and a universal ability graph are not currently justified.

## Executive Status

| Area | Status | Meaning |
|---|---|---|
| Player separation | Implemented, gameplay verification pending | `PlayerCharacter` no longer inherits the shared character base. |
| Enemy foundation | Implemented, gameplay verification pending | `EnemyCharacter` inherits the small enemy-only `EnemyBase`. |
| Damage request/result pipeline | Implemented | All first-party producers use `DamageRequest`/`DamageResult`; the legacy API is removed. |
| Weapon execution and damage migration | Implemented, gameplay verification pending | `WeaponManager` owns attack decisions/lifecycle while plain C# helpers own sequencing, attack motion, hit resolution, and damage delivery. |
| Ability/mod runtime architecture | Implemented, gameplay verification pending | Per-slot executions, cancellation cleanup, lifecycle separation, and composable player ability locks are in place. |
| Damage/lock EditMode tests | Passing | Unity 6000.3.22f1 passes all 7 focused tests. |
| Game root / level context | Migration implemented and validator passing; Play Mode verification pending | `V2.5` contains the reusable root and standalone level context without removing authored environment content. |
| Scene-local camera binding | Implemented, Play Mode verification pending | Core and trigger cameras use one cached registry and rebind to every spawned/respawned player. |
| Restart/loading transition | Timing fix implemented, Play Mode verification pending | Loading video and async scene loading now overlap; the obsolete serialized six-second activation delay is removed. |
| Player lifecycle extraction | Implemented, Play Mode verification pending | `PlayerLifecycle` owns player creation, identity, spawn selection, death, and soft respawn. Direct consumers no longer use player APIs on `GameManager`. |
| Game UI lifecycle extraction | Implemented, Play Mode verification pending | `GameUIManager` owns HUD, pause, game-over, loading UI, prefab configuration, instances, and state-driven visibility. |
| Player arm weapon | Implemented (2026-10-27), Play Mode verification pending | `PlayerArmament` owns the one current weapon (fists → blades), its authored held visual and ownership through `PlayerUpgrades`. No slots, no durability, no combat mode. |
| Composed enemy AI foundation | Implemented for all current first-party enemy prefabs, latest migrations need Play Mode verification | Grunt/Hyena are user-verified. Robot, Flying Dummy, Patrol Dummy, and Dummy now use the same composition boundary without forcing every archetype through the same brain. |
| Grunt group tactics | Code implemented and compiling; prefab migration and Play Mode verification pending | `GruntBrain` adds hold/pace, vault to the open side, hit-pressure retreat, and group mood on top of the engagement director. See the dated section at the top. |
| Encounter/wave progression | Phases 1–4 implemented; scene authoring, EditMode, and Play Mode verification pending | Scene-local waves, exact-once participant tracking, required-encounter level goals, explicit event-driven camera locks, cancellation semantics, validation, and the Level 0 legacy bridge are in place. |
| Full game/level manager cleanup | In progress | Player and UI lifecycle are extracted; `GameManager` retains global state, pause coordination, scene transitions, and music. |

## Implemented Architecture

### 1. Damage contracts and authoritative health mutation

`Assets/Game/Scripts/Character/DamageContracts.cs` defines:

- `DamageRequest`: requested amount, source, type, knockback, tick flag, and explicit defense/mitigation bypasses.
- `DamageOutcome`: `Applied`, `Blocked`, `Parried`, `Invulnerable`, `FriendlyFire`, `Dead`, and `Invalid`.
- `DamageResult`: requested damage, actual applied damage, outcome, and `WasApplied`.
- `IDamageReceiver`: the only first-party damage-receiver contract.
- `DamageReceiverUtility`: hierarchy-aware receiver resolution with no legacy fallback.

`Damageable` validates requests, applies armor mitigation, mutates health through `AttributeManager.ApplyDamage`, returns clamped applied damage, and emits `OnDamageResolved` only for applied damage.

The old `IDamageable`, `DamageInfo`, boolean `TakeDamage`, conversion helpers, fallback resolution, and legacy damage event have been removed. A source search on 2026-08-26 found no remaining first-party references.

Damage flow:

```text
weapon / hazard / ability / status / enemy attack
                         |
                         v
          IDamageReceiver.ReceiveDamage(request)
                         |
                         v
                    Damageable
          validation + mitigation + health mutation
                         |
                         v
                    DamageResult
                         |
            actor/producer-owned reactions
```

`Damageable` no longer applies generic hit-stun. Player and enemy actor code own stun, knockback, animation, VFX, audio, and other presentation reactions.

### 2. Player and enemy separation

`PlayerCharacter` inherits directly from `MonoBehaviour` and implements `IDamageReceiver` and `IGrabbable`. It owns player-specific input orchestration, defenses, damage reactions, death/respawn, grabbing, and presentation.

Player defense order is:

1. Request/source/team/alive validation.
2. Parry.
3. Invulnerability/capability state.
4. Shield absorption.
5. Armor mitigation and health mutation.
6. Player feedback, knockback, and non-tick hit-stun after applied non-lethal damage.

`EnemyBase` owns only enemy stats/attributes, damage binding, health/death lifecycle, healing, activation, and forced death. Enemy targeting, movement, FSM decisions, interruption, knockback, presentation, drops, and encounters remain enemy-specific.

The unused universal `CharacterBase` was deleted after confirming it had no inheritors, code consumers, or serialized references. Player and enemy lifecycle now use only their focused boundaries.

### 3. WeaponManager result-based damage migration

`WeaponManager` uses `DamageRequest`/`DamageResult` for melee, directional blast, piercing/non-piercing hitscan, single-target, and multi-target damage.

- `OnEnemyHit` publishes `DamageResult.AppliedDamage`.
- Hit VFX, hit-stop, recoil, melee durability, and hit events require `WasApplied`.
- Ranged durability remains consumed when a shot is fired.
- Piercing and area attacks deduplicate by resolved receiver instance.
- Target resolution and result consequences use a small internal helper without redesigning weapon definitions or attack detection.

### 4. Mod definitions, instances, and execution ownership

The mod system keeps the existing useful structure:

- `ModData`, `ActiveModData`, and `PassiveModData` are ScriptableObject definitions/configuration.
- `ModInstance` owns per-slot durability, capped charges, cooldown, and execution state.
- `ModManager` owns installed slots, activation, durability consumption, lifecycle dispatch, and combat-mode availability.
- `ModExecutionRunner` is a player-owned runtime component added automatically by `ModManager`; no scene or prefab edit is required.
- `ModExecutionContext` owns one activation's cleanup callbacks and player-control scope.

The runtime flow is:

```text
player input
    -> ModManager selects ModInstance
    -> ActiveModData validates configuration/state
    -> ModExecutionRunner starts per-instance execution
    -> concrete ability performs its unique behavior
    -> DamageRequest / DamageResult handles damage
    -> runner restores all owned state on completion or cancellation
```

`PulseBarrierMod`, `DontBlinkMod`, and `SocialDistanceMod` no longer store execution flags, player references, active VFX, or shield state in shared ScriptableObject assets. `EnergyWaveMod` uses the same execution path and no longer starts cooldown twice. `PhantomStrikeTracker` remains a per-player runtime component and now delegates execution/cancellation to the runner.

### 5. Explicit mod lifecycle

As of 2026-10-10, mod slot timers follow **active effect -> cooldown -> ready**. `ModInstance` holds active time and queues the full configured cooldown until both execution and any independent effect have ended. `ModExecutionContext.ShowActiveDuration` owns the display lifetime of coroutine abilities and clears it on completion/cancellation. Pulse Barrier uses shield duration (ending early on break), Social Distance uses pulse duration, and blink/slam sequences report their current remaining execution time. `EnergyWavePulse` owns its lifetime separately from the short casting lock and releases it on expiry, disable, or destruction. Instant abilities start cooldown immediately; zero-cooldown abilities return directly to their existing readiness/charge checks. HUD and inventory share a dark full-square timer background with a lighter overlay that clears radially clockwise and cyan ACTIVE / magenta COOLDOWN accents. The dark background keeps the numbers readable through the final fraction of either phase and disappears when timing ends. Both layers use the shared `ModCooldownStyle` asset. Overlay size, opacity, tint, wipe direction, labels, and ready feedback are Inspector-adjustable. No scene wiring is required.

The ambiguous `OnEquip`/`OnUnequip` callbacks were replaced with:

- `OnInstalled`: a runtime instance entered a slot.
- `OnRemoved`: a runtime instance left a slot.
- `OnCombatModeEntered`: an installed mod became enabled.
- `OnCombatModeExited`: an installed mod became disabled.

Entering or leaving Mod Combat no longer pretends to install or remove an item. Leaving combat mode, disabling the player, or explicitly removing a mod cancels its active execution through `ModExecutionRunner` before lifecycle teardown.

If an activation consumes the final durability point, the broken mod leaves its slot but that final successfully-started ability is allowed to finish. The runner still owns and cleans up that execution.

### 6. Composable player ability locks

`PlayerState` now provides disposable, owner-independent input-lock and damage-immunity leases. Multiple abilities can hold locks concurrently; releasing one lease cannot unlock the player while another lease is still active.

`ModExecutionContext.LockPlayerControl` composes these leases with reference-counted movement, physics-override, and rigidbody-kinematic ownership. It captures the previous controller/rigidbody state and restores it when the final ability scope releases.

This removes direct `SetInputLocked(false)`, `SetVulnerable(true)`, and hard-coded physics restoration from active mods. Existing non-mod systems can continue using the original state setters until they are reviewed separately.

### 7. Remaining damage producers migrated

These producers now use `DamageRequest`/`DamageResult`:

- `StatusEffectHandler` damage-over-time ticks.
- `EnergyWavePulse` initial and repeated damage.
- `DontBlinkMod` strike damage.
- `SocialDistanceMod` pulse damage.
- `PhantomStrikeTracker` slam damage.

Important behavior corrections included in the migration:

- Status tick events publish actual applied damage and reuse an expiry buffer instead of allocating a new list every frame.
- Social Distance and Phantom Strike deduplicate multi-collider targets and only spawn hit feedback for applied results.
- Energy Wave captures an enemy only after applied damage and restores the rigidbody/NavMeshAgent states that enemy had before capture.
- Fire and Electric status effects retain the player as their damage source; chained Electric application deduplicates multi-collider enemies.
- Phantom Strike resets charges from `OnDamageResolved` instead of the removed legacy event.
- `PlayerCharacter` caches `DamageShield` after it is first found instead of resolving it on every shielded hit.

### 8. Explicit game-root and level-context foundation

The redesigned scene boundary is two roots with different lifetimes:

- `Game Root` is the duplicate-safe persistent root. It owns `GameManager`, `PlayerLifecycle`, `GameUIManager`, `GameInputManager`, `PlayerCombatTracker`, the runtime gameplay canvas, and the event system.
- `Level Context` is a standalone scene-local root. It owns the level identity, whether a player should spawn, and explicit typed player spawn points.

`LevelContext` must not be nested under the persistent prefab. `GameRoot` temporarily detaches contexts found in an older prefab so unmigrated scenes remain usable, while the rebuild command removes that legacy nesting from the prefab entirely.

The `V2.5` spawn failure was traced to a duplicate-singleton race. The scene had a standalone `GameInputManager` while the composed `Game Root` also contained one. The duplicate path called `Destroy(gameObject)`, so depending on `Awake` order it could destroy the complete `Game Root`, including `GameManager`, before player spawning. Duplicate `GameInputManager`, `GameManager`, and `PlayerCombatTracker` instances now disable and remove only their own duplicate component, never the shared host object.

`Assets/Game/Editor/GameRootTrainingLevelMigration.cs` is now manual-only. It no longer uses `[InitializeOnLoad]` or silently edits a scene. The command:

`Tools > JunkLite > Systems > Rebuild`

does the following in one reviewed operation:

1. Rebuilds `Assets/Game/Prefabs/Manager/Game Root.prefab` without scene-local `LevelContext` data.
2. Removes obsolete player/bootstrap/input/UI infrastructure from `Assets/Game/Scenes/V2.5.unity`.
3. Installs exactly one persistent `Game Root` at the world origin.
4. Creates one standalone `Level Context` and preserves the authored spawn transform.
5. Preserves level geometry, cameras, enemies, pickups, and required supporting services such as audio, combat effects, projectiles, drops, and feedback.
6. Saves and validates the resulting scene.

`PlayerLifecycle` is now serialized on the reusable `Game Root` and owns the player prefab, current-player reference, typed spawn selection, death observation, lifecycle events, and delayed soft respawn. `GameUIManager` is also serialized on the root and owns all runtime UI prefab references, creation, instances, canvas discovery, loading presentation, and state-driven visibility. `GameManager` coordinates scene initialization but retains only global game state, pause coordination, scene transitions, and music. Hidden player and UI fields remain solely as compatibility bridges for old scenes that have not yet been rebuilt with the reusable prefab.

### 9. Scene-local camera ownership and player binding

`CameraManager` remains scene-local because Cinemachine rigs, blends, and trigger cameras belong to a level. It is not part of the persistent `Game Root`.

The original V2.5 camera failure was caused by a split configuration: the scene assigned `mainCamera`, but `ConnectToPlayer` only targeted the optional `cameraList`, which was empty. The main camera was prioritized without ever receiving the spawned player as its `TrackingTarget`.

The corrected flow is:

1. `PlayerLifecycle` spawns or revives the player and publishes `PlayerSpawned` once.
2. The scene-local `CameraManager` subscribes directly to that event and owns all camera response.
3. Main, spawn, death, and explicitly configured level cameras enter one cached, deduplicated registry.
4. Every registered camera is rebound to the current player on spawn and respawn.
5. A camera selected later by `CameraSwitchTrigger` registers and binds on demand.
6. Respawn prioritizes the configured spawn camera, falling back to main and then the first registered camera.

This uses explicit serialized references and small cached collections rather than repeated scene-wide camera searches. Follow-freeze state is retained when switching cameras, singleton duplicates remove only the duplicate component, and the manager cleans up both player and `PlayerLifecycle` event subscriptions when disabled.

The V2.5 validation command now requires exactly one scene-local `CameraManager`, exactly one `CinemachineBrain`, and a main camera reference belonging to the scene camera rig.

#### Camera layers, occlusion and transitions (2026-11-01)

- **Ownership.**
  - `CameraManager` is the only code that makes a vcam live. `CameraLayerStack<T>` (plain C#, `Scripts/Camera/`) resolves Cinematic > Zone > Lane.
  - API:
    - `SetLaneCamera(cam, blend?)` (the old `SetActiveCamera` alias, the Main/Death switch helpers and `SetPlayerTarget` were removed as unused).
    - `SetZoneCamera` / `ClearZoneCamera(cam, blend)`. Clearing only works for the owning camera.
    - `IDisposable PushCinematic(shot, blendIn, blendOut)`.
  - Zone cameras register and follow the player. Cinematic shots are never rebound by the manager.
  - Follow-freeze applies to the follow camera (zone, else lane), never to a shot.
- **Blends.**
  - `CinemachineCore.GetBlendOverride` returns the pending blend for the transition into the camera just made live.
  - `brain.DefaultBlend` is no longer mutated. `CameraSwitchTrigger` used to overwrite it permanently with its own blend duration. Now its duration applies only to its own turn, and other transitions use the brain's authored default.
  - Respawn is a cut plus `PreviousStateIsValid = false`.
- **Priority.** Cinemachine 3.1.4 `Prioritize()` only moves a camera to the top of its equal-priority peers, so all lane, zone and shot vcams must share one priority. Zone and shot cameras start inactive.
- **Death and respawn.**
  - Zone and Cinematic layers are cleared on `PlayerDied`, not on spawn, because subscriber order isn't guaranteed. Outstanding leases then become no-ops.
  - `CameraZone` re-applies itself (with a cut) on `PlayerSpawned` when the player spawns inside it. `CameraTransition` re-arms on `PlayerDied`.
- **Occlusion.**
  - `CameraOcclusionFader` (on the brain camera) does a `SphereCastNonAlloc` from the camera to the player collider center, about every 0.05 s unscaled, against the `CameraOcclusion` layer (index 19, collides with nothing).
  - It includes hits the camera starts inside, keeps a linger window, and makes no allocations after warm-up.
  - `CameraOccluder` either cuts away (ShadowsOnly) or swaps to one shared transparent Lit material with per-submesh property blocks. It restores the original materials and shadow mode exactly, including on disable.
  - The legacy per-wall `LEVEL/Fade.cs` is untouched.
  - While any occluder is hidden or fading, the fader turns `Camera.useOcclusionCulling` off (restored to its authored value afterwards). Baked Umbra data otherwise keeps culling the player and room behind a hidden static wall.
- **Zone extras.** `CameraZone.freeRoamOnly` keeps the zone live only while `Character2D5Controller.IsFreeRoaming`, polled in Update while the player is inside, so a lane snap hands back to the lane camera. `CameraZone.roomOccluders` are enabled only while the zone is live.
- **Door blockers are on the Wall layer** (`Door4_Sliding.prefab` → `Blocker`), so a closed door blocks enemy line of sight (`EnemyPerception.losBlockingLayers` = Ground + Wall). Before, a Room 1 Grunt that chased the player to `Door_Entry` kept seeing her through the locked door after a respawn at `Checkpoint_ServiceDoor`; combat stayed on, `PlayerCharacter.InteractBlocker` swallowed E, and the gate never unlocked. Open doors disable the blocker, so sight passes through them.
- **Harmless (0-damage) hits on the player.** `PlayerCharacter.ReceiveDamage` treats `Amount == 0` as a hit that lands: team validation (as 1), parry, i-frames, shield, `OnHurt`, hurt VFX/shake and `hitReactionResolver` all run, but `Damageable` is skipped, so health never changes. It returns `DamageResult.Applied(0, 0)`, whose `WasApplied` is false, so producers (lifesteal, durability, enemy hit VFX) still treat it as no damage. `Damageable` itself still rejects 0. Used by `Hyena EASY` (simulation demo practice enemy: melee and dash damage 0, contact shove 0 so the shove no longer calls damage).
- **Parry VFX.** `Parry Impact Sparks` has no start delay (it had 0.51 s, which slow motion stretched past the parry clip). `ParryHandler` no longer clones its inactive `Shockwave Parry` child each parry (an invisible copy per parry); it only toggles it. `Player_Cass`: `ShockWave2` distortion ×1.2, `Portal blue` size ×1.3 plus a flat `Portal Ring Ground` ring.
- **B+9 boss shortcut (works in builds).** `HotkeyTeleport` (`Scripts/LEVEL`) sits on `[Gameplay]/Spawn & Recovery/brute room spawn` in Service Floor. Pressing B and 9 together (keys are Inspector fields) moves the living player there through `HotkeyTeleport.Teleport` (snap to the nearest lane, sync corners, cut to the lane camera); the dev console's room buttons call the same method. It is not Editor-only, so it ships in builds; delete the component to remove it.
- **Prompt Zone.** `PromptZone` (`Scripts/INTERACTION`) + prefab `Prefabs/Interactables/Prompt Zone.prefab`: a trigger box (orange gizmo) that shows the existing `TutorialPromptHUD` entry `[systemButton] prompt` while the player is inside, counted by Player-tag contacts, hidden on exit, death and disable. `systemButton` is an `[InputActionPath]` string; `Editor/InputActionPathDrawer.cs` turns it into a dropdown of the `InputSystem_Actions` actions ("Map/Action"). Device switching stays in `TutorialPromptHUD` (unchanged). The zone creates one shared `PromptZoneHUD` instance on first use.
- **Dev console GIVE SERVICE KEY** (ROOMS tab) adds `PlayerKeyring.ZKey` ("Z Key"), which opens Room 3's Z Door.
- **Broken mods stay in their slot.** `ModManager` no longer nulls a slot when a mod hits 0 durability. `IsBroken` mods leave combat mode once (`OnCombatModeExited`), are skipped by hooks and activation, and are not re-entered by `Activate`, resize or `EquipModAt`/`EquipModAny`. They still occupy the slot until the player moves them to inventory (`UnequipMod` calls `OnRemoved`, no second exit). `ModSlotUI` tints the icon and toggles an optional `brokenBadge`.
- **Sliding door leaves are never Occluder Static either.** Baked (Umbra) occlusion treated the closed leaves as walls, so an open Z Door showed an empty, culled world (occlusion on = black doorway, off = the room). Cleared Occluder Static on all 38 leaves (as recorded prefab-instance overrides; a plain `SetStaticEditorFlags` is lost on the next domain reload or Play Mode), then rebaked occlusion (`Service Floor/OcclusionCullingData.asset`; Umbra only, lighting untouched). `CameraArchitectureValidation` reports a leaf that is Occluder Static. Rebake occlusion after any change to static flags in a scene. A closed door no longer hides the rooms behind it from the renderer; an `OcclusionPortal` on the door prefab would restore that if it ever matters.
- **Sliding door leaves are never Batching Static.** All 38 Service Floor leaves had it (frozen mesh); it was cleared, other flags untouched. `CameraArchitectureValidation` reports it. Inspector guides: `DOOR_CINEMATICS.md` (door with a camera shot) and `DOOR_PLAIN.md` (lane door, or E-exit without a shot).
- **E exit sequence (`LaneEntryTrigger.CoEnter`, every trigger).** On Interact (gate rule met) it takes a `PlayerState.AcquireInputLock` lease, optionally calls `CameraTransition.Play` (Start On = Script) and waits for `IsSettled` (`CameraManager.IsSettledOn`: live and not blending; bounded by `maxWait`), unlocks the gate, steps to the lane, then walks to `walkThrough` unless another owner still locks the door, then disposes the lease. It does not wait for `IsOpen`: the door opens only while the player is in its trigger, and an E-press at the far edge of the entry box stood outside it, so the old wait timed out and left her on this side (seen after respawn). The step ends in `SnapToLane` at its target, so it always finishes. `PlayerDied`, `PlayerSpawned` and `OnDisable` cancel it and release input. The transition still owns the shot (Arrival, death, max hold); a free-roaming player re-entering the trigger calls `CameraTransition.Release`, since a Script-mode shot never sees a retreat. Validate Cameras reports a trigger without `walkThrough`.
- **Lane step.** `LaneEntryTrigger` calls `Character2D5Controller.StepToLane` (eased walk under a physics-override lease, then `SnapToLane`). `SnapToLane`, `ResetToSpawnOrientation` and `OnDisable` cancel it.
- **Validation:** *Tools > JunkLite > Systems > Validate Cameras* (`Editor/CameraArchitectureValidation.cs`).
- **Tests:** `CameraLayerStackTests` (5) pass, and so do `MovementAndCameraRegressionTests` (21), `DamagePipelineTests` (7) and `PlayerLifecycleConfigurationTests` (4).
- **Still to check in Play Mode:**
  - Corner turns under a zone or shot.
  - Fade on lightmapped walls.
  - Death mid-shot.
  - Parry zoom during a shot.
- **Verified in Play Mode (Service Floor, Room 10 sample):** the transition holds through a gap between Start and Arrival, releases on arrival into the zone camera and on retreat back to the lane camera, and the occluder cuts away the near pier at the room entrance.
- **Verified in Play Mode (Rooms 0 and 3):** the Room 0 camera stops at x −16 (confiner), and the lane step hands back to `PosZCam` with a 1.5 s blend. In Room 3 free roam, `BackWall_B1_R` plus the Room 4 back-wall panels, monitors and props fade out and the player stays visible. They stay solid from the lane.
- **Verified in Play Mode (Room 0 → Room 1):** E does nothing until `Door_Entry`'s rule is met. Then input locks, the shot blends in and settles, the door opens, the player steps onto the lane and walks through to x −3.5, and input returns. The shot hands back to `PosZCam` when the player enters Arrival.
- **Scene state:** Service Floor has `CameraOcclusionFader` on `Cameras/CinemachineBrain`, plus under `[Gameplay]/Camera`:
  - `CameraOccluder_Room10_NearPier`, `CameraZone_Room10`, `CameraTransition_Room10`.
  - `CameraTransition_Room1` (a copy of the Room 10 transition; Start On = Script, played by `LaneEntryTrigger_Room0` on E, which walks the player to its `WalkThrough` child at x −3.5, just short of Arrival).
  - `CameraZone_Room3` (Free Roam Only, gates `CameraOccluder_Room3_BackWall_B1_R`: Fade, alpha 0).
  - `CameraZone_Room0` (user-tuned: Free Roam Only off, Rotation Composer plus `CinemachineConfiner3D` on its `Camera Bounds` child, Blend Out 1.5 s).

### 10. Restart and loading-transition timing

The original scene-restart coroutine played the entire loading video before it even called `LoadSceneAsync`, then held the loaded scene behind a serialized `debugLoadDelay` of six seconds. Restart duration was therefore video duration plus scene-loading duration plus an artificial delay, producing a visibly frozen loading frame before the player returned.

`GameManager.LoadLevelWithScreen` now starts the video and asynchronous scene load together. Scene activation waits until the scene is ready and the video is finished, so the two real operations overlap instead of accumulating. The debug delay field and its stale values were removed from both manager prefabs. Input remains disabled until `InitializeForNewScene` has refreshed level references and spawned the player.

### 11. Focused game UI lifecycle

`GameUIManager` owns the runtime HUD, pause menu, game-over screen, and loading screen without introducing a service locator or event bus. It subscribes directly to `GameManager.OnGameStateChanged` and `PlayerLifecycle.PlayerSpawned`, activates the HUD only for a live player in a player-enabled level, presents game over from global state, and restores HUD binding after soft respawn.

The reusable `Game Root` and legacy `Game Manager` prefabs both serialize the four UI prefabs on `GameUIManager`. The V2.5 rebuild command adds and migrates this component when necessary, and validation rejects a root with missing or incompatible UI prefabs. `GameManager` delegates scene UI initialization, loading begin/cancel, loading-video completion, and inventory-first pause handling through the focused UI owner.

The load-failure path now preserves the current player until Unity confirms the scene request is valid and restores the pause subscription if loading cannot start.

### 12. Player arm weapon (replaces the weapon loadout)

See the dated Phase 1 section at the top. `PlayerArmament` owns the single current `WeaponData`, the authored held visual and `WeaponChanged`; `WeaponManager` owns combat for `PlayerArmament.Current`. Weapons are permanent upgrades recorded in `PlayerUpgrades`; there are no slots, pickups-as-items, durability or combat mode.

### 13. Composed enemy-AI foundation

The first enemy architecture vertical slice now follows this rule:

> Sensors report facts. Brains make voluntary decisions. States execute actions. Character/combat systems may force interrupts.

The current ownership boundaries are:

| Part | Owns | Must not own |
|---|---|---|
| `EnemyCharacter` | Enemy identity, damage reactions, death, lifecycle, combat participation | Normal chase/attack/dodge decisions |
| `EnemyPerception` | Current single-player target, distance, collider tracking, LOS/reachability checks, target changes | FSM transitions or combat policy |
| `EnemyBrain` | Voluntary behavior selection and normal FSM transitions | Hitbox damage, physical movement implementation, animation playback |
| Enemy states | One action's enter/update/exit and completion | The next long-term behavior decision |
| `EnemyMovement` | Movement commands, facing, physics, knockback | Knowledge of concrete FSM state types |
| Serializable behaviors | Capability tuning and reusable mechanics such as melee/dash hitbox damage | Archetype-level decision policy |

Implemented details:

- `EnemyCharacter.Died` is exact-once and `Level 0 Sequence Manager` now tracks wave deaths through that lifecycle event instead of inspecting `DeadState`.
- On death, enemy body colliders immediately exclude the `Enemies` layer while retaining their existing world collision settings. Corpses can land and play their death animation without being pushed by other enemies; the existing delayed teardown still disables all colliders afterward.
- `EnemyPerception` replaces detection logic while `DetectionZone` remains a thin compatibility subclass, preserving existing prefab script references and serialized sensor fields.
- The sensor safely tracks multiple colliders for the single player, rejects dead targets, retains the existing optional LOS/reachability rules, and resets expanded pursuit radius when disabled.
- `EnemyMovement` no longer references `StateMachine` or `StunnedState`; states stop or command movement explicitly.
- `EnemyBrain` is the decision boundary. `MeleeChaserBrain` implements the reusable passive/patrol, chase, single-melee-action, and re-evaluation loop.
- `HyenaBrain` adds only Hyena policy: reactive dodge, optional counter-charge/dash, and whiff stun.
- `PatrolBehavior`, `ChaseBehavior`, `MeleeAttackBehavior`, `DodgeBehavior`, `ChargeBehavior`, `DashBehavior`, and `StunBehavior` provide capabilities to states through one composed provider. Melee and dash damage remain in the behavior that owns the hitbox rather than in the brain.
- `GruntEnemy`, `HyenaEnemy`, `RobotEnemy`, `FlyingDummy`, and `PatrolEnemy` are now thin identity/migration components. `DummyEnemy` additionally retains only its unique invincibility/health-reset damage options.
- `RobotBrain` owns the charge/dash/optional-grab/recovery policy. Its focused runtime capability owns Robot-specific dash-contact damage and grab selection while reusing patrol, charge, dash, grab, recovery, and universal action states.
- `FlyingFollowerBrain` owns only patrol/follow decisions. `FlyingHoverController` independently owns gravity, passive hover/height return, and death falling; it does not inspect the FSM.
- `PassiveEnemyBrain` supplies either permanent patrol or idle behavior for non-combat test enemies and intentionally ignores perception.
- Older scene-embedded enemies retain hidden legacy fields and receive a runtime brain/controller bridge, avoiding broad scene edits during migration.
- Grunt, all four Hyena variants, Robot Enemy, Flying Dummy, Patrol Dummy, and Dummy prefabs were migrated. No scene was edited.
- `Tools > JunkLite > Systems > Validate Enemies` validates all nine prefabs, including brain/controller type, perception where required, serialized ownership, attack hitboxes, passive settings, and reusable capabilities.

Deliberately deferred until this vertical slice is gameplay-proven:

- No generalized target/threat framework, service locator, AI event bus, or universal action graph was added.
- `EnemyType`, `EnemyConfig`, and a possible identity-only `EnemyDefinition` were not redesigned.
- Animation-presentation cleanup remains deferred. Encounter phases 1–4 are implemented; native scene authoring and gameplay verification remain.

### 14. Encounter and wave architecture — phases 1–4 implemented

The first implementation slice extracts one concrete responsibility from level-specific code:

> The sequence manager decides when a fight happens. The encounter decides which enemies belong to that fight and when the fight is finished.

This design is intentionally not a universal mission, quest, or sequencing framework. Before phases 1–2, the code demonstrated the need for the smaller boundary:

- `Level0SequenceManager` owned enemy configuration, instantiation, living counts, death subscriptions, tutorial reactions, and progression waits.
- `LevelGoal` separately finds enemies and subscribes to attribute death events, which duplicates ownership and does not naturally cover later runtime spawns.
- `CameraSwitchTrigger` can maintain a manual enemy list and poll health every frame while also reacting to `PlayerCombatTracker`.
- `PlayerCombatTracker` represents current aggression against the player. Losing aggro is not the same as defeating an encounter.
- `LevelStatsTracker` derives its expected total from the initially discovered enemies, while spawned enemies may appear later.

#### Final ownership decision

| Part | Owns | Must not own |
|---|---|---|
| `EncounterController` | Encounter state, sequential wave progression, participant registration, living-enemy tracking, completion, cancellation cleanup | Tutorial logic, dialogue, cameras, gates, music, loot, stats, enemy AI, or level victory |
| `EncounterWave` | Ordered scene-local participant entries and optional wave delay | Runtime tracking or reactions to completion |
| `EncounterEnemyEntry` | One explicit prefab spawn or one existing scene enemy | Both source modes at once |
| `Level0SequenceManager` | Tutorial order, parry prompt, Hyena reward, pickups, cinematics, and deciding when to start combat | Instantiating enemies, maintaining alive counts, or deciding wave completion |
| `LevelGoal` | Level-completion policy based on required encounters, zones, or manual objectives | Reconstructing encounter completion from enemy health/counts |
| `LevelStatsTracker` | Time and statistical totals | Encounter progression or level-completion policy |
| `PlayerCombatTracker` | Whether living enemies are currently engaging the player and the resulting combat presentation/music | Encounter or wave completion |
| Gates and camera triggers | Local presentation/gameplay response to an explicitly referenced encounter | Polling enemy health or inspecting enemy FSM states |
| `GameManager` / `LevelContext` | Their existing global-state and scene/player-configuration responsibilities | Individual encounter execution or wave state |

The encounter remains a normal scene-local component. It is not a singleton and does not publish through a global event bus.

#### Initial data model

Use scene-local serialized data on `EncounterController`; do not introduce `ScriptableObject` wave assets yet. Scene transforms make local configuration clearer, and no proven repeated wave template currently justifies another asset layer.

`EncounterState` begins with only externally meaningful states:

- `Idle`
- `Running`
- `Completed`
- `Cancelled`

Internal spawn and between-wave delays remain coroutine details rather than additional public states.

Each `EncounterWave` contains an ordered list of `EncounterEnemyEntry` objects and an optional non-negative delay before it begins. Waves run sequentially in v1; overlapping/reinforcement waves are deferred until a real encounter requires them.

Each `EncounterEnemyEntry` has an explicit source mode:

- `SpawnPrefab`: requires an `EnemyCharacter` prefab and a scene spawn transform.
- `ExistingEnemy`: requires one scene enemy reference and no prefab/spawn transform.

Use an enum plus validation rather than polymorphic serialization or an inheritance hierarchy. `OnValidate` and the encounter validator must reject or loudly report the following:

- Both prefab and existing-enemy fields assigned.
- The field required by the selected source mode missing.
- A prefab entry without a spawn transform.
- Duplicate existing enemies within or across waves.
- Negative delays.
- Null/invalid entries and encounters with no waves.

Existing scene enemies intended for a later wave should normally begin inactive. The controller registers and subscribes them before activation. Spawned prefabs are registered immediately after `Instantiate` and before control returns to gameplay; enemy prefabs must not kill themselves during `Awake` as part of the v1 lifecycle contract.

#### Runtime contract

`EncounterController` exposes:

- `State`
- `CurrentWaveIndex`
- `AliveEnemyCount`: the number of living enemies currently registered with the encounter, not a historical or configured total.
- `StartEncounter()`
- `CancelEncounter()`
- `UnregisterEnemy(EnemyCharacter enemy)` for an intentional scripted despawn that should stop blocking progression without being reported as a kill.
- A small coroutine convenience such as `WaitUntilFinished()` for sequence code. Events remain the authoritative notification mechanism for other consumers.

The public event surface in v1 is deliberately limited to events with known consumers:

- `EncounterStarted`
- `EnemyRegistered` — covers both newly spawned and existing scene participants.
- `EnemyDied`
- `EncounterCompleted`

Do not add public wave-started/completed, count-changed, preparing, paused, resumed, or cancellation events until a concrete UI/presentation consumer needs them. Callers already know when they invoke cancellation, and cancellation is not equivalent to successful completion.

Living participants are stored in a `HashSet<EnemyCharacter>`, never represented only by an integer. Registration subscribes to `EnemyCharacter.Died`. Death handling must first remove from the set; if removal fails, the duplicate callback is ignored. It then unsubscribes, publishes `EnemyDied`, and evaluates wave completion. `EncounterCompleted` is guarded and fires exactly once.

Runtime edge-case semantics are fixed as follows:

- `StartEncounter()` is valid only from `Idle`. Calling it while running, completed, or cancelled is a no-op with a development warning; it never silently restarts.
- Empty waves complete immediately and progression continues.
- Invalid entries log a clear warning, are skipped, and cannot deadlock the wave.
- An encounter containing no valid participants still publishes `EncounterStarted` followed by one `EncounterCompleted`.
- A partially invalid wave tracks its valid participants normally.
- A disabled enemy remains registered because temporary disabling is not death or removal.
- An enemy intentionally removed by script must use `UnregisterEnemy`; this does not publish `EnemyDied` or award a kill.
- The running progression loop defensively prunes actually destroyed Unity-null participants, logs a warning, and treats them as removed rather than killed so external `Destroy` cannot deadlock the encounter or inflate statistics.
- `CancelEncounter()` stops pending spawn/delay work, unsubscribes every participant, clears runtime tracking, enters `Cancelled`, and leaves participating enemies alive and independent. It does not kill, destroy, despawn, unlock gates, or publish `EncounterCompleted`.
- True reset/restart semantics are not part of v1. Respawning dead scene enemies, restoring health/AI, replaying callbacks, and resetting statistics require explicit product behavior and will only be added when encounter replay is needed.

#### Implementation phase 1 — encounter foundation (implemented, verification pending)

Focused first-party scripts now live under `Assets/Game/Scripts/Encounters/`:

1. `EncounterTypes.cs` containing the state/source enums and serializable `EncounterWave` / `EncounterEnemyEntry` data.
2. `EncounterController.cs` containing the runtime lifecycle, sequential-wave coroutine, set-based participant tracking, exact-once completion, cancellation, and validation.
3. `EncounterArchitectureTests.cs` and an editor validation entry for configuration and lifecycle contracts.

Do not add a singleton, factory abstraction, pooling interface, wave asset, mission graph, or generic action framework in this phase. Continue using `Instantiate`; pooling would require a separate enemy reset/activation contract and should be driven by profiling.

#### Implementation phase 2 — migrate the tutorial combat boundary (implemented, scene authoring pending)

`Level0SequenceManager` now has one explicit `EncounterController` reference. Its combat portion is:

```text
subscribe to encounter participant/death events
StartEncounter()
wait until the encounter reaches a terminal state
continue only when it completed successfully
unsubscribe
```

The tutorial subscribes to `EnemyRegistered` so it can listen for the first attack notification, and to `EnemyDied` so it can detect the tutorial Hyena and create/activate the mod reward. Those rules remain tutorial-owned and must never move into `EncounterController`.

**Tutorial teaching (Oct 2026).** The tutorial never pauses or freezes anything. It teaches through `TutorialPromptHUD` (Cassidy's optic HUD: key chip + label, labels follow the active device via `GameInputManager.GetBindingHint`/`OnInputDeviceChanged`). Each prompt stays until its condition is met and the coroutine waits on it.
- Parry gate: on `EnemyRegistered` for the Hyena the tutorial calls `EnemyCharacter.SetTutorialInvulnerable(true)`. `EnemyCharacter.ReceiveDamage` rejects non-bypass hits as `Invulnerable` before `Damageable`, so the single damage path is unchanged. The `F Parry` prompt appears on the first `OnAttackNotifyShown`. The gate clears on `ParryHandler.ParrySucceeded` (a real stage-1 parry against that Hyena), not on the button press. `SetTutorialFrozen` and `SetParryOnlyInputEnabled` remain available but are unused by Level 0.
- Inventory gates read `GameUIManager.PlayerHUD.IsInventoryOpen` (state, not toggle counts). The Hyena mod pickup has `WorldModPickup.autoEquip = false`, so it goes to the inventory and the player slots it (`ModManager.OnModSlotsChanged` + `FindEquippedMod`). The order is: weapon → combat mode → open inventory → slot mod → close → activate mod.
- Dialogue presentation is `DialogueBubbleView` (on the `DialogueManager` object). It gets speaker, side, accent and mood portrait from `DialogueSpeaker` SOs referenced by `DialogueLine.speaker`/`mood`. `DialogueManager` keeps the flow and only swaps its text target per line. The legacy panel is the fallback when no view is present. Parry no longer advances dialogue.
- Simulation levels set `PlayerCharacter.CannotDie`: hits still apply but are clamped so health stays at 1 or above (inside `PlayerCharacter.ReceiveDamage`, before `Damageable`). The end-glitch values on the shared Volume Profile are zeroed in `Level0SequenceManager.Awake`/`OnDestroy`, because a stopped coroutine never runs its `finally`.
- The intro Timeline must not start dialogue itself. The scene's `DialogueManager` SignalReceiver, which restarted the intro at the end of the reveal, was removed. The sequence manager owns every dialogue start.

For the two existing tutorial scenes, `enemyPrefabs` and `enemySpawnPoints` remain only as hidden migration fields. If no native encounter configuration is assigned, the sequence manager obtains/adds a local controller and converts paired legacy entries into one runtime wave. It emits a development warning whenever this bridge is used. Remove the bridge once both scenes have an explicitly authored encounter.

The sequence manager's manual `spawnedEnemies`, `enemiesAlive`, spawn/count/wait methods, and direct `EnemyCharacter.Died` subscription ownership are removed. The unused post-pickup enemy spawning method/fields were also removed after a source and serialized-scene audit found only null authored values. No scene was bulk-edited as part of the code extraction.

#### Implementation phase 3 — level goal and statistics (implemented, scene wiring pending)

`LevelGoal` now has an explicit `RequiredEncounters` mode. It subscribes to each unique assigned encounter, recognizes encounters that had already completed before binding, and completes only when every valid required encounter publishes or already holds successful completion. Empty configuration does not auto-complete, cancellation is not success, and null/duplicate assignments are reported by validation. The old scene-scan `KillAll`, `ReachZone`, and `Manual` modes remain compatible for levels not yet migrated.

Do not change statistics in the first encounter slice. `EnemyCharacter.HandleDeath` currently reports kills directly to `LevelStatsTracker`; also subscribing the tracker to `EncounterController.EnemyDied` would double-count. Once representative levels use encounters, choose one kill source deliberately. The preferred eventual direction is for a scene-configured stats consumer to observe `EnemyRegistered` and `EnemyDied`, after which the direct enemy-to-stats call can be removed. Until that migration is complete, preserve the existing universal kill path and keep encounter events out of statistics.

Level-goal completion and statistical enemy totals remain separate concepts. A required encounter can complete through an explicit scripted removal without that removal being counted as a kill.

#### Implementation phase 4 — event-driven gates and cameras (implemented, scene wiring pending)

`CameraSwitchTrigger` now exposes one explicit lock policy: `Encounter`, `GlobalCombat`, `None`, or the temporary legacy enemy-list path. Encounter policy references one `EncounterController`, locks on `EncounterStarted`, and unlocks only on `EncounterCompleted`. Old scenes deserialize to `LegacyAutomatic`, which resolves to their prior enemy-list intent when `enableEnemyLock` is set and otherwise to global combat, so scene migration can be incremental.

Cancellation is not interpreted as successful completion and does not unlock an encounter-bound trigger. Policy locking and the trigger's one-way lock are composed independently, preventing encounter completion or combat end from accidentally clearing a one-way lock. `PlayerCombatTracker` remains available for triggers intentionally representing global current-combat engagement, but a trigger no longer combines global combat and an enemy list implicitly.

If two or more unrelated gate types repeat identical encounter subscription logic, extract a small `EncounterGate` adapter then. Do not create it pre-emptively.

#### Validation and focused tests

The implementation is not complete until tests cover:

1. Multiple sequential waves advance and complete correctly.
2. Empty waves skip safely.
3. Null and invalid entries warn and do not block progression.
4. Spawned and existing scene enemies register through the same runtime path.
5. Duplicate registration is ignored.
6. Each `EnemyCharacter.Died` affects progression once.
7. `EncounterCompleted` fires exactly once.
8. An enemy dying immediately after registration is handled.
9. A destroyed-without-`Died` participant is pruned without awarding a kill or deadlocking.
10. A disabled participant remains tracked.
11. `UnregisterEnemy` removes a scripted participant without publishing a death.
12. Cancellation stops pending work, unsubscribes safely, leaves enemies alive, and never publishes completion.
13. Repeated `StartEncounter()` calls cannot duplicate waves or enemies.
14. `Level0SequenceManager` source no longer instantiates or manually counts enemies.
15. Tutorial parry and Hyena-reward reactions remain outside encounter code.
16. Gates and level goals no longer inspect enemy health or concrete FSM states after their migration phases.
17. A required-encounter goal completes only after every assigned encounter completes.
18. Encounter cancellation never completes a level goal or unlocks an encounter-bound camera trigger.
19. Camera triggers lock/unlock from encounter start/completion events.
20. Encounter completion cannot clear an independent one-way trigger lock.

#### Definition of complete

The encounter/wave architecture is structurally complete when:

- `EncounterController` alone knows which enemies participate in its fight and when its sequential waves finish.
- Existing and spawned participants follow one exact-once registration/death path.
- Empty, invalid, cancelled, disabled, and externally destroyed cases have the defined behavior above and cannot deadlock progression.
- `Level0SequenceManager` starts/waits for combat but neither instantiates nor counts enemies.
- Tutorial-specific parry, reward, pickup, dialogue, and cinematic logic remains tutorial-owned.
- `LevelGoal` consumes encounter completion rather than reconstructing it from kills.
- Gates react through encounter events rather than per-frame health polling.
- Statistics have one—and only one—kill-reporting source during every migration phase.
- The editor validator, focused EditMode tests, and tutorial/representative-level Play Mode checks pass.

Only after this definition is met should the project consider reusable wave assets, overlapping waves, encounter replay/reset, enemy pooling, or a more general objective system.

### 15. Audited unused-script cleanup

On 2026-08-28, a code-symbol and serialized-GUID audit removed ten first-party scripts that had no consumers anywhere under `Assets`:

- The superseded `CharacterBase`.
- Empty prototype `Item` and `Weapon` components.
- Unused `DropRateTable`, `ModEffectBase`, and `Items` crafting prototypes.
- Unused `ChargeStrikeSplitBehaviour` and `SpineEnemyMovement` enemy prototypes.
- The fully commented-out `TutorialManager` prototype.
- The unused `DashTiltEffect` prototype.

Their matching `.meta` files were removed with them. Runtime and editor assemblies compile with 0 errors after the deletion.

Legacy-looking scripts with active serialized consumers were deliberately retained. In particular, `DetectionZone`, `ActivateTestManager`, `TestManager`, `UIManager`, older level UI components, and scene-specific trigger scripts must not be deleted until their referenced scenes/prefabs are explicitly migrated or retired.

### 16. Brute boss (first boss) and grabber-owned grabs

- `Scripts/New Enemies/Brute/`: `BruteEnemy` (identity, charge armor, long stun when the dash is parried), `BruteBrain` (weighted Taunt+Attack / Charge+Dash with cooldowns, a close-range grab, and phase two at 50% HP via phase-aware capability wrappers; the serialized tuning is never mutated), `BruteGrabState` (warning, reach, hold, throw), and `BruteAnimationPresenter` (reuses the Enemy_3 clips by holding single frames; no Spine edits).
- **Armor:** while in `ChargeState`, `BruteEnemy.ReceiveDamage` returns `DamageOutcome.Blocked` and plays its own feedback (spark, `EnemySoundProfile.armorClank`, camera shake, flash, jitter).
- **`DamageRequest.Unparryable`** (set with `AsUnparryable()`): `PlayerCharacter` skips parry for these hits, while i-frames and shields still apply. Used by the Brute grab.
- **Grabs:** `GrabInfo.Anchor` (follow a bone) and `GrabInfo.HoldUntilReleased` let the grabber own the timing through `IGrabbable.ReleaseGrab` / `CancelGrab`. The Robot keeps the timed path. `BruteGrabState.Exit` always cancels a held grab, so stunning or killing the boss frees the player.
- **Optional `IMeleeLunge`:** `MeleeAttackState` glides toward the target during the swing. Enemies without it are unchanged.
- **Prefab:** `ENEMIES/Brute/Brute Boss.prefab` (with `Brute Stats.asset` and `Brute Sound.asset`). It is checked by Validate Enemies and `BruteBossTests`.
- **Verified in Play Mode (Service Floor):** armor blocks, charge → dash, a parried dash gives a 2.5 s stun, grab → hold → throw, stun mid-hold frees the player, phase two multipliers apply, 0 console errors. **Pending:** feel tuning, the clank clip, and a real player parry and dash-through.

## Verification Recorded

On 2026-08-26 with Unity 6000.3.22f1:

- Runtime and editor assemblies compiled successfully after the mod cleanup.
- Runtime and editor assemblies compile with 0 errors after the `V2.5` spawn, camera-binding, lifecycle, UI-lifecycle, and migration-tool changes. The wider project still reports pre-existing analyzer, obsolete-API, and unused-field warnings.
- `DamagePipelineTests` passed 7/7 in EditMode.
- `PlayerLifecycleConfigurationTests` passed 3/3 in EditMode before the UI extraction; one additional reusable-root UI configuration test is implemented and awaits an in-Editor rerun because Unity was open during the change.
- `Tools > JunkLite > Systems > Validate` passes with one configured `PlayerLifecycle` hosted by `Game Root`.
- The tests cover requested versus applied damage, rejection outcomes, defensive immunity, death/revive, idempotent attribute initialization, composable input locks, and composable damage-immunity locks.
- A source search found no `IDamageable`, `DamageInfo`, `TakeDamage`, `FromLegacy`, `ToLegacy`, or `OnDamaged` references in first-party gameplay scripts.

On 2026-08-27, a direct build of `Assembly-CSharp.csproj` completed with 0 errors after the lifecycle/UI extraction and editor-menu rename. Existing third-party, obsolete-API, analyzer, and unused-field warnings remain.

After the weapon-loadout extraction, direct runtime and editor assembly builds completed with 0 errors. Five focused `PlayerWeaponLoadoutTests` compile and cover equip, atomic replacement, swap/pickup pairing, break removal, and active-player-prefab configuration; they still require an in-Editor EditMode run.

The user subsequently confirmed the current tests pass and weapon pickup/break behavior works in Play Mode.

On 2026-08-27, after the enemy-AI vertical slice and interruption audit:

- `Assembly-CSharp-Editor.csproj` builds with 0 errors. Existing unrelated/third-party warnings remain.
- Five focused enemy architecture tests (eight generated cases) compile. They cover Grunt/Hyena prefab composition, composed capability resolution, exact-once death notification, and source guards preventing movement/Level 0 from depending on concrete enemy states.
- The enemy tests could not be executed through a second Unity batch process because the project is already open in Unity; run them from the open Editor before gameplay approval.

On 2026-08-27, after migrating the remaining active enemy prefabs:

- Direct runtime and editor assembly builds complete with 0 warnings and 0 errors when warning output is suppressed for the focused compile check.
- The architecture suite now contains nine focused tests producing fifteen cases. Added coverage checks Robot composition/runtime capabilities, Flying Dummy brain/hover separation, passive-dummy settings, and source guards that keep migrated identity classes free of decision FSMs.
- Robot, Flying Dummy, Patrol Dummy, and Dummy still require the in-Editor validator, EditMode tests, and focused Play Mode checks below. Grunt and Hyena behavior was already confirmed working by the user.

On 2026-08-28, after implementing encounter phases 1–2:

- `EncounterTypes` and the scene-local `EncounterController` implement explicit prefab/existing participant modes, sequential waves, set-based living tracking, exact-once death/completion, destroyed-participant pruning, scripted unregister, cancellation, and runtime/configuration warnings.
- `Level0SequenceManager` delegates spawning and completion to the encounter while retaining tutorial-owned parry and Hyena-reward reactions. The two existing tutorial scenes remain compatible through hidden legacy arrays and a warning-emitting runtime conversion bridge.
- The direct runtime and editor assembly builds complete with 0 errors. Existing unrelated/third-party warnings remain.
- `EncounterArchitectureTests` and `Tools > JunkLite > Systems > Validate Encounters` are implemented. The focused tests compile but still require an in-Editor EditMode run.
- No scene or prefab was changed. Unity generated the runtime encounter script `.meta` files; the Editor will generate metadata for the new validator/test files when it imports them.

On 2026-08-29, after implementing encounter phases 3–4:

- `LevelGoal.RequiredEncounters` consumes authoritative encounter completion and retains the old Kill-All path for unmigrated levels.
- `CameraSwitchTrigger` supports one explicit encounter/global/none/legacy lock policy. Encounter locks are event-driven, cancellation stays locked, and the independent one-way lock composes safely with policy state.
- The encounter validator now checks encounters, required-encounter goals, and camera lock configuration. Five focused consumer tests were added for aggregate completion, cancellation, start/completion locking, and one-way lock composition.
- Direct runtime and editor assembly builds complete with 0 errors. The new focused tests compile but still require an in-Editor EditMode run because the project was already open in Unity.
- No scene or prefab was changed. Native encounter, goal, and camera-trigger references must be authored with user review.

After the unused-script audit on the same date, the direct runtime and editor assembly builds completed with 0 errors. The audit checked both code symbols and script GUIDs across all assets before deletion; no scene, prefab, or ScriptableObject referenced a removed script.

No scene or prefab was changed for the mod-runtime or camera-binding cleanup. Unity generated only the `.meta` for the new mod runtime script.

## Known Gaps and Required Gameplay Verification

Automated tests cover contracts and lock composition, not animation/physics/VFX timing. Before adding more abilities, verify these paths in Play Mode:

1. Enter and leave Mod Combat repeatedly with active and passive mods installed.
2. Explicitly unequip an idle mod and a currently executing mod.
3. Consume the last durability point and confirm the final activation completes while the slot becomes empty.
4. Disable/kill the player during each active ability and confirm input, visibility, camera, physics, and VFX are restored.
5. Pulse Barrier: activation, absorbed hit, partial overflow, depletion, expiry, mode exit, and removal.
6. Don't Blink: no target, successful target, rejected damage, and target death during vanish.
7. Social Distance: multi-collider enemy, invulnerable enemy, pulse cancellation, and VFX cleanup.
8. Energy Wave: capture, repeated ticks, enemy death during drag, early pulse destruction, and restoration of previously disabled NavMesh/kinematic state.
9. Phantom Strike: charge gain/reset, successful slam, multi-collider AOE, camera reset, cancellation, and UI rebinding.
10. Fire, Electric, Lifesteal, and Pogo behavior after actual-applied-damage migration.

For the scene-local camera slice, verify initial spawn follow, death-camera switching, respawn snap, camera-switch triggers, follow freeze/unfreeze, zoom effects, and loading V2.5 repeatedly from another scene.

For the restart transition, verify that restart begins loading immediately, the video does not sit frozen for the former six-second delay, the scene activates cleanly, and player input/camera/UI are restored once.

For the focused UI lifecycle, verify that exactly one HUD, pause menu, game-over screen, and loading screen are created; pause/resume visibility is correct; an open inventory closes before the game pauses; death hides the HUD and shows game over; the game-over restart button revives at the primary spawn; HUD data rebinds; and a failed/invalid scene request restores UI and pause input.

For the player weapon loadout, verify pickup into either slot, replacing an occupied slot, dropping, drag/click swapping, melee and ranged holder visibility, entering/leaving Mod Combat, durability UI updates, last-hit break removal, automatic combat-mode exit when the final weapon breaks, and the Level 0 pickup tutorial.

For the enemy architecture, verify in Play Mode:

1. Run `Tools > JunkLite > Systems > Validate Enemies`, then run `EnemyArchitectureTests` in EditMode.
2. Grunt: detect the player, chase, stop at configured distance, perform one complete wind-up/swing/cooldown, and choose attack/chase again correctly.
3. Grunt: lose the player beyond pursuit range, move to the last known position, return to idle, and reacquire correctly.
4. Grunt: normal hitstun, knockback, parry stun, attack interruption, death VFX/drop, and exactly one death/wave decrement.
5. Hyena: patrol, detect/chase/melee, reactive dodge, successful counter-dash, missed-dash stun, target loss during actions, parry, and death.
6. Repeat the Hyena check on EASY, Blue, and Green so prefab-specific tuning and hitbox references are confirmed.
7. Confirm combat music/tracking and the Level 0 attack-warning freeze/death-wave flow still work without level code reading the enemy FSM.
8. Robot: patrol, detect, charge, dash damage, successful and failed grab rolls, throw, recovery, target loss during each action, knockback, parry recovery, death/drop, and reacquisition.
9. Flying Dummy: patrol at its authored height, detect/follow, stop near the player without repeatedly firing completion decisions, return to patrol height after target loss, accept knockback, and fall on death.
10. Patrol Dummy: patrol continuously and ignore player detection. Dummy: remain idle, preserve invincibility/health-reset settings, and complete normal death when configured as mortal.

The broader foundation still needs representative player/enemy/weapon gameplay verification. The migrated `V2.5` scene still needs visual and functional Play Mode approval.

For the encounter system, run `EncounterArchitectureTests`, validate a natively authored encounter, and verify both tutorial scenes first through the legacy bridge and then with explicit scene-local encounter configuration. Also wire one representative `LevelGoal` to `RequiredEncounters` and one `CameraSwitchTrigger` to the `Encounter` lock policy. Confirm sequential wave activation, tutorial attack/parry handling, Hyena reward creation, cancellation staying incomplete/locked, and successful continuation/unlock only after `EncounterCompleted`.

## What Should Be Done Next

### Gate 1: Play-test the completed combat/mod slice

Fix only regressions inside the implemented boundaries. Do not add another abstraction layer during verification.

### Gate 2: Harden the game-root migration workflow

1. Re-run `Tools > JunkLite > Systems > Rebuild` only when the training scene infrastructure needs to be regenerated.
2. Inspect the preserved authored content, enter Play Mode, and verify the player spawns at `Level Context/Player Spawn Point` and the main Cinemachine camera immediately follows it.
3. Run `Tools > JunkLite > Systems > Validate` after infrastructure changes.
4. Migrate one additional gameplay scene and one menu/non-gameplay scene with user review.
5. Retire legacy spawn/UI fallbacks only after all scenes use the new workflow.

### Gate 3: Verify the extracted player and UI lifecycles

The player lifecycle boundary has been extracted. In Play Mode, verify:

1. Player spawn at the `LevelContext` primary typed spawn and immediate camera/HUD binding.
2. Death presentation, `PlayerDied`, game-over state, and delayed soft respawn from the game-over button.
3. Camera, HUD, combat tracking, trigger state, enemies, and debug UI all rebind to the revived player.
4. Confirm the pause menu, game-over screen, and loading presentation are created once by `GameUIManager` and remain correct across restart and scene transitions.
5. Confirm a gameplay scene with `LevelContext.SpawnPlayer` disabled creates no player HUD while retaining pause/loading UI.

### Gate 4: Verify player weapon loadout

Completed according to the user's current test and pickup/break report. Keep the broader replacement/drop/swap checklist above for regression passes.

### Gate 5: Validate the composed enemy migration

Run the validator, focused tests, and Play Mode checklist above. Fix regressions inside the existing character/perception/brain/state/behavior/controller boundaries. Do not add `EnemyDefinition` until a concrete content requirement proves it is useful.

### Gate 6: Verify and author encounter consumers

Encounter phases 1–4 are implemented. Run `EncounterArchitectureTests` and `Tools > JunkLite > Systems > Validate Encounters`, then Play Mode-check the Level 0 combat boundary and the required-goal/camera-lock cases above. With user review, author one explicit scene-local encounter in each tutorial scene and migrate representative goals/triggers from compatibility modes. Remove the Level 0 legacy bridge and per-frame legacy enemy-list usage only after their serialized consumers are migrated. Keep enemy lifecycle behind `EnemyCharacter.Died`; do not introduce reset/replay, reusable wave assets, pooling, a global AI event bus, or a universal action graph.

### Weapon execution extraction boundary

`WeaponManager` remains the authority for attack eligibility, combo state, cancellation, and public combat events. Plain C# `WeaponAttackExecutor`, `WeaponAttackMotion`, `WeaponHitResolver`, and `WeaponDamageResolver` helpers own their focused operational work without adding prefab components or competing attack state. Stop this refactor here; only add another weapon abstraction when an authored weapon behavior proves the current definition/executor boundary insufficient.

## Performance Priorities

The current architecture does not need ECS or a broad pooling rewrite. Useful near-term work is:

- Keep AOE receiver deduplication and reusable physics buffers in frequently executed paths.
- Profile fixed-size overlap buffers for truncation before increasing them blindly.
- Keep scene-wide searches in initialization paths and cache the resulting references.
- Profile VFX/projectile pooling before expanding pooling infrastructure.

## Definition of Closed for the Current Combat/Mod Foundation

Structurally complete now:

- All first-party damage producers use `DamageRequest`/`DamageResult`.
- Downstream weapon/mod hit consumers receive actual applied damage.
- No damage producer directly edits health.
- Legacy damage contracts and events are removed.
- Damage resolution owns validation/math/state mutation; actors own reactions.
- Mod ScriptableObjects contain configuration, not per-player execution state.
- Executions have deterministic completion/cancellation cleanup.
- Mod installation and combat-mode lifecycles are distinct.
- Player ability locks compose correctly.
- Unity compiles and all 7 focused EditMode tests pass.

Still required before calling the slice gameplay-closed:

- Complete the Play Mode checklist above.
- Verify representative player, enemy, weapon, status, and mod prefabs in the Inspector.

## Continuation Prompt for a New Codex Task

> Read `ARCHITECTURE_HANDOFF.md` completely and inspect the current code before changing anything. JunkLite is single-player. The player/combat/lifecycle/loadout and focused weapon-execution work described here is implemented. The composed enemy architecture is implemented across Grunt, all Hyena variants, Robot, Flying Dummy, Patrol Dummy, and Dummy. Encounter phases 1–4 are implemented: `EncounterController` owns scene-local waves and participant lifecycle; `LevelGoal` consumes required encounter completion; `CameraSwitchTrigger` supports an explicit event-driven encounter lock; and `Level0SequenceManager` owns tutorial reactions/sequencing with a temporary legacy-array bridge. Run the enemy and encounter validators/tests, complete the Robot/Flying/passive and Level 0 Play Mode checklists, then author explicit encounter/goal/trigger references with user review and retire compatibility paths only after their consumers are migrated. Do not add reset/replay, reusable wave assets, pooling, networking architecture, a universal AI/ability graph, a service locator, or a broad manager rewrite.

## Synchronization Checklist

Before changing computers:

- Commit and push this handoff and its associated script changes.
- Note the active branch and Unity editor version.

On the other computer:

- Clone or pull branch `4.7` (or the branch containing this document).
- Open the project with Unity 6000.3.22f1.
- Open a new Codex task against the repository.
- Use the continuation prompt above.


## Sword grapple prototype (2026-10-09)

Implemented for the rooftop's existing `Player_2.2` prefab. Gameplay verification is pending.

### Controls and behavior

- (Updated 2026-10-27) Grappling needs the grapple hook item and a current arm weapon with `WeaponData.enablesSwordGrapple` (the blades). There is no combat mode or slot condition any more.
- Hold left or right Ctrl for mouse aiming in the current movement plane. Releasing Ctrl immediately hides the preview; a sword already fired continues travelling and pulling. Normal time and gravity continue while aiming in free movement.
- Cyan marks a valid wall anchor; red marks an invalid target or the range limit. The ray stops at the first solid blocker. The player's capsule must also have clearance along the route and at arrival.
- LMB throws the visual sword and rope, then pulls the player after an adjustable impact delay (default 0.1 seconds). The embedded sword and rope remain visible during the delay. On arrival the sword becomes available again and `Jump_Wall` plays once, retaining its final pose for the wall hold.
- Hold Ctrl and press LMB to chain to another point on the same wall or an opposite wall. The old hold stays active while aiming/throwing and during the impact delay as long as movement input points toward that wall. Releasing Ctrl cancels aiming and retains a directionally held wall. Releasing the wall direction during an already-fired chain drops the old hold but lets the new sword finish its flight/pull.
- Hold movement toward the wall (A for left, D for right) to remain attached at a fixed height. Neutral or away input drops the hold; pressing toward the wall again permits ordinary downward sliding, not automatic reattachment. Airborne contact while pressing toward a wall also permits sliding without needing a sword. Space from a grapple hold, or from nearby wall contact with a drawn sword, launches up and away even with a spent air jump. A short push-off window preserves outward speed before ordinary air steering resumes. During aiming/flight without a hold, Space cancels the grapple and attempts the usual ground/air jump.
- No grapple durability cost, time limit on holding, or damage immunity in this prototype. Combat, dash, parry, active mod activation, and loadout changes are blocked during the grapple transaction. Stun, death, disable, lost weapon/anchor, camera-axis reposition, or another movement owner cancels it.
- Pausing freezes the current transaction. Switching to another input map during unpaused gameplay cancels it.

### Ownership and tuning

- `PlayerSwordGrapple` owns Idle/Aiming/Flying/ImpactDelay/Pulling/Holding, the reserved weapon, and its composable movement/physics leases. It writes motion through `Character2D5Controller`, whose external reposition event cancels traversal before teleport/camera-plane changes.
- `SwordGrappleTargeting` shares the preview/throw validation; `SwordGrappleVisuals` is a prefab component instantiated once per player and reused for subsequent throws. No runtime weapon/pickup instance is thrown or recreated, preserving durability and mods.
- `PlayerState.IsWallAttached` drives animation separately from `IsGrappleActive`, so the pose remains while aiming from a hold. Existing serialized `wallSlide` animation fields are retained for the `Jump_Wall` clip, but the old wall-slide behavior/state is removed.
- `Assets/Game/Scripts/Player/Sword Grapple Settings.asset` is already referenced by the player prefab. Current values: range 10, throw speed 48, impact-to-pull delay 0.1 seconds, constant pull speed 22, clearance 0.025, minimum distance between chained anchors 1. Acceleration and distance-based easing were removed. Wall Contact Distance is 0.08, Wall Slide Speed 2, Wall Jump Away Speed 6, Wall Jump Up Speed 12 and Wall Jump Push Off Time 0.15 seconds. Speeds and distances use Unity world units. The visual prefab's `Sword Visual Length` is 1.25 (previously 1).
- The visual prefab uses `Sword Grapple Lines.mat` for aiming and a separate textured `Sword Grapple Rope.mat` for the deployed rope, both URP Particles/Unlit with depth testing. The flight defaults to the existing weapon icon; a dedicated character throw animation remains future presentation work.
- Current anchors are static, near-vertical colliders on the `Wall` layer (12), including triggers when `allowTriggerAnchors` is enabled (the default). Non-attachable triggers are ignored. Solid `Default`, `Ground`, `Wall`, `Damageable`, and `Enemies` colliders block targeting/travel. Floors, ceilings, dynamic/kinematic Rigidbody anchors, swinging ropes, and moving platforms are outside this prototype.
- The rooftop already has `Wall Collider` and `Wall Colliders` objects. To author additional anchors, assign suitable collision geometry to `Wall` and ensure the full player capsule can fit; render meshes alone cannot receive throws. No rooftop geometry/layout was changed for this feature.
- Unity was not available for asset import during this change. Only the new GUID metadata required to wire the component, settings, and material was authored; Unity generates metadata for the remaining new scripts/tests on import.

### Verification

- Runtime and focused test sources compile using the installed Unity 6000.3.22f1 Roslyn compiler and project references.
- Static checks confirm the generated input wrapper matches the input-actions JSON, the prefab/component/settings/material references are connected, and existing Sword data changes only by its grapple eligibility flag.
- `SwordGrappleTests` covers range/occlusion, capsule route/arrival clearance, both movement planes, trigger and Rigidbody exclusions, both weapon slots/broken weapons, chained travel, combat gating, durability preservation, independent lock cleanup, and prefab wiring.
- Test execution could not start because the open Unity editor owns the project lock. Run `SwordGrappleTests` in Window > General > Test Runner > EditMode after import. Also rerun `MovementAndCameraRegressionTests` and `PlayerWeaponLoadoutTests` for surrounding-system regressions.
- In Rooftop Scene v2 Play Mode, check: no-sword rejection; sword in either slot; cyan/red preview; same/opposite wall chains; wall pose lasting throughout hold/re-aim; Space release; obstacles entering during a pull; stun/death/respawn; pause/resume; and camera-turn triggers. Check both normal and Mod Combat mode, and confirm sword durability is unchanged by traversal but still consumed by combat hits.

### Grapple input/targeting correction (2026-10-09)

- Ctrl aiming now uses press/release events, with a held-state check to recover from a missed release. Release removes only the preview; it preserves an established wall hold or a throw already launched.
- LMB resolves the current pointer immediately and starts the flight transaction before the next physics step. It no longer relies on a previous frame's `HasValidAim` flag or a queued click that could be discarded when Ctrl is released.
- Gameplay targeting uses the Rigidbody position, while rope drawing uses the interpolated Transform. An isolated Unity regression exposed same-wall chaining failures when the rendered Transform lagged the physics body.
- Rejected throws now report a concrete reason and the first collider/layer hit in the Editor Console, prefixed `[Sword Grapple] Cannot throw`. Valid wall layers can still be rejected when a different solid collider is in front, the target is out of range, or the player's capsule cannot fit/reach it. Collision protection remains enabled.
- Validation: 15 focused cases executed successfully in an isolated Unity 6000.3.22f1 project using the actual compiled runtime, including real keyboard/mouse action callbacks, Ctrl release, flight/pull/hold, chaining, range/obstruction, weapon eligibility/durability, and lock cleanup. The asset-configuration test is excluded from that isolated project; prefab wiring is checked separately in the main project. This is not a full rooftop Play Mode test.
- A read-only sample of the rooftop's 79 native box colliders reproduced both valid anchors and red targets caused by clearance/other blocking colliders. Prefab/mesh geometry is outside that reduced scene sample; a live rejection log is needed to identify a particular red target in the complete scene.

### Rooftop red-target diagnosis (2026-10-09)

- The reported `Ceiling_Floor (53)` is nested in `Cyber Punk Room 1.prefab`. Its source has an enabled, non-trigger BoxCollider (local size `8.1, 6.2999988, 0.1000016`, center approximately zero), but both room instances in `Rooftop Scene v2` explicitly remove that component through prefab overrides. Changing the visible object's layer to Wall does not restore its removed collider.
- Recent Editor throw logs report no collision hit within the 10-unit range, or a hit on the Default-layer floor boxes owned by `Track 01 All Assets`. They do not report hitting the selected wall.
- Required scene authoring: outside Play Mode, restore only the removed BoxCollider on the intended `Ceiling_Floor (53)` instance, keep that collider's GameObject on Wall, and save the scene. Do not revert all room overrides or change the whole track to Wall. Aim at the wall's vertical face within 10 units with room for the player's capsule. Scene files were left unchanged in this diagnostic pass, following the user's scene-edit boundary. The user subsequently confirmed the collider works when non-trigger and needs to stay a trigger for other systems; the trigger-support update below supersedes the earlier non-trigger requirement.
- Fixed the separate `MissingReferenceException` on leaving Play Mode: grapple visual cleanup now tolerates the independent visual root being destroyed before the player. All 16 focused cases pass in the isolated Unity physics/input harness, including that destruction order. This does not replace a live rooftop check after restoring the wall collider.

### Trigger walls, one-shot attachment and editable rope (2026-10-09)

- Aiming and flight share a nearest-hit query combining solid blockers with attachable-layer trigger anchors. Other trigger volumes remain ignored. Capsule clearance and movement sweeps still test solid obstacles; this feature never changes a collider's trigger flag or global physics settings.
- `SpineAnimationController` now honors `Wall Attach Loop` (serialized `wallSlideLoop` for compatibility). It is off on `Player_2.2`. Each new attachment plays `Jump_Wall` once and retains its final pose; aiming while held reuses the same track entry. A new attachment after pulling plays it again. Animation name and playback speed remain editable on the player prefab.
- `Assets/Game/Prefabs/PLAYER/Grapple/Sword Grapple Visuals.prefab` owns the Aim, Target, Rope and Thrown Sword renderers. `Player_2.2` directly references it; the grapple settings asset also retains a fallback reference. It is instantiated lazily, unparented to avoid the player's facing/scale changes, reused and cleaned up with the player.
- Edit the Rope child's Line Renderer for width, color gradient, material and Texture Scale. Default width is 0.1, Texture Mode is Tile and X Texture Scale is 3 repeats per world unit. Runtime updates positions/visibility without overwriting these choices. Edit marker colors/radius on the root component; edit marker thickness on the Aim/Target renderers. Turn off `Use Weapon Icon` to supply your own thrown-sword sprite in the prefab.
- Rope assets are `Assets/Game/Prefabs/PLAYER/Grapple/Sword Grapple Rope.mat` and `Sword Grapple Rope.png`. The rope has its own material so changing its texture does not affect the cyan/red aim marker. The texture repeats horizontally, clamps vertically, uses alpha transparency and mipmaps, and has a 1024 import cap. Prefab/material/texture metadata was generated by Unity in the isolated authoring project; the prefab's script reference points to the first-party source component in this project.
- No scene changes or changes to the user's room-prefab edits were made in this update. Keep the intended wall collider enabled, on Wall, with Is Trigger on as required by the other systems.
- Validation: runtime and first-party Editor code compile with Unity's Roslyn compiler. All 21 focused tests pass in the isolated Unity physics/input/Spine harness: trigger anchors and chaining, ignored trigger volumes, solid occlusion, flight interception, one completion and the actual final keyed bone pose, restarting on a new attachment, prefab customization, and previous grapple regressions. Main-project asset references were checked separately; final rope appearance and gameplay feel still require Rooftop Play Mode review.

Rope texture generated with the built-in image generation tool. Final prompt:

> Create a production game texture: a seamless repeating horizontal strip of a single taut twisted three-strand rope for a Unity LineRenderer. The rope runs exactly left to right, fills the entire canvas width, and continues beyond both left and right edges with no end caps or knots. Neutral light warm gray/tan fiber, three clearly defined spiral strands and subtle thread detail, soft cylindrical shading across the vertical width, crisp readable silhouette. Transparent background above and below only, rope body occupies almost all image height (90%). Wide rectangular canvas aspect ratio about 4:1. Orthographic front view, no perspective, no drop shadow, no text, no labels, no scene, no extra objects. Left and right boundaries should tile continuously with matching rope strand phase. This will be a small tile repeatedly sampled along a moving gameplay rope, so favor regular even braid spacing and clean edge-to-edge tiling.

### Equipped sword and visual integration correction (2026-10-09)

- Grappling now requires `WeaponManager.IsModCombat` and an active, unbroken grapple-enabled melee weapon in the player's own equipped hierarchy and loadout. Keeping a sword in a holstered slot is insufficient. Combat-mode changes are observed alongside equipment changes; a forced holster or lost/broken sword cancels traversal and releases its locks. Temporarily hiding the held sword renderer during flight does not count as unequipping it.
- `Player_2.2` now directly serializes the visual prefab on `PlayerSwordGrapple`. The settings asset reference is a fallback for other player prefabs. `EnsureVisuals` validates renderer bindings, creates/activates the instance, and restores a destroyed/disabled instance during an active grapple. Missing visual configuration reports an error and blocks traversal instead of silently allowing an invisible grapple.
- Visuals use the Player object layer and Player sorting layer (order 12), and dynamic occlusion culling is disabled on their renderers. They retain ordinary material depth testing and physical target clipping. Position counts/world-space geometry are initialized explicitly; user-authored width, material, tiling and color choices are retained.
- Validation: 24 focused Unity/Spine/input cases pass, including missing/holstered/detached sword rejection, forced holster cancellation and recovery of the aim, rope and sword presentation. Runtime and first-party Editor code compile. The exact visual prefab, materials, rope texture and actual sword icon also render successfully in an isolated Unity 6000.3.22f1 / URP 17.3.0 GPU check, with a camera restricted to the Player layer; aim and flight screenshots are in `Temp/GrappleVisualCheck/`.
- The reported missing visuals could not be reproduced by importing/rendering the assets in isolation. The integration changes cover missing/stale instances and rendering membership, but a live Rooftop check is still required after restarting Play Mode so the existing player is respawned with its new prefab reference. No scene or room-prefab edits were made.

### Wall alignment and grapple timing refinement (2026-10-09)

- Wall clearance was 0.1 world units, and arrival could permanently stop up to another 0.06 units short. Clearance is now 0.025. The hold keeps the calculated destination instead of the early arrival position and settles there through collision-swept movement. Arrival Distance still controls when the attach pose starts. No teleport or collision bypass is used.
- The hand-height offset now follows the wall tangent on supported sloped walls, so it does not add/remove capsule clearance depending on slope direction. The remaining clearance is measured from the player capsule to the wall collider, not between visible meshes. If the rendered pose still has a larger gap, inspect the wall collider's face against its mesh and the player capsule against the final `Jump_Wall` pose; these authored shapes were not changed. The production player capsule has radius 0.35, root scale 1.1 and an offset center.
- Throw Speed increased from 40 to 48, Pull Speed from 16 to 19 and Pull Acceleration from 65 to 78. Sword Visual Length increased from 1 to 1.25 on the visual prefab. These remain Inspector-editable; no new wiring is required.
- `Impact To Pull Delay` on the settings asset defaults to 0.1 seconds; zero starts pulling immediately. The fixed-time countdown pauses with gameplay. Free movement/gravity continues until the pull starts; a chained grapple retains the existing wall hold. The route is revalidated after the delay, and a missing/moved anchor or new obstacle cannot pull the player through geometry. Sword/rope rendering includes the delay phase, while releasing Ctrl still hides only the aim preview.
- Validation: all 34 focused cases pass in the isolated Unity physics/input/Spine harness using the updated runtime. New cases cover both slope directions, production-size/offset capsules facing either wall with solid and trigger anchors, delayed/zero-delay pulls, pause, impact visuals, new blockers, and retaining the old hold when a chained anchor disappears. This checks physics queries and manually stepped grapple motion; the final pose/mesh alignment and gameplay feel still need Rooftop Play Mode review. No full build or scene changes were made.

### Directional wall holding, instant pull and wall-pose alignment (2026-10-09)

- `PlayerSwordGrapple` now applies the configured Pull Speed immediately, with no acceleration ramp or proximity slowdown. Only the final step is shortened to avoid overshooting, and solid collision sweeps can shorten/block travel. Removed the unused Pull Acceleration and Slowdown Distance Inspector fields; user tuning now has one speed authority.
- Holding requires raw movement input toward the held wall. Intent is read independently of the grapple's movement lock, which otherwise clears controller movement input. Neutral/away input releases the hold and its leases. Arrival without the correct directional input does not retain a hold. A pending chained sword continues if the old wall is released.
- `Character2D5Controller` owns ordinary wall-contact sliding and jump velocity, configured by the existing grapple component/settings. Static Wall trigger anchors remain supported. Nearby contact plus directional input stops horizontal penetration and allows rising motion or downward sliding; grounded, stunned, locked, dashed, rolling and grapple-owned movement do not slide. Releasing direction returns to normal gravity. `PlayerState.IsWallSliding` is separate from `IsWallAttached`; Spine/Animator/audio consumers handle both without turning a slide into a grapple hold.
- Space from a hold launches up and away, emits the usual jump event, and restores an air jump. The configurable push-off interval prevents held input from immediately cancelling outward speed. Wall jumps from ordinary contact still require a drawn, eligible sword; sliding itself does not. Jump input is gated by pause and player jump capability. Existing control interruption clears the push-off state.
- Measured the actual `Cas.json` final `Jump_Wall` pose using Spine in isolated Unity (scale 0.02). Its foremost hand mesh vertex is approximately x=0.0991 in skeleton space; the prefab's BODY SPINE offset is -0.247. At root scale 1.1, compared with capsule center x=-0.17522341, radius 0.35 and clearance 0.025, the hand is about 0.38 world units behind the target wall. This explains a visible gap even when the wall collider matches the mesh.
- Added `Wall Pose Forward Offset` on `SpineAnimationController`, authored to 0.345 local units on `Player_2.2`. It moves only the child Spine artwork during hold/slide, mirrors with facing, and restores on release/disable; the physics capsule stays outside the wall. This is independently adjustable for pose/skin art changes. The cyan wire box drawn by `LedgeDetection` is its trigger bounds, not a wall-hook distance gizmo. Wall Clearance remains the physical capsule-to-wall gap; Wall Contact Distance is only the ordinary-contact probe range.
- Validation: 46 focused grapple/wall cases and all 13 existing movement/camera regression cases pass in the isolated Unity harness against the compiled first-party runtime. This includes real input callbacks, both movement planes, solid/trigger walls, unchanged holding height, release/repress sliding, no-sword sliding, constant speed at pull start and near arrival, spent-air-jump push-off, chain release, and artwork-only offset cleanup. No full build or scene edits. Final visual alignment and movement feel still need a Rooftop Play Mode check after reimport/respawn.

### Held-Ctrl chaining and pull-speed adjustment (2026-10-09)

- On reaching/returning to a valid directional wall hold, `PlayerSwordGrapple` now reads the current Grapple Aim action and resumes aiming while Ctrl remains held. Releasing and pressing Ctrl again is no longer required. The same check runs before consuming LMB so a follow-up click arriving before Update can still start the next throw.
- Resuming requires enabled gameplay input, an unpaused game, a usable equipped sword, a valid wall anchor and directional input toward that wall. A Ctrl release during flight/pulling keeps the preview hidden at arrival. The change does not restart aiming from Idle after cancellation.
- Pull Speed increased from 19 to 22 in both the settings asset and class default. It remains constant-speed movement without an acceleration ramp.
- Validation: all 50 focused grapple/wall tests pass in isolated Unity, including actual keyboard/mouse callbacks for both Ctrl keys, preview restoration, chaining without a new Ctrl press, clicking before Update, and releasing Ctrl before arrival. Test setup now preserves/restores temporary default Input System settings safely across multiple cases. Runtime compilation passed; no full build or scene edits.

### Grapple aiming presentation refresh (2026-10-09)

- Replaced the plain circle/solid-line presentation with cyan corner brackets, a bright central diamond for valid targets, a coral X for invalid targets, a faint inner ring and a lighter guide line with animated directional dashes. Shape and color both communicate validity. A short contracting pulse plays when aiming begins or a target becomes valid; animation uses scaled gameplay time.
- The marker faces the camera and uses a 22-pixel radius by default, constrained to 0.1–0.65 world units to keep it readable across camera zooms. `Scale Marker With Camera`, `Reticle Pixel Radius` and `World Radius Limits` control this; `Reticle Radius` is the fallback when camera scaling is disabled. The guide stops before the marker so it does not cross through the status glyph. Physics still determines the actual endpoint/range/blocker.
- All appearance is authored on `Assets/Game/Prefabs/PLAYER/Grapple/Sword Grapple Visuals.prefab`: root colors, marker size, bracket thickness, focus pulse, guide opacity, dash length/spacing/travel speed and maximum dash count. The new `Aim Details` child supplies its mesh renderer material and sorting, using the existing URP line material. Aim and Target line widths are 0.011 and 0.012; rope/sword styling is preserved.
- `SwordGrappleVisuals` reuses one dynamic mesh and preallocated geometry buffers for the decorative strokes, bounded to 48 dashes by default. Dark backing strokes improve contrast. The details hide with Ctrl release, firing, pause and cancellation, and are disposed with the visual owner, including explicit EditMode disposal. Prefabs without the optional detail mesh retain a circle fallback.
- No text/font assets were added or changed; the UI guide in `Assets/Game/New UI/` was read. Gameplay input, targeting, grapple speed and scene content were not changed. Unity serialized the prefab in an isolated authoring project; existing prefab GUID/component references remain intact.
- Validation: runtime compiles and all 53 focused grapple/wall/presentation cases pass in isolated Unity. New checks cover bounded/reused mesh geometry, release/flight visibility, disposal and screen-size consistency for orthographic/perspective camera zoom. The exact updated prefab was rendered and visually reviewed with Unity 6000.3.22f1/URP on the GPU for valid, blocked and flight states. Preview: `Temp/GrappleVisualCheck/aim-comparison.png` (valid above, blocked below). The complete rooftop backdrop still needs an in-game appearance check; no full build or scene edits.

### Keyboard diagonal movement speed fix (2026-10-09)

- The Player Move keyboard composite already uses unnormalized digital axes (`Dpad(mode=1)`), but `GameInputManager` passed keyboard values through the radial stick-deadzone helper. This normalized W+D from (1,1) to roughly (0.707,0.707). Since platformer locomotion consumes only X, holding W or S while running reduced speed by about 29.3%.
- Keyboard movement now preserves the raw digital axes. W/S attack direction remains available without reducing A/D running speed; arrow keys receive the same fix. Analog device deadzone/actuation and input bindings are unchanged. No Inspector wiring or scene changes are required.
- Validation: first-party runtime compilation passed. All 19 movement/camera regression cases and 53 grapple/wall/presentation cases pass in isolated Unity. Six new keyboard cases exercise actual input callbacks and physics-step running velocity, vertical-only intent, opposing-key cancellation and release. No full build was run.

### Grapple axis-switch verification (2026-10-09)

- Confirmed the existing grapple derives its horizontal axis from `Character2D5Controller.MovementAxis` (player-local right) and constructs the aiming/travel plane from that axis plus world up. Pointer projection, anchor validation, pulling, directional wall holding and wall jumps support both XY and ZY. Marker/sword presentation follows the viewing camera.
- `CameraSwitchTrigger` repositions the player, calls `RotatePLayer` and then `FreezePerpendicularAxis`. The rotation event cancels any active grapple and releases its movement/physics leases, hides the old visuals and restores the equipped sword. New aiming uses the new plane. An axis transition intentionally requires aiming again; held-Ctrl auto-resume currently applies to wall-to-wall chaining, not a cancelled axis transition.
- Added nine regression cases: real pointer/keyboard input through flight, pull, hold and jump at both +90/-90 degrees with either wall side and solid/trigger anchors; and the actual camera-trigger handler switching XY to ZY and back during each active grapple phase, with successful grapples after each change. All 62 focused grapple cases pass in isolated Unity. No gameplay/prefab/scene changes or full build were needed. The authored camera blend in Rooftop still merits an in-game check.

### Permanent player progression (2026-10-10)

- `PlayerProgression` is serialized on both manager prefabs and ensured by `GameRoot`/the player fallback for older scenes. It owns permanent total XP and emits one change per award, including multi-level gains. `PlayerRuntimeStats` is initialized by `PlayerCharacter` after attributes exist, and reapplies bonuses before respawn healing. Passive slot rules remain unchanged.
- Authoring asset: `Assets/Game/Resources/PlayerProgressionConfig.asset`. Menu: `Tools > JunkLite > Progression > Select Profile`. Defaults: levels 1–20, active slots at 1/5/10/15, XP costs starting at 100 and increasing by 50, +10 maximum HP and +3 additive percentage points of outgoing damage per earned level. Each level entry has editable maximum-health, outgoing-damage and armor rewards. Formula: `(base + sum(flat)) * (1 + sum(percent) / 100)`. Adding a new stat requires a typed enum value and gameplay integration; adjusting supported stats needs only asset edits.
- The Inspector provides an undoable level-table generator, validation, cumulative XP/stat/slot previews and temporary Play Mode previews. Increment `revision` when rebalancing a published profile. Migration defaults to preserving earned level and progress within it; preserving total XP is also selectable. Reducing the maximum level clamps progression. Health policy supports keeping current HP, preserving percentage, adding the new capacity (default), or healing to full. Rebinding/recalculation never heals or revives a dead player.
- `EnemyBase.experienceReward` is the editable per-enemy XP reward (default 25); `Dummy.prefab` uses zero. XP is awarded only after a player-attributed applied lethal hit, including inactive sources for lingering DoT. Rejected hits, corpse hits, source-less forced deaths, despawns and encounter cancellation award nothing. Fresh enemy lives may award XP again. Environmental deaths without player attribution do not currently award XP. Encounter/statistics events are not additional reward sources.
- `Damageable` applies outgoing player scaling once before armor across weapons, abilities and DoT. Caller-owned damage amounts remain base amounts. Use `DamageScaling.Fixed` for derived procs whose damage is already scaled; `DamageRequest.Forced` opts out automatically. Armor mitigation and its HUD read the same runtime value. Shared character/weapon/mod assets are immutable; other health-capacity changes survive progression recalculation.
- `ModManager` allocates four supported active input slots. The player prefab now serializes maximum 4 / starting 1. Progression synchronizes availability; lowered previews suspend locked-slot executions while retaining installed items. The developer unlock button is a temporary override. End Level Preview restores saved XP and clears the active-slot override. Preview XP, including combat kills while previewing, is never saved.
- `PlayerLevelUI` is built beside the portrait: clockwise rectangular XP perimeter, level badge, XP-gain text, combined level/reward notification and screen pulse. Newly unlocked combat slots flash; locked inventory slots display required levels. Level-up reuses Cassidy's authored parry distortion (see presentation notes below). Timing, colors, ripple visibility/scale and optional audio are configured in the profile. No sound is assigned by default. New text uses `UIFonts`; decorations ignore raycasts. Hiding the HUD cancels feedback and subscriptions.
- The portrait badge displays the plain level number (`1`, without `LV` or zero padding). Each earned positive XP change also spawns a cyan `+amount XP` above the bound player through the existing `DamagePopupManager` pool. XP labels pop in, rise along camera up, hold briefly and fade; reused damage labels reset their original scale/style. The profile's **XP popups** section controls visibility, camera-relative offset, horizontal spread, lifetime, rise speed and relative size; it shares **XP Color**. Existing level scenes already contain the popup manager, so no additional wiring is required. Loading/binding and level-preview changes do not spawn rewards. Runtime/editor compilation and all 30 existing progression/damage tests pass after this change; the popup appearance still needs an authored-scene Play Mode check.
- Save: `Application.persistentDataPath/player-progression.json`, schema version 1, atomic temporary-file replacement and `.bak` recovery. XP saves are debounced for one unscaled second and flushed on level-up, death, scene transitions, pause/quit and service destruction. Invalid saves or missing/invalid configuration disable writes to protect existing data.
- `Tools > JunkLite > Progression > Install Defaults` explicitly repairs configuration/player/manager prefabs and preserves an existing profile. Training reward initialization only runs when creating a new profile. Root rebuild/validation includes the progression service. No scene edits. Unity generated the new metadata in the isolated verification project.
- Validation: runtime and editor/test sources compile without errors with Unity 6000.3.22f1's compiler. All 30 focused EditMode tests pass in isolated Unity (23 progression cases plus 7 existing damage regressions), including imported profile/prefab wiring. Results are in ignored `Logs/progression-tests.xml`. The main checkout's batch editor exited before compilation; no full build or authored-scene Play Mode verification was performed. Still check portrait readability, pulse/ripple coverage, inventory/gamepad flow, four mod inputs, respawn and restart persistence in the authored level.

### Progression presentation and inventory character stats (2026-10-11)

- The portrait perimeter starts at the bottom-left corner, sweeps clockwise up the left edge and across the top/right/bottom, then closes at the bottom-left. Four segments preserve distance-based progress for rectangular portraits. The plain numeric badge sits below the frame, leaving the entire perimeter visible.
- Level-up feedback keeps its notification above the root Canvas and clones `ParryHandler.ScreenPulseTemplate` for the actual screen distortion. Cassidy's prefab overrides ShockWave2 to the current ShockWave graph; the original source prefab uses OLD ShockWave, which caused the earlier mismatch. The cloned effect preserves the parry instance's graph/property overrides and world scale, activates renderers, and restarts VFX once. The prior UI ring/tint has been removed. The profile's Show Level Up Ripple toggles it; Level Up Ripple Prefab is an optional override (default unassigned). Ripple Lifetime bounds cleanup in unscaled time; Ripple Scale multiplies the authored scale. Portrait Highlight Duration only controls the portrait color flash. Parry gameplay, slow motion and input locks are not invoked. Unbinding/hiding releases the clone; loading and direct level previews do not celebrate, while earned level-ups do.
- Clicking Cassidy's inventory artwork, or focusing it with gamepad navigation, opens her STATS in the existing details card. The player stats asset names her Cassidy. The compact card shows level, current/required XP, a horizontal progress bar and three rows: HEALTH (current/max), ARMOR (effective) and DAMAGE (cumulative outgoing bonus). Stat labels are cyan and values are pale white; item/mod stats use the same distinction. Health and damage labels are written out, including level-up rewards. Slot counts, weapon breakdowns, duplicate XP/unlock summaries and explanatory paragraphs are omitted. Maximum level uses a full bar and an explicit MAX LEVEL label. Health, armor, XP and equipment events refresh the selected card; item hover temporarily restores the normal item layout and returns to Cassidy on exit. Subscriptions are released on unbind.
- Locked active mod slots accept clicks and controller focus/confirm to show `Reach X level to unlock` in the details card. X comes from that player's progression profile, including customized unlock schedules. Inspecting a locked slot cannot equip, swap or drag a mod into it. Passive slots keep their existing non-level rules and use a generic locked message.
- Damage progression remains a player outgoing-damage bonus across fists, weapons and abilities; shared weapon base values are unchanged. Cassidy's card reads cumulative flat/percentage bonuses from the same progression profile used by the damage pipeline. Item/mod descriptions explicitly label their authored values BASE DAMAGE. No new scene or Inspector wiring is needed.
- Validation: runtime/editor compilation succeeds, and all 35 focused progression/UI/damage cases pass (`Logs/progression-ui-tests.xml`). Checks cover perimeter geometry, numeric badges, parry-template cloning/scale, lifecycle cleanup, preview suppression, live stats, label/value colors, hover restoration, max-level fill, gamepad selection and locked-slot click/confirm at both default and customized unlock levels. Actual UGUI/TMP assets were rendered and visually inspected in an isolated Unity 6000.3.22f1 project: `Logs/progression-inventory-preview.png`, `Logs/progression-locked-slot-preview.png`, and `Logs/progression-notification-preview.png`. No full game build or authored-level Play Mode check was performed; the reused parry distortion still needs a visual check with the level's VFX/URP setup.

### Render performance pass (2026-10-14)

- Room 1 was GPU-bound (16.5–19.6 ms) and VSync flipped frames between 60 and 30 fps (jitter). Volumetric fog was ~11 ms of that.
- `Assets/DefaultVolumeProfile.asset` fog: `maxSteps` 128 → 40, `blurIterations` 2 → 1. `HIGH ASSET RENDER FEATURES` MSAA 4x → 2x (SMAA stays on the camera).
- `VFX/GlitchFeatureGate` (static, self-starting): the URPGlitch passes blit every frame even at zero intensity, so their renderer features are only active while the glitch volume values are non-zero. Features are set back on at quit so the asset never saves disabled. Don't edit the URPGlitch package for this.
- `Managers/FrameRateLock` (static, BeforeSceneLoad): 60 fps lock. VSync divider on 60/120/240 Hz, plain cap otherwise.
- Result in Editor: Room 1 GPU ~7.6 ms uncapped. On Mac, capped GPU timings read higher because the GPU idles; compare uncapped.

### Level events, objective lifecycle and HUD tracker (2026-10-14)

- `ObjectiveTracker` now has states (`ObjectiveState` Inactive/Active/Complete): `Begin`, `Complete`, `GetState`, `IsActive`, `Current` (newest active, else unfinished primary), `StateChanged(def, state)` plus the old no-arg `Changed`. `startActive` list begins objectives on `Start`. Completing an inactive objective is allowed (it goes straight to Complete).
- `Scripts/LevelEvents/`: `LevelEvent` (scene component) runs an ordered `[SerializeReference] List<LevelEventAction>` when its source fires (trigger enter, objective started/completed, `SlidingDoor.PlayerOpened`, level start, manual `Play()`). It is a flat, scene-local step list, not a global bus or graph. It owns every player lock its steps take (`LockPlayer`/`AddLease`) and releases them on finish, `Abort`, disable and `PlayerLifecycle.PlayerDied`. New steps = subclass `LevelEventAction` (+ `[LevelEventActionMenu]`); `Editor/LevelEventEditor.cs` finds them via `TypeCache`.
- `SlidingDoor.PlayerOpened` event (fires when fully open with the player inside).
- HUD: `UI/ObjectiveTrackerView` on `New UI/Prefabs/New/Objective Tracker HUD.prefab`, nested in `New Player UI 2`; it rebinds to each scene's tracker. Missions: `Missions Page.prefab` (`MissionsPageView` + inactive `MissionRowView` template) is assigned to `InventoryUI.missionsScreen`, replacing the code placeholder. Both prefabs were made by *Tools > JunkLite > UI > Build Objective HUD + Missions Prefabs* (creates missing ones only); edit their look in the Inspector.
- Service Floor: the Room 8/9 wall (`PierPanels` at x≈156) and `Door_Bay_124` are removed. `[Gameplay]/Room8 Collapse` holds the cinematic: `Room8_Collapse` LevelEvent (trigger x159–165) → `Room8_Collapse.playable` (shake signals, explosion, debris anim, floor `Intact` off / `Crater` on at 1.9 s; wrap None so post-playback states keep the crater) → player falls into `[Environment]/Room 8 Basement` (floor y −10) → Crow `ServiceFloor_Room8_Collapse` → Grapple Hook granted → `ESCAPE_BASEMENT` + grapple hint. Climb out: Wall-layer chimney between `Broken_Slab` (x164.5 face) and `Wall_Chimney_Rim` (x168 face); `Room8_BasementExit` (activated by the beat) completes the objective. `Floor_Main` and `Floor_Lane_Upper` are split around the hole (x156–168).
- The Brute no longer grants the hook (`ObjectiveOnDeath.grantKey` cleared); `ServiceFloor_UseGrapple` now points at the 5A grapple box. `ZDoor_StartBruteObjective` begins `DEFEAT_BRUTE` when the Z door first opens.
- Tests: `ObjectiveSystemTests` (lifecycle), `LevelEventTests` (order, leases, sources).

### Grapple-only walls + crater view (2026-10-14)

- `Character2D5Controller`: plain wall contact no longer slides or sticks (input into a Wall-layer wall is cancelled and the player falls at normal speed), `Jump()` no longer wall-kicks from contact, and `JumpFromWall` (grapple hold kick-off) no longer refills the air jump. Walls are climbed only by aiming and firing the grapple, holding, and kicking off. Supersedes the 2026-10-09 notes about contact sliding/jumping. Tests: `SwordGrappleTests` (`OrdinaryWallContactNeverSlidesOrGrabs`, `DirectionalHoldReleaseThenRepressNeverSlides`, `JumpTouchingAWallWithTheHookIsNotAWallKick`).
- New LevelEvent step `World/Switch Camera` (`SwitchCameraAction`): activates a Cinemachine camera, makes it the lane camera via `CameraManager.SetLaneCamera` (or `Prioritize()` when there is no manager).
- Room 8 crater is a front cutaway: in x156–168 the front floor tiles, `Floor_Main_South`, `Floor_Upper`/`Floor_Upper_Fascia` hole pieces, front fascia/foreground panels, pillar and rail middles sit under `Room8 Collapse/Intact` and vanish at impact (`Floor_Upper`, fascia and rails are split into West/East/Back pieces). `BasementCam` (offset 0, 9.5, −44) is switched on after landing so the shaft, exit lip and Room 8 ceiling are in view; the exit event switches back to `PosZCam`. Rubble and falling chunks sit behind the walk line (z > 1.8) so nothing clips the player.

### Grapple controls: RT fires, automatic wall stick (2026-10-14)

- Gamepad: hold LT (`GrappleAim`) to aim with the right stick, **RT fires**. `GameInputManager.ConsumeGamepadGrappleFire` routes gamepad presses of `SpecialAttack`/`Parry` (both on RT) to the grapple's `PrimaryAttackConsumer` first, so RT never parries/specials while the grapple is aiming or holding. X (`Attack`) still fires too. Keyboard is unchanged (Ctrl aim, LMB fire).
- Holding is automatic: arrival sticks without pushing into the wall, and the hold stays with no input (no slide). Only **down** (`MoveDirection.y < -0.6`, S / stick down) lets go; jump kicks off. Chained throws keep the old hold until the new wall is reached. `PlayerSwordGrapple.PressingIntoWall` was replaced by `WantsToDrop`.
- Tests: `GamepadLeftTriggerAimsAndRightTriggerFires`, `HoldIsAutomaticAndOnlyDownLetsGo`, `ChainedFlightKeepsOldHoldUntilTheNewWall`.

### Service Floor play-flow pass (2026-11-10)

- **Doors gated by kills:** `DoorAccessRule.requiredDefeated` (list of `EnemyCharacter`) keeps a door locked until all are dead; it re-checks on each `Died`. Used on Room 1 `Door_Bay_16` (`Grunt_Room1`) and Wing `Room 4A/Bay_8/Door_Bay_64` (`Grunt_4A_C`, `Hyena_4A`).
- **Proceed dialogue:** `LaneEntryTrigger.proceedDialogue` plays once on Interact (after any running dialogue), before the gate unlocks. `LaneEntryTrigger_Bay8` uses it (`ServiceFloor_Bay8_Proceed`) with a WalkThrough at z 243.5.
- **Brute intro:** `Story & Objectives/BruteIntro` (trigger z 245–247) → lock, `CinematicShotAction` (`BruteIntroCam`, a static camera pushed on the Cinematic layer as an event lease), `PlayStoryMusicAction`, `ServiceFloor_BruteIntro` (new `Speakers/Brute.asset`), unlock, then `BruteBrain.OpenWithCharge()` (sets the pending move to ChargeDash and acquires the player at pursuit range).
- **Story music:** `GameManager.SetMusicOverride/ClearMusicOverride`. While set it replaces level and combat music; cleared on scene load. `BruteDefeated_RestoreMusic` (ObjectiveCompleted DEFEAT_BRUTE) clears it. Track: `MUSIC/bloom_brute_boss_theme.mp3`.
- **Basement reward:** `CMA Upgrade CyberBox` now holds a `WorldModPickup` (Pulse Barrier). `WorldModPickup.NotifyCollected` completes an `ObjectiveLink` on the pickup (called by `WeaponManager` on collect). Objective asset `GET_GRAPPLE_HOOK` keeps its file name/id but reads "FIND THE CMA UPGRADE". Pulse Barrier: 5 uses, 12 s cooldown (global asset change).
- `HealPickUp.healToFull` (Room 0). Porta box removed from 5A; `ServiceFloor_UseGrapple` renamed `ServiceFloor_BruteDefeated`. `Room10_KeyNear` drone line. Dev menu: "SPAWN NEAR BRUTE ROOM" (`brute room spawn` anchor, start of Room 4A).

### New inventory: UPGRADES tab (2026-11-10)

- **Package edits (keep when re-importing `Assets/Junklite`):** `InventoryTab.Upgrades`; `Inventory.uxml` has a `tab-upgrades` button and an empty `upgrades` element; `InventoryScreen` registers the tab only if both exist, hides `page`/`upgrades` per tab, exposes `UpgradesRoot` and raises `TabShown(tab)`, focuses the first `.upgrade-node` on Upgrades, and only focuses a mod tile in `Enter` while on the Inventory tab. `Inventory.uss` has an "Upgrades" section (all look lives there).
- **Game side:** `UI/Upgrades/UpgradesScreenView` (on `Prefabs/UI/Inventory Screen.prefab`) builds the page into `UpgradesRoot` from `PlayerUpgrades.Config` (one column per `UpgradeBranch`, focusable `.upgrade-node` cards with a state class, a details card with a BUY element) and buys through `PlayerUpgrades.TryPurchase`; it redraws on `PlayerUpgrades.Changed` while shown. Hover/focus selects, click/submit buys when available. Text helpers are shared with the old page (`UpgradeDetailsView.BranchName/DescribeEffects/StatusText`).
- `InventoryScreenBridge.Open` always starts on the Inventory tab; `ShowTab(tab)` switches. Esc on Upgrades goes back to the Inventory tab first (screen convention), a second Esc closes, which lets `OpenUpgradesAction` (Room 1 demo points) continue.
- Verified in Play Mode (Service Floor): Room 1 grunt kill → Crow line → 5 points → new screen on UPGRADES (15 nodes), buy (5→4, card turns owned), Esc back, Esc close, event finishes; I-key opens on INVENTORY. The old uGUI panel stays hidden. Not run: real mouse/gamepad pass.
- **Controller (added 2026-11-10):** the UI Toolkit screen got no gamepad navigation (the pad reached the game's UI actions but never the panel). `UI/InventoryScreenGamepad` (on `Inventory Screen.prefab`) reads `Gamepad.current` while the screen is open and sends the panel the keyboard's events to the focused element: D-pad/left stick → `NavigationMoveEvent` (0.35 s delay, 0.11 s repeat), A → `NavigationSubmitEvent`, LB/RB → previous/next tab (Inventory, Upgrades, Missions; tabs the screen lacks are skipped). B stays on PlayerUI's UI Cancel. A same-frame guard drops a duplicate if UI Toolkit ever receives the pad's navigation itself. `UpgradesScreenView` handles `NavigationMoveEvent` spatially: Left/Right to the nearest card in the next column, Up/Down within the column, Down past the end to BUY, Up from BUY back to the selected card. Verified with a virtual pad: tab cycling, mods-page moves, Upgrades moves and A buys. Not run on a physical controller.

### New pause screen, results input, cursor (2026-11-10)

- **Pause:** `Prefabs/UI/Pause Screen.prefab` (variant of `Junklite/Pause/Prefabs/PauseMenu`, panel `Pause Screen Panel Settings` sort 100, package `openWithEscape`/`pauseTime` off, `SceneLink` disabled) is the `pauseMenuUIPrefab` on `Game Root` and `Game Manager` (GameUIManager accepts it or the legacy `PauseMenuUI`). `UI/PauseScreenBridge` opens it on `GameState.Paused`, closes it otherwise, maps RESUME → `ResumeGame`, QUIT TO TITLE → `RestartGame` (scene 0), resumes on Esc/Start (UI Cancel) and gamepad B, and fills the build strip via `InventoryScreenBridge.SyncForDisplay`. Package edit: `PauseMenu.SetInventory`. MAP/SETTINGS stay locked. The legacy pause's RESTART SECTOR and dev-tools toggle are gone with it (F10 dev panel unchanged); `Prefabs/UI/Pause Menu UI.prefab` is kept unused.
- **Controller:** `UI/UIToolkitGamepadInput` (renamed from `InventoryScreenGamepad`, same GUID) drives both screens: D-pad/stick moves (0.35 s delay, 0.14 s repeat), A submits; on the inventory LB/RB switch tabs and B closes; it idles while the inventory is dimmed by the pause screen.
- **Results screen:** `LevelResultsScreen` switches to the UI map (blocks pause), shows the cursor and selects Continue on show (selected colour = hover colour); its buttons release the UI map before loading. Continue → EndCard (`continueSceneName`); EndCard spawns no player or HUD; pausing there works and QUIT TO TITLE returns to Menu.
- **Cursor:** `GameManager` shows/unlocks the cursor after every scene reveal (the Simulation outro hid it and handed off to Service Floor before restoring it).

### Door pass: respawn gates, boss seal, enemy-proof rooms, camera collision (2026-11-16)

- **Respawn no longer relocks doors the player already passed.** `LaneEntryTrigger.HandlePlayerSpawned` used to relock every gate on every spawn, so a checkpoint respawn inside the Z wing locked the Z Door behind her (E only walks *forward*, so the way back never reopened). Now a gate opened this run (`gateOpened`) stays open when she respawns at a checkpoint on the far side of its door (`IsPastGate`: beyond the gate door, away from the trigger). Level start, restart, and spawns still on the room side relock it as before. Repro: open the Z gate, reach `Checkpoint_Wing1`, die: before = `Z Door locked=True`, after = unlocked.
- `SlidingDoor`: the player contact is now a pruned `HashSet<Collider>` (a collider disabled on death inside the trigger no longer leaves a stale count), and **`enemiesCanOpen`** (default true) lets a door open for the player only. It is off on every door touching a `ZMovementZone` (Room 0, Room 2→3, Room 3 east, Z Door, Room 10→11), the boss doors (`Bay_8`, `Door_Shaft`).
- **`EnemyBarrier`** (`LEVEL/`): an invisible solid that only enemies collide with. It sits on its own layer 21 `EnemyBarrier`, and `EnemyBarrier.ConfigureLayerMatrix` (BeforeSceneLoad + Awake) sets the layer matrix so that layer collides only with Enemies. The matrix is required: `Character2D5Controller.BodyCollisionMask` is built from it and its sweep ignores a collider's `excludeLayers` (queries do), so a Default-layer barrier with only an exclude override stopped the walking player dead (dash passed). The controller, grapple and enemy probes use masks without layer 21, so only enemy bodies feel it; `LeapState`'s sweep includes it explicitly. `[Gameplay]/Enemy Barriers` holds one across Room 0 east, Room 3 west, the Z Door (wing side), the Room 10 north door and the boss-room door. Placement rule: no enemy within 12 m of a free-roam room (`Grunt_Room2_A (1)` moved to x 30.5).
- **`BossRoomLock`** (`LEVEL/`, `[Gameplay]/Story & Objectives/BossRoomLock`): trigger z 244.7–246.5 past the Bay 8 door. Once she is in and the Brute lives, the entry door is locked (owner = the component, separate from the lane gate and the access rule). Released on boss death, `PlayerDied` and `PlayerSpawned`, so a respawn outside can re-enter and the door seals again on every entry (the intro is play-once and does not replay). `Barrier_BossRoom_Door` keeps the Brute inside even when the door is open; it switches off when he dies. Verified: die mid-fight → respawn at z 236 → E → re-enter → sealed → kill Brute → lock, barrier and `Door_Shaft` released.
- **Leap sweep:** `LeapState` (hyena and grunt vaults) is kinematic and the landing point slides while airborne, so it could carry them through walls. Each air step is now raycast at body height against Default/Ground/Wall (`LeapState.SweepBlocked`); on a hit she lands short of the wall.
- **Camera collision:** new layer 20 `CameraCollision`. `Colliders/Camera/CameraBlock_EndWall_East` (x 224.32–224.92, excludeLayers = everything, so only the camera cast sees it). `CameraWallCollision` (`Scripts/Camera/CameraWallCollision.cs`, a position-only CinemachineExtension, CameraCollision only, radius 0.3) is on the follow cameras (lane cams, Room 3/10 cams, BasementCam); fixed shots and Room 0 (Confiner3D) are untouched. Add any wall the camera must not pass the same way: a box on `CameraCollision`. Measured at the Room 10 free-roam east edge with `NegXCam` live: x 226.4 without, 223.8 with. The Room 10 zone camera itself stays at x ≤ 220.4 there.
- Removed the Room 9 hyena and grunt (`[Enemies]/Room 9`, woken by `Room8_Collapse`); the event no longer references the group.
- Tests: `DoorAndBarrierTests` (leap sweep, pruned contacts, player-only doors, barrier layers, gate side rule). `EnemyArchitectureTests` (7) and `EncounterArchitectureTests` (9) fail on the commit without these edits too.
- **Room exits ignore the combat block.** `GameInputManager.OnProceed` is raised on every Interact press, even while `IsInteractBlocked`; `OnInteract` stays gated. `LaneEntryTrigger` moved to `OnProceed` and shows its prompt with `TutorialPromptHUD.ShowInteract(..., allowInCombat: true)`. Reason: an enemy held back by a closed door or barrier keeps the player "in combat" (it still targets her) and E at a room-exit gate did nothing, so she could be trapped in a free-roam room. This narrows the 2026-10 "no interact in combat" rule to pickups, boxes and other interactables. Verified through the real input path (virtual keyboard): combat on, E at the Room 3 gate: before = gate stays locked, after = opens and she walks through.
- **Walk-through check (real keys, no teleport):** walking, jumping, dashing and backtracking pass `Barrier_Room3_West`, and walking west passes `Barrier_Room0_East`; an enemy-layer body stops at the boss-door barrier (z 243.4) while a player-layer body passes.
- **Camera note (fixed 2026-11-16, second pass):** `CinemachineDeoccluder` was removed from all follow cameras. They have Follow but no Aim, and after each pull the Deoccluder re-aims at LookAt; that rotation is written into the camera transform and builds up (NegXCam ended up facing the Room 11 ceiling / away from Cass). `CameraWallCollision` replaces it and only corrects position (standby `NegXCam` at the Room 10 edge: raw x 226.6, corrected 223.9, rotation unchanged). Separately, with the Room 10 camera past x 220.0 the baked occlusion culling hides Cass and the room (you see the city). `Room10 Cam` now has a `CinemachineConfiner3D` with `Colliders/Camera/CameraBounds_Room10` (trigger, Ignore Raycast, x ≤ 219.8). Other camera spots outside the baked occlusion data were not audited; an Occlusion Area plus rebake would be the general fix. The free-roam floor ends at x 198.6 and `Wall_Room10_Rail` closes it, so she cannot walk off the east edge.

Door pass addenda (2026-11-16):
- `BruteBrain.ReturnToPost(pos, rot, ignoreSeconds)` resets the boss to his post (idle, no target, health kept). `BossRoomLock` calls it when the player dies so the Brute does not camp the doorway on retry.
- `DodgeState` wall mask also includes the `EnemyBarrier` layer, so dodges cannot slide through barriers.
- The Bay 8 seal trigger spans z 241.6–244.4, just inside the door.
- **Occlusion culling outside the bake (2026-11-17):** cameras that sit outside the baked occlusion data cull wrong and walls flicker as they move. BasementCam (z -44) culled the Room 8 basement walls whenever Cass jumped (camera y above ~1.5). New marker `NoOcclusionCullingCamera` (`Scripts/Camera/`): while a marked Cinemachine camera is live, `CameraOcclusionFader` turns `useOcclusionCulling` off on the rendering camera. It was on BasementCam until the rebake below; it is now unused but kept for any future camera that leaves the baked data.

- **Occlusion rebake (2026-11-17, user-approved):** Service Floor occlusion was rebaked with smallest occluder 4, smallest hole 0.25 (was 1) and backface threshold 100 (was 20). The old threshold of 20 dropped every view cell that saw many wall backs, and the cutaway cameras see lots of them, so culling went wrong at the Room 10 east edge and in the basement. `[Gameplay]/OcclusionArea_Cameras` (view volume x -48..226, y -8..22, z -50..300) covers every camera position, including BasementCam at z -44. Occluder Static was cleared on the `Room8 Collapse/Intact` pieces (they hide at runtime) and on every SlidingDoor renderer (Occludee too, since they move), plus all transparent materials (glass, holograms, god rays). ContributeGI and the lighting bake were not touched. Verified with the workarounds disabled: Room 10 camera at x 223.9 with Cass visible; basement on vs off screenshots identical at every jump height; Cass visible at 69 lane and room spots. The Room10 Cam confiner stays as a harmless clamp. **Rule:** anything that moves, toggles at runtime or is transparent must not be Occluder Static. Rebake after changing walls or floors (Window > Rendering > Occlusion Culling > Bake, ~15 s). Occlusion is separate from the lighting bake, which stays final.
- **Service Floor front wall + door fade (2026-11-17):** `[Environment]/Shared/FrontWall` closes the building's south face along z -34.6/-34.0 from EndWall_Start_South (x -6.4) to EndWall_East (x 224.9). It has 14 bays (16.45 m), dressed from the level kit: SF_Cold_Wall body, steel plinth and foundation down to y -12, pillars with ped/cap, orange Clad band (the shared valance's Floor2_2.1/2.4 prefabs), cornice, cyan/magenta neon lines, a Durasteel pipe run, and alternating Window_Deep-style windows and vent/service bays. It is grouped into 7 sections; each has a Fade `CameraOccluder` under `[Gameplay]/Camera/FrontWall Occluders` (alpha 0.15), so only the section between the camera and Cass fades. The lane cameras sit inside it (z -28.6) and never trigger it. The dressing sits on the inside face (z -34.0, facing +z) so it reads from inside the level, e.g. at the corner CameraSwitchTrigger. All pieces have no colliders, shadows off and no ContributeGI. The 7 `Wall` bodies and 7 `Foundation` pieces are Occluder + Occludee static; all decor is Occludee only. Occlusion was rebaked afterwards (same settings, 575 KB). The fade volumes span z -34.9..-32.6. `CameraOccluder_EndWall_Start_South` (Fade, alpha 0, volume x -6.8..-4.3) fades the Room 0 south end wall while the camera passes through it at the Room 0 exit (the blend out of Room 0 and the lane camera), and it stays solid while Cass is inside Room 0. A stray `CameraOcclusionFader` was removed from that wall.

- 2026-11-19: Player combat is mapped in `COMBAT.md` (moves, owning scripts, tuning). Mantis Blades steps 1–3 use step wind-ups (`MeleeComboStep.windupIgnoreClipEvents`, `windupReleaseSpeed`), and `SpineAnimationController` adds a DOTween squash on the wind-up pause and a stretch on release (region *Wind-up Squash & Stretch*).
