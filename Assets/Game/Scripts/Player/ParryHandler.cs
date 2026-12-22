using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace junklite
{
    [RequireComponent(typeof(PlayerState), typeof(PlayerCharacter))]
    public class ParryHandler : MonoBehaviour
    {
        [Header("Parry Settings")]
        [SerializeField] private float parryDuration = 0.25f;
        [SerializeField] private float parryCooldown = 0.2f;
        [SerializeField, Tooltip("How long player input remains locked after successful parry (usually matches the Parry Hit Clip length)")]
        private float parryLockDuration = 0.3f;
        [Tooltip("Clip played when the parry starts. A rig without it plays nothing; the parry itself is timed, not clip-driven.")]
        [SerializeField] private string parryStartClip = "Perry_1";
        [Tooltip("Clip played on a successful parry. It replaces the whole pose, with no blend.")]
        [SerializeField] private string parryHitClip = "Perry_2";
        [SerializeField] private float parryRadius = 3f;
        [SerializeField] private LayerMask enemyLayer;
        [SerializeField] private GameObject parryVFXPrefab;
        [SerializeField] private GameObject VisualEffectParry;
        [SerializeField] private float pushForce = 20.5f;
        [SerializeField] private float pushDuration = 0.25f; // short push window; independent from parry stun duration
        [SerializeField] private float stunDuration = 0.3f;

        [SerializeField] private float parryStunDuration = 0.5f; // how long enemies are stunned when hit by a parry (primary attacker gets full duration, others get half)

        [Header("Feedback")]
        [SerializeField] private float hitstopDuration = 0.1f;
        [Tooltip("Seconds after the block before the push, slow motion and zoom. Short = the hit reads at once.")]
        [SerializeField, Min(0f)] private float impactDelay = 0.05f;
        [Tooltip("One-shot burst where the blows met (between her and the attacker), e.g. sparks.")]
        [SerializeField] private GameObject parryImpactBurstPrefab;
        [SerializeField, Min(0f)] private float parryImpactBurstLifetime = 0.8f;
        [Tooltip("Camera shake force on a parry. Negative = the default impulse.")]
        [SerializeField] private float parryShakeForce = 1.6f;
        [Tooltip("Gamepad rumble on a successful parry (motor speeds 0..1, real seconds).")]
        [SerializeField, Range(0f, 1f)] private float parryRumbleLow = 0.4f;
        [SerializeField, Range(0f, 1f)] private float parryRumbleHigh = 0.8f;
        [SerializeField, Min(0f)] private float parryRumbleDuration = 0.15f;

        [Header("Slow Motion And Zoom (negative = the camera's own value)")]
        [Tooltip("Time scale during the parry slow motion.")]
        [SerializeField] private float slowMoScale = 0.4f;
        [Tooltip("Real seconds the slow motion holds.")]
        [SerializeField] private float slowMoHoldRealtime = 0.35f;
        [Tooltip("Real seconds of zoom before the slow motion starts.")]
        [SerializeField] private float slowMoStartDelayRealtime = 0.02f;
        [Tooltip("Zoom target (field of view, or ortho size). Lower = closer (lane cameras sit near 29, so 26 is slight). Negative = the camera's own.")]
        [SerializeField] private float zoomTarget = 26f;

        // remembered attacker for stage-2 special logic
        private GameObject primaryAttacker;

        CameraManager camManager; // for screen shake on successful parry

        // internal state
        private PlayerState playerState;
        private PlayerCharacter playerChar;
        private Character2D5Controller controller;
        private WeaponManager weaponManager;
        private AudioManager audioManager;

        private bool parryActive;
        private int parryStage; // 1 or 2
        private Coroutine parryRoutine;
        private Collider[] parryOverlapBuffer = new Collider[64];
        private readonly HashSet<EnemyCharacter> processedEnemies = new();
        private const int MaxParryOverlapCapacity = 256;

        public bool IsParrying => parryActive;
        public string ParryHitClip => parryHitClip;
        public string ParryStartClip => parryStartClip;
        /// <summary>Raised once per successful parry with the attacker that was parried (may be null).</summary>
        public event Action<GameObject> ParrySucceeded;
        // Other rewards can clone this authored distortion without triggering a parry or its gameplay effects.
        public GameObject ScreenPulseTemplate => VisualEffectParry;

        private void Awake()
        {
            playerState = GetComponent<PlayerState>();
            playerChar = GetComponent<PlayerCharacter>();
            controller = GetComponent<Character2D5Controller>();
            weaponManager = GetComponent<WeaponManager>();
            audioManager = AudioManager.Instance;

            if (GameInputManager.Instance != null)
                GameInputManager.Instance.OnParry += BeginParry;

            camManager = CameraManager.Instance;

        }

        private void OnDestroy()
        {
            if (GameInputManager.Instance != null)
                GameInputManager.Instance.OnParry -= BeginParry;
        }

        // A parry pressed while a hitbox is active waits for it to close (the swing is animation-locked).
        private const float ParryBufferTime = 0.2f;
        private float parryBufferedUntil = -1f;

        private void Update()
        {
            if (parryBufferedUntil < 0f) return;
            if (Time.time > parryBufferedUntil || parryActive) { parryBufferedUntil = -1f; return; }
            if (weaponManager != null && weaponManager.IsInHitboxWindow) return;
            parryBufferedUntil = -1f;
            BeginParry();
        }

        public void BeginParry()
        {
            // cannot parry while already in parry or when state disallows it
            if (parryActive) return;
            if (playerState != null && !playerState.CanParry)
            {
                // Hitbox active: no cancel. Keep the press briefly so the parry comes out as it closes.
                if (weaponManager != null && weaponManager.IsInHitboxWindow)
                {
                    parryBufferedUntil = Time.time + ParryBufferTime;
                    return;
                }
                if (!TryCancelAttackIntoParry()) return;
            }
            parryBufferedUntil = -1f;

            // kill any residual momentum so the player stops immediately
            controller?.StopAllVelocity();

            PlayParryStartSound();
            parryRoutine = StartCoroutine(ParryCoroutine());
        }

        /// <summary>
        /// Parry cuts a ground attack in its wind-up (Hold), startup, recovery or combo-string hold,
        /// never while a hitbox is active. Only cancels when the attack is the one thing blocking
        /// the parry, so a stunned or locked player keeps their swing.
        /// </summary>
        private bool TryCancelAttackIntoParry()
        {
            if (playerState == null || weaponManager == null) return false;
            if (!weaponManager.IsAttacking && !weaponManager.IsInStringHold) return false;
            if (weaponManager.IsInHitboxWindow) return false;
            if (!playerState.CanParryIgnoringAttack(weaponManager.HoldsAttackInputLock)) return false;

            weaponManager.CancelForParry();
            return playerState.CanParry;
        }

        private IEnumerator ParryCoroutine()
        {
            parryActive = true;
            parryStage = 1;
            playerState?.SetParrying(true);
            playerState?.ApplyInvulnerability(parryDuration);
            playerState?.RequestAttackAnimation(parryStartClip);

            yield return new WaitForSeconds(parryDuration);

            // whiff
            EndParryWithWhiff();
        }

        private void EndParryWithWhiff()
        {
            parryActive = false;
            playerState?.SetParrying(false);
            // lock input briefly
            if (playerState != null)
            {
                playerState.SetInputLocked(true);
                StartCoroutine(CooldownCoroutine());
            }
        }

        private IEnumerator CooldownCoroutine()
        {
            yield return new WaitForSeconds(parryCooldown);
            playerState?.SetInputLocked(false);
        }

        /// <summary>
        /// Called from PlayerCharacter when damage is incoming.  Returns true if the hit
        /// was blocked by a parry (in which case no further processing should occur).
        /// </summary>
        public bool HandleIncomingHit(GameObject attacker)
        {
            if (!parryActive) return false;

            if (parryStage == 1)
            {
                // remember who hit us so we can treat it specially later
                primaryAttacker = attacker;

                // transition to stage two
                parryStage = 2;
                if (parryRoutine != null) StopCoroutine(parryRoutine);

                playerState?.ApplyInvulnerability(parryDuration);
                // immediately switch to the hit animation before anything else
                playerState?.RequestAttackAnimation(parryHitClip);

                if (parryImpactBurstPrefab != null)
                {
                    Vector3 point = attacker != null
                        ? Vector3.Lerp(transform.position, attacker.transform.position, 0.5f) + Vector3.up
                        : transform.position + Vector3.up;
                    VFXPool.SpawnTimed(parryImpactBurstPrefab, point, Quaternion.identity, parryImpactBurstLifetime);
                }

                PlayParrySuccessSound();

                // feedback effects (no hit-stop: it would fight the slow motion over Time.timeScale)
                FeedbackManager.Instance?.DoCameraShake(parryShakeForce);
                FeedbackManager.Instance?.DoRumble(parryRumbleLow, parryRumbleHigh, parryRumbleDuration);

                // delay slow‑motion/zoom slightly so animation plays first
                StartCoroutine(DelayedCameraEffect());

                if (VisualEffectParry != null) VisualEffectParry.SetActive(true);
                if (parryVFXPrefab != null) parryVFXPrefab.SetActive(true);

                ParrySucceeded?.Invoke(attacker);
            }

            // always block damage while active
            return true;
        }

        private IEnumerator DelayedCameraEffect()
        {
            if (impactDelay > 0f)
                yield return new WaitForSeconds(impactDelay);
            PushEnemies();

            parryRoutine = StartCoroutine(ParryStage2Coroutine());
            if (camManager == null) camManager = CameraManager.Instance;
            camManager?.DoParryCameraEffect(zoomTarget, slowMoScale, slowMoHoldRealtime, slowMoStartDelayRealtime);
        }

        private void PlayParryStartSound()
        {
            if (audioManager == null) audioManager = AudioManager.Instance;
            var profile = playerChar != null ? playerChar.SoundProfile : null;
            if (audioManager == null || profile == null) return;

            audioManager.PlaySpatialAtPosition(profile.parryStart, transform.position);
        }

        private void PlayParrySuccessSound()
        {
            if (audioManager == null) audioManager = AudioManager.Instance;
            var profile = playerChar != null ? playerChar.SoundProfile : null;
            if (audioManager == null || profile == null) return;

            audioManager.PlaySpatialAtPosition(profile.parrySuccess, transform.position);
        }

        //cooldown
        private IEnumerator ParryStage2Coroutine()
        {
            yield return new WaitForSeconds(parryDuration);
            parryActive = false;
            playerState?.SetParrying(false);
            if (VisualEffectParry != null) VisualEffectParry.SetActive(false);
            if (parryVFXPrefab != null) parryVFXPrefab.SetActive(false);

            if (playerState != null)
            {
                playerState.SetInputLocked(true);
                // hold lock for the duration of the parry hit animation (tunable)
                yield return new WaitForSeconds(parryLockDuration);
                playerState.SetInputLocked(false);
            }
        }

        private void PushEnemies()
        {
            int hitCount = QueryParryOverlaps();
            processedEnemies.Clear();

            for (int i = 0; i < hitCount; i++)
            {
                Collider c = parryOverlapBuffer[i];
                if (c == null) continue;

                var enemyChar = c.GetComponent<EnemyCharacter>() ?? c.GetComponentInParent<EnemyCharacter>();
                if (enemyChar == null) continue;
                if (!processedEnemies.Add(enemyChar)) continue; // avoid duplicate pushes/stuns from multiple colliders

                var state = enemyChar.GetComponent<CharacterState>() ?? enemyChar.GetComponentInParent<CharacterState>();
                bool isPrimary = false;
                if (primaryAttacker != null)
                {
                    isPrimary = enemyChar.gameObject == primaryAttacker
                             || enemyChar.transform.IsChildOf(primaryAttacker.transform)
                             || primaryAttacker.transform.IsChildOf(enemyChar.transform);
                }

                // Primary attacker: full parryStunDuration lock via OnParryStunned
                if (isPrimary)
                {
                    // Retaliatory parry damage — use isTickDamage to skip hitstun
                    // so the FSM doesn't bounce through HurtState and double-trigger
                    // the Hurt animation while the enemy should be parry-stunned.
                    DamageReceiverUtility.Receive(enemyChar, new DamageRequest(
                        5f,
                        gameObject,
                        isTickDamage: true));
                    enemyChar.OnParryStunned(parryStunDuration);
                }
                // Bystanders in radius: half duration stun
                else
                {
                    if (state != null)
                        state.ApplyStun(parryStunDuration * 0.5f);

                    enemyChar.OnParryStunned(parryStunDuration * 0.5f);
                }

                // Apply parry push through the enemy's axis-aware movement system
                Vector3 dir = (enemyChar.transform.position - transform.position).normalized;
                enemyChar.ApplyParryPush(dir, pushForce, 1f, pushDuration);
            }

            // clear remembered attacker once we're done
            primaryAttacker = null;
        }

        private int QueryParryOverlaps()
        {
            while (true)
            {
                int count = Physics.OverlapSphereNonAlloc(
                    transform.position,
                    parryRadius,
                    parryOverlapBuffer,
                    enemyLayer);
                if (count < parryOverlapBuffer.Length || parryOverlapBuffer.Length >= MaxParryOverlapCapacity)
                    return count;

                parryOverlapBuffer = new Collider[Mathf.Min(parryOverlapBuffer.Length * 2, MaxParryOverlapCapacity)];
            }
        }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(transform.position, parryRadius);
    }
}
}
