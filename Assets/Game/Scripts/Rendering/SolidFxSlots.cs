using Spine;
using Spine.Unity;
using UnityEngine;

namespace JunkLite.Rendering
{
    /// <summary>
    /// Keeps hand-drawn effect slots (the white pixel-art slash) fully solid: any slot alpha above zero becomes 1,
    /// so a slot fade keyed in Spine never dims, washes or alpha-clips the drawn art. Alpha 0 still hides it.
    /// Put it on the skeleton GameObject. Off switch: disable this component.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SkeletonAnimation))]
    public sealed class SolidFxSlots : MonoBehaviour
    {
        [Tooltip("Slots with drawn effects that must never fade.")]
        [SpineSlot, SerializeField] string[] slots = { "SlashFX", "SlashFX2" };

        SkeletonAnimation m_Skeleton;
        Slot[] m_Slots;

        void Awake() => m_Skeleton = GetComponent<SkeletonAnimation>();

        void OnEnable()
        {
            m_Slots = null;
            m_Skeleton.UpdateComplete += MakeSolid;
        }

        void OnDisable() => m_Skeleton.UpdateComplete -= MakeSolid;

        /// <summary>After the clip is applied, before the mesh is built. The next Apply sets the keyed alpha again.</summary>
        void MakeSolid(ISkeletonAnimation _)
        {
            Skeleton skeleton = m_Skeleton.Skeleton;
            if (skeleton == null) return;
            if (m_Slots == null || (m_Slots.Length > 0 && m_Slots[0] != null && m_Slots[0].Skeleton != skeleton))
            {
                m_Slots = new Slot[slots.Length];
                for (int i = 0; i < slots.Length; i++) m_Slots[i] = skeleton.FindSlot(slots[i]);
            }
            for (int i = 0; i < m_Slots.Length; i++)
            {
                Slot slot = m_Slots[i];
                if (slot != null && slot.Attachment != null && slot.A > 0f) slot.A = 1f;
            }
        }
    }
}
