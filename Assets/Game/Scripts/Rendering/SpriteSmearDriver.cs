using UnityEngine;

namespace JunkLite.Rendering
{
    /// <summary>
    /// Feeds the player's smear material (JunkLite/Spine/Sprite Smear) with recent motion through a property block.
    /// Lives on the player's skeleton object, next to SkeletonRendererCustomMaterials (which swaps in the smear
    /// material for this instance only). Untick that component to roll back; this driver is then harmless.
    ///
    /// Turns itself on for the dash via Character2D5Controller.OnDashStarted/OnDashEnded. Other actions can call
    /// Pulse() or SetActive(). Writes nothing while idle.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class SpriteSmearDriver : MonoBehaviour
    {
        static readonly int s_Amount = Shader.PropertyToID("_SmearAmount");
        static readonly int s_Vector = Shader.PropertyToID("_SmearVector");
        static readonly int s_Pivot = Shader.PropertyToID("_SmearPivot");
        static readonly int s_Seed = Shader.PropertyToID("_SmearSeed");

        [Header("Noise")]
        [Tooltip("How many times per second the random shards re-roll (the material's Noise Amount sets how strong). Low = choppy, hand-drawn.")]
        [SerializeField] float noiseFps = 12f;

        [Header("Triggers")]
        [Tooltip("Smear while the controller is dashing.")]
        [SerializeField] bool smearOnDash = true;
        [Range(0f, 1f)] [SerializeField] float dashAmount = 1f;

        [Header("Motion")]
        [Tooltip("Seconds of recent motion the trail shows (trail length = speed x this). Material Max Length clamps it.")]
        [SerializeField] float trailSeconds = 0.06f;
        [Tooltip("Below this speed (units/s) the trail shrinks to nothing, so walking never smears.")]
        [SerializeField] float minSpeed = 4f;
        [Tooltip("Time for the smear to build up. Keep short so it peaks during the move.")]
        [SerializeField] float riseTime = 0.02f;
        [Tooltip("Time for the smear to ease out. Higher = longer, softer tail after the dash.")]
        [SerializeField] float relaxTime = 0.08f;
        [Tooltip("Moves the smear pivot along the motion, as a fraction of the body half-width. 0 = body centre (only the trailing legs/arms smear), up to 1 = pivot at the front, so almost the whole body is 'behind' it and smears.")]
        [Range(-1f, 1f)] [SerializeField] float pivotForward = 0f;
        [Tooltip("Keep vertical motion (air dashes, jumps). Off = lane axis only.")]
        [SerializeField] bool allowVertical = false;
        [Tooltip("Speeds above this (units/s) are treated as a teleport (respawn, camera switch) and ignored.")]
        [SerializeField] float teleportSpeed = 120f;

        MeshRenderer m_Renderer;
        MaterialPropertyBlock m_Block;
        junklite.Character2D5Controller m_Controller;

        Vector3 m_PrevPosition;
        Vector3 m_Trail, m_TrailVelocity;
        float m_Amount, m_AmountVelocity;
        bool m_Held;
        float m_PulseAmount, m_PulseEnd;
        bool m_Written;

        public float CurrentAmount => m_Amount;

        /// <summary>Holds the smear on (amount 0..1) until SetActive(false).</summary>
        public void SetActive(bool on, float amount = 1f)
        {
            m_Held = on;
            if (on) m_PulseAmount = Mathf.Max(m_PulseAmount, amount);
        }

        /// <summary>Smear for a short time, e.g. from an attack or animation event.</summary>
        public void Pulse(float amount, float duration)
        {
            m_PulseAmount = Mathf.Max(amount, Time.time < m_PulseEnd ? m_PulseAmount : 0f);
            m_PulseEnd = Mathf.Max(m_PulseEnd, Time.time + duration);
        }

        void Awake()
        {
            m_Renderer = GetComponent<MeshRenderer>();
            m_Block = new MaterialPropertyBlock();
        }

        void OnEnable()
        {
            m_PrevPosition = transform.position;
            m_Trail = m_TrailVelocity = Vector3.zero;
            m_Amount = m_AmountVelocity = 0f;
            m_Controller = GetComponentInParent<junklite.Character2D5Controller>();
            if (m_Controller != null)
            {
                m_Controller.OnDashStarted += HandleDashStarted;
                m_Controller.OnDashEnded += HandleDashEnded;
            }
        }

        void OnDisable()
        {
            if (m_Controller != null)
            {
                m_Controller.OnDashStarted -= HandleDashStarted;
                m_Controller.OnDashEnded -= HandleDashEnded;
            }
            m_Held = false;
            m_PulseEnd = 0f;
            Write(0f, Vector3.zero, Vector3.zero, 0f, 0f, 0f);
            m_Written = false;
        }

        void HandleDashStarted() { if (smearOnDash) SetActive(true, dashAmount); }
        void HandleDashEnded() { if (smearOnDash) SetActive(false); }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            Vector3 position = transform.position;
            if (dt <= 0f) { m_PrevPosition = position; return; } // hit-stop / pause: hold the current smear

            Vector3 velocity = (position - m_PrevPosition) / dt;
            m_PrevPosition = position;
            if (velocity.magnitude > teleportSpeed) velocity = Vector3.zero;
            if (!allowVertical)
            {
                Vector3 laneAxis = m_Controller != null ? m_Controller.transform.right : transform.right;
                velocity = Vector3.Project(velocity, laneAxis);
            }

            bool pulsing = Time.time < m_PulseEnd;
            float targetAmount = m_Held || pulsing ? m_PulseAmount : 0f;
            if (!m_Held && !pulsing) m_PulseAmount = 0f;

            Vector3 targetTrail = velocity.magnitude >= minSpeed ? velocity * trailSeconds : Vector3.zero;
            float trailSmooth = Mathf.Max(targetTrail.sqrMagnitude > m_Trail.sqrMagnitude ? riseTime : relaxTime, 0.0001f);
            float amountSmooth = Mathf.Max(targetAmount > m_Amount ? riseTime : relaxTime, 0.0001f);
            m_Trail = Vector3.SmoothDamp(m_Trail, targetTrail, ref m_TrailVelocity, trailSmooth, Mathf.Infinity, dt);
            m_Amount = Mathf.SmoothDamp(m_Amount, targetAmount, ref m_AmountVelocity, amountSmooth, Mathf.Infinity, dt);

            if (m_Amount < 0.001f && targetAmount <= 0f)
            {
                m_Amount = 0f;
                if (m_Written) { Write(0f, Vector3.zero, Vector3.zero, 0f, 0f, 0f); m_Written = false; }
                return;
            }

            Bounds bounds = m_Renderer.bounds;
            Vector3 dir = m_Trail.sqrMagnitude > 1e-8f ? m_Trail.normalized : Vector3.right;
            Vector3 e = bounds.extents;
            float extent = Mathf.Abs(dir.x) * e.x + Mathf.Abs(dir.y) * e.y + Mathf.Abs(dir.z) * e.z;
            Vector3 pivot = bounds.center + dir * (extent * pivotForward);
            float seed = noiseFps > 0f ? Mathf.Floor(Time.time * noiseFps) % 997f : 0f;
            Write(m_Amount, m_Trail, pivot, extent, e.y, seed);
            m_Written = true;
        }

        void Write(float amount, Vector3 trail, Vector3 pivot, float extent, float halfHeight, float seed)
        {
            if (m_Renderer == null) return;
            m_Renderer.GetPropertyBlock(m_Block);
            m_Block.SetFloat(s_Amount, amount);
            m_Block.SetVector(s_Vector, new Vector4(trail.x, trail.y, trail.z, halfHeight)); // w = body half height, for the edge bias
            m_Block.SetFloat(s_Seed, seed);
            m_Block.SetVector(s_Pivot, new Vector4(pivot.x, pivot.y, pivot.z, extent));
            m_Renderer.SetPropertyBlock(m_Block);
        }
    }
}
