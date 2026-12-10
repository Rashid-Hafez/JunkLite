#if UNITY_EDITOR
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace junklite
{
    /// <summary>Row for a float: a slider plus a number box (which accepts values past the slider).</summary>
    public sealed class AnimationTunerSliderRow : AnimationTunerRow
    {
        [SerializeField] private Slider slider;
        [SerializeField] private TMP_InputField valueInput;

        private float sliderMin;
        private float sliderMax;

        protected override void OnBind(TuningField field)
        {
            sliderMin = field.Min;
            sliderMax = Mathf.Max(field.Max, field.Min + 0.01f);
            if (slider != null)
            {
                slider.wholeNumbers = false;
                slider.minValue = sliderMin;
                slider.maxValue = sliderMax;
                slider.onValueChanged.AddListener(v => Notify(Round(v)));
            }
            if (valueInput != null)
                valueInput.onEndEdit.AddListener(OnTyped);
        }

        protected override void ShowValue(float value)
        {
            if (slider != null)
            {
                // Typed values can sit outside the slider; widen it so the handle stays honest.
                if (value < slider.minValue) slider.minValue = value;
                if (value > slider.maxValue) slider.maxValue = value;
                slider.SetValueWithoutNotify(value);
            }
            if (valueInput != null && !valueInput.isFocused)
                valueInput.SetTextWithoutNotify(Format(value));
        }

        private void OnTyped(string text)
        {
            if (TryParse(text, out float value))
                Notify(Round(value));
            else if (slider != null)
                valueInput.SetTextWithoutNotify(Format(slider.value));
        }

        private static bool TryParse(string text, out float value) =>
            float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        private static float Round(float value) => Mathf.Round(value * 1000f) / 1000f;

        private static string Format(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
#endif
