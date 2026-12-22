# Combat

How player combat works in JunkLite: every move, which script owns it, and where to tune it.
For deep rules and history see `ARCHITECTURE_HANDOFF.md`; for feel ideas see `COMBAT_FEEL_PLAN.md`; for enemies see `ENEMIES.md`.

Scripts are under `Assets/Game/Scripts/`. Tuning lives on the **`Player_Cass` prefab** (`Prefabs/PLAYER/Player_Cass.prefab`) and the **weapon assets** (`Scripts/Weapons/Fist (Cass).asset`, `Scripts/Weapons/Sword (Cass).asset`).

## Map

```
Input (GameInputManager)
  ├─ Attack ──► PlayerCharacter.HandleAttackInput ──► WeaponManager.Attack
  │                 WeaponManager ─► ComboState (which step)
  │                               ─► SpineAnimationController (clip, wind-up hold, squash & stretch)
  │                               ─► WeaponAttackMotion (lunge, float, recoil) ◄─ PlayerCombatFocus / LungeWarp
  │                               ─► WeaponHitResolver ─► WeaponDamageResolver ─► DamageRequest
  │                                                                             └► enemy Damageable ─► DamageResult
  │                               ─► FeedbackManager (hitstop, shake, rumble)  ◄─ only on an applied result
  │                               ─► ModManager (charges, on-hit passives)
  ├─ Dash ────► PlayerCharacter.PerformDash ──► Character2D5Controller.Dash ─► PlayerState.SetDashing (i-frames)
  │                                                                          ─► SkeletonGhost trail, PlayerDashStrike
  ├─ Parry ───► ParryHandler.BeginParry
  ├─ Special ─► PlayerPush.TryPush
  └─ Mod 1 ───► ModManager ─► ModExecutionRunner ─► ActiveModData.ExecuteAbility (the one equipment slot)

Incoming hit ─► PlayerCharacter.ReceiveDamage: parry ► i-frames/dash ► shield ► Damageable
```

## Moves

| Move | Input | Script | Links to | What it does |
|---|---|---|---|---|
| **Ground combo** | Attack (LMB / X) | `Weapons/WeaponManager.cs` | `ComboState.cs`, `MeleeWeaponData.cs` (`sideCombo`), `Player/SpineAnimationController.cs` | Each step = one `MeleeComboStep`: clip, damage, reach, lunge, leap, knockback, feel. Hit timing comes from the clip's Spine events (see **Hit windows and holds**). Fists: 3 hits, `Attack_Punch_Combo_1–3`. Mantis Blades: 4 hits, `Attack_Punch_Mantis_1–4`: 1 is a quick double hit, 2 and 3 hold at their `Hold` event, 4 is a leaping finisher. |
| **Combo string window** | (between ground hits) | `Weapons/WeaponManager.cs` (`comboWindow`, `StringHoldSeconds`, `IsInStringHold`, `EndStringHold`) | `ComboState.cs` (cooldown), `Player/SpineAnimationController.cs` (`AttackEndHold`), `PlayerCharacter.HandleAttackInput` / `TryClearAttackFor` | One window (`comboWindow`, 0.2 s) is both the input buffer and the string lock. Between ground hits she holds the attack's last frame and can't move. A press inside the window starts the next hit straight from that pose; no press means she blends to idle (`attackMixOut` after `attackMixOutDelay`) and the combo resets. Jump, dash or parry ends the string at once. A clip's `nextHitDelay` (Attack Clip Timing) adds a beat: the next hit can't start for that long, and the buffer and window grow by the same amount (Mantis hit 3 → 4: 0.15 s). `attackCooldown` (0.2 s) only follows the string's last hit. |
| **Air combo** | Attack in air | `WeaponManager.cs` | `airSideCombo`, `WeaponAttackMotion.cs` (air float) | 3-hit air chain (`Attack_Air_Combo_1–3`). She floats briefly while swinging (Air Attack Float, Air Hit Hang). |
| **Up attack** | Up + Attack | `WeaponManager.cs` | `upAttack` step, `Up Attack` header | Launcher. Own hitstop (`upLaunchHitstop`). |
| **Down attack / pogo** | Down + Attack in air | `WeaponManager.cs` | `downAttack` step, `Mods/PogoModData.cs`, `PlayerState.MarkAirAttackUsed` | Downward strike; a hit bounces her up. Air attacks are counted, and a pogo refund comes back after a double jump. |
| **Hold (wind-up)** | (part of a swing) | `Player/SpineAnimationController.cs` (`attackClipTimings`) | Spine `Hold` event | Slows the clip (`holdSlowSpeed`, 0.4 on Cass) from its `Hold` event for that clip's `holdSeconds` (0.3 s on Mantis 2 and 3), planted; with `holdSlowEndsAtHit` on it ends early when a hitbox opens (off on Cass). No freeze. See **Hit windows and holds** below. |
| **Leaping finisher** | (Mantis hit 4) | `Weapons/WeaponAttackMotion.cs` (`ApplyLeap`) | `MeleeComboStep.leapHeight`, `WeaponAttackExecutor.RunMelee`, combat focus | She jumps forward in an arc (`leapHeight` 0.6 m) and lands as the clip's `HitboxOn` fires. The arc follows the clip's playback, so its speed ramp (slow rise, fast strike) carries the jump. A focused enemy sets the distance; with none she leaps the authored lunge distance. Nothing stops her mid-air, and no recoil on hit. |
| **Squash & stretch** | (auto on wind-up) | `Player/SpineAnimationController.cs` (region *Wind-up Squash & Stretch*) | DOTween | Squishes the rig on the pause, stretches it on release, then springs back. See **Squash & stretch** below. |
| **Combat focus (soft lock)** | (auto on side swings) | `Player/PlayerCombatFocus.cs` | `CombatFocusSelector.cs`, `FocusMarker.cs` (+ `Focus Marker.prefab`), `Weapons/LungeWarp.cs` | Picks the enemy on the side she swings toward and warps the lunge to reach it. Never turns her around. |
| **Dash** | Dash | `Character/Character2D5Controller.cs` (`Dash`) | `Player/PlayerCharacter.cs` (`PerformDash`, `HandleDashStarted/Ended`), `PlayerState.SetDashing`, Spine `SkeletonGhost` | Fast burst along the lane (0.2 s, cooldown 1 s, air dash on). **I-frames for the whole dash:** `SetDashing(true)` → `SetVulnerable(false)`, so every normal and unparryable hit is rejected as `Invulnerable`. It also dodges the Brute grab. Only `DamageRequest.Forced` (kill zones, fall recovery, grab throw damage, dev tools) goes through. `SkeletonGhost` draws the after-image trail, `DashStreaks` trails pixel rows behind her, and a dash burst particle and trail play too. Can cancel an attack's recovery (buffered). |
| **Dash Strike** (upgrade) | Dash | `Player/PlayerDashStrike.cs` | `WeaponDamageResolver.cs`, `WeaponManager` (hit report), `PlayerCharacter.ApplyUpgrades` | While dashing, enemies she passes through take one hit each. Hits charge mods like weapon hits. Enabled when the upgrade is owned. |
| **Parry** | Parry | `Player/ParryHandler.cs` | `PlayerCharacter.ReceiveDamage`, `SpineAnimationController` (`Perry_1` / `Perry_2`), `New Enemies/AttackTellView.cs` | Opens a 0.25 s window. Cancels a ground attack in its wind-up (`Hold`), startup, recovery or combo-string hold (`WeaponManager.CancelForParry`). Never while a hitbox is active: the press waits up to 0.2 s and the parry comes out as the hitbox closes. A hit inside it is rejected as `Parried`. Then: hit clip, hitstop, sparks, shake, rumble, slow motion, nearby enemies pushed and stunned (attacker full, others half). Red, shaking tells are **unparryable** (`DamageRequest.AsUnparryable`, e.g. the Brute grab): dash those instead. |
| **Push** | Special | `Player/PlayerPush.cs` | Enemy knockback API (same as parry push) | Shoves enemies in front away. No damage. |
| **Hurt i-frames** | (on taking a hit) | `Player/PlayerCharacter.cs` (`ReceiveDamage`) | `PlayerState.ApplyInvulnerability` | 0.5 s invulnerable after a real hit (not damage over time). |
| **Shield** | (mod/upgrade) | `PlayerCharacter.ReceiveDamage` | `damageShield` component | Absorbs damage before health. |

## Weapons

| Piece | Script / asset | Notes |
|---|---|---|
| Current weapon | `Weapons/PlayerArmament.cs` | One weapon at a time: fists by default, Mantis Blades after `WeaponUpgradePickup`. Permanent, saved in `PlayerUpgrades`. UI listens to `WeaponChanged`. |
| Weapon config | `Weapons/WeaponData.cs`, `Weapons/MeleeWeaponData.cs` | Read-only assets. `sideCombo`, `airSideCombo`, `upAttack`, `downAttack`, plus reach and lunge defaults. |
| Fists | `Weapons/Fist (Cass).asset` | Clip speed `fistAttackTimeScale` 1.62 (on the Spine controller). |
| Mantis Blades | `Weapons/Sword (Cass).asset` | Clip speed `weaponAttackTimeScale` (2 on `Player_Cass`). Side combo: `Attack_Punch_Mantis_1–4`. |
| Combat rules | `Weapons/WeaponManager.cs` | Input buffering, combo windows, cancel windows, hitstop, air hang, focus lunge, damage requests. |
| Combo counter | `Weapons/ComboState.cs` | Plain C#: step index, combo reset, cooldowns. |
| Movement in attacks | `Weapons/WeaponAttackMotion.cs` | Lunge, vertical impulse, air float, recoil, hover, all through the controller (never the Rigidbody). |
| Hit detection | `Weapons/WeaponHitResolver.cs` | Overlap queries, classifies what was hit. |
| Damage build | `Weapons/WeaponDamageResolver.cs` | One `DamageRequest` per receiver; dedupes enemies with several colliders. |

## Hit windows and holds

Owner: `SpineAnimationController.cs` (region *Attack Clip Timing*). The executor (`WeaponAttackExecutor.RunMelee`) polls it. Nothing is timed by hand.

Spine events on the attack clips (side rigs `Cas_R` / `Cas_L`):

| Event | Effect |
|---|---|
| `Hold` | The clip plays at `holdSlowSpeed` (0.4 of its speed on Cass) for its `holdSeconds` (divided by the attack-speed upgrade), planted. With `holdSlowEndsAtHit` on, a hitbox opening ends it so the strike plays at full speed. The lunge fires when it ends, but at least 0.1 s before the hitbox opens. |
| `HitboxOn` | Opens a hit window (`OpenHitboxWindow`). Each window can connect once: one target, or every target if `piercing`. |
| `HitboxOff` | Closes it. A clip ending or being interrupted always closes it too. |

Per clip, on the `Player_Cass` Spine Animation Controller → **Attack Clip Timing** (`attackClipTimings`). This table also shows in the Animation Tuner dev tool:

| Field | Meaning |
|---|---|
| `holdSeconds` | Real seconds of slow-down from each `Hold` event. 0 = none. |
| `windupSpeed` / `strikeSpeed` / `speedSplit` | Speed ramp: the clip plays at `windupSpeed` until `speedSplit` (fraction of its length), then at `strikeSpeed`, with a squash on the slow part and a stretch on the speed-up. 0 or 1 = normal. Mantis 2: 1 → 1.6 at 0.5; Mantis 4: 0.6 → 1.6 at 0.5. |
| `squashStrength` | Times the Wind-up Squash & Stretch amount on this clip. 0 or 1 = as set; Mantis 2 and 4 use 4. |
| `nextHitDelay` | Ground string: extra seconds after this clip before the next hit (buffer and window grow too). Mantis 3: 0.15. |
| `hitboxOnAt` | Only for clips without `HitboxOn`: clip seconds where the hitbox opens (0 = start). |
| `hitboxOffAt` | Only for clips without `HitboxOff`: clip seconds where it closes (0 = clip end). |

Current values: Mantis 1 hold 0 (quick double hit), Mantis 2 and 3 hold 0.5, Mantis 4 has no `Hold`. Fists `Attack_Punch_Combo_1–3` hold 0.12. `Attack_Up` holds 0.15. The air combos have no events and open at 0.16 / 0.22 / 0.32 clip s. `Attack_Down` opens at the start.

- **Animation lock:** while a hitbox is open (`WeaponManager.IsInHitboxWindow`) nothing cancels the swing: no parry, jump or dash. Parry works during `Hold` pauses and between windows.
- **Cancel:** jump or dash can cut a swing once its last window has connected or closed (`AttackHitboxesDone`), never while it is still open. Before that the press is buffered.
- **Focus:** the lunge is timed to arrive as the first `HitboxOn` fires (`AttackClipInfo.FirstHitbox`).
- **Air float:** a fraction of the clip's real length.
- **Not yet:** `ChargeDashAttack` (hold attack) is planned as its own move.

## Squash & stretch

Owner: `SpineAnimationController.cs`, region **Wind-up Squash & Stretch** (`PlaySquash`, `ApplySquash`, `SettleSquashIfIdle`, `ResetSquash`). Uses DOTween.

- **Pause starts** (`BeginAttackHold`, at a `Hold` event): rig eases to `holdSquashScale` (1.08 wide, 0.92 tall) over `holdSquashTime` (0.06 s).
- **Release** (`UpdateAttackTimeline` when the hold runs out): snaps to `releaseStretchScale` (0.93, 1.08) over `releaseStretchTime` (0.05 s), then springs back to 1 over `stretchSettleTime` (0.12 s, OutBack).
- **Interrupted mid-pause** (hurt, dash, death): eases back to 1. Disabling the controller resets it.
- Scales the shown skeleton's transform as a delta (keeps facing flips and the left/right rig swap). Scales from the rig pivot (feet). A rig on the root object is skipped so the collider never scales.
- Tune on `Player_Cass` → Spine Animation Controller → **Wind-up Squash & Stretch**. Untick `Windup Squash` to turn it off. Applies to every paused attack (fists and blades).
- Shape changes inside a swing (limb squash) belong in Spine; this tween is whole-body game feel.

## Damage

One path only (`Character/DamageContracts.cs`, `Character/Damageable.cs`):

1. A producer (weapon, dash strike, mod, hazard) builds a `DamageRequest`.
2. The receiver's `Damageable` validates it, applies armor, changes health through `AttributesManager`, and returns a `DamageResult`.
3. Only an **applied** result triggers hit VFX, hitstop, recoil, mod charges and lifesteal.

Player defenses, in order (`PlayerCharacter.ReceiveDamage`):

1. Parry: rejected as `Parried`, unless the request is unparryable.
2. Can't take damage (dash, hurt i-frames, immunity lease) or invincible: rejected as `Invulnerable`.
3. Shield absorbs.
4. Simulation levels: she never drops below 1 HP.
5. `Damageable` applies the hit, then the hurt reaction plays and 0.5 s of i-frames start.

`DamageRequest.Forced` skips steps 1–3.

## Feedback

| What | Where |
|---|---|
| Hitstop, camera shake, rumble, FOV kick | `Managers/FeedbackManager.cs`, called by `WeaponManager` per hit. Per-step weight: `MeleeComboStep.feel` (0 = WeaponManager default). |
| Attack clips, blends, hurt and parry clips | `Player/SpineAnimationController.cs` (see `SpineAnimationController.md`) |
| Dash trail | Spine `SkeletonGhost` on each skeleton (`PlayerCharacter.SkeletonGhostActivation`) |
| Dash pixel streaks | `Rendering/DashStreaks.cs` on `BODY SPINE/Dash Streaks`: Max Length, Release Time, Noise Fps. Look: `Cassidy1/Cas_DashStreaks.mat` (density, row height, breakup, colours). Where streaks come from: paint `Cas_R/L_SmearMask.png` (black = none) |
| Blade arc | `Rendering/BladeArc.cs` on `Cass_R/Blade Arc` and `Cass_L/Blade Arc`: Life, Inner Radius, Reach, Clips. Life (trail length, 0.3 s), Glow Margin. Look: `Cassidy1/Cas_BladeArc.mat` (width, edge, scratches, colours, Opacity At Inner Rim, Trail Fade, Pixel Opacity Steps, Glow colour and width). Blue arc on Mantis 1, 3 and 4. Drawn pixel-art FX take priority: the white slash is never hidden or faded (`SolidFxSlots` forces slot alpha 1) and draws over the arc (`Cas_R/L_SlashFX_Material`, queue 3002); the arc sits behind the character (`_DepthPull` -0.2 on the arc material) |
| Old vertex smear (parked) | `SpriteSmearDriver` + `SkeletonRendererCustomMaterials` on `Cass_R`/`Cass_L`, both disabled |
| Enemy attack tells (parryable / unparryable) | `New Enemies/AttackTellView.cs` |

## Mods (CMA)

CMA is the mod system: one **equipment** slot (code: `ActiveModData`, fired by Mod 1, infinite durability) and up to four **mod** slots (code: `PassiveModData`, 2 at start, the Mod Slot upgrades add two). See `PROGRAMMER_AND_DESIGNER_GUIDE.md`.

| Piece | Script |
|---|---|
| Slots and activation | `Mods/ModManager.cs` (`EquipmentSlots` = 1, Mod 1 input; mod slots via `ApplyUnlockedSlots`) |
| Runtime state (charges, cooldown, durability) | `Mods/ModInstance.cs`, one per slot. Mod assets are read-only. |
| Long abilities (owner, cancel, cleanup) | `Mods/ModExecutionRunner.cs` |
| Base types | `Mods/ModData.cs`, `PassiveModData.cs` (mods: always on, on-hit hooks), `ActiveModData.cs` (equipment: charges from hits, then activate; **Infinite Durability** flag) |
| Mods | `FireModData.cs`, `ElectricModData.cs` (chain zap), `LifestealMod.cs` (heal from applied damage), `PogoModData.cs` |
| Equipment | `Active Mods/EnergyWaveMod.cs` (+ `EnergyWavePulse.cs`; **Stun Chance** / **Stun Duration** leave a dragged enemy stunned when dropped, bosses resist), `PhantomStrikeMod.cs` (aerial slam, charges reset when hurt), `DontBlinkMod.cs` (blink behind the enemy), `SocialDistanceMod.cs` (radial push) |
| Pickups | `Mods/WorldModPickup.cs` |

## State and locks

- `Player/PlayerState.cs`: grounded, jumping, dashing, attacking, parrying, stunned, wall sliding, and the input and damage-immunity **leases**. Never set locks directly: acquire a lease and dispose it.
- `PlayerCharacter.CanInteract`: no interacting while airborne, attacking, dashing, parrying or stunned.
- `Managers/PlayerCombatTracker.cs`: counts enemies engaged with her. "In combat" blocks pickups and boxes, but not room-exit doors.
- Status effects (stun, slow…): `New Status Effect/StatusEffectHandler.cs`, `StatusEffectDefinition.cs`, `StatusEffectInstance.cs`.
- Grab / throw by enemies: `Player/PlayerGrabController.cs`. Mash jump to break free. A dash or roll dodges it.
- Upgrades reach combat in one place: `PlayerCharacter.ApplyUpgrades` (stats from `PlayerRuntimeStats.Evaluate` go to the controller, `WeaponManager` and `PlayerDashStrike`).

## Tests and tools

- EditMode: `Assets/Game/Tests/Editor/` (`DamagePipelineTests`, `PlayerAnimationRulesTests`, …).
- **Tools > JunkLite > Systems > Validate / Validate Enemies / Validate Encounters**.
- Dev keys (Editor only): H heal, T hurt, Y instant death. Pause menu developer tools can kill enemies.
