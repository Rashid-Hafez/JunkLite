using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace JunkLite.Rendering
{
    /// <summary>
    /// Dash smear: pixel rows streak back from the player's silhouette, on a quad drawn behind the body.
    /// Read-only towards the character: it copies the visible skeleton's mesh into a small texture and never touches
    /// the skeleton's renderer or material. Costs nothing while idle (quad hidden, no capture).
    /// Look: the streak material. Off switch: disable this GameObject.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)] // after Spine has built this frame's mesh
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class DashStreaks : MonoBehaviour
    {
        [Serializable]
        struct Source
        {
            [Tooltip("Skeleton renderer to streak. The first active one is used.")]
            public MeshRenderer renderer;
            [Tooltip("Optional paint mask on the atlas: white = gives off streaks, black = none.")]
            public Texture2D mask;
        }

        static readonly int s_Silhouette = Shader.PropertyToID("_Silhouette");
        static readonly int s_Size = Shader.PropertyToID("_StreakSize");
        static readonly int s_Seed = Shader.PropertyToID("_StreakSeed");
        static readonly int s_CaptureTex = Shader.PropertyToID("_CaptureTex");
        static readonly int s_CaptureMask = Shader.PropertyToID("_CaptureMask");
        static readonly int s_CaptureMatrix = Shader.PropertyToID("_CaptureMatrix");
        static readonly int s_MainTex = Shader.PropertyToID("_MainTex");

        [SerializeField] Source[] sources;

        [Header("Streaks")]
        [Tooltip("Longest streak, world units. Never longer than the distance dashed so far.")]
        [SerializeField, Min(0.1f)] float maxLength = 2.6f;
        [Tooltip("Seconds for the streaks to snap back into the body after the dash.")]
        [SerializeField, Min(0.01f)] float releaseTime = 0.12f;
        [Tooltip("How often the rows re-roll per second. Low = choppy, hand-drawn.")]
        [SerializeField, Min(0f)] float noiseFps = 18f;

        [Header("Capture")]
        [Tooltip("World size of the square around the body that is captured. Must fit the dash pose.")]
        [SerializeField, Min(1f)] float boxSize = 4.6f;
        [Tooltip("Pixels per world unit. Matches the character's art pixels (1 / (Spine import scale x object scale)).")]
        [SerializeField, Min(4f)] float pixelsPerUnit = 36.8f;
        [Tooltip("Moves above this speed (units/s) are teleports and cancel the streaks.")]
        [SerializeField] float teleportSpeed = 120f;

        MeshRenderer m_Quad;
        MaterialPropertyBlock m_Block, m_CaptureBlock;
        CommandBuffer m_Cmd;
        RenderTexture m_Texture;
        junklite.Character2D5Controller m_Controller;
        int m_CapturePass = -1;
        bool m_Dashing;
        float m_Travelled, m_Length, m_Direction = 1f;
        Vector3 m_Previous;

        int BoxPixels => Mathf.Clamp(Mathf.CeilToInt(boxSize * pixelsPerUnit), 16, 512);

        void Awake()
        {
            m_Quad = GetComponent<MeshRenderer>();
            m_Block = new MaterialPropertyBlock();
            m_CaptureBlock = new MaterialPropertyBlock();
            m_Cmd = new CommandBuffer { name = "Dash Streaks Capture" };
            m_Quad.enabled = false;
        }

        void OnEnable()
        {
            m_Controller = GetComponentInParent<junklite.Character2D5Controller>();
            if (m_Controller == null) return;
            m_Controller.OnDashStarted += HandleDashStarted;
            m_Controller.OnDashEnded += HandleDashEnded;
        }

        void OnDisable()
        {
            if (m_Controller != null)
            {
                m_Controller.OnDashStarted -= HandleDashStarted;
                m_Controller.OnDashEnded -= HandleDashEnded;
            }
            Stop();
            if (m_Texture != null) { m_Texture.Release(); Destroy(m_Texture); m_Texture = null; }
        }

        void OnDestroy() => m_Cmd?.Release();

        void HandleDashStarted()
        {
            m_Dashing = true;
            m_Travelled = m_Length = 0f;
            m_Previous = m_Controller.transform.position;
        }

        void HandleDashEnded() => m_Dashing = false;

        void Stop()
        {
            m_Dashing = false;
            m_Length = 0f;
            if (m_Quad != null) m_Quad.enabled = false;
        }

        void LateUpdate()
        {
            if (!m_Dashing && m_Length <= 0f) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return; // hit-stop / pause: hold the frame

            Vector3 right = m_Controller.transform.right;
            Vector3 position = m_Controller.transform.position;
            float step = Vector3.Dot(position - m_Previous, right);
            bool teleported = (position - m_Previous).magnitude / dt > teleportSpeed;
            m_Previous = position;
            if (teleported) { Stop(); return; }

            if (m_Dashing)
            {
                if (Mathf.Abs(step) > 1e-4f) m_Direction = Mathf.Sign(step);
                m_Travelled += Mathf.Abs(step);
                m_Length = Mathf.Min(m_Travelled, maxLength);
            }
            else m_Length -= maxLength / releaseTime * dt;

            if (m_Length * pixelsPerUnit < 1f || !TryGetSource(out Source source, out Mesh mesh))
            {
                m_Quad.enabled = false;
                if (!m_Dashing) m_Length = 0f;
                return;
            }

            Vector3 centre = source.renderer.bounds.center;
            Capture(source, mesh, centre, right);
            PlaceQuad(centre, right);
            m_Quad.enabled = true;
        }

        bool TryGetSource(out Source source, out Mesh mesh)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                MeshRenderer r = sources[i].renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!r.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                source = sources[i];
                mesh = filter.sharedMesh;
                return r.sharedMaterial != null;
            }
            source = default;
            mesh = null;
            return false;
        }

        void Capture(in Source source, Mesh mesh, Vector3 centre, Vector3 right)
        {
            Material material = m_Quad.sharedMaterial;
            if (m_CapturePass < 0) m_CapturePass = material.FindPass("Capture");
            int size = BoxPixels;
            if (m_Texture == null || m_Texture.width != size)
            {
                if (m_Texture != null) { m_Texture.Release(); Destroy(m_Texture); }
                m_Texture = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                { name = "Dash Streaks", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            }

            // World -> lane plane (right, up) -> clip. Flipped where needed so texel row 0 is the feet on every platform.
            float s = 2f * pixelsPerUnit / size, flip = SystemInfo.graphicsUVStartsAtTop ? -1f : 1f;
            Matrix4x4 toClip = Matrix4x4.identity;
            toClip.SetRow(0, new Vector4(right.x * s, right.y * s, right.z * s, -Vector3.Dot(right, centre) * s));
            toClip.SetRow(1, new Vector4(0f, s * flip, 0f, -centre.y * s * flip));
            toClip.SetRow(2, Vector4.zero);

            Material character = source.renderer.sharedMaterial;
            m_CaptureBlock.SetTexture(s_CaptureTex, character.GetTexture(s_MainTex));
            m_CaptureBlock.SetTexture(s_CaptureMask, source.mask != null ? source.mask : Texture2D.whiteTexture);
            m_CaptureBlock.SetMatrix(s_CaptureMatrix, toClip * source.renderer.localToWorldMatrix);

            m_Cmd.Clear();
            m_Cmd.SetRenderTarget(m_Texture);
            m_Cmd.ClearRenderTarget(false, true, Color.clear);
            for (int i = 0; i < mesh.subMeshCount; i++)
                m_Cmd.DrawMesh(mesh, Matrix4x4.identity, material, i, m_CapturePass, m_CaptureBlock);
            Graphics.ExecuteCommandBuffer(m_Cmd);
        }

        void PlaceQuad(Vector3 centre, Vector3 right)
        {
            float box = BoxPixels / pixelsPerUnit;
            float trailPixels = Mathf.Ceil(maxLength * pixelsPerUnit), trail = trailPixels / pixelsPerUnit;
            transform.SetPositionAndRotation(centre - right * (m_Direction * trail * 0.5f),
                Quaternion.LookRotation(Vector3.Cross(right, Vector3.up), Vector3.up));
            Vector3 parent = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            transform.localScale = new Vector3((trail + box) / parent.x, box / parent.y, 1f);

            m_Block.SetTexture(s_Silhouette, m_Texture);
            m_Block.SetVector(s_Size, new Vector4(trailPixels, BoxPixels, m_Direction, m_Length * pixelsPerUnit));
            m_Block.SetFloat(s_Seed, Mathf.Floor(Time.time * noiseFps) % 251f);
            m_Quad.SetPropertyBlock(m_Block);
        }
    }
}
