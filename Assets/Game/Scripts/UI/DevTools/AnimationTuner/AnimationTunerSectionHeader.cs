#if UNITY_EDITOR
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace junklite
{
    /// <summary>Clickable section header: folds its rows and shows how many values changed.</summary>
    public sealed class AnimationTunerSectionHeader : MonoBehaviour
    {
        [SerializeField] private Button button;
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text count;
        [Tooltip("Rotated 90 degrees (pointing right) while the section is folded.")]
        [SerializeField] private RectTransform chevron;

        public void Bind(string sectionTitle, Action onClicked)
        {
            if (title != null) title.text = sectionTitle;
            if (button != null) button.onClick.AddListener(() => onClicked?.Invoke());
        }

        public void Show(bool expanded, int changed, int total)
        {
            if (chevron != null) chevron.localEulerAngles = new Vector3(0f, 0f, expanded ? 0f : 90f);
            if (count != null) count.text = changed > 0 ? $"<b>{changed} changed</b>  ·  {total}" : total.ToString();
        }
    }
}
#endif
