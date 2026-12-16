using System;
using SkeletonGhost = Spine.Unity.Examples.SkeletonGhost;
using System.Collections;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace junklite
{
    [RequireComponent(typeof(Character2D5Controller))]
    [RequireComponent(typeof(PlayerState))]
    [RequireComponent(typeof(AttributeManager))]
    [RequireComponent(typeof(Damageable))]
    [RequireComponent(typeof(StatusEffectHandler))]
    [DefaultExecutionOrder(5)]
    [RequireComponent(typeof(CinemachineImpulseSource))]
    public class PlayerCharacter : MonoBehaviour, IDamageReceiver, IGrabbable, IStatusEffectTarget
    {
        [Header("Config")]
        [SerializeField] protected CharacterStats baseStats;

        [Header("Audio")]
        [SerializeField] private PlayerSoundProfile soundProfile;

        [Header("VFX")]
        [SerializeField] private ParticleSystem particleJumpUp;
        [SerializeField] private ParticleSystem particleJumpDown;
        [Tooltip("Found automatically. A left/right skeleton player has one ghost per skeleton; only the shown one spawns.")]
        [SerializeField] private SkeletonGhost[] skeletonGhosts;

        [Header("Dash VFX")]
        [SerializeField] private ParticleSystem particleDashBurst;
        [SerializeField] private TrailRenderer dashTrail;
        [SerializeField] private Transform feet;
        [SerializeField, Min(0.033f)] private float minimumDashGhostSpawnInterval = 0.06f;
        [SerializeField, Range(1, 8)] private int maximumDashGhosts = 4;

        [Header("Respawn Settings")]
        [SerializeField] private float reviveInvulnerability = 1.25f;
        [SerializeField] private bool disableCollidersOnDeactivate = true;
        [SerializeField] private bool reloadSceneOnDeathTemp = false;

        [Header("Damage Feedback")]
        [SerializeField] private float damageInvulnerability = 0.5f;
        [SerializeField, Min(0f)] private float defaultHitstunDuration = 0.25f;
        [SerializeField] private GameObject damageHitVFXPrefab;
        [SerializeField] private float damageHitVFXLifetime = 0.5f;

        [SerializeField] private float cameraShakeOnHit = 5f;
        [Tooltip("Gamepad rumble when she takes a hit (motor speeds 0..1, real seconds).")]
        [SerializeField, Range(0f, 1f)] private float hurtRumbleLow = 0.7f;
        [SerializeField, Range(0f, 1f)] private float hurtRumbleHigh = 0.4f;
        [SerializeField, Min(0f)] private float hurtRumbleDuration = 0.2f;
        [SerializeField] private CinemachineImpulseSource damageImpulseSource;

        public AttackDirection LastAttackDirection => _weaponManager?.CurrentAttackDirection ?? AttackDirection.Side;
        public bool JumpHeld => inputManager != null && inputManager.IsJumpHeld;
        public bool ReloadSceneOnDeathTemp => reloadSceneOnDeathTemp;
        public event Action<bool> OnCameraFollowRequested;
        public event Action OnActivated;
        public event Action OnDeactivated;
        public event Action OnRevived;
        /// <summary>A hit landed and she survived: applied damage only (never blocked, parried or invulnerable) and not periodic ticks.</summary>
        public event Action OnHurt;

        private Vector3 damageVFXOffset;

        // Movement input
        float horizontalAxis = 0f;
        float verticalAxis = 0f;

        // Cached
        Collider[] _cachedColliders;
        private SpriteRenderer[] _spriteRenderers;
        GameInputManager inputManager;
        [HideInInspector] public AttributeManager attributes;
        protected Damageable damageable;
        private DamageShield damageShield;
        private StatusEffectHandler statusEffects;
        private PlayerHitReactionResolver hitReactionResolver;

        // Controller
        protected Character2D5Controller controller;
        public Character2D5Controller Controller => controller;

        // Player State
        protected PlayerState playerState;
        public PlayerState PlayerState => playerState;
        public PlayerState State => playerState;
        public CharacterStats Stats => baseStats;
        public PlayerRuntimeStats RuntimeStats { get; private set; }
        /// <summary>Dash Strike upgrade component (added at runtime when the prefab lacks it).</summary>
        public PlayerDashStrike DashStrike { get; private set; }

        [Header("Upgrades")]
        private float baseDoubleJumpForce;
        private float baseDashCooldown;
        private int baseMaxAirJumps;
        private bool movementBaselineCaptured;
        public StatusEffectHandler StatusEffects => statusEffects;
        public Attribute Health => attributes ? attributes.Health : null;
        public bool IsAlive => attributes ? attributes.IsAlive : true;
        /// <summary>In combat while any enemy is engaging the player. Blocks interact and its prompt.</summary>
        public bool IsInCombat => PlayerCombatTracker.Instance != null && PlayerCombatTracker.Instance.IsPlayerInCombat;
        /// <summary>Set by simulation levels: damage is clamped so health never reaches 0.</summary>
        public bool CannotDie { get; set; }
        public bool IsActive { get; private set; }

        // Grab state
        private PlayerGrabController grabController;
        private Coroutine knockDownRoutine;
        private Coroutine grabRoutine;
        public bool IsGrabbed => grabController?.IsGrabbed ?? false;

        /// <summary>
        /// Her body is free to interact (doors included): alive, standing on the ground and not busy.
        /// Jumping, wall sliding, attacking, dashing, rolling, parrying, stunned, grabbed or input-locked all say no.
        /// </summary>
        public bool CanInteract =>
            IsAlive && playerState != null && controller != null &&
            playerState.IsGrounded && controller.IsGrounded && !playerState.IsJumping &&
            !playerState.IsWallSliding && !playerState.IsDashing && !playerState.IsRolling &&
            !playerState.IsParrying && !playerState.IsStunned && !playerState.IsInputLocked &&
            !playerState.IsAttacking && (_weaponManager == null || !_weaponManager.IsAttacking) &&
            !IsGrabbed && !controller.IsPhysicsOverridden;
        /// <summary>Physically held right now. IsGrabbed also covers the throw's flight and the get-up, when physics is hers again.</summary>
        public bool IsHeldByGrabber => IsGrabbed && controller != null && controller.IsPhysicsOverridden;
        public bool CanBeGrabbed => grabController?.CanBeGrabbed ?? false;
        public PlayerSoundProfile SoundProfile => soundProfile;

        // Attached Comps
        private WeaponManager _weaponManager;
        private ModManager _modManager;
        private ParryHandler parryHandler;
        private bool inputSubscribed;

        private FeedbackManager feedbackManager;
        private PlayerAudioHandler audioHandler;


        public Vector3 VFXCenter => transform.position + damageVFXOffset;
        protected virtual void Awake()
        {
            controller = GetComponent<Character2D5Controller>();
            playerState = GetComponent<PlayerState>();
            parryHandler = GetComponent<ParryHandler>();
            attributes = GetComponent<AttributeManager>();
            damageable = GetComponent<Damageable>();
            TryGetComponent(out damageShield);

            statusEffects = GetComponent<StatusEffectHandler>();
            if (statusEffects == null)
                statusEffects = gameObject.AddComponent<StatusEffectHandler>();
            statusEffects.BindTarget(this);
            playerState?.BindStatusEffects(statusEffects);
            hitReactionResolver = new PlayerHitReactionResolver(
                transform,
                controller,
                statusEffects,
                defaultHitstunDuration);
            grabController = new PlayerGrabController(this, playerState, controller);

            if (attributes != null && baseStats != null)
                attributes.Initialize(baseStats);

            RuntimeStats = GetComponent<PlayerRuntimeStats>();
            if (RuntimeStats == null) RuntimeStats = gameObject.AddComponent<PlayerRuntimeStats>();
            PlayerProgression progression = PlayerProgression.Ensure();
            RuntimeStats.Initialize(baseStats, attributes, progression, PlayerUpgrades.Ensure(progression.transform));
            RuntimeStats.Refreshed += ApplyUpgrades;
            DashStrike = GetComponent<PlayerDashStrike>() ?? gameObject.AddComponent<PlayerDashStrike>();

            if (damageable != null)
                damageable.Bind(baseStats, attributes, playerState);

            if (attributes != null)
                attributes.OnDeath += HandleDeath;

            skeletonGhosts = GetComponentsInChildren<SkeletonGhost>(includeInactive: true);
            if (skeletonGhosts.Length == 0)
            {
                Debug.LogError("SkeletonGhost component not found on player character!", this);
            }
            else
            {
                ConfigureDashGhost();
            }

            inputManager = GameInputManager.Instance;
            _cachedColliders = GetComponentsInChildren<Collider>(includeInactive: true);
            _spriteRenderers = GetComponentsInChildren<SpriteRenderer>(includeInactive: true);
            audioHandler = GetComponent<PlayerAudioHandler>();

            Collider col = GetComponent<Collider>();
            damageVFXOffset = col != null ? col.bounds.center - transform.position : Vector3.up;

            Deactivate();
        }


        protected virtual void Start()
        {
            // Pipe controller events into CharacterState flags
            ConnectController();

            // Apply movement stats and owned upgrades to the controller, weapon manager and dash strike.
            UpdateControllerStats();

            ////// SCREENSHAKE AND FEEDBACK, VIBRATION CONTROLLER, FLASH VFX ETC
            feedbackManager = FeedbackManager.Instance;

            if (damageImpulseSource == null)
                damageImpulseSource = GetComponent<CinemachineImpulseSource>();

            _weaponManager = GetComponent<WeaponManager>();
            _modManager = GetComponent<ModManager>();

            if (playerState != null)
            {
                playerState.OnGroundedChanged += OnGroundedStateChanged;
                playerState.OnMovingChanged += OnMovingStateChanged;
                playerState.OnDashingChanged += OnDashingStateChanged;
                playerState.OnAttackingChanged += OnAttackingStateChanged;
                playerState.OnStunnedChanged += OnStunnedStateChanged;
            }
        }

        protected virtual void OnDestroy()
        {
            if (attributes != null)
                attributes.OnDeath -= HandleDeath;
            if (RuntimeStats != null)
                RuntimeStats.Refreshed -= ApplyUpgrades;

            if (controller != null && playerState != null)
            {
                controller.OnGroundedStateChanged -= playerState.SetGrounded;
                controller.OnDashStarted -= OnDashStarted;
                controller.OnDashEnded -= OnDashEnded;
                controller.OnMovementChanged -= OnMovementChanged;
            }

            if (playerState != null)
            {
                playerState.OnGroundedChanged -= OnGroundedStateChanged;
                playerState.OnMovingChanged -= OnMovingStateChanged;
                playerState.OnDashingChanged -= OnDashingStateChanged;
                playerState.OnAttackingChanged -= OnAttackingStateChanged;
                playerState.OnStunnedChanged -= OnStunnedStateChanged;
            }

            UnsubscribeFromInput();
        }

        // --- Controller -> State wiring
        private void ConnectController()
        {
            if (controller == null || playerState == null) return;

            controller.OnGroundedStateChanged += playerState.SetGrounded;
            controller.OnDashStarted += OnDashStarted;
            controller.OnDashEnded += OnDashEnded;
            controller.OnMovementChanged += OnMovementChanged;
        }


        private void OnDashStarted() => playerState.SetDashing(true);
        private void OnDashEnded() => playerState.SetDashing(false);
        private void OnMovementChanged(Vector3 move)
        {
            // Use X/Z magnitude for 2.5D movement
            // 0.1f threshold => compare squared to avoid sqrt
            bool isMoving = (move.x * move.x + move.z * move.z) > 0.01f;
            playerState.SetMoving(isMoving);
        }

        // Apply baseStats movement into the controller, then the owned upgrades on top.
        protected virtual void UpdateControllerStats()
        {
            if (controller == null) return;
            CaptureMovementBaseline();
            if (baseStats != null)
            {
                controller.MoveSpeed = baseStats.moveSpeed;
                controller.JumpForce = baseStats.jumpForce;
                controller.DashForce = baseStats.dashForce;
                controller.DashDuration = baseStats.dashDuration;
            }
            ApplyUpgrades();
        }

        /// <summary>Remembers the prefab-authored values that have no CharacterStats field, before any multiplier is applied.</summary>
        private void CaptureMovementBaseline()
        {
            if (movementBaselineCaptured || controller == null) return;
            baseDoubleJumpForce = controller.DoubleJumpForce;
            baseDashCooldown = controller.DashCooldown;
            baseMaxAirJumps = Mathf.Max(1, controller.MaxAirJumps);
            movementBaselineCaptured = true;
        }

        /// <summary>
        /// The one place upgrades reach the mechanics: movement stats, attack speed,
        /// finisher force and the dash strike. Runs on spawn and whenever runtime stats refresh.
        /// </summary>
        public void ApplyUpgrades()
        {
            PlayerRuntimeStats stats = RuntimeStats;
            if (controller != null)
            {
                CaptureMovementBaseline();
                float baseMove = baseStats != null ? baseStats.moveSpeed : controller.MoveSpeed;
                float baseJump = baseStats != null ? baseStats.jumpForce : controller.JumpForce;
                controller.MoveSpeed = stats != null ? stats.Evaluate(PlayerStat.MoveSpeed, baseMove) : baseMove;
                controller.JumpForce = stats != null ? stats.Evaluate(PlayerStat.JumpForce, baseJump) : baseJump;
                controller.DoubleJumpForce = stats != null ? stats.Evaluate(PlayerStat.DoubleJumpForce, baseDoubleJumpForce) : baseDoubleJumpForce;
                controller.DashCooldown = stats != null ? stats.Evaluate(PlayerStat.DashCooldown, baseDashCooldown) : baseDashCooldown;
                controller.DashEnabled = true;
                controller.MaxAirJumps = baseMaxAirJumps;
            }
            if (_weaponManager != null)
            {
                _weaponManager.AttackSpeedMultiplier = stats != null ? stats.Multiplier(PlayerStat.AttackSpeed) : 1f;
                _weaponManager.FinisherForceMultiplier = stats != null ? stats.Multiplier(PlayerStat.FinisherForce) : 1f;
            }
            if (DashStrike != null)
                DashStrike.Unlocked = stats != null && stats.HasAbility(PlayerAbility.DashStrike);
        }

        public Attribute GetAttribute(AttributeType type) => attributes ? attributes.Get(type) : null;

        public void Heal(float amount)
        {
            attributes?.Heal(amount);
        }

        public DamageResult Kill()
        {
            if (!IsAlive || attributes?.Health == null)
                return DamageResult.Rejected(DamageOutcome.Dead, 0f);

            return ReceiveDamage(DamageRequest.Forced(attributes.Health.Current));
        }

        protected void InstantDeath()
        {
            Kill();
        }

        // ====================================================================
        // DEACTIVATE & ACTIVATE
        // ====================================================================

        public virtual void Deactivate()
        {
            IsActive = false;
            ResetDashVFX();
            CancelGrab(stopCoroutine: true);
            UnsubscribeFromInput();

            if (Controller != null)
            {
                Controller.InterruptSpecialMovement();
                Controller.SetLocomotionEnabled(false);
                Controller.StopAllVelocity();
            }

            if (disableCollidersOnDeactivate && _cachedColliders != null)
            {
                foreach (var c in _cachedColliders)
                    if (c) c.enabled = false;

                if (playerState != null)
                {
                    playerState.SetAttacking(false);
                    playerState.SetDashing(false);
                    playerState.SetRolling(false);
                    playerState.SetVulnerable(false);
                }
            }

            OnDeactivated?.Invoke();
        }

        public virtual void Activate()
        {
            IsActive = true;
            if (_cachedColliders != null)
                foreach (var c in _cachedColliders)
                    if (c) c.enabled = true;

            if (Controller != null)
                Controller.SetLocomotionEnabled(true);

            if (playerState != null)
            {
                playerState.SetAttacking(false);
                playerState.SetDashing(false);
                playerState.SetRolling(false);
                playerState.ApplyInvulnerability(reviveInvulnerability);
            }

            SubscribeToInput();
            OnActivated?.Invoke();
        }

        public void ReviveAt(Vector3 position)
        {
            RuntimeStats?.Refresh(false);
            // The same player object is reused across deaths. Clear transient dash
            // presentation in case deactivation interrupted its end callback.
            ResetDashVFX();

            if (attributes != null)
                attributes.RestoreHealthToMax();

            if (Controller != null)
            {
                Controller.InterruptSpecialMovement();
                Controller.TeleportTo(position);
                Controller.SetMovementInput(0f);
                Controller.SetLocomotionEnabled(false);
            }
            else
                transform.position = position;

            if (playerState != null)
            {
                playerState.ResetForRespawn();
                playerState.SetGrounded(true);
                playerState.SetVulnerable(false);
            }

            OnRevived?.Invoke();
        }

        //  void OnEnable() => SubscribeToInput();
        void OnDisable()
        {
            ResetDashVFX();
            UnsubscribeFromInput();
            CancelGrab(stopCoroutine: true);
        }

        // ====================================================================
        // INPUT
        // ====================================================================

        void Update() //PLEASE REMOVE THIS
        {
            HandleInput();
            UpdateBufferedAttackCancels();

#if UNITY_EDITOR
            // Dev test keys, Editor only: H heal, T hurt, Y instant death.
            if (Keyboard.current?.hKey.wasPressedThisFrame == true) Heal(20f);
            if (Keyboard.current?.tKey.wasPressedThisFrame == true) ReceiveDamage(new DamageRequest(15f));
            if (Keyboard.current?.yKey.wasPressedThisFrame == true) InstantDeath();
#endif
        }

        void FixedUpdate()
        {
            if (playerState != null && playerState.CanMove && Controller != null)
            {
                Controller.SetMovementInput(horizontalAxis, verticalAxis);
                Controller.SetJumpHeld(JumpHeld);
            }

            // if we're airborne but our ledge probe is active, try snapping down
            if (controller != null && playerState != null && !playerState.IsGrounded)
            {
                if (controller.LedgeDetected)
                {
                    if (controller.TrySnapToGround())
                    {
                        // landing logic already handled in TrySnapToGround
                        playerState.SetGrounded(true);
                    }
                }
            }

            // Handle velocity-based state transitions
            UpdateAirborneStates();

        }

        // A jump's first frames can still read grounded before the body leaves the floor.
        private const float JumpTakeOffGrace = 0.15f;
        private float lastJumpStartTime = float.NegativeInfinity;

        /// <summary>
        /// Updates jumping/falling states based on velocity when airborne, and clears stale air flags once grounded.
        /// </summary>
        void UpdateAirborneStates()
        {
            if (playerState == null || Controller == null) return;

            float yVel = Controller.Velocity.y;

            // Standing but still flagged in the air: a jump that never left the ground (blocked, cancelled, cut
            // by an interaction or lock) never flips grounded, so SetGrounded can't clear it. Not rising = landed.
            if (playerState.IsGrounded)
            {
                if (yVel <= 0.1f && (playerState.IsJumping || playerState.IsFalling || playerState.IsWallSliding) &&
                    Time.time - lastJumpStartTime > JumpTakeOffGrace)
                {
                    playerState.SetWallSliding(false);
                    playerState.SetJumping(false);
                    playerState.SetFalling(false);
                }
                return;
            }

            // Wall sliding owns its airborne pose.
            if (playerState.IsWallSliding) return;

            // Transition from jumping to falling when velocity goes negative
            if (playerState.IsJumping && yVel < -0.1f)
            {
                playerState.SetJumping(false);
                playerState.SetFalling(true);
            }
            // If not jumping and going down, ensure falling is set
            else if (!playerState.IsJumping && yVel < -0.1f && !playerState.IsFalling)
            {
                playerState.SetFalling(true);
            }
            // If going up but not marked as jumping (e.g. launched by something), set jumping
            else if (yVel > 0.1f && !playerState.IsJumping && !playerState.IsDoubleJumping)
            {
                // Only auto-set jumping if we're clearly going upward
                // This handles edge cases like external forces
            }
        }

        void HandleInput()
        {
            bool canMove = inputManager != null && playerState != null && playerState.CanMove && Controller != null;
            horizontalAxis = canMove ? inputManager.MoveDirection.x : 0f;
            verticalAxis = canMove ? inputManager.MoveDirection.y : 0f;

        }


        // SUBSCRIBE / UNSUBSCRIBE
        void SubscribeToInput()
        {
            if (inputSubscribed)
                return;

            if (inputManager == null) inputManager = GameInputManager.Instance;

            if (inputManager != null)
            {
                inputManager.OnJump += OnJumpPressed;
                inputManager.OnJumpReleased += OnJumpReleased;
                inputManager.OnAttack += HandleAttackInput;
                inputManager.OnDash += OnDashPressed;
                inputManager.InteractBlocker = () => IsInCombat;
                inputManager.InteractAllowed = () => CanInteract;

                
                inputManager.OnModActivate1 += HandleModActivate1;
                inputManager.OnModActivate2 += HandleModActivate2;
                inputManager.OnModActivate3 += HandleModActivate3;
                inputManager.OnModActivate4 += HandleModActivate4;
            }

            if (Controller != null)
            {
                // Base movement updates
                Controller.OnGroundedStateChanged += HandleGroundedFromController;
                Controller.OnMovementChanged += HandleMovementFromController;
                Controller.OnDashStarted += HandleDashStarted;
                Controller.OnDashEnded += HandleDashEnded;

                // === NEW MOVEMENT STATES ===
                Controller.OnLedgeDetectedChanged += HandleLedgeDetectedChanged;
                Controller.OnWallJumped += HandleWallJumped;
                Controller.OnDoubleJumpPerformed += HandleDoubleJump;
                Controller.OnJumpStarted += HandleJumpStarted;
                Controller.OnFallStarted += HandleFallStarted;
                Controller.OnFallEnded += HandleFallEnded;
            }

            inputSubscribed = true;
        }

        void UnsubscribeFromInput()
        {
            if (!inputSubscribed)
                return;

            if (inputManager != null)
            {
                inputManager.OnJump -= OnJumpPressed;
                inputManager.OnJumpReleased -= OnJumpReleased;
                inputManager.OnAttack -= HandleAttackInput;
                inputManager.OnDash -= OnDashPressed;
                inputManager.InteractBlocker = null;
                inputManager.InteractAllowed = null;

                // TODO: Unwire when added to GameInputManager
                inputManager.OnModActivate1 -= HandleModActivate1;
                inputManager.OnModActivate2 -= HandleModActivate2;
                inputManager.OnModActivate3 -= HandleModActivate3;
                inputManager.OnModActivate4 -= HandleModActivate4;
            }

            if (Controller != null)
            {
                Controller.OnGroundedStateChanged -= HandleGroundedFromController;
                Controller.OnMovementChanged -= HandleMovementFromController;
                Controller.OnDashStarted -= HandleDashStarted;
                Controller.OnDashEnded -= HandleDashEnded;

                // New movement unsubscriptions
                Controller.OnLedgeDetectedChanged -= HandleLedgeDetectedChanged;
                Controller.OnWallJumped -= HandleWallJumped;
                Controller.OnDoubleJumpPerformed -= HandleDoubleJump;
                Controller.OnJumpStarted -= HandleJumpStarted;
                Controller.OnFallStarted -= HandleFallStarted;
                Controller.OnFallEnded -= HandleFallEnded;
            }

            inputSubscribed = false;
        }

        // ====================================================================
        // CONTROLLER → STATE ADAPTERS
        // ====================================================================

        void HandleGroundedFromController(bool grounded)
        {
            playerState?.SetGrounded(grounded);
        }

        void HandleMovementFromController(Vector3 move)
        {
            bool moving = Mathf.Abs(move.x) > 0.05f || Mathf.Abs(move.z) > 0.05f;
            playerState?.SetMoving(moving);
        }

        // =======================
        // NEW MOVEMENT STATE HOOKS
        // =======================

        void HandleLedgeDetectedChanged(bool detected)
        {
            playerState?.SetLedgeDetected(detected);
        }

        void HandleWallJumped()
        {
            lastJumpStartTime = Time.time;
            // The controller already cleared the slide; the push-off is an ordinary rising jump.
            playerState?.SetFalling(false);
            playerState?.SetJumping(true);
        }

        void HandleDoubleJump()
        {
            // Refund one air attack if scheduled (e.g. pogo hit) so player can pogo again after double jump
            lastJumpStartTime = Time.time;
            playerState?.TryRefundAirAttackAfterDoubleJump();

            // Double jump: clear falling, set jumping BEFORE double jumping.
            // Order matters: OnDoubleJumpChanged fires synchronously from
            // SetDoubleJumping(true), and the Spine controller's guard requires a
            // valid airborne state (IsJumping/IsFalling) at that instant. Setting
            // jumping first prevents the animation from being swallowed when double
            // jumping while falling.
            playerState?.SetFalling(false);       // Clear falling first
            playerState?.SetJumping(true);        // Set regular jumping first
            playerState?.SetDoubleJumping(true);  // Now fire double jump with valid state
            StartCoroutine(ResetDoubleJumpFlag());
        }

        IEnumerator ResetDoubleJumpFlag()
        {
            yield return new WaitForSeconds(0.15f);
            playerState?.SetDoubleJumping(false);
        }

        void HandleJumpStarted()
        {
            lastJumpStartTime = Time.time;
            // Ground jump: set jumping and clear falling
            playerState?.SetFalling(false);  // Clear falling first
            playerState?.SetJumping(true);   // Now set jumping

            if (particleJumpUp != null)
            {
                if (feet) particleJumpUp.transform.position = feet.position;
                particleJumpUp.Play();
            }
        }

        void HandleFallStarted()
        {
            // Note: This fires when leaving the ground, NOT when starting to fall downward
            // Do NOT clear IsJumping here - jumping transitions to falling based on velocity
            // IsJumping will be cleared when we land or when velocity goes negative
            playerState?.SetFalling(true);
        }

        void HandleFallEnded()
        {
            playerState?.SetFalling(false);
            playerState?.SetJumping(false);
            playerState?.SetDoubleJumping(false);

            if (particleJumpDown != null)
            {
                if (feet) particleJumpDown.transform.position = feet.position;
                particleJumpDown.Play();
            }
        }

        #region Input Actions

        // Jump / dash pressed during an attack's startup or hit window waits here and
        // fires the moment the swing reaches recovery (see WeaponManager.TryCancelAttackForMovement).
        private const float AttackCancelBufferTime = 0.25f;
        private const float UpAttackJumpBufferTime = 0.7f;
        private float bufferedJumpUntil = -1f;
        private float bufferedDashUntil = -1f;
        private bool jumpButtonHeld;

        /// <summary>
        /// True when no attack blocks the action (none running, or it was just cancelled
        /// in recovery). Otherwise the press is buffered and false is returned.
        /// </summary>
        private bool TryClearAttackFor(ref float bufferedUntil)
        {
            // A jump or dash between combo hits ends the string and gives movement back.
            _weaponManager?.EndStringHold();
            if (_weaponManager == null || !_weaponManager.IsAttacking)
                return true;

            if (_weaponManager.TryCancelAttackForMovement())
            {
                bufferedUntil = -1f;
                return true;
            }

            // A jump pressed during the launcher's wind-up or dash waits for the launch, so it is never lost.
            bufferedUntil = Time.time + (_weaponManager.IsUpAttacking ? UpAttackJumpBufferTime : AttackCancelBufferTime);
            return false;
        }

        private void UpdateBufferedAttackCancels()
        {
            // Hit-stop pauses time right as a swing connects: wait it out.
            if (Time.timeScale <= 0f)
                return;

            if (bufferedJumpUntil > 0f)
            {
                if (Time.time > bufferedJumpUntil)
                    bufferedJumpUntil = -1f;
                else if (_weaponManager == null || !_weaponManager.IsAttacking || _weaponManager.IsAttackCancelable)
                {
                    bufferedJumpUntil = -1f;
                    PerformJump(jumpButtonHeld);
                }
            }

            if (bufferedDashUntil > 0f)
            {
                if (Time.time > bufferedDashUntil)
                    bufferedDashUntil = -1f;
                else if (_weaponManager == null || !_weaponManager.IsAttacking || _weaponManager.IsAttackCancelable)
                {
                    bufferedDashUntil = -1f;
                    PerformDash();
                }
            }
        }

        void OnJumpPressed()
        {
            jumpButtonHeld = true;
            PerformJump(true);
        }

        private void PerformJump(bool held)
        {
            if (playerState == null) return;
            if (IsGrabbed)
            {
                // Each press struggles against the hold; enough of them break it.
                grabController?.RegisterEscapePress();
                return;
            }
            if (Time.timeScale <= 0f)
            {
                // Pressed during an attack's hit-stop: keep it for when time resumes.
                if (_weaponManager != null && _weaponManager.IsAttacking)
                    bufferedJumpUntil = Time.time + (_weaponManager.IsUpAttacking ? UpAttackJumpBufferTime : AttackCancelBufferTime);
                return;
            }
            if (!TryClearAttackFor(ref bufferedJumpUntil)) return;
            if (!playerState.CanJump) return;
            if (playerState != null && playerState.CanJump && Controller != null)
            {
                Controller.SetJumpHeld(true);
                Controller.Jump();
                // A buffered tap released before it fired is a short hop, like any tap.
                if (!held)
                    Controller.SetJumpHeld(false);
            }
        }

        void OnDashPressed()
        {
            PerformDash();
        }

        private void PerformDash()
        {
            if (playerState == null) return;
            if (!TryClearAttackFor(ref bufferedDashUntil)) return;
            if (playerState.CanDash && Controller != null)
                Controller.Dash();
        }


        void OnJumpReleased()
        {
            jumpButtonHeld = false;
            if (Controller != null)
                Controller.SetJumpHeld(false);
        }
        #endregion

        // DASH STATE
        void HandleDashStarted()
        {
            playerState?.SetDashing(true);

            if (particleDashBurst != null)
            {
                if (feet) particleDashBurst.transform.position = feet.position;
                else particleDashBurst.transform.position = transform.position;
                particleDashBurst.Play();
            }

            if (dashTrail != null) dashTrail.emitting = true;

            SkeletonGhostActivation(true);
        }

        void HandleDashEnded()
        {
            playerState?.SetDashing(false);
            if (dashTrail != null) dashTrail.emitting = false;
            SkeletonGhostActivation(false);
        }

        void HandleAttackInput()
        {
            // Held by a grabber: attacking does nothing. Mash jump to break free.
            if (IsGrabbed)
                return;

            // Between combo hits input stays locked, but the next attack must still get through.
            if (playerState == null || _weaponManager == null ||
                (!playerState.CanAttack && !_weaponManager.IsInStringHold))
                return;

            // One attack input, one weapon: whatever the arm currently carries.
            _weaponManager.Attack(inputManager.MoveDirection, playerState.IsGrounded);
        }

        void HandleModActivate1() => _modManager?.TryActivateMod(0);
        void HandleModActivate2() => _modManager?.TryActivateMod(1);
        void HandleModActivate3() => _modManager?.TryActivateMod(2);
        void HandleModActivate4() => _modManager?.TryActivateMod(3);


        public void RequestCameraFollow(bool follow)
        {
            OnCameraFollowRequested?.Invoke(follow);
        }

        public void SetVisible(bool visible)
        {
            // Hide/show player sprites
            if (_spriteRenderers != null)
            {
                foreach (var sr in _spriteRenderers)
                {
                    if (sr != null)
                        sr.enabled = visible;
                }
            }

            // Hide/show weapon
            if (_weaponManager != null)
                _weaponManager.SetWeaponVisible(visible);
        }
        public Vector3 GetGroundPosition()
        {
            return feet != null ? feet.position : transform.position;
        }

        void OnGroundedStateChanged(bool grounded)
        {
            if (grounded) OnLanding();
            else OnFall();
        }

        void OnMovingStateChanged(bool moving) { }
        void OnDashingStateChanged(bool dashing) { }
        void OnAttackingStateChanged(bool attacking) { }
        void OnStunnedStateChanged(bool stunned) { }

        public void OnFall() { }
        public void OnLanding() { }

        // ====================================================================
        // DAMAGE
        // ====================================================================

        #region Damage

        public void ApplyStatusEffectSnapshot(StatusEffectSnapshot snapshot)
        {
            bool wasCrowdControlled = playerState != null && playerState.IsStunned;

            playerState?.ApplyStatusEffectSnapshot(snapshot);
            controller?.SetStatusMoveSpeedMultiplier(snapshot.MoveSpeedMultiplier);

            if (snapshot.IsCrowdControlled && !wasCrowdControlled)
                controller?.InterruptSpecialMovement();
        }

        public DamageResult ReceiveDamage(DamageRequest request)
        {
            float originallyRequested = request.Amount;

            if (damageable == null)
                return DamageResult.Rejected(DamageOutcome.Invalid, originallyRequested);

            // A 0-damage hit (practice enemies) still lands: parry, i-frames and the full hurt
            // reaction run as usual, but health never changes. Damageable rejects 0, so validate as 1.
            bool harmless = request.Amount == 0f;

            // Validate the target/source/team before player-specific defenses.
            if (!damageable.TryValidateRequest(harmless ? request.WithAmount(1f) : request, out var rejection, checkDefensiveState: false))
                return rejection;

            if (!request.BypassesDefenses)
            {
                if (!request.Unparryable && parryHandler != null && parryHandler.HandleIncomingHit(request.Source))
                    return DamageResult.Rejected(DamageOutcome.Parried, originallyRequested);

                if (playerState != null && (!playerState.CanTakeDamage || playerState.IsInvincible))
                    return DamageResult.Rejected(DamageOutcome.Invulnerable, originallyRequested);

                if (damageShield == null)
                    TryGetComponent(out damageShield);

                var shield = damageShield;
                if (shield != null && shield.IsActive)
                {
                    float remainder = shield.Absorb(request.Amount);
                    if (remainder <= 0f)
                        return DamageResult.Rejected(DamageOutcome.Blocked, originallyRequested);

                    request = request.WithAmount(remainder);
                }
            }

            // Simulation levels: hits still land, but never below 1 HP.
            if (!harmless && CannotDie && Health != null)
            {
                float allowed = Health.Current - 1f;
                if (allowed <= 0f)
                    return DamageResult.Rejected(DamageOutcome.Invulnerable, originallyRequested);
                if (request.Amount > allowed)
                    request = request.WithAmount(allowed);
            }

            DamageResult result = harmless
                ? DamageResult.Applied(0f, 0f)
                : damageable.ReceiveDamage(request).WithRequestedDamage(originallyRequested);
            if (!harmless && !result.WasApplied)
                return result;

            if (!IsAlive)
                return result;

            // Periodic damage changes health without repeatedly granting i-frames
            // or replaying the full impact presentation.
            if (!request.IsTickDamage)
            {
                if (playerState != null && damageInvulnerability > 0f && !request.SkipsHitInvulnerability)
                    playerState.ApplyInvulnerability(damageInvulnerability);

                audioHandler?.PlayHurt();
                OnHurt?.Invoke();

                if (damageHitVFXPrefab != null)
                {
                    Vector3 spawnPos = transform.position + damageVFXOffset;
                    if (damageHitVFXLifetime > 0f)
                    {
                        VFXPool.SpawnTimed(
                            damageHitVFXPrefab,
                            spawnPos,
                            Quaternion.identity,
                            damageHitVFXLifetime);
                    }
                    else
                    {
                        Instantiate(damageHitVFXPrefab, spawnPos, Quaternion.identity);
                    }
                }

                if (feedbackManager != null)
                {
                    feedbackManager.DoCameraShake(damageImpulseSource, cameraShakeOnHit);
                    feedbackManager.DoRumble(hurtRumbleLow, hurtRumbleHigh, hurtRumbleDuration);
                }
            }

            hitReactionResolver?.Resolve(request);

            return result;
        }
        #endregion

        // ====================================================================
        // GRAB (IGrabbable)
        // ====================================================================

        #region Grab

        public void GetGrabbed(GrabInfo info)
        {
            if (grabController == null || !grabController.TryBegin())
                return;

            grabRoutine = StartCoroutine(RunGrab(info));
        }

        public void ReleaseGrab(GameObject source, int throwDirection, Vector2 throwForce, float throwDamage)
        {
            grabController?.RequestRelease(source, throwDirection, throwForce, throwDamage);
        }

        public void CancelGrab(GameObject source)
        {
            if (grabController == null || !grabController.IsHeldBy(source))
                return;

            CancelGrab(stopCoroutine: true);
            playerState?.ApplyStun(0f);
        }

        /// <summary>
        /// Body-contact shove (<see cref="EnemyContactDamage"/>): sets her lane speed away from
        /// the body instead of adding to it, so running into the enemy can't cancel it, and
        /// stuns her for lockSeconds so input can't either. Runs with or without damage.
        /// </summary>
        public void ApplyBodyShove(Vector3 direction, Vector2 force, float lockSeconds, GameObject source)
        {
            if (!IsAlive || IsGrabbed || controller == null)
                return;

            if (lockSeconds > 0f)
                statusEffects?.ApplyHitstun(lockSeconds, source);
            controller.ApplyExternalShove(direction, force);
        }

        /// <summary>
        /// Body push (<see cref="EnemyContactDamage"/>): moves her back and holds off her input
        /// for holdSeconds, with no stun, no Hurt clip and no damage.
        /// </summary>
        public void ApplyBodyPush(Vector3 direction, Vector2 force, float holdSeconds)
        {
            if (!IsAlive || IsGrabbed || controller == null)
                return;

            controller.ApplyExternalShove(direction, force, holdSeconds);
        }

        /// <summary>
        /// Launches the player away from sourcePosition; on landing she lies down
        /// (death pose) and gets up after a short delay. Ignored while grabbed.
        /// </summary>
        public void KnockDown(Vector3 sourcePosition, Vector2 force)
        {
            if (!IsAlive || IsGrabbed || controller == null)
                return;

            if (knockDownRoutine != null)
                StopCoroutine(knockDownRoutine);
            knockDownRoutine = StartCoroutine(RunKnockDown(sourcePosition, force));
        }

        private IEnumerator RunKnockDown(Vector3 sourcePosition, Vector2 force)
        {
            var anim = GetComponentInChildren<SpineAnimationController>();

            // Stunned skips air drag, so the launch carries the flight.
            playerState?.ApplyStun(10f);
            controller.StopAllVelocity();
            controller.ApplyExternalKnockback(sourcePosition, force);

            float flight = 0f;
            while (flight < 2f && (flight < 0.1f || !controller.IsGrounded))
            {
                if (!IsAlive) yield break;
                flight += Time.deltaTime;
                yield return null;
            }

            if (!IsAlive) yield break;
            controller.StopAllVelocity();
            anim?.PlayKnockdown();
            float lieDown = anim != null && anim.TryGetKnockdownDuration(out float deathTime) ? deathTime : 0f;
            yield return new WaitForSeconds(lieDown + 0.5f);

            if (!IsAlive) yield break;
            anim?.EndKnockdown();
            playerState?.ApplyStun(0f);
            knockDownRoutine = null;
        }

        private IEnumerator RunGrab(GrabInfo info)
        {
            yield return grabController.Execute(info);
            grabRoutine = null;
        }

        private void CancelGrab(bool stopCoroutine)
        {
            if (stopCoroutine && grabRoutine != null)
                StopCoroutine(grabRoutine);

            grabRoutine = null;
            grabController?.Cancel();
        }

        #endregion

        #region Death Handling

        protected virtual void HandleDeath()
        {
            RuntimeStats?.Progression?.Flush();
            IsActive = false;
            // Stop all movement and velocity on death
            if (controller != null)
            {
                controller.SetLocomotionEnabled(false);
                controller.StopAllVelocity();
            }

            statusEffects?.ClearAllEffects();
            // Do not stop the coroutine from inside a damage callback. Cancelling the
            // helper releases ownership immediately; the iterator exits on its next check.
            CancelGrab(stopCoroutine: false);

            UnsubscribeFromInput();
        }

        void OnDrawGizmosSelected()
        {
            // Gizmos.color = Color.red;
            // Gizmos.DrawWireSphere(transform.position, attackRange);
        }

        #endregion

        #region Animation

        public void SkeletonGhostActivation(bool activate)
        {
            if (skeletonGhosts == null || skeletonGhosts.Length == 0)
            {
                Debug.LogWarning("[PlayerCharacter] SkeletonGhost is null!", this);
                return;
            }

            // Both sides ghost; the hidden skeleton is inactive, so it never spawns.
            foreach (SkeletonGhost ghost in skeletonGhosts)
            {
                if (ghost != null)
                    ghost.ghostingEnabled = activate;
            }
        }

        private void ConfigureDashGhost()
        {
            // SkeletonGhost clones a mesh for every after-image. Cap both the spawn
            // rate and pool size before its Start method allocates the pool.
            foreach (SkeletonGhost ghost in skeletonGhosts)
            {
                if (ghost == null) continue;
                ghost.ghostingEnabled = false;
                ghost.enabled = true;
                ghost.spawnInterval = Mathf.Max(ghost.spawnInterval, minimumDashGhostSpawnInterval);
                ghost.maximumGhosts = Mathf.Clamp(ghost.maximumGhosts, 1, Mathf.Max(1, maximumDashGhosts));
            }
        }

        private void ResetDashVFX()
        {
            if (dashTrail != null)
            {
                dashTrail.emitting = false;
                dashTrail.Clear();
            }

            if (particleDashBurst != null)
            {
                particleDashBurst.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            SkeletonGhostActivation(false);
        }

        #endregion
    }

    /// <summary>
    /// Resolves the player's response after damage was accepted. It does not own
    /// health, Rigidbody state or timers; it delegates those responsibilities.
    /// </summary>
    internal sealed class PlayerHitReactionResolver
    {
        private readonly Transform targetTransform;
        private readonly Character2D5Controller controller;
        private readonly StatusEffectHandler statusEffects;
        private readonly float defaultHitstunDuration;

        public PlayerHitReactionResolver(
            Transform targetTransform,
            Character2D5Controller controller,
            StatusEffectHandler statusEffects,
            float defaultHitstunDuration)
        {
            this.targetTransform = targetTransform;
            this.controller = controller;
            this.statusEffects = statusEffects;
            this.defaultHitstunDuration = Mathf.Max(0f, defaultHitstunDuration);
        }

        public void Resolve(DamageRequest request)
        {
            HitReactionRequest reaction = request.HitReaction;
            if (!reaction.HasAnyReaction)
                return;

            float hitstunDuration = reaction.ResolveHitstunDuration(defaultHitstunDuration);
            if (hitstunDuration > 0f)
                statusEffects?.ApplyHitstun(hitstunDuration, request.Source);

            if (reaction.HasKnockback && controller != null)
            {
                Vector3 sourcePosition = request.Source != null
                    ? request.Source.transform.position
                    : targetTransform.position;
                controller.ApplyExternalKnockback(
                    sourcePosition,
                    reaction.KnockbackForce,
                    reaction.InterruptsActions);
            }
            else if (reaction.InterruptsActions && hitstunDuration <= 0f)
            {
                controller?.InterruptSpecialMovement();
            }
        }
    }

}
