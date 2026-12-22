# Mod stats

Durability and damage for every mod asset in `Assets/Game/New Prefabs/Mods/`.
CMA terms: **Equipment** (code `ActiveModData`) has one fixed slot and infinite durability; **Mod** (code `PassiveModData`) goes in the mod slots (2 at start, up to 4) and wears out.

| Mod | Type | Max Durability | Durability per Use | Uses | Damage | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| Dont Blink | Equipment | ∞ | 0 (infinite) | ∞ | Strike 30 × 1.5 bonus = **45** | Cooldown 10 s. Teleport VFX out and in, Blade slash and Flash VFX on the strike. VFX destroyed after 2 s. |
| Electric | Mod | 10 | 2 | 5 | Zap **5** per 0.3 s for 5 s; area zap **2.5** within 1 m | Area damage = 5 × 0.5. The status effect asset can override the zap timing. |
| Energy Wave | Equipment | ∞ | 0 (infinite) | ∞ | **15** per 0.5 s tick | Cooldown 3 s, pulse lasts 5 s |
| Fire | Mod | 10 | 2 | 5 | **5** per 0.5 s for 3 s = **30** total | Burn over time |
| Life Steal | Mod | 10 | 1 | 10 | **0** (no damage) | Heals 30% of damage dealt |
| Phantom Strike | Equipment | ∞ | 0 (infinite) | ∞ | Slam **50**, crit × 3 = **150** | Needs 3 hits to charge |
| Pogo | Mod | 10 | 1 | 10 | **0** (no damage) | Pushes player up, force 10 |
| Pulse Barrier | Equipment | ∞ | 0 (infinite) | ∞ | **0** (no damage) | Shield 100 HP for 10 s, cooldown 40 s |
| Social Distance | Equipment | ∞ | 0 (infinite) | ∞ | Push **20** to all enemies in 5 m | Push force 35 |
| Phantom Strike (tutorial copy) | Equipment | ∞ | 0 (infinite) | ∞ | Slam 50, crit × 3 = 150 | `phantomstrike tutorial.asset`, not the main one |

## Notes

- The **Base Damage** field is 0 on every mod asset. The damage numbers above come from each mod's own fields.
- **Uses** = Max Durability ÷ Durability per Use, for mods. Equipment has **Infinite Durability** on, so its durability fields are ignored.
- **Electric's total** is not listed. Its status effect asset can change the zap timing, and that asset was not checked.
- The tutorial Phantom Strike asset uses 3 durability per use, not 1. Check which one the tutorial loads before changing either.
- A mod at 0 durability is BROKEN. It stays in its slot until moved to inventory. Equipment never breaks.
- Energy Wave will be replaced by the **WAVE** mod (phase 2 of the CMA rework).
