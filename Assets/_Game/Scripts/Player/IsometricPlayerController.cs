using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Survival2D.Core;
using Survival2D.Enemies;
using Survival2D.Inventory;

namespace Survival2D.Player
{
    /// <summary>
    /// Isometric action-RPG player controller matching the movement, dash, and mouse-aim feel of the reference video.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public class IsometricPlayerController : MonoBehaviour
    {
        [Header("Movement")]
        [SerializeField] private float moveSpeed = 6.2f;
        [SerializeField] private float sprintSpeedMultiplier = 1.65f;
        [SerializeField] private float rotationSpeed = 24f;

        [Header("Dash & Stamina")]
        [SerializeField] private float dashSpeed = 20f;
        [SerializeField] private float dashDuration = 0.16f;
        [SerializeField] private float dashCooldown = 0.25f;
        [SerializeField] private float maxStamina = 100f;
        [SerializeField] private float dashStaminaCost = 50f;
        [SerializeField] private float staminaRegenRate = 45f;
        [SerializeField] private TrailRenderer dashTrail;

        private Rigidbody rb;
        private Camera mainCamera;
        private Health playerHealth;
        private MonsterProceduralAnimator heroAnim;
        private SegmentedCharacterAnimator segAnim;
        private Animator heroAnimator;
        private Renderer[] heroRenderers;
        private MaterialPropertyBlock flashMpb;
        private float hitFlashTimer;
        private int lastHealth = -1;

        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int InSafeHash = Animator.StringToHash("InSafe");
        private static readonly int HasWeaponHash = Animator.StringToHash("HasWeapon");
        private static readonly int HasWingsHash = Animator.StringToHash("HasWings");
        private static readonly int FlyingStateHash = Animator.StringToHash("Flying");
        private static readonly int AttackHash = Animator.StringToHash("Attack");
        private static readonly int UnarmedAttackHash = Animator.StringToHash("UnarmedAttack");
        private static readonly int RunStateHash = Animator.StringToHash("Run");
        private static readonly int SafeWalkStateHash = Animator.StringToHash("SafeWalk");
        /// <summary>Relaxed plaza idle. CombatIdle uses the out-of-safe idle clip, which leans the body.</summary>
        private static readonly int IdleStateHash = Animator.StringToHash("Idle");
        private static readonly int CombatIdleStateHash = Animator.StringToHash("CombatIdle");
        private static readonly int DashHash = Animator.StringToHash("Dash");
        private static readonly int HitHash = Animator.StringToHash("Hit");
        private static readonly int DieHash = Animator.StringToHash("Die");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private Vector3 moveInput;
        private bool isDashing;
        private bool isSprinting;
        private bool isDead;
        private AudioSource safeFootstepSource;
        private AudioSource wildFootstepSource;
        private float dashTimer;
        private float dashCooldownTimer;
        private float attackFacingLockTimer;
        private float attackMoveLockTimer;
        private float currentStamina;
        private Vector3 dashDirection;
        private bool isAutoMoving;
        private Vector3 autoMoveTarget;
        private float autoMoveStopRadius = 2.0f;
        private System.Func<Vector3?> autoMoveTargetProvider;
        private readonly List<Vector3> autoPath = new List<Vector3>();
        private int autoPathIndex;
        private float autoRepathTimer;
        private float autoStuckTimer;
        private Vector3 autoLastProgressPos;
        private readonly List<Transform> waterVisualChildren = new List<Transform>();
        private readonly List<float> waterVisualBaseY = new List<float>();
        private float currentWaterOffsetY;
        private GameObject playerRoundShadow;
        private Transform waterRippleRing;
        private bool isInWater;
        private bool isOnBridge;
        private float currentBridgeY;
        // Altura da superfície da água do fosso (as faixas de água ficam em y = 0.038).
        private const float MoatWaterSurfaceY = 0.038f;
        // A cintura fica a ~52% da altura total do personagem, medida a partir dos pés.
        private const float WaistHeightFraction = 0.52f;
        // Altura da cintura acima dos pés; calculada a partir do CapsuleCollider.
        private float heroWaistHeight = 1.3f;
        private Collider playerCollider;
        private int ignoredBridgeCount;
        private Transform wingsSpineBone;
        private Transform wingsVisualRoot;
        private Vector3 wingsSpineBaseScale = Vector3.one;
        private bool wingsSpineCached;
        private bool hasWingsEquipped;

        // Camera rotated 45° around Y: W -> (+X,+Z), D -> (+X,-Z)
        private static readonly Vector3 IsoForward = new Vector3(1f, 0f, 1f).normalized;
        private static readonly Vector3 IsoRight   = new Vector3(1f, 0f, -1f).normalized;

        public Vector3 MoveInput => moveInput;
        public bool IsDashing => isDashing;
        public bool IsAutoMoving => isAutoMoving;
        // Quanto o visual está afundado na água do fosso (0 fora da água, negativo dentro).
        public float CurrentWaterOffsetY => currentWaterOffsetY;

        public void StartAutoMove(Vector3 targetPos, float stopRadius = 2.0f, System.Func<Vector3?> dynamicTarget = null)
        {
            autoMoveTarget = targetPos;
            autoMoveStopRadius = Mathf.Max(0.6f, stopRadius);
            autoMoveTargetProvider = dynamicTarget;
            isAutoMoving = true;
            autoRepathTimer = 0f;
            autoStuckTimer = 0f;
            autoLastProgressPos = transform.position;
            RebuildAutoPath();
        }

        public void CancelAutoMove()
        {
            isAutoMoving = false;
            autoMoveTargetProvider = null;
            autoPath.Clear();
            autoPathIndex = 0;
        }

        public bool RestoreStaminaPercent(float fraction)
        {
            if (currentStamina >= maxStamina - 0.01f) return false;
            currentStamina = Mathf.Min(maxStamina, currentStamina + maxStamina * Mathf.Clamp01(fraction));
            return true;
        }
        public float StaminaNormalized => maxStamina > 0f ? currentStamina / maxStamina : 1f;
        public float StaminaPercent => Mathf.RoundToInt(StaminaNormalized * 100f);

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.useGravity = true;
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            currentStamina = maxStamina;
            mainCamera = Camera.main;

            playerHealth = GetComponent<Health>();
            heroAnim = GetComponentInChildren<MonsterProceduralAnimator>();
            segAnim = GetComponentInChildren<SegmentedCharacterAnimator>();
            RefreshHeroVisualRefs();

            safeFootstepSource = CreateLoopAudioSource("Audio/SafeFootsteps", 0.72f);
            wildFootstepSource = CreateLoopAudioSource("Audio/WildFootsteps", 0.72f);
        }

        private AudioSource CreateLoopAudioSource(string resourcePath, float volume)
        {
            AudioClip clip = Resources.Load<AudioClip>(resourcePath);
            if (clip == null) return null;
            var src = gameObject.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = volume;
            return src;
        }

        private void RefreshHeroVisualRefs()
        {
            segAnim = GetComponentInChildren<SegmentedCharacterAnimator>();
            heroAnimator = GetComponentInChildren<Animator>();
            if (heroAnimator != null)
            {
                heroAnimator.applyRootMotion = false;
                heroAnimator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                heroRenderers = heroAnimator.GetComponentsInChildren<Renderer>(true);
                if (heroAnimator.GetComponent<OpenSwordArcModifier>() == null)
                {
                    heroAnimator.gameObject.AddComponent<OpenSwordArcModifier>();
                }

                // The plaza uses the clip's own pose. No bone is turned afterwards: the legs, the
                // pelvis and the torso stay exactly as the animation left them, with or without
                // wings equipped.
            }
            else if (heroAnim != null)
            {
                heroRenderers = heroAnim.GetComponentsInChildren<Renderer>(true);
            }
        }

        private void Start()
        {
            CharacterOcclusionSilhouette.AddOrUpdate(
                gameObject,
                new Color(0f, 0.95f, 1f, 1f),
                new Color(0.1f, 0.85f, 1f, 1f),
                0.024f
            );

            if (playerHealth != null)
            {
                lastHealth = playerHealth.CurrentHealth;
                playerHealth.onHealthChanged.AddListener(OnPlayerHealthChanged);
                playerHealth.onDeath.AddListener(OnPlayerDeath);
                playerHealth.SetDestroyOnDeath(false);
            }

            RemoveLegacySelectedHeroVisual();
        }

        /// <summary>
        /// Drops the static body the character screen used to stamp on the player. It was a second,
        /// unanimated copy of the character (and a second Animator), which stayed in the plaza and
        /// fought the real rig for the pose. Scenes captured before the cleanup still carry it.
        /// </summary>
        private void RemoveLegacySelectedHeroVisual()
        {
            Transform stale = transform.Find("CustomSelectedHeroVisual");
            if (stale != null) Destroy(stale.gameObject);

            // The screen used to switch the rig's own renderers off while the copy was shown.
            Transform rig = transform.Find("HeroFbxVisual");
            if (rig == null && heroAnimator != null) rig = heroAnimator.transform;
            if (rig == null) return;

            foreach (var r in rig.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.enabled = true;
            }
        }

        private void Update()
        {
            if (isDead) return;

            if (attackFacingLockTimer > 0f) attackFacingLockTimer -= Time.deltaTime;
            if (attackMoveLockTimer > 0f) attackMoveLockTimer -= Time.deltaTime;
            ReadMoveInput();
            CancelAttackIfMoving();
            HandleDash();
            HandleFacing();

            if (heroAnimator == null && heroAnim == null)
            {
                RefreshHeroVisualRefs();
            }

            if (heroAnimator != null && rb != null)
            {
                bool inSafe = SafeZone.IsInsideSafePlaza(transform.position, -0.15f);
                hasWingsEquipped = EquipmentManager.Instance != null && EquipmentManager.Instance.HasWingsEquipped();

                // The wings stay on the hero at all times, the safe plaza included. Only the flight
                // locomotion is dropped there: the hero walks on the ground like any other character,
                // with the wing pair still attached and flapping normally.
                bool wingsActive = hasWingsEquipped;
                SetWingsVisible(wingsActive);

                heroAnimator.SetBool(InSafeHash, inSafe);
                heroAnimator.SetBool(HasWeaponHash, Survival2D.UI.ArkonInventoryWindow.IsSwordEquipped);
                heroAnimator.SetBool(HasWingsHash, wingsActive && !inSafe);
                Vector3 v = rb.linearVelocity;
                bool isBlocking = playerHealth != null && playerHealth.IsBlocking;
                HeroWingFlapAnimator.IsBlockingPose = isBlocking;
                float horizSpeed = (attackMoveLockTimer > 0f || isBlocking) ? 0f : new Vector2(v.x, v.z).magnitude;
                heroAnimator.SetFloat(SpeedHash, horizSpeed, (attackMoveLockTimer > 0f || isBlocking) ? 0.01f : 0.08f, Time.deltaTime);

                bool groundedLocomotion = inSafe || !wingsActive;
                bool isWalking = horizSpeed > 0.25f && !isDashing && !isBlocking && Time.timeScale > 0f && groundedLocomotion;
                UpdateFootstepSource(safeFootstepSource, isWalking && inSafe);
                UpdateFootstepSource(wildFootstepSource, isWalking && !inSafe);

                if (wingsActive && !inSafe && !isDashing && !isBlocking && attackMoveLockTimer <= 0f && heroAnimator.HasState(0, FlyingStateHash))
                {
                    var cur = heroAnimator.GetCurrentAnimatorStateInfo(0);
                    var nxt = heroAnimator.GetNextAnimatorStateInfo(0);
                    if (!cur.IsName("Flying") && !nxt.IsName("Flying") && !cur.IsName("SlashAttack") && !cur.IsName("UnarmedAttack"))
                    {
                        heroAnimator.CrossFadeInFixedTime(FlyingStateHash, 0.14f, 0);
                    }
                }
                else if (inSafe && horizSpeed > 0.25f && !isDashing)
                {
                    int safeTarget = heroAnimator.HasState(0, SafeWalkStateHash) ? SafeWalkStateHash : RunStateHash;
                    var cur = heroAnimator.GetCurrentAnimatorStateInfo(0);
                    var nxt = heroAnimator.GetNextAnimatorStateInfo(0);
                    if (!cur.IsName("SafeWalk") && !nxt.IsName("SafeWalk") && !cur.IsName("Run") && !nxt.IsName("Run")
                        && heroAnimator.HasState(0, safeTarget))
                    {
                        heroAnimator.CrossFadeInFixedTime(safeTarget, 0.10f, 0);
                    }
                }
                else if (inSafe && horizSpeed <= 0.25f && !isDashing && !isBlocking)
                {
                    // Standing still in the plaza must not keep the flight pose or the combat stance:
                    // both lean the body forward, which is what made the hero look tilted next to the
                    // NPCs. The plaza uses the relaxed Idle state, with CombatIdle only as a fallback.
                    int idleTarget = heroAnimator.HasState(0, IdleStateHash) ? IdleStateHash
                                   : (heroAnimator.HasState(0, CombatIdleStateHash) ? CombatIdleStateHash : 0);
                    if (idleTarget != 0)
                    {
                        var cur = heroAnimator.GetCurrentAnimatorStateInfo(0);
                        var nxt = heroAnimator.GetNextAnimatorStateInfo(0);
                        bool inTransition = heroAnimator.IsInTransition(0);
                        // Restarting the crossfade while the blend to the idle is already running would
                        // keep the hero frozen halfway between the flight pose and the idle, which is
                        // exactly the tilted body that showed up in the plaza. Only fire it once.
                        bool alreadyIdle = cur.shortNameHash == idleTarget
                                        || (inTransition && nxt.shortNameHash == idleTarget);
                        bool leavingBadPose = cur.IsName("Flying") || nxt.IsName("Flying")
                                           || cur.IsName("Run") || nxt.IsName("Run")
                                           || cur.IsName("CombatIdle") || nxt.IsName("CombatIdle")
                                           // SafeWalk holds the last stride when the hero stops: one leg
                                           // forward and the torso behind it. Without this the plaza kept
                                           // that pose until something else forced a state change.
                                           || cur.IsName("SafeWalk") || nxt.IsName("SafeWalk");
                        if (!alreadyIdle && leavingBadPose)
                        {
                            heroAnimator.CrossFadeInFixedTime(idleTarget, 0.14f, 0);
                        }
                    }
                }
            }

            UpdateWaterSubmersion();

            if (hitFlashTimer > 0f)
            {
                hitFlashTimer -= Time.deltaTime;
                if (hitFlashTimer <= 0f)
                {
                    ClearHitFlash();
                }
            }

            dashCooldownTimer = Mathf.Max(0f, dashCooldownTimer - Time.deltaTime);
            if (!isDashing && currentStamina < maxStamina)
            {
                currentStamina = Mathf.Min(maxStamina, currentStamina + staminaRegenRate * Time.deltaTime);
            }
        }

        private void UpdateWaterSubmersion()
        {
            if (playerCollider == null) playerCollider = GetComponent<Collider>();
            if (playerCollider != null && ignoredBridgeCount != SafeZone.BridgeSurfaceCount)
            {
                SafeZone.IgnoreBridgeSurfaceCollisions(playerCollider);
                ignoredBridgeCount = SafeZone.BridgeSurfaceCount;
            }

            if (waterVisualChildren.Count == 0)
            {
                for (int i = 0; i < transform.childCount; i++)
                {
                    Transform ch = transform.GetChild(i);
                    string n = ch.name;
                    if (n == "PlayerRoundShadow" || n == "PlayerWaterRipple" || n == "PlayerGroundCircle") continue;
                    if (ch.GetComponentInChildren<Renderer>(true) != null || ch.GetComponentInChildren<Animator>(true) != null)
                    {
                        waterVisualChildren.Add(ch);
                        waterVisualBaseY.Add(ch.localPosition.y);
                    }
                }
            }
            if (playerRoundShadow == null)
            {
                var sh = transform.Find("PlayerRoundShadow");
                if (sh != null) playerRoundShadow = sh.gameObject;
            }

            isOnBridge = SafeZone.TrySampleBridgeHeight(transform.position, out float bridgeY);
            currentBridgeY = bridgeY;
            isInWater = !isOnBridge && SafeZone.IsInMoatWater(transform.position);

            // Cintura na linha da água: afunda o visual até a cintura (heroWaistHeight
            // acima dos pés) ficar na superfície do fosso. Usa a altura atual do
            // personagem, então funciona tanto no fundo do fosso quanto na borda.
            // Da cintura para baixo o corpo fica dentro da água, sem aparecer.
            if (playerCollider is CapsuleCollider cap && cap.height > 0.1f)
            {
                heroWaistHeight = cap.height * WaistHeightFraction;
            }
            float targetOffset = isInWater
                ? (MoatWaterSurfaceY - transform.position.y - heroWaistHeight) + Mathf.Sin(Time.time * 4.2f) * 0.03f
                : 0f;
            currentWaterOffsetY = Mathf.MoveTowards(currentWaterOffsetY, targetOffset, Time.deltaTime * 5.2f);

            for (int i = 0; i < waterVisualChildren.Count; i++)
            {
                Transform ch = waterVisualChildren[i];
                if (ch == null) continue;
                Vector3 lp = ch.localPosition;
                lp.y = waterVisualBaseY[i] + currentWaterOffsetY;
                ch.localPosition = lp;
            }

            if (playerRoundShadow != null)
            {
                bool showShadow = currentWaterOffsetY > -0.15f;
                if (playerRoundShadow.activeSelf != showShadow)
                {
                    playerRoundShadow.SetActive(showShadow);
                }
            }

            if (isInWater)
            {
                EnsureWaterRippleRing();
                if (waterRippleRing != null)
                {
                    waterRippleRing.gameObject.SetActive(true);
                    float pulse = 1.0f + Mathf.Sin(Time.time * 5.0f) * 0.14f;
                    waterRippleRing.localScale = new Vector3(1.15f * pulse, 1.15f * pulse, 1f);
                    waterRippleRing.position = new Vector3(transform.position.x, 0.048f, transform.position.z);
                }
            }
            else if (waterRippleRing != null && waterRippleRing.gameObject.activeSelf)
            {
                waterRippleRing.gameObject.SetActive(false);
            }

            ApplyWingsBreathing();
            if (playerRoundShadow != null && playerRoundShadow.activeSelf && hasWingsEquipped && !isInWater &&
                !SafeZone.IsInsideSafePlaza(transform.position, -0.15f))
            {
                float shadowY = (isOnBridge ? currentBridgeY : 0f) + 0.02f;
                Vector3 sp = playerRoundShadow.transform.position;
                playerRoundShadow.transform.position = new Vector3(sp.x, shadowY, sp.z);
            }
        }

        private void SetWingsVisible(bool visible)
        {
            if (wingsVisualRoot == null)
            {
                wingsVisualRoot = transform.Find("WingsAttachPivot");
                if (wingsVisualRoot == null)
                {
                    foreach (var t in GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name == "WingsAttachPivot") { wingsVisualRoot = t; break; }
                    }
                }
                if (wingsVisualRoot == null) return; // wings not attached yet; try again next frame
            }

            if (wingsVisualRoot.gameObject.activeSelf != visible)
            {
                wingsVisualRoot.gameObject.SetActive(visible);
            }
        }

        private void ApplyWingsBreathing()
        {
            if (isDead || heroAnimator == null) return;
            if (!wingsSpineCached && heroAnimator.isHuman)
            {
                wingsSpineBone = heroAnimator.GetBoneTransform(HumanBodyBones.UpperChest)
                              ?? heroAnimator.GetBoneTransform(HumanBodyBones.Chest)
                              ?? heroAnimator.GetBoneTransform(HumanBodyBones.Spine);
                if (wingsSpineBone != null)
                {
                    wingsSpineBaseScale = wingsSpineBone.localScale;
                    wingsSpineCached = true;
                }
            }
            if (!wingsSpineCached || wingsSpineBone == null) return;

            if (hasWingsEquipped && !SafeZone.IsInsideSafePlaza(transform.position, -0.15f))
            {
                float breath = Mathf.Sin(Time.time * 2.4f);
                float sx = 1f + breath * 0.026f;
                float sy = 1f + breath * 0.018f;
                float sz = 1f + breath * 0.030f;
                wingsSpineBone.localScale = new Vector3(
                    wingsSpineBaseScale.x * sx,
                    wingsSpineBaseScale.y * sy,
                    wingsSpineBaseScale.z * sz
                );
            }
            else if (wingsSpineBone.localScale != wingsSpineBaseScale)
            {
                wingsSpineBone.localScale = wingsSpineBaseScale;
            }
        }

        private void EnsureWaterRippleRing()
        {
            if (waterRippleRing != null) return;
            var go = new GameObject("PlayerWaterRipple");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = CreateWaterRingSprite();
            sr.color = new Color(0.85f, 0.96f, 1f, 0.45f);
            sr.sortingOrder = 5;
            waterRippleRing = go.transform;
        }

        private static Sprite CreateWaterRingSprite()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(center, center)) / center;
                    float ring = Mathf.Exp(-Mathf.Pow((d - 0.80f) * 10f, 2f)) * 0.85f
                               + Mathf.Exp(-Mathf.Pow((d - 0.54f) * 12f, 2f)) * 0.40f;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(ring)));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 64f);
        }

        private void OnPlayerHealthChanged(int current, int max)
        {
            if (isDead) return;

            if (lastHealth >= 0 && current < lastHealth)
            {
                if (heroAnimator == null && heroAnim == null && segAnim == null) RefreshHeroVisualRefs();
                heroAnimator?.SetTrigger(HitHash);
                segAnim?.TriggerHit();
                if (heroAnim != null)
                {
                    heroAnim.TriggerHit(true);
                }
                else
                {
                    ApplyHitFlash();
                }
            }
            lastHealth = current;
        }

        private void OnPlayerDeath()
        {
            if (isDead) return;
            isDead = true;

            if (heroAnimator == null && heroAnim == null && segAnim == null) RefreshHeroVisualRefs();
            heroAnimator?.SetTrigger(DieHash);
            segAnim?.TriggerDeath();

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
            }
            if (dashTrail != null) dashTrail.emitting = false;
            UpdateFootstepSource(safeFootstepSource, false);
            UpdateFootstepSource(wildFootstepSource, false);

            PlayGameOverAudio();
            StartCoroutine(RespawnRoutine());
        }

        private static void PlayGameOverAudio()
        {
            AudioClip clip = Resources.Load<AudioClip>("Audio/GameOver");
            if (clip == null) return;

            var audioGo = new GameObject("PlayerGameOverAudio");
            var src = audioGo.AddComponent<AudioSource>();
            src.clip = clip;
            src.spatialBlend = 0f;
            src.volume = 1f;
            src.Play();
            Destroy(audioGo, clip.length + 0.1f);
        }

        private static void UpdateFootstepSource(AudioSource src, bool shouldPlay)
        {
            if (src == null) return;
            if (shouldPlay)
            {
                if (!src.isPlaying)
                {
                    src.time = 0f;
                    src.Play();
                }
            }
            else if (src.isPlaying)
            {
                src.Stop();
                src.time = 0f;
            }
        }

        // After dying the hero automatically respawns in the safe plaza of Pedra Clara
        // (no game over screen, no need to press R). Timer and score keep running.
        private System.Collections.IEnumerator RespawnRoutine()
        {
            // Let the death animation play before bringing the hero back.
            yield return new WaitForSeconds(2.4f);
            RespawnInSafePlaza();
        }

        private void RespawnInSafePlaza()
        {
            // Random point inside the central plaza, clear of the walls.
            float range = Survival2D.Core.SafeZone.PlazaHalfExtent - 1.5f;
            Vector3 spawn = new Vector3(
                Random.Range(-range, range),
                transform.position.y,
                Random.Range(-range, range));

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.position = spawn;
            }
            else
            {
                transform.position = spawn;
            }

            isDashing = false;
            isDead = false;
            attackFacingLockTimer = 0f;
            attackMoveLockTimer = 0f;
            CancelAutoMove();
            if (dashTrail != null) dashTrail.emitting = false;

            playerHealth?.Revive();

            // Bring the hero visual back from the death state. The Animator's Death
            // state has no exit transition, so it must be reset explicitly.
            if (heroAnimator != null)
            {
                heroAnimator.Rebind();
            }
            segAnim?.Revive();
        }

        private void ApplyHitFlash()
        {
            if (heroRenderers == null || heroRenderers.Length == 0) return;
            if (flashMpb == null) flashMpb = new MaterialPropertyBlock();

            flashMpb.SetColor(BaseColorId, new Color(1.6f, 0.35f, 0.35f, 1f));
            flashMpb.SetColor(EmissionColorId, new Color(0.95f, 0.12f, 0.12f, 1f));
            for (int i = 0; i < heroRenderers.Length; i++)
            {
                if (heroRenderers[i] != null) heroRenderers[i].SetPropertyBlock(flashMpb);
            }
            hitFlashTimer = 0.14f;
        }

        private void ClearHitFlash()
        {
            if (heroRenderers == null) return;
            for (int i = 0; i < heroRenderers.Length; i++)
            {
                if (heroRenderers[i] != null) heroRenderers[i].SetPropertyBlock(null);
            }
        }

        private void FixedUpdate()
        {
            if (isDead)
            {
                rb.linearVelocity = new Vector3(0f, rb.linearVelocity.y, 0f);
                return;
            }

            if (hasWingsEquipped && !isInWater && !SafeZone.IsInsideSafePlaza(transform.position, -0.15f))
            {
                rb.useGravity = false;
                if (playerHealth != null && playerHealth.IsBlocking)
                {
                    rb.linearVelocity = Vector3.zero;
                    return;
                }
                float baseGroundY = isOnBridge ? currentBridgeY : 0f;
                float targetHoverY = baseGroundY + 0.36f + HeroWingFlapAnimator.CurrentFlapEased * 0.22f;
                Vector3 p = rb.position;
                p.y = Mathf.MoveTowards(p.y, targetHoverY, Time.fixedDeltaTime * 12f);
                rb.position = p;
                rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            }
            else if (isOnBridge)
            {
                rb.useGravity = false;
                Vector3 p = rb.position;
                p.y = Mathf.MoveTowards(p.y, currentBridgeY, Time.fixedDeltaTime * 18f);
                rb.position = p;
                rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            }
            else if (!isInWater && !rb.useGravity)
            {
                rb.useGravity = true;
            }

            if (isDashing)
            {
                dashTimer -= Time.fixedDeltaTime;
                rb.linearVelocity = new Vector3(dashDirection.x * dashSpeed, rb.linearVelocity.y, dashDirection.z * dashSpeed);
                if (dashTimer <= 0f)
                {
                    isDashing = false;
                    if (dashTrail != null) dashTrail.emitting = false;
                }
                return;
            }

            bool isPlayingAttackAnim = heroAnimator != null &&
                (heroAnimator.GetCurrentAnimatorStateInfo(0).IsName("UnarmedAttack") ||
                 heroAnimator.GetNextAnimatorStateInfo(0).IsName("UnarmedAttack"));

            if (moveInput.sqrMagnitude <= 0.01f && (attackMoveLockTimer > 0f || isPlayingAttackAnim))
            {
                rb.linearVelocity = new Vector3(0f, rb.linearVelocity.y, 0f);
                return;
            }

            bool inSafe = SafeZone.IsInsideSafePlaza(transform.position, -0.15f);
            float activeSpeed = inSafe
                ? moveSpeed * 0.68f
                : moveSpeed * (isSprinting ? sprintSpeedMultiplier : 1f);
            if (isInWater) activeSpeed *= 0.72f;
            if (playerHealth != null && playerHealth.IsBlocking)
            {
                rb.linearVelocity = new Vector3(0f, rb.linearVelocity.y, 0f);
                return;
            }
            if (isOnBridge || (hasWingsEquipped && !SafeZone.IsInsideSafePlaza(transform.position, -0.15f)))
            {
                rb.linearVelocity = new Vector3(moveInput.x * activeSpeed, 0f, moveInput.z * activeSpeed);
            }
            else
            {
                rb.linearVelocity = new Vector3(moveInput.x * activeSpeed, rb.linearVelocity.y, moveInput.z * activeSpeed);
            }
        }

        private void ReadMoveInput()
        {
            bool hoverWithWings = hasWingsEquipped && !isInWater && !SafeZone.IsInsideSafePlaza(transform.position, -0.15f);
            if (hoverWithWings)
            {
                rb.useGravity = false;
                if (playerHealth != null && playerHealth.IsBlocking)
                {
                    rb.linearVelocity = Vector3.zero;
                    return;
                }
                float baseGroundY = isOnBridge ? currentBridgeY : 0f;
                float targetHoverY = baseGroundY + 0.36f + HeroWingFlapAnimator.CurrentFlapEased * 0.22f;
                Vector3 p = rb.position;
                p.y = Mathf.MoveTowards(p.y, targetHoverY, Time.fixedDeltaTime * 12f);
                rb.position = p;
                rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            }
            else if (isOnBridge)
            {
                rb.useGravity = false;
                Vector3 p = rb.position;
                p.y = Mathf.MoveTowards(p.y, currentBridgeY, Time.fixedDeltaTime * 18f);
                rb.position = p;
                rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            }
            else if (!isInWater && !rb.useGravity)
            {
                rb.useGravity = true;
            }

            if (isDashing) return;

            isSprinting = false;

            Vector2 rawInput = Vector2.zero;
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) rawInput.y += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) rawInput.y -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) rawInput.x += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) rawInput.x -= 1f;
            }
            if (Gamepad.current != null && rawInput == Vector2.zero)
            {
                rawInput = Gamepad.current.leftStick.ReadValue();
            }

            if (rawInput.sqrMagnitude > 0.01f)
            {
                if (isAutoMoving) CancelAutoMove();
                rawInput = rawInput.normalized;
                moveInput = IsoForward * rawInput.y + IsoRight * rawInput.x;
                if (moveInput.sqrMagnitude > 1f) moveInput.Normalize();
                return;
            }

            if (isAutoMoving)
            {
                if (autoMoveTargetProvider != null)
                {
                    Vector3? liveTarget = autoMoveTargetProvider();
                    if (liveTarget.HasValue) autoMoveTarget = liveTarget.Value;
                }

                Vector3 toFinal = autoMoveTarget - transform.position;
                toFinal.y = 0f;
                if (toFinal.magnitude <= autoMoveStopRadius)
                {
                    CancelAutoMove();
                    moveInput = Vector3.zero;
                    return;
                }

                autoRepathTimer += Time.deltaTime;
                if ((transform.position - autoLastProgressPos).sqrMagnitude > 0.16f)
                {
                    autoLastProgressPos = transform.position;
                    autoStuckTimer = 0f;
                }
                else
                {
                    autoStuckTimer += Time.deltaTime;
                }

                if (autoStuckTimer > 0.55f || (autoMoveTargetProvider != null && autoRepathTimer > 0.55f) || autoPath.Count == 0)
                {
                    autoRepathTimer = 0f;
                    autoStuckTimer = 0f;
                    RebuildAutoPath();
                }

                while (autoPathIndex < autoPath.Count - 1)
                {
                    Vector3 toWp = autoPath[autoPathIndex] - transform.position;
                    toWp.y = 0f;
                    if (toWp.magnitude <= 0.85f) autoPathIndex++;
                    else break;
                }

                Vector3 wpTarget = autoPathIndex < autoPath.Count ? autoPath[autoPathIndex] : autoMoveTarget;
                Vector3 desiredDir = wpTarget - transform.position;
                desiredDir.y = 0f;
                if (desiredDir.sqrMagnitude < 0.001f)
                {
                    moveInput = Vector3.zero;
                    return;
                }
                desiredDir.Normalize();

                moveInput = SteerAroundObstacles(desiredDir);
                return;
            }

            moveInput = Vector3.zero;
        }

        private static readonly Collider[] OverlapBuf = new Collider[24];
        private static readonly RaycastHit[] CastBuf = new RaycastHit[16];

        private bool ShouldIgnoreAutoCollider(Collider col, Vector3 goalPos)
        {
            if (col == null || col.isTrigger) return true;
            if (col.transform == transform || col.transform.IsChildOf(transform)) return true;
            if (col.GetComponentInParent<IsometricEnemy>() != null || col.GetComponentInParent<EnemyChaser>() != null) return true;

            // Ignore floor/ground surfaces below waist height
            if (col.bounds.max.y <= transform.position.y + 0.25f) return true;
            string n = col.gameObject.name;
            if (n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            // Allow reaching NPCs right at the goal
            Vector2 colXZ = new Vector2(col.transform.position.x, col.transform.position.z);
            Vector2 goalXZ = new Vector2(goalPos.x, goalPos.z);
            if (Vector2.Distance(colXZ, goalXZ) <= 1.5f) return true;

            return false;
        }

        private bool IsCellBlocked(Vector3 worldPos, Vector3 goalPos)
        {
            Vector3 probe = new Vector3(worldPos.x, transform.position.y + 0.95f, worldPos.z);
            int count = Physics.OverlapSphereNonAlloc(probe, 0.46f, OverlapBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (!ShouldIgnoreAutoCollider(OverlapBuf[i], goalPos)) return true;
            }
            return false;
        }

        private bool HasClearPathSegment(Vector3 from, Vector3 to, Vector3 goalPos)
        {
            Vector3 delta = to - from;
            delta.y = 0f;
            float dist = delta.magnitude;
            if (dist < 0.2f) return true;

            Vector3 origin = new Vector3(from.x, transform.position.y + 0.95f, from.z);
            int hits = Physics.SphereCastNonAlloc(origin, 0.44f, delta / dist, CastBuf, dist, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                if (!ShouldIgnoreAutoCollider(CastBuf[i].collider, goalPos)) return false;
            }
            return true;
        }

        private Vector3 SteerAroundObstacles(Vector3 desiredDir)
        {
            if (HasClearPathSegment(transform.position, transform.position + desiredDir * 1.4f, autoMoveTarget))
                return desiredDir;

            float[] angles = { 35f, -35f, 65f, -65f, 95f, -95f };
            for (int i = 0; i < angles.Length; i++)
            {
                Vector3 candidate = Quaternion.Euler(0f, angles[i], 0f) * desiredDir;
                if (HasClearPathSegment(transform.position, transform.position + candidate * 1.35f, autoMoveTarget))
                    return candidate.normalized;
            }
            return desiredDir;
        }

        private void RebuildAutoPath()
        {
            autoPath.Clear();
            autoPathIndex = 0;

            Vector3 start = transform.position;
            Vector3 goal = autoMoveTarget;

            if (HasClearPathSegment(start, goal, goal))
            {
                autoPath.Add(goal);
                return;
            }

            const float cellSize = 1.25f;
            Vector2Int startCell = new Vector2Int(Mathf.RoundToInt(start.x / cellSize), Mathf.RoundToInt(start.z / cellSize));
            Vector2Int goalCell = new Vector2Int(Mathf.RoundToInt(goal.x / cellSize), Mathf.RoundToInt(goal.z / cellSize));

            int minX = Mathf.Min(startCell.x, goalCell.x) - 14;
            int maxX = Mathf.Max(startCell.x, goalCell.x) + 14;
            int minZ = Mathf.Min(startCell.y, goalCell.y) - 14;
            int maxZ = Mathf.Max(startCell.y, goalCell.y) + 14;

            var open = new List<Vector2Int>(128) { startCell };
            var closed = new HashSet<Vector2Int>();
            var cameFrom = new Dictionary<Vector2Int, Vector2Int>();
            var gScore = new Dictionary<Vector2Int, float> { [startCell] = 0f };
            var fScore = new Dictionary<Vector2Int, float> { [startCell] = Vector2Int.Distance(startCell, goalCell) };

            Vector2Int bestNode = startCell;
            float bestDistToGoal = Vector2Int.Distance(startCell, goalCell);

            Vector2Int[] dirs =
            {
                new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
                new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
            };

            int expansions = 0;
            bool found = false;
            while (open.Count > 0 && expansions < 1600)
            {
                int bestIdx = 0;
                float lowestF = fScore.TryGetValue(open[0], out float f0) ? f0 : float.MaxValue;
                for (int i = 1; i < open.Count; i++)
                {
                    float fi = fScore.TryGetValue(open[i], out float fv) ? fv : float.MaxValue;
                    if (fi < lowestF) { lowestF = fi; bestIdx = i; }
                }

                Vector2Int cur = open[bestIdx];
                open.RemoveAt(bestIdx);
                if (cur == goalCell) { found = true; break; }

                closed.Add(cur);
                expansions++;

                float dGoal = Vector2Int.Distance(cur, goalCell);
                if (dGoal < bestDistToGoal)
                {
                    bestDistToGoal = dGoal;
                    bestNode = cur;
                }

                for (int d = 0; d < dirs.Length; d++)
                {
                    Vector2Int nb = cur + dirs[d];
                    if (nb.x < minX || nb.x > maxX || nb.y < minZ || nb.y > maxZ) continue;
                    if (closed.Contains(nb)) continue;

                    Vector3 nbWorld = new Vector3(nb.x * cellSize, start.y, nb.y * cellSize);
                    if (nb != goalCell && IsCellBlocked(nbWorld, goal))
                    {
                        closed.Add(nb);
                        continue;
                    }

                    // Prevent diagonal corner-cutting across blocked cardinal neighbors
                    if (dirs[d].x != 0 && dirs[d].y != 0)
                    {
                        Vector3 adj1 = new Vector3((cur.x + dirs[d].x) * cellSize, start.y, cur.y * cellSize);
                        Vector3 adj2 = new Vector3(cur.x * cellSize, start.y, (cur.y + dirs[d].y) * cellSize);
                        if (IsCellBlocked(adj1, goal) || IsCellBlocked(adj2, goal)) continue;
                    }

                    float stepCost = (dirs[d].x != 0 && dirs[d].y != 0) ? 1.414f : 1f;
                    float tentativeG = gScore[cur] + stepCost;
                    if (!gScore.TryGetValue(nb, out float prevG) || tentativeG < prevG)
                    {
                        cameFrom[nb] = cur;
                        gScore[nb] = tentativeG;
                        fScore[nb] = tentativeG + Vector2Int.Distance(nb, goalCell);
                        if (!open.Contains(nb)) open.Add(nb);
                    }
                }
            }

            Vector2Int trace = found ? goalCell : bestNode;
            var rawPoints = new List<Vector3>();
            while (cameFrom.TryGetValue(trace, out Vector2Int prev))
            {
                rawPoints.Add(trace == goalCell ? goal : new Vector3(trace.x * cellSize, start.y, trace.y * cellSize));
                trace = prev;
            }
            rawPoints.Reverse();

            if (rawPoints.Count == 0)
            {
                autoPath.Add(goal);
                return;
            }

            // Smooth / string-pull waypoints so movement is natural and direct around obstacles
            Vector3 anchor = start;
            int idx = 0;
            while (idx < rawPoints.Count)
            {
                int furthest = idx;
                for (int j = rawPoints.Count - 1; j > idx; j--)
                {
                    if (HasClearPathSegment(anchor, rawPoints[j], goal))
                    {
                        furthest = j;
                        break;
                    }
                }
                autoPath.Add(rawPoints[furthest]);
                anchor = rawPoints[furthest];
                idx = furthest + 1;
            }
        }

        private void HandleDash()
        {
            if (SafeZone.IsInsideSafePlaza(transform.position, -0.15f)) return;
            if (attackMoveLockTimer > 0f) return;
            if (heroAnimator != null && heroAnimator.GetCurrentAnimatorStateInfo(0).IsName("UnarmedAttack")) return;

            bool dashPressed = false;
            if (Keyboard.current != null)
            {
                dashPressed = Keyboard.current.spaceKey.wasPressedThisFrame;
            }
            if (Gamepad.current != null && !dashPressed)
            {
                dashPressed = Gamepad.current.buttonSouth.wasPressedThisFrame;
            }

            if (dashPressed && !isDashing && dashCooldownTimer <= 0f && currentStamina >= dashStaminaCost)
            {
                currentStamina -= dashStaminaCost;
                dashDirection = moveInput.sqrMagnitude > 0.01f ? moveInput : transform.forward;
                dashDirection.y = 0f;
                dashDirection.Normalize();

                isDashing = true;
                dashTimer = dashDuration;
                dashCooldownTimer = dashCooldown;
                if (heroAnimator == null && segAnim == null) RefreshHeroVisualRefs();
                heroAnimator?.SetTrigger(DashHash);
                segAnim?.TriggerDash(dashDuration);

                if (dashTrail != null) dashTrail.emitting = true;
            }
        }

        private void HandleFacing()
        {
            if (isDashing && dashDirection.sqrMagnitude > 0.01f)
            {
                Quaternion dashRot = Quaternion.LookRotation(dashDirection, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, dashRot, rotationSpeed * 1.5f * Time.deltaTime);
                if (rb != null) rb.rotation = transform.rotation;
                return;
            }

            if (playerHealth != null && playerHealth.IsBlocking)
            {
                if (TryGetMouseAimDirection(transform, mainCamera != null ? mainCamera : Camera.main, out Vector3 aimDir, 1.15f))
                {
                    Quaternion blockRot = Quaternion.LookRotation(aimDir, Vector3.up);
                    transform.rotation = Quaternion.Slerp(transform.rotation, blockRot, rotationSpeed * 1.4f * Time.deltaTime);
                    if (rb != null) rb.rotation = transform.rotation;
                }
                return;
            }

            if (attackFacingLockTimer > 0f) return;

            if (moveInput.sqrMagnitude > 0.01f)
            {
                Quaternion targetRot = Quaternion.LookRotation(new Vector3(moveInput.x, 0f, moveInput.z), Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
                if (rb != null) rb.rotation = transform.rotation;
            }
        }

        public void LockFacingForAttack(float duration = 0.24f)
        {
            attackFacingLockTimer = Mathf.Max(attackFacingLockTimer, duration);
        }

        public void LockMovementForAttack(float duration = 0.36f)
        {
            if (moveInput.sqrMagnitude > 0.01f) return;
            attackMoveLockTimer = Mathf.Max(attackMoveLockTimer, duration);
            if (rb != null)
            {
                rb.linearVelocity = new Vector3(0f, rb.linearVelocity.y, 0f);
            }
            if (heroAnimator != null)
            {
                heroAnimator.SetFloat(SpeedHash, 0f);
            }
        }

        private void CancelAttackIfMoving()
        {
            if (moveInput.sqrMagnitude <= 0.01f) return;
            if (playerHealth != null && playerHealth.IsBlocking) return;

            bool wasAttackLocked = attackMoveLockTimer > 0f || attackFacingLockTimer > 0f;
            bool inAttackState = false;
            if (heroAnimator != null)
            {
                var cur = heroAnimator.GetCurrentAnimatorStateInfo(0);
                var nxt = heroAnimator.GetNextAnimatorStateInfo(0);
                inAttackState = cur.IsName("UnarmedAttack") || cur.IsName("SlashAttack") || cur.IsName("ThrustAttack") || cur.IsName("Attack")
                             || nxt.IsName("UnarmedAttack") || nxt.IsName("SlashAttack") || nxt.IsName("ThrustAttack") || nxt.IsName("Attack");
            }

            if (!wasAttackLocked && !inAttackState) return;

            attackMoveLockTimer = 0f;
            attackFacingLockTimer = 0f;

            var arcMod = GetComponentInChildren<OpenSwordArcModifier>(true);
            if (arcMod != null) arcMod.CancelAttack();

            if (heroAnimator != null)
            {
                heroAnimator.ResetTrigger(AttackHash);
                heroAnimator.ResetTrigger(UnarmedAttackHash);
                heroAnimator.SetFloat(SpeedHash, moveSpeed);
                if (inAttackState)
                {
                    bool inSafe = SafeZone.IsInsideSafePlaza(transform.position, -0.15f);
                    int targetHash = inSafe && heroAnimator.HasState(0, SafeWalkStateHash) ? SafeWalkStateHash : RunStateHash;
                    if (heroAnimator.HasState(0, targetHash)) heroAnimator.CrossFadeInFixedTime(targetHash, 0.02f, 0);
                    else if (heroAnimator.HasState(0, IdleStateHash)) heroAnimator.CrossFadeInFixedTime(IdleStateHash, 0.02f, 0);
                }
            }
        }

        public static bool TryGetMouseAimDirection(Transform targetTransform, Camera cam, out Vector3 aimDir, float heightOffset = 0.85f)
        {
            aimDir = targetTransform.forward;
            if (cam == null || Mouse.current == null) return false;

            Vector2 screenPos = Mouse.current.position.ReadValue();
            Ray ray = cam.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));
            Plane aimPlane = new Plane(Vector3.up, targetTransform.position + Vector3.up * heightOffset);
            if (aimPlane.Raycast(ray, out float enter))
            {
                Vector3 hitPoint = ray.GetPoint(enter);
                Vector3 dir = hitPoint - targetTransform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.001f)
                {
                    aimDir = dir.normalized;
                    return true;
                }
            }
            return false;
        }

        public void SetDashTrail(TrailRenderer trail) => dashTrail = trail;
    }
}
