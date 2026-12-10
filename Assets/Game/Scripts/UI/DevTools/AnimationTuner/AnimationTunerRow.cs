#if UNITY_EDITOR
using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace junklite
{
    /// <summary>Shared row behaviour: label, reset button, "changed" highlight and hover help.</summary>
    public abstract class AnimationTunerRow : MonoBehaviour, IPointerEnterHandler
    {
        [SerializeField] private TMP_Text label;
        [SerializeField] private Button resetButton;
        [Tooltip("Shown while the value differs from its start value. Style it in the prefab.")]
        [SerializeField] private GameObject changedHighlight;

        private Action<TuningField, float> changed;
        private Action<TuningField> reset;
        private Action<TuningField> hovered;

        public TuningField Field { get; private set; }

        public void Bind(TuningField field, Action<TuningField, float> onChanged, Action<TuningField> onReset,
            Action<TuningField> onHovered)
        {
            Field = field;
            changed = onChanged;
            reset = onReset;
            hovered = onHovered;
            if (label != null) label.text = field.Label;
            if (resetButton != null) resetButton.onClick.AddListener(() => reset?.Invoke(Field));
            OnBind(field);
        }

        public void Show(float value, bool changedFromStart)
        {
            ShowValue(value);
            if (changedHighlight != null && changedHighlight.activeSelf != changedFromStart)
                changedHighlight.SetActive(changedFromStart);
            if (resetButton != null && resetButton.gameObject.activeSelf != changedFromStart)
                resetButton.gameObject.SetActive(changedFromStart);
        }

        public void OnPointerEnter(PointerEventData eventData) => hovered?.Invoke(Field);

        protected void Notify(float value) => changed?.Invoke(Field, value);

        protected abstract void OnBind(TuningField field);
        protected abstract void ShowValue(float value);
    }
}
#endif
