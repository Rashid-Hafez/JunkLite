using UnityEngine;
using System.Collections;

namespace junklite
{
    public class DamageFlashUniversal : MonoBehaviour
    {
        [SerializeField] private float flashDuration = 0.1f;
        [SerializeField] private float flashAmount = 0.4f;
        [SerializeField] private float normalAmount = 1f;
        [SerializeField] private bool isSpine = false;
        [SerializeField] private Color flashColor = Color.white;
        [Tooltip("Spine Sprite shader only: brightness of the flash overlay. Above 1 blooms. The flash amount sets how much of the body it covers (0 = fully).")]
        [SerializeField, Min(0f)] private float overlayIntensity = 2f;
        private Renderer[] _renderers;
        private bool[] _supportsFlashAmount;
        private bool[] _supportsFlashColor;
        private bool[] _supportsOverlay;
        private Coroutine _flashCoroutine;
        private MaterialPropertyBlock _propertyBlock;
        private static readonly int AmountToFlashId = Shader.PropertyToID("_AmountToFlash");
        private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");
        // Spine Sprite shader. The material also needs the _COLOR_ADJUST keyword.
        private static readonly int OverlayColorId = Shader.PropertyToID("_OverlayColor");

        private void Awake()
        {
            _renderers = isSpine
                ? GetComponentsInChildren<Renderer>(true)
                : GetComponentsInChildren<SpriteRenderer>(true);
            _propertyBlock = new MaterialPropertyBlock();
            CacheSupportedProperties();
        }

        private void CacheSupportedProperties()
        {
            _supportsFlashAmount = new bool[_renderers.Length];
            _supportsFlashColor = new bool[_renderers.Length];
            _supportsOverlay = new bool[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer renderer = _renderers[i];
                if (renderer == null) continue;

                Material[] materials = renderer.sharedMaterials;
                for (int j = 0; j < materials.Length; j++)
                {
                    Material material = materials[j];
                    if (material == null) continue;
                    _supportsFlashAmount[i] |= material.HasProperty(AmountToFlashId);
                    _supportsFlashColor[i] |= material.HasProperty(FlashColorId);
                    _supportsOverlay[i] |= material.HasProperty(OverlayColorId);
                }
            }
        }

        public void Flash()
        {
            if (!gameObject.activeInHierarchy) return;

            if (_flashCoroutine != null)
                StopCoroutine(_flashCoroutine);
            _flashCoroutine = StartCoroutine(FlashCoroutine());
        }

        /// <summary>One-off flash with custom settings (e.g. a full-white charge flash).</summary>
        public void Flash(Color color, float amount, float duration)
        {
            if (!gameObject.activeInHierarchy) return;

            if (_flashCoroutine != null)
                StopCoroutine(_flashCoroutine);
            _flashCoroutine = StartCoroutine(FlashCoroutine(color, amount, duration));
        }

        private IEnumerator FlashCoroutine() => FlashCoroutine(flashColor, flashAmount, flashDuration);

        private IEnumerator FlashCoroutine(Color color, float amount, float duration)
        {
            if (_renderers == null || _renderers.Length == 0) yield break;
            SetFlashProperties(amount, color);

            yield return new WaitForSeconds(duration);
            ResetFlash();
            _flashCoroutine = null;
        }

        private void ResetFlash()
        {
            if (_renderers == null) return;
            SetFlashProperties(normalAmount, flashColor);
        }

        private void SetFlashProperties(float amountToFlash, Color color)
        {
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer renderer = _renderers[i];
                if (renderer == null || (!_supportsFlashAmount[i] && !_supportsFlashColor[i] && !_supportsOverlay[i]))
                    continue;

                _propertyBlock.Clear();
                renderer.GetPropertyBlock(_propertyBlock);
                if (_supportsFlashAmount[i])
                    _propertyBlock.SetFloat(AmountToFlashId, amountToFlash);
                if (_supportsFlashColor[i])
                    _propertyBlock.SetColor(FlashColorId, color);
                if (_supportsOverlay[i])
                {
                    // SetVector skips the colour conversion, so the HDR value reaches the shader as is.
                    Vector4 overlay = color.linear * overlayIntensity;
                    overlay.w = 1f - Mathf.Clamp01(amountToFlash);
                    _propertyBlock.SetVector(OverlayColorId, overlay);
                }
                renderer.SetPropertyBlock(_propertyBlock);
            }
        }

        private void OnDisable()
        {
            if (_flashCoroutine != null)
            {
                StopCoroutine(_flashCoroutine);
                _flashCoroutine = null;
            }
            ResetFlash();
        }
    }
}
