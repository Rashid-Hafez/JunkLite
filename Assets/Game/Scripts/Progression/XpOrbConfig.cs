using UnityEngine;

namespace junklite
{
    /// <summary>
    /// Read-only tuning for the XP orbs an enemy drops on a player kill (<see cref="XpOrbSystem"/>).
    /// Loaded from Resources/XpOrbConfig. Runtime state (orb positions, timers, pending XP) lives on the system.
    /// Without this asset (or with <see cref="enabled"/> off) kill XP is granted at once, as before.
    /// </summary>
    [CreateAssetMenu(menuName = "JunkLite/Progression/XP Orb Config", fileName = ResourceName)]
    public sealed class XpOrbConfig : ScriptableObject
    {
        public const string ResourceName = "XpOrbConfig";

        [Tooltip("Off: kill XP is granted instantly with no orbs.")]
        public bool enabled = true;

        [Header("Prefabs")]
        [Tooltip("One orb: a quad (local X = length, local Y = width) with an additive material and PixelateKeepCrisp. Pooled.")]
        public Renderer orbPrefab;
        [Tooltip("Played at the player when the last orb of one kill is absorbed: flash + outward particles. Pooled.")]
        public ParticleSystem burstPrefab;
        [Min(1)] public int poolSize = 64;
        [Min(1)] public int burstPoolSize = 4;

        [Header("Count")]
        [Tooltip("XP carried by one orb before rounding. 25 XP at 5 per orb = 5 orbs.")]
        [Min(1)] public int experiencePerOrb = 5;
        [Min(1)] public int minOrbs = 3;
        [Min(1)] public int maxOrbs = 10;

        [Header("Look")]
        [ColorUsage(true, true), Tooltip("HDR: intensity above 1 glows through bloom.")]
        public Color glowColor = new(0.8f, 3f, 8f, 1f);
        [Tooltip("Shader colour property the glow is written to (URP particles: _BaseColor).")]
        public string colorProperty = "_BaseColor";
        [Tooltip("Orb diameter while floating.")]
        [Min(0.01f)] public float size = 0.6f;
        [Tooltip("Width multiplier at full homing speed: below 1 makes the orb thinner as it speeds up.")]
        [Range(0.05f, 1f)] public float minWidth = 0.35f;
        [Tooltip("Extra length per unit of speed (world units per m/s), along the direction of travel.")]
        [Min(0f)] public float stretchPerSpeed = 0.045f;
        [Tooltip("Longest the orb may get, in multiples of its size.")]
        [Min(1f)] public float maxStretch = 6f;
        [Tooltip("Gentle size pulse while floating.")]
        [Range(0f, 0.5f)] public float pulse = 0.15f;
        [Min(0f)] public float pulseSpeed = 9f;

        [Header("Drop and float")]
        [Tooltip("Outward pop speed when dropped (random in range).")]
        public Vector2 popSpeed = new(2.5f, 4.5f);
        [Tooltip("Extra upward pop speed.")]
        [Min(0f)] public float popUp = 2f;
        [Tooltip("How fast the pop slows down while floating (per second).")]
        [Min(0f)] public float floatDrag = 5f;
        [Tooltip("Seconds an orb floats before homing (random in range, so they leave one by one).")]
        public Vector2 floatTime = new(0.35f, 0.7f);
        [Tooltip("Bob height while floating.")]
        [Min(0f)] public float bobHeight = 0.08f;

        [Header("Homing")]
        [Tooltip("Speed when homing starts.")]
        [Min(0f)] public float startSpeed = 3f;
        [Tooltip("Top speed, reached as the orb closes in.")]
        [Min(0.1f)] public float maxSpeed = 28f;
        [Tooltip("Speed gained per second regardless of distance, so orbs always arrive.")]
        [Min(0f)] public float acceleration = 25f;
        [Tooltip("Distance below which speed ramps towards max speed.")]
        [Min(0.1f)] public float rampDistance = 5f;
        [Tooltip("Speed ramp by closeness: x = 0 at ramp distance, 1 at the player. y = 0 start speed, 1 max speed.")]
        public AnimationCurve speedByCloseness = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("How fast the orb turns towards the player (degrees per second). Lower = wider curves.")]
        [Min(1f)] public float turnRate = 720f;
        [Tooltip("Absorbed when this close to the player's centre.")]
        [Min(0.01f)] public float absorbRadius = 0.25f;
        [Tooltip("Safety: an orb alive this long is absorbed (XP granted) wherever it is.")]
        [Min(0.5f)] public float timeout = 4f;

        [Header("Burst (last orb of a kill)")]
        [Tooltip("Outward particles per burst.")]
        [Min(0)] public int burstParticles = 14;
        [Tooltip("Outward particle speed (random in range).")]
        public Vector2 burstSpeed = new(3f, 6f);
        [Min(0.01f)] public float burstParticleSize = 0.2f;
        [Min(0.01f)] public float burstParticleLifetime = 0.35f;
        [Tooltip("Size of the central flash. 0 = no flash.")]
        [Min(0f)] public float flashSize = 2f;
        [Min(0.01f)] public float flashLifetime = 0.12f;
        [ColorUsage(true, true), Tooltip("HDR colour of the burst and flash.")]
        public Color burstColor = new(1f, 3.5f, 8f, 1f);

        public int OrbCountFor(int experience)
        {
            if (experience <= 0) return 0;
            int count = Mathf.CeilToInt(experience / (float)Mathf.Max(1, experiencePerOrb));
            int low = Mathf.Max(1, minOrbs);
            return Mathf.Min(experience, Mathf.Clamp(count, low, Mathf.Max(low, maxOrbs)));
        }

        /// <summary>XP of orb <paramref name="index"/> of <paramref name="count"/>; the shares always sum to <paramref name="total"/>.</summary>
        public static int ShareFor(int total, int count, int index)
        {
            if (count <= 0 || total <= 0) return 0;
            return total / count + (index < total % count ? 1 : 0);
        }
    }
}
