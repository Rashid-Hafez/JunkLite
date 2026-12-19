# Spine Enemy Damage Flash Setup

Use this as the source of truth when setting up new Spine-based enemies.

## Required Material

- Every Spine enemy uses Cassidy's shader, `Universal Render Pipeline/Spine/Sprite`, on its atlas material. Start from a working enemy material (for example `Rapier_Material`) and set `_MainTex` to the new atlas png.
- **Color Adjustment must be on** (`_COLOR_ADJUST` keyword): the hit flash is the shader's Overlay Color. Without it there is no flash.
- Blend mode follows the texture: straight alpha = *PMA Vertex, Straight Texture* (Grunt, Hyena, Brute); premultiplied png = *PMA* with straight alpha off (Rapier).
- Material variants (Hyena Blue / Green) don't inherit keywords. Set them on the variant too.

## Required Renderer Settings

- The shader is lit. Rendering Layer Mask must include **Default** (Default + Player, like Cassidy) or the level lights skip the enemy and it renders dark.
- Too dark in shadow? Raise **Emission Power** on the material (Emission on, white, no map). It is added to the light and multiplied by the art, so it acts as a light only the enemy gets. Current: 0.4, Grunt 0.8. Material variants need `_EMISSION` enabled themselves.
- Light Probes: **Blend Probes**.

## Required Components

On the enemy root:

- `GruntEnemy` / `HyenaEnemy` / other `EnemyCharacter` subclass
- `Damageable`
- `DamageFlashUniversal`

On the Spine visual object:

- `SkeletonAnimation` (or Spine renderer used by that enemy)

## DamageFlashUniversal Settings (Spine Enemies)

- `isSpine = true`
- `flashAmount` and `flashDuration` tuned per enemy
- `normalAmount` = 1 or higher (no flash at rest)
- `flashColor` and `overlayIntensity` set the colour and brightness (above 1 blooms). `flashAmount` sets how much of the body it covers: 0 = fully, 1 = none.
- `URP_Unlit_DamageFlash` materials still work; there the material's own flash settings apply and `overlayIntensity` is ignored.

## Wiring Notes

- In the enemy script component (`EnemyCharacter` subclass), `damageFlashUniversal` should reference the Spine `DamageFlashUniversal` component.
- If the field is left empty, `EnemyCharacter.Awake()` will auto-find the first `DamageFlashUniversal` in children.
- Avoid adding multiple `DamageFlashUniversal` components unless you are sure which one is referenced.

## Quick Verification Checklist

1. Enemy takes damage and does not disappear.
2. Hit flash appears for `flashDuration`.
3. Material returns to normal value after flash.
4. `DamagePopupManager` still shows damage numbers.

## Common Failure Causes

- Wrong material assigned (most common): Color Adjustment off, or a shader without Overlay Color
- `isSpine` left disabled on a Spine enemy
- Serialized reference points to the wrong `DamageFlashUniversal` when duplicates exist
