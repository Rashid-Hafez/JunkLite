#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace junklite
{
    /// <summary>Row for a bool: one checkbox.</summary>
    public sealed class AnimationTunerToggleRow : AnimationTunerRow
    {
        [SerializeField] private Toggle toggle;

        protected override void OnBind(TuningField field)
        {
            if (toggle != null)
                toggle.onValueChanged.AddListener(on => Notify(on ? 1f : 0f));
        }

        protected override void ShowValue(float value)
        {
            if (toggle != null)
                toggle.SetIsOnWithoutNotify(value >= 0.5f);
        }
    }
}
#endif
