using System.Collections.Generic;
using Spine;
using Spine.Unity;
using UnityEngine;

namespace JunkLite.Rendering
{
    /// <summary>
    /// Attack smear: a crescent swept by the mantis blade. Put it on a child of the skeleton.
    /// The path is read from the playing clip in small fixed steps on a private copy of the skeleton, so the arc is
    /// smooth at any frame rate even though a swing lasts about 0.06 s. Only attachments whose name contains
    /// <see cref="bladeAttachment"/> sweep, so kicks and punches never get an arc. Never changes the character.
    /// Look: the arc material. Off switch: disable this GameObject.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class BladeArc : MonoBehaviour
    {
        const int MaxSamples = 256;
        const float SlowGrace = 0.035f; // clip seconds: swings ease almost to a stop at keyframes, which must not cut the arc
        static readonly int s_State = Shader.PropertyToID("_ArcState");

        [Tooltip("Clips that swing the blades. Others (kicks, punches, the Mantis_2 thrust) keep only their drawn art.")]
        [SerializeField] string[] clips = { "Attack_Punch_Mantis_1", "Attack_Punch_Mantis_3", "Attack_Punch_Mantis_4" };
        [Tooltip("Rig slot with the drawn white slash, hidden during the arc clips if you want only the blue arc. Empty = keep the white pixel-art slash (default).")]
        [SpineSlot, SerializeField] string hideSlashSlot = "";
        [Tooltip("Forearm attachments that show a blade (name contains this).")]
        [SerializeField] string bladeAttachment = "Mantis";
        [Tooltip("Slots that can hold a blade.")]
        [SerializeField] string[] bladeSlots = { "LeftForearm", "RightForearm" };

        [Header("Sweep")]
        [Tooltip("Seconds each part of the arc lives.")]
        [SerializeField, Min(0.02f)] float life = 0.3f;
        [Tooltip("Blade tip speed (skeleton units per clip second) needed to draw. Filters wind-ups and idle drift.")]
        [SerializeField, Min(0f)] float minTipSpeed = 20f;
        [Tooltip("Where the ribbon starts between the elbow (0) and the tip (1).")]
        [SerializeField, Range(0f, 0.95f)] float innerRadius = 0.35f;
        [Tooltip("Stretches the arc past the real blade tip. 1 = exactly the tip.")]
        [SerializeField, Range(1f, 2f)] float reach = 1.05f;
        [Tooltip("Extra ribbon past the blade tip for the glow, as a fraction of the ribbon length. Keep it >= the material's Glow Width.")]
        [SerializeField, Range(0f, 1f)] float glowMargin = 0.2f;
        [Tooltip("Clip seconds between path samples.")]
        [SerializeField, Range(0.002f, 0.02f)] float sampleStep = 0.005f;

        readonly Dictionary<Attachment, int> m_TipVertex = new(); // fixed per attachment, so the tip never jumps corners

        struct Blade { public int slot; public bool sweeping; public Vector2 tip; public bool hasTip; public float slowFor; }

        readonly List<Vector3> m_Vertices = new(MaxSamples * 2);
        readonly List<Vector2> m_Uvs = new(MaxSamples * 2);
        readonly List<bool> m_Joined = new(MaxSamples); // sample connects to the previous sample of the same blade
        readonly List<int> m_Owner = new(MaxSamples);
        readonly List<int> m_Triangles = new(MaxSamples * 6);

        SkeletonAnimation m_Source;
        Skeleton m_Pose;
        Blade[] m_Blades;
        float[] m_World = new float[64];
        Mesh m_Mesh;
        MeshRenderer m_Renderer;
        MaterialPropertyBlock m_Block;
        TrackEntry m_Entry;
        float m_ClipTime, m_Clock, m_Seed, m_PixelsPerUnit = 50f;

        void Awake()
        {
            m_Renderer = GetComponent<MeshRenderer>();
            m_Renderer.enabled = false;
            m_Block = new MaterialPropertyBlock();
            m_Mesh = new Mesh { name = "Blade Arc", hideFlags = HideFlags.HideAndDontSave };
            m_Mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = m_Mesh;
            m_Source = GetComponentInParent<SkeletonAnimation>(true);
        }

        void OnDestroy() => Destroy(m_Mesh);

        void OnEnable()
        {
            if (m_Source != null) m_Source.UpdateComplete += HideDrawnSlash;
        }

        void OnDisable()
        {
            if (m_Source != null) m_Source.UpdateComplete -= HideDrawnSlash;
            ClearSamples();
            m_Entry = null;
            if (m_Renderer != null) m_Renderer.enabled = false;
        }

        void LateUpdate()
        {
            if (m_Source == null || !m_Source.valid) return;
            float dt = Time.deltaTime;
            m_Clock += dt;

            TrackEntry entry = FindSwing();
            if (entry != null) Trace(entry, dt);
            m_Entry = entry;

            if (m_Vertices.Count == 0) return;
            DropOldSamples();
            BuildMesh();
        }

        TrackEntry FindSwing()
        {
            ExposedList<TrackEntry> tracks = m_Source.AnimationState.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                TrackEntry e = tracks.Items[i];
                if (e != null && e.Animation != null && System.Array.IndexOf(clips, e.Animation.Name) >= 0) return e;
            }
            return null;
        }

        /// <summary>After the clip is applied, before the mesh is built. The next Apply restores the slot by itself.</summary>
        void HideDrawnSlash(ISkeletonAnimation _)
        {
            if (string.IsNullOrEmpty(hideSlashSlot) || FindSwing() == null) return;
            Slot slot = m_Source.Skeleton.FindSlot(hideSlashSlot);
            if (slot != null) slot.Attachment = null;
        }

        void EnsurePose()
        {
            SkeletonData data = m_Source.Skeleton.Data;
            if (m_Pose != null && m_Pose.Data == data) return;
            m_Pose = new Skeleton(data);
            m_Blades = new Blade[bladeSlots.Length];
            for (int i = 0; i < bladeSlots.Length; i++)
            {
                SlotData slot = data.FindSlot(bladeSlots[i]);
                m_Blades[i].slot = slot != null ? slot.Index : -1;
            }
            m_PixelsPerUnit = 1f / Mathf.Max(m_Source.SkeletonDataAsset.scale, 1e-4f);
        }

        void Trace(TrackEntry entry, float dt)
        {
            EnsurePose();
            float now = entry.AnimationTime;
            if (entry != m_Entry || now < m_ClipTime)
            {
                // A facing swap copies a half-played clip to the other rig: pick it up here, don't redraw the whole swing.
                m_ClipTime = Mathf.Max(entry.AnimationStart, now - Mathf.Max(dt * entry.TimeScale, sampleStep));
                m_Seed = Random.Range(0, 200);
                for (int i = 0; i < m_Blades.Length; i++) { m_Blades[i].hasTip = false; m_Blades[i].sweeping = false; }
            }

            float span = now - m_ClipTime;
            if (span <= 0f) return;
            int steps = Mathf.Clamp(Mathf.CeilToInt(span / sampleStep), 1, 64);
            float step = span / steps;
            m_Pose.ScaleX = m_Source.Skeleton.ScaleX;
            m_Pose.ScaleY = m_Source.Skeleton.ScaleY;
            for (int s = 1; s <= steps; s++)
            {
                m_Pose.SetToSetupPose();
                entry.Animation.Apply(m_Pose, 0f, m_ClipTime + step * s, false, null, 1f, MixBlend.Setup, MixDirection.In);
                m_Pose.UpdateWorldTransform(Skeleton.Physics.Pose);
                float birth = m_Clock - dt * (1f - (float)s / steps);
                for (int b = 0; b < m_Blades.Length; b++) Sample(b, step, birth);
            }
            m_ClipTime = now;
        }

        void Sample(int index, float step, float birth)
        {
            ref Blade blade = ref m_Blades[index];
            Vector2 elbow = default, tip = default;
            if (blade.slot < 0 || !TryGetBlade(m_Pose.Slots.Items[blade.slot], out elbow, out tip))
            {
                blade.hasTip = blade.sweeping = false;
                return;
            }

            bool fast = blade.hasTip && (tip - blade.tip).magnitude / step >= minTipSpeed;
            blade.slowFor = fast ? 0f : blade.slowFor + step;
            bool sweep = fast || (blade.sweeping && blade.slowFor <= SlowGrace);
            blade.tip = tip;
            blade.hasTip = true;
            if (sweep && m_Joined.Count < MaxSamples)
            {
                m_Vertices.Add(Vector2.LerpUnclamped(elbow, tip, innerRadius));
                m_Vertices.Add(Vector2.LerpUnclamped(elbow, tip, reach + glowMargin * (reach - innerRadius)));
                m_Uvs.Add(new Vector2(birth, 0f));
                m_Uvs.Add(new Vector2(birth, 1f + glowMargin));
                m_Joined.Add(blade.sweeping);
                m_Owner.Add(index);
            }
            blade.sweeping = sweep;
        }

        /// <summary>Elbow = the slot's bone. Tip = the attachment vertex farthest from it when first seen.</summary>
        bool TryGetBlade(Slot slot, out Vector2 elbow, out Vector2 tip)
        {
            elbow = new Vector2(slot.Bone.WorldX, slot.Bone.WorldY);
            tip = elbow;
            Attachment attachment = slot.Attachment;
            if (attachment == null || !attachment.Name.Contains(bladeAttachment)) return false;

            int count;
            if (attachment is RegionAttachment region)
            {
                count = 8;
                region.ComputeWorldVertices(slot, m_World, 0);
            }
            else if (attachment is MeshAttachment mesh)
            {
                count = mesh.WorldVerticesLength;
                if (m_World.Length < count) m_World = new float[count];
                mesh.ComputeWorldVertices(slot, m_World);
            }
            else return false;

            if (!m_TipVertex.TryGetValue(attachment, out int vertex))
            {
                float best = 0f;
                for (int i = 0; i < count; i += 2)
                {
                    float d = (new Vector2(m_World[i], m_World[i + 1]) - elbow).sqrMagnitude;
                    if (d > best) { best = d; vertex = i; }
                }
                m_TipVertex.Add(attachment, vertex);
            }
            tip = new Vector2(m_World[vertex], m_World[vertex + 1]);
            return true;
        }

        void ClearSamples()
        {
            m_Vertices.Clear();
            m_Uvs.Clear();
            m_Joined.Clear();
            m_Owner.Clear();
        }

        void DropOldSamples()
        {
            int dead = 0;
            while (dead < m_Joined.Count && m_Clock - m_Uvs[dead * 2].x > life) dead++;
            if (dead == 0) return;
            m_Vertices.RemoveRange(0, dead * 2);
            m_Uvs.RemoveRange(0, dead * 2);
            m_Joined.RemoveRange(0, dead);
            m_Owner.RemoveRange(0, dead);
        }

        void BuildMesh()
        {
            m_Triangles.Clear();
            for (int i = 1; i < m_Joined.Count; i++)
            {
                if (!m_Joined[i]) continue;
                int previous = i - 1;
                while (previous >= 0 && m_Owner[previous] != m_Owner[i]) previous--;
                if (previous < 0) continue;
                int a = previous * 2, b = i * 2;
                m_Triangles.Add(a); m_Triangles.Add(a + 1); m_Triangles.Add(b);
                m_Triangles.Add(b); m_Triangles.Add(a + 1); m_Triangles.Add(b + 1);
            }

            m_Mesh.Clear();
            m_Renderer.enabled = m_Triangles.Count > 0;
            if (m_Triangles.Count == 0) return;
            m_Mesh.SetVertices(m_Vertices);
            m_Mesh.SetUVs(0, m_Uvs);
            m_Mesh.SetTriangles(m_Triangles, 0);
            m_Block.SetVector(s_State, new Vector4(m_Clock, life, m_PixelsPerUnit, m_Seed));
            m_Renderer.SetPropertyBlock(m_Block);
        }
    }
}
