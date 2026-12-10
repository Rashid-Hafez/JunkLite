using UnityEngine;
using UnityEngine.Rendering;

namespace JunkLite.Rendering
{
    /// <summary>
    /// Keeps this object's renderers (and its children's) full resolution under the Pixelate World effect.
    /// It only sets PixelCrisp* rendering layer bits, which affect drawing, not physics or gameplay layers.
    /// Use it on the drone, interactables, enemies, fog cards and VFX prefabs.
    /// Applied once in Awake. Renderers parented in later need <see cref="Apply"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PixelateKeepCrisp : MonoBehaviour
    {
        public enum Coverage
        {
            [Tooltip("Per renderer: opaque materials -> Solid, additive materials -> Additive, everything else -> Alpha.")]
            Auto,
            [Tooltip("Coverage from texture alpha: sprites, Spine, alpha-blended VFX and fog cards.")]
            Alpha,
            [Tooltip("Coverage from brightness: additive glows whose textures have alpha 1 on black.")]
            Additive,
            [Tooltip("Full coverage: opaque meshes (their texture alpha is often smoothness, not transparency).")]
            Solid,
        }

        [SerializeField] Coverage coverage = Coverage.Auto;
        [SerializeField] bool includeChildren = true;

        void Awake() => Apply();

        /// <summary>Adds the matching crisp rendering layer bit to every renderer under this object.</summary>
        public void Apply()
        {
            uint alphaBit = PixelateWorldFeature.CrispBit;
            uint additiveBit = PixelateWorldFeature.CrispAdditiveBit;
            uint solidBit = PixelateWorldFeature.CrispSolidBit;
            uint allCrisp = alphaBit | additiveBit | solidBit;
            if (allCrisp == 0) return;

            Renderer[] renderers = includeChildren
                ? GetComponentsInChildren<Renderer>(true)
                : GetComponents<Renderer>();

            foreach (Renderer r in renderers)
            {
                uint bit = Resolve(r.sharedMaterial) switch
                {
                    Coverage.Additive => additiveBit,
                    Coverage.Solid => solidBit,
                    _ => alphaBit,
                };
                if (bit == 0) continue;

                // Clearing the other crisp bits also turns "Everything" (an old particle default, which the mask
                // shader rejects) into a real opt-in.
                r.renderingLayerMask = (r.renderingLayerMask & ~allCrisp) | bit;
            }
        }

        static readonly int s_DstBlend = Shader.PropertyToID("_DstBlend");

        Coverage Resolve(Material material)
        {
            if (coverage != Coverage.Auto) return coverage;
            if (material == null) return Coverage.Alpha;
            if (IsAdditive(material)) return Coverage.Additive;
            return material.renderQueue < (int)RenderQueue.AlphaTest ? Coverage.Solid : Coverage.Alpha;
        }

        static bool IsAdditive(Material material)
        {
            if (material.HasProperty(s_DstBlend) && Mathf.Approximately(material.GetFloat(s_DstBlend), (float)BlendMode.One))
                return true;
            return material.shader != null && material.shader.name.IndexOf("Additive", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
