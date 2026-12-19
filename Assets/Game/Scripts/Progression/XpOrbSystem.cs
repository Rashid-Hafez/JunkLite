using UnityEngine;
using UnityEngine.SceneManagement;

namespace junklite
{
    /// <summary>
    /// Kill XP as orbs: an enemy's reward drops as glowing orbs that float, home in on the player (speeding up and
    /// stretching along their travel) and grant their share of XP as each one is absorbed. When the last orb of a kill
    /// lands, a flash and outward particles play at the player. The XP total is exactly the enemy's reward.
    /// Persistent and self-created on the Game Root (<see cref="Ensure"/>); tuning is <see cref="XpOrbConfig"/>.
    /// Pending XP is never lost: it is granted at once on player death or spawn, scene change, disable, per-orb timeout,
    /// a missing player, a full pool, and while a level preview is active.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class XpOrbSystem : MonoBehaviour
    {
        public static XpOrbSystem Instance { get; private set; }

        [SerializeField] private XpOrbConfig config;

        private struct Orb
        {
            public Vector3 position;
            public Vector3 direction;
            public Vector3 popVelocity;
            public float speed;
            public float age;
            public float floatEnd;
            public float phase;
            public int experience;
            public int group;
            public bool homing;
        }

        private Orb[] orbs;
        private Transform[] orbTransforms;
        private int orbCount;
        private int[] groupRemaining;
        private PlayerProgression[] groupProgression;
        private int[] freeGroups;
        private int freeGroupCount;
        private ParticleSystem[] bursts;
        private ParticleSystemRenderer[] burstRenderers;
        private int nextBurst;
        private MaterialPropertyBlock block;
        private int colorId;
        private PlayerCharacter target;
        private PlayerLifecycle boundLifecycle;
        private bool poolBuilt;

        public XpOrbConfig Config => config;
        public int ActiveOrbs => orbCount;

        public static XpOrbSystem Ensure(Transform parent = null)
        {
            if (Instance != null) return Instance;
            if (parent != null) return parent.GetComponent<XpOrbSystem>() ?? parent.gameObject.AddComponent<XpOrbSystem>();
            var go = new GameObject("XP Orb System");
            DontDestroyOnLoad(go);
            return go.AddComponent<XpOrbSystem>();
        }

        /// <summary>
        /// The one entry point for kill XP. Drops orbs that grant <paramref name="experience"/> as they are absorbed,
        /// or grants it at once outside Play Mode, while previewing, or when orbs are unavailable.
        /// </summary>
        public static void Award(PlayerProgression progression, int experience, Vector3 dropPosition, Component owner)
        {
            if (progression == null || experience <= 0) return;
            XpOrbSystem system = null;
            if (Application.isPlaying && !progression.IsPreviewing) system = Instance != null ? Instance : Ensure();
            if (system == null || !system.TrySpawn(progression, experience, dropPosition, owner))
                progression.AddExperience(experience);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            if (config == null) config = Resources.Load<XpOrbConfig>(XpOrbConfig.ResourceName);
            block = new MaterialPropertyBlock();
            SceneManager.activeSceneChanged += OnSceneChanged;
        }

        private void OnDisable() => FlushAll();

        private void OnDestroy()
        {
            if (Instance != this) return;
            FlushAll();
            UnbindLifecycle();
            SceneManager.activeSceneChanged -= OnSceneChanged;
            Instance = null;
        }

        private bool Usable => config != null && config.enabled && config.orbPrefab != null && isActiveAndEnabled;

        private bool TrySpawn(PlayerProgression progression, int experience, Vector3 dropPosition, Component owner)
        {
            if (!Usable) return false;
            BuildPool();
            BindLifecycle();

            PlayerCharacter player = boundLifecycle != null ? boundLifecycle.Player : null;
            if (player == null && owner != null) player = owner.GetComponentInParent<PlayerCharacter>();
            if (player == null || !player.isActiveAndEnabled) return false;
            target = player;

            int count = config.OrbCountFor(experience);
            if (count <= 0 || freeGroupCount == 0) return false;
            int free = orbs.Length - orbCount;
            if (free <= 0) return false;
            // Overflow beyond the pool is granted at once; the orbs that fit carry the rest.
            int spawned = Mathf.Min(count, free);
            int overflow = 0;
            for (int i = spawned; i < count; i++) overflow += XpOrbConfig.ShareFor(experience, count, i);

            int group = freeGroups[--freeGroupCount];
            groupRemaining[group] = spawned;
            groupProgression[group] = progression;

            Color color = config.glowColor;
            for (int i = 0; i < spawned; i++)
            {
                Vector2 flat = Random.insideUnitCircle.normalized;
                Vector3 pop = new Vector3(flat.x, Mathf.Abs(flat.y) * 0.5f, flat.y * 0.35f) * Random.Range(config.popSpeed.x, config.popSpeed.y)
                              + Vector3.up * config.popUp;
                int index = orbCount++;
                orbs[index] = new Orb
                {
                    position = dropPosition,
                    direction = pop.sqrMagnitude > 0.0001f ? pop.normalized : Vector3.up,
                    popVelocity = pop,
                    speed = 0f,
                    age = 0f,
                    floatEnd = Random.Range(config.floatTime.x, config.floatTime.y),
                    phase = Random.value * 6.2831f,
                    experience = XpOrbConfig.ShareFor(experience, count, i),
                    group = group,
                    homing = false,
                };
                Transform t = orbTransforms[index];
                t.position = dropPosition;
                Renderer r = t.GetComponent<Renderer>();
                r.GetPropertyBlock(block);
                block.SetColor(colorId, color);
                r.SetPropertyBlock(block);
                t.gameObject.SetActive(true);
            }

            if (overflow > 0) progression.AddExperience(overflow);
            return true;
        }

        private void BuildPool()
        {
            if (poolBuilt) return;
            poolBuilt = true;
            colorId = Shader.PropertyToID(string.IsNullOrEmpty(config.colorProperty) ? "_BaseColor" : config.colorProperty);

            int size = Mathf.Max(1, config.poolSize);
            orbs = new Orb[size];
            orbTransforms = new Transform[size];
            groupRemaining = new int[size];
            groupProgression = new PlayerProgression[size];
            freeGroups = new int[size];
            for (int i = 0; i < size; i++) freeGroups[i] = size - 1 - i;
            freeGroupCount = size;

            var root = new GameObject("XP Orbs").transform;
            root.SetParent(transform, false);
            for (int i = 0; i < size; i++)
            {
                Renderer orb = Instantiate(config.orbPrefab, root);
                orb.gameObject.SetActive(false);
                orbTransforms[i] = orb.transform;
            }

            int burstSize = config.burstPrefab != null ? Mathf.Max(1, config.burstPoolSize) : 0;
            bursts = new ParticleSystem[burstSize];
            burstRenderers = new ParticleSystemRenderer[burstSize];
            for (int i = 0; i < burstSize; i++)
            {
                bursts[i] = Instantiate(config.burstPrefab, root);
                burstRenderers[i] = bursts[i].GetComponent<ParticleSystemRenderer>();
            }
        }

        private void LateUpdate()
        {
            if (orbCount == 0) return;
            if (target == null || !target.isActiveAndEnabled) { FlushAll(); return; }

            float dt = Time.deltaTime;
            Vector3 goal = target.VFXCenter;
            Camera cam = Camera.main;
            Vector3 camForward = cam != null ? cam.transform.forward : Vector3.forward;
            Vector3 camRight = cam != null ? cam.transform.right : Vector3.right;
            float maxSpeed = Mathf.Max(0.1f, config.maxSpeed);
            float turnRadians = config.turnRate * Mathf.Deg2Rad;

            for (int i = orbCount - 1; i >= 0; i--)
            {
                ref Orb orb = ref orbs[i];
                orb.age += dt;
                bool absorbed = orb.age >= config.timeout;
                Vector3 velocity;

                if (!orb.homing && orb.age < orb.floatEnd)
                {
                    orb.popVelocity *= Mathf.Exp(-config.floatDrag * dt);
                    float bob = Mathf.Cos(orb.age * config.pulseSpeed * 0.5f + orb.phase) * config.bobHeight * config.pulseSpeed * 0.5f;
                    velocity = orb.popVelocity + Vector3.up * bob;
                    orb.position += velocity * dt;
                }
                else
                {
                    if (!orb.homing)
                    {
                        orb.homing = true;
                        orb.speed = config.startSpeed;
                        Vector3 pop = orb.popVelocity;
                        orb.direction = pop.sqrMagnitude > 0.01f ? pop.normalized : (goal - orb.position).normalized;
                    }
                    Vector3 toGoal = goal - orb.position;
                    float distance = toGoal.magnitude;
                    float closeness = 1f - Mathf.Clamp01(distance / config.rampDistance);
                    float ramp = Mathf.Lerp(config.startSpeed, maxSpeed, config.speedByCloseness.Evaluate(closeness));
                    orb.speed = Mathf.Min(maxSpeed, Mathf.Max(orb.speed + config.acceleration * dt, ramp));
                    if (distance > 0.0001f)
                    {
                        // Turn harder up close so fast orbs land instead of orbiting.
                        float turn = turnRadians * (1f + 4f * closeness) * dt;
                        orb.direction = Vector3.RotateTowards(orb.direction, toGoal / distance, turn, 0f);
                    }
                    float step = orb.speed * dt;
                    if (distance <= config.absorbRadius || step >= distance)
                    {
                        absorbed = true;
                        orb.position = goal;
                    }
                    else orb.position += orb.direction * step;
                    velocity = orb.direction * orb.speed;
                }

                if (absorbed) { Absorb(i, true); continue; }
                Place(orbTransforms[i], orb, velocity, camForward, camRight, maxSpeed);
            }
        }

        private void Place(Transform t, in Orb orb, Vector3 velocity, Vector3 camForward, Vector3 camRight, float maxSpeed)
        {
            float speed = velocity.magnitude;
            Vector3 travel = velocity - camForward * Vector3.Dot(velocity, camForward);
            Vector3 dir = travel.sqrMagnitude > 0.0001f ? travel.normalized : camRight;
            // Quad faces the camera with local X (length) along the on-screen direction of travel.
            t.SetPositionAndRotation(orb.position, Quaternion.LookRotation(camForward, Vector3.Cross(camForward, dir)));

            float size = config.size;
            if (!orb.homing) size *= 1f + Mathf.Sin(orb.age * config.pulseSpeed + orb.phase) * config.pulse;
            float speed01 = Mathf.Clamp01(speed / maxSpeed);
            float width = size * Mathf.Lerp(1f, config.minWidth, speed01);
            float length = Mathf.Clamp(size + speed * config.stretchPerSpeed, width, size * config.maxStretch);
            t.localScale = new Vector3(length, width, 1f);
        }

        /// <summary>Grants the orb's XP, frees it, and plays the burst if it was its kill's last orb.</summary>
        private void Absorb(int index, bool allowBurst)
        {
            Orb orb = orbs[index];
            int last = --orbCount;
            orbTransforms[index].gameObject.SetActive(false);
            if (index != last)
            {
                orbs[index] = orbs[last];
                (orbTransforms[index], orbTransforms[last]) = (orbTransforms[last], orbTransforms[index]);
            }

            PlayerProgression progression = groupProgression[orb.group];
            if (--groupRemaining[orb.group] <= 0)
            {
                groupProgression[orb.group] = null;
                freeGroups[freeGroupCount++] = orb.group;
                if (allowBurst) PlayBurst();
            }
            if (progression != null) progression.AddExperience(orb.experience);
        }

        private void PlayBurst()
        {
            if (bursts == null || bursts.Length == 0 || target == null) return;
            ParticleSystem burst = bursts[nextBurst];
            ParticleSystemRenderer burstRenderer = burstRenderers[nextBurst];
            nextBurst = (nextBurst + 1) % bursts.Length;

            Vector3 center = target.VFXCenter;
            burst.transform.position = center;
            if (burstRenderer != null)
            {
                burstRenderer.GetPropertyBlock(block);
                block.SetColor(colorId, config.burstColor);
                burstRenderer.SetPropertyBlock(block);
            }

            Camera cam = Camera.main;
            Vector3 right = cam != null ? cam.transform.right : Vector3.right;
            Vector3 up = cam != null ? cam.transform.up : Vector3.up;
            var emit = new ParticleSystem.EmitParams { applyShapeToPosition = false, position = center, startColor = Color.white };

            if (config.flashSize > 0f)
            {
                emit.velocity = Vector3.zero;
                emit.startSize = config.flashSize;
                emit.startLifetime = config.flashLifetime;
                burst.Emit(emit, 1);
            }

            int count = config.burstParticles;
            emit.startSize = config.burstParticleSize;
            emit.startLifetime = config.burstParticleLifetime;
            for (int i = 0; i < count; i++)
            {
                float angle = (i + Random.value * 0.6f) / Mathf.Max(1, count) * 6.2831f;
                Vector3 dir = right * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                emit.velocity = dir * Random.Range(config.burstSpeed.x, config.burstSpeed.y);
                burst.Emit(emit, 1);
            }
        }

        /// <summary>Grants every orb still in flight at once, with no burst.</summary>
        public void FlushAll()
        {
            while (orbCount > 0) Absorb(orbCount - 1, false);
        }

        private void BindLifecycle()
        {
            PlayerLifecycle lifecycle = PlayerLifecycle.Instance;
            if (lifecycle == boundLifecycle) return;
            UnbindLifecycle();
            boundLifecycle = lifecycle;
            if (boundLifecycle == null) return;
            boundLifecycle.PlayerDied += OnPlayerChanged;
            boundLifecycle.PlayerSpawned += OnPlayerChanged;
        }

        private void UnbindLifecycle()
        {
            if (boundLifecycle == null) return;
            boundLifecycle.PlayerDied -= OnPlayerChanged;
            boundLifecycle.PlayerSpawned -= OnPlayerChanged;
            boundLifecycle = null;
        }

        private void OnPlayerChanged(PlayerCharacter player) => FlushAll();
        private void OnSceneChanged(Scene previous, Scene next) => FlushAll();
    }
}
