using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using Survival2D.Core;
using Survival2D.Inventory;
using Survival2D.UI;

namespace Survival2D.Weapons
{
    /// <summary>
    /// Melee slash and piercing thrust combat system matching the reference video's cyan/white arc & thrust attacks.
    /// Left Click = Sweeping Arc Slash | Right Click = Piercing Thrust
    /// </summary>
    public class SwordAttack : MonoBehaviour
    {
        [Header("Slash Settings (Left Click)")]
        [SerializeField] private int slashDamage = 25;
        [SerializeField] private float attackRange = 2.4f;
        [SerializeField] private float attackArcAngle = 135f;
        [SerializeField] private float attackCooldown = 0.48f;
        [SerializeField] private string targetTag = "Enemy";

        [Header("Thrust Settings (Right Click)")]
        [SerializeField] private int thrustDamage = 86;
        [SerializeField] private float thrustRange = 5.2f;
        [SerializeField] private float thrustCooldown = 0.65f;

        [Header("VFX")]
        [SerializeField] private Transform weaponPivot;
        [SerializeField] private float slashDuration = 0.14f;
        [SerializeField] private int arcResolution = 24;
        [SerializeField] private float slashWidth = 0.26f;
        [SerializeField] private Color slashColorStart = new Color(0.75f, 0.97f, 1f, 1f);
        [SerializeField] private Color slashColorEnd   = new Color(0.15f, 0.65f, 1f, 0.2f);

        [Header("Animated VFX Flipbooks")]
        [SerializeField] private Material slashFlipbookMat;
        [SerializeField] private Material thrustFlipbookMat;

        private LineRenderer slashLineRenderer;
        private Animator heroAnimator;
        private Health playerHealth;
        private AudioSource slashAudioSource;
        private float slashCooldownTimer;
        private float thrustCooldownTimer;
        private float blockTapTimer;
        private float rapidClickTimer;
        private float lastClickTime = -10f;
        private bool swingFlip;
        private Coroutine vfxRoutine;

        private static readonly int AttackHash = Animator.StringToHash("Attack");
        private static readonly int SlashHash  = Animator.StringToHash("Slash");
        private static readonly int ThrustHash = Animator.StringToHash("Thrust");
        private static readonly int UnarmedAttackHash = Animator.StringToHash("UnarmedAttack");
        private static readonly int BlockImpactHash = Animator.StringToHash("BlockImpact");
        private static readonly int IsBlockingHash = Animator.StringToHash("IsBlocking");

        private void Awake()
        {
            SetupLineRenderer();
            heroAnimator = GetComponentInChildren<Animator>();
            playerHealth = GetComponent<Health>();

            AudioClip slashClip = Resources.Load<AudioClip>("Audio/SwordSlash");
            if (slashClip != null)
            {
                slashAudioSource = gameObject.AddComponent<AudioSource>();
                slashAudioSource.clip = slashClip;
                slashAudioSource.loop = false;
                slashAudioSource.playOnAwake = false;
                slashAudioSource.spatialBlend = 0f;
                slashAudioSource.volume = 0.85f;
            }
            if (slashFlipbookMat == null)
                slashFlipbookMat = Resources.Load<Material>("VFX/Mat_VFX_CortePersonagem");
            if (thrustFlipbookMat == null)
                thrustFlipbookMat = Resources.Load<Material>("VFX/Mat_VFX_AtaqueLongo");
        }

        private void TriggerAttackVisuals(bool isThrust = false)
        {
            if (heroAnimator == null)
            {
                heroAnimator = GetComponentInChildren<Animator>();
            }
            if (heroAnimator != null)
            {
                if (isThrust)
                {
                    heroAnimator.SetTrigger(ThrustHash);
                }
                else
                {
                    var cur = heroAnimator.GetCurrentAnimatorStateInfo(0);
                    if (cur.IsName("SlashAttack"))
                    {
                        heroAnimator.ResetTrigger(AttackHash);
                        heroAnimator.CrossFadeInFixedTime("SlashAttack", 0.08f, 0, 0.04f);
                    }
                    else
                    {
                        heroAnimator.ResetTrigger(AttackHash);
                        heroAnimator.SetTrigger(SlashHash);
                        heroAnimator.SetTrigger(AttackHash);
                    }
                }
            }

            GetComponentInChildren<Survival2D.Player.DirectionalSpriteBillboard>()?.TriggerAttackPulse();
            GetComponentInChildren<Survival2D.Enemies.MonsterProceduralAnimator>()?.TriggerAttack();

            var segAnim = GetComponentInChildren<Survival2D.Player.SegmentedCharacterAnimator>();
            if (segAnim != null)
            {
                if (isThrust) segAnim.TriggerThrust();
                else segAnim.TriggerSlash(swingFlip);
            }

            if (heroAnimator != null)
            {
                var arcMod = heroAnimator.GetComponent<Survival2D.Player.OpenSwordArcModifier>();
                if (arcMod == null) arcMod = heroAnimator.gameObject.AddComponent<Survival2D.Player.OpenSwordArcModifier>();
                if (isThrust) arcMod.TriggerThrust();
                else arcMod.TriggerSlash(swingFlip);
            }
        }

        private void Update()
        {
            slashCooldownTimer = Mathf.Max(0f, slashCooldownTimer - Time.deltaTime);
            thrustCooldownTimer = Mathf.Max(0f, thrustCooldownTimer - Time.deltaTime);
            blockTapTimer = Mathf.Max(0f, blockTapTimer - Time.deltaTime);
            rapidClickTimer = Mathf.Max(0f, rapidClickTimer - Time.deltaTime);

            bool inventoryOpen = InventoryUIController.Instance != null && InventoryUIController.Instance.IsOpen;
            if (Time.timeScale <= 0f || inventoryOpen || SafeZone.IsInsideSafePlaza(transform.position, -0.15f))
            {
                if (heroAnimator != null) heroAnimator.speed = 1f;
                SetBlockingState(false);
                return;
            }

            bool leftJustPressed = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            bool leftHeld = Mouse.current != null && Mouse.current.leftButton.isPressed;
            if (Keyboard.current != null)
            {
                if (!leftJustPressed)
                    leftJustPressed = Keyboard.current.jKey.wasPressedThisFrame || Keyboard.current.zKey.wasPressedThisFrame;
                if (!leftHeld)
                    leftHeld = Keyboard.current.jKey.isPressed || Keyboard.current.zKey.isPressed;
            }

            if (leftJustPressed)
            {
                if (Time.time - lastClickTime <= 0.48f)
                {
                    rapidClickTimer = 0.55f;
                }
                lastClickTime = Time.time;
            }

            bool rightPressed = Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
            bool rightHeld = Mouse.current != null && Mouse.current.rightButton.isPressed;
            if (Keyboard.current != null)
            {
                if (!rightPressed)
                    rightPressed = Keyboard.current.kKey.wasPressedThisFrame || Keyboard.current.xKey.wasPressedThisFrame;
                if (!rightHeld)
                    rightHeld = Keyboard.current.kKey.isPressed || Keyboard.current.xKey.isPressed;
            }

            if (ArkonInventoryWindow.IsShieldEquipped)
            {
                if (rightPressed)
                {
                    ResolveAttackForward();
                    if (heroAnimator == null) heroAnimator = GetComponentInChildren<Animator>();
                    heroAnimator?.SetTrigger(BlockImpactHash);
                    blockTapTimer = 0.42f;
                    SetBlockingState(true);
                }
                else if (rightHeld)
                {
                    SetBlockingState(true);
                }
                else if (blockTapTimer <= 0f)
                {
                    SetBlockingState(false);
                }
            }
            else
            {
                SetBlockingState(false);
            }

            bool isAttackAnimBusy = false;
            bool isRapidMode = rapidClickTimer > 0f;
            if (heroAnimator != null)
            {
                var cur = heroAnimator.GetCurrentAnimatorStateInfo(0);
                var nxt = heroAnimator.GetNextAnimatorStateInfo(0);
                bool inSlashOrUnarmed = cur.IsName("SlashAttack") || nxt.IsName("SlashAttack")
                                     || cur.IsName("UnarmedAttack") || nxt.IsName("UnarmedAttack");

                heroAnimator.speed = (isRapidMode && inSlashOrUnarmed) ? 1.65f : 1f;

                float completeThreshold = (isRapidMode && leftJustPressed) ? 0.45f : 0.86f;
                isAttackAnimBusy = (cur.IsName("SlashAttack") && cur.normalizedTime < completeThreshold)
                                || nxt.IsName("SlashAttack")
                                || (cur.IsName("UnarmedAttack") && cur.normalizedTime < completeThreshold)
                                || nxt.IsName("UnarmedAttack");
            }

            bool canTriggerByRapidClick = isRapidMode && leftJustPressed;
            bool wantAttack = leftJustPressed || leftHeld;

            if (!ArkonInventoryWindow.IsSwordEquipped)
            {
                if (wantAttack && (slashCooldownTimer <= 0f || canTriggerByRapidClick) && !isAttackAnimBusy && !(playerHealth != null && playerHealth.IsBlocking))
                {
                    PerformUnarmedAttack();
                }
                return;
            }

            if (wantAttack && (slashCooldownTimer <= 0f || canTriggerByRapidClick) && !isAttackAnimBusy && !(playerHealth != null && playerHealth.IsBlocking))
            {
                PerformSlash();
            }
            else if (!ArkonInventoryWindow.IsShieldEquipped && rightPressed && thrustCooldownTimer <= 0f)
            {
                PerformThrust();
            }
        }

        private void SetBlockingState(bool blocking)
        {
            if (playerHealth != null) playerHealth.IsBlocking = blocking;
            if (heroAnimator == null) heroAnimator = GetComponentInChildren<Animator>();
            if (heroAnimator != null)
            {
                heroAnimator.SetBool(IsBlockingHash, blocking);
            }
        }

        private void PerformUnarmedAttack()
        {
            slashCooldownTimer = 0.55f;
            Vector3 forward = ResolveAttackForward();

            if (TryGetComponent<Survival2D.Player.IsometricPlayerController>(out var ctrl))
            {
                ctrl.LockMovementForAttack(0.55f);
            }

            if (heroAnimator == null) heroAnimator = GetComponentInChildren<Animator>();
            if (heroAnimator != null)
            {
                heroAnimator.SetTrigger(UnarmedAttackHash);
            }

            Vector3 origin = transform.position + Vector3.up * 1.15f;
            Collider[] hits = Physics.OverlapSphere(origin, 2.0f);
            bool hitAny = false;
            foreach (Collider col in hits)
            {
                if (!col.CompareTag(targetTag)) continue;
                Vector3 toTarget = col.transform.position - origin;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude < 0.001f || Vector3.Angle(forward, toTarget.normalized) <= 110f)
                {
                    if (col.TryGetComponent<Health>(out var h))
                    {
                        int dmg = Mathf.Max(8, Mathf.RoundToInt(slashDamage * 0.55f) + Random.Range(-2, 4));
                        h.TakeDamage(dmg);
                        FloatingDamageNumber.Spawn(col.transform.position, dmg, false);
                        hitAny = true;
                    }
                }
            }

            if (hitAny && IsometricCameraController.Instance != null)
            {
                IsometricCameraController.Instance.Shake(0.06f, 0.06f);
            }
        }

        private void PerformSlash()
        {
            slashCooldownTimer = Mathf.Max(attackCooldown, 0.48f);
            swingFlip = !swingFlip;

            Vector3 forward = ResolveAttackForward();
            if (TryGetComponent<Survival2D.Player.IsometricPlayerController>(out var ctrl))
            {
                ctrl.LockMovementForAttack(0.34f);
            }
            TriggerAttackVisuals(false);
            PlaySwordSlashSound();

            Vector3 origin = transform.position + Vector3.up * 1.15f;
            var arcMod = heroAnimator != null ? heroAnimator.GetComponent<Survival2D.Player.OpenSwordArcModifier>() : null;
            SwordSlashTipVfxPool.SpawnAt(origin + forward * 1.35f, arcMod, swingFlip);

            Collider[] hits = Physics.OverlapSphere(origin, attackRange);
            bool hitAny = false;
            foreach (Collider col in hits)
            {
                if (!col.CompareTag(targetTag)) continue;
                Vector3 toTarget = col.transform.position - origin;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude < 0.001f || Vector3.Angle(forward, toTarget.normalized) <= attackArcAngle * 0.5f)
                {
                    if (col.TryGetComponent<Health>(out var h))
                    {
                        int dmg = slashDamage + Random.Range(-4, 6);
                        h.TakeDamage(dmg);
                        FloatingDamageNumber.Spawn(col.transform.position, dmg, false);
                        hitAny = true;
                    }
                }
            }

            if (hitAny && IsometricCameraController.Instance != null)
            {
                IsometricCameraController.Instance.Shake(0.08f, 0.08f);
            }
        }

        private void PerformThrust()
        {
            thrustCooldownTimer = thrustCooldown;

            Vector3 forward = ResolveAttackForward();
            if (TryGetComponent<Survival2D.Player.IsometricPlayerController>(out var ctrl))
            {
                ctrl.LockMovementForAttack(0.36f);
            }
            TriggerAttackVisuals(true);

            Vector3 origin = transform.position + Vector3.up * 1.15f;

            // Piercing energy wave projectile (from AtaqueLongo.mp4)
            Material thrustMat = thrustFlipbookMat != null ? thrustFlipbookMat : Resources.Load<Material>("VFX/Mat_VFX_AtaqueLongo");
            if (thrustMat != null)
            {
                float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                FlipbookVfxInstance.Spawn(
                    thrustMat,
                    origin + forward * 0.9f,
                    Quaternion.Euler(45f, yaw, 0f),
                    new Vector2(2.8f, 2.8f),
                    duration: 0.52f,
                    billboard: false,
                    velocity: forward * 13.5f,
                    damageRadius: 1.35f,
                    damage: thrustDamage,
                    targetTag: targetTag
                );
            }

            RaycastHit[] hits = Physics.SphereCastAll(origin, 0.55f, forward, thrustRange);
            bool hitAny = false;
            foreach (var hit in hits)
            {
                if (!hit.collider.CompareTag(targetTag)) continue;
                if (hit.collider.TryGetComponent<Health>(out var h))
                {
                    int dmg = thrustDamage + Random.Range(0, 35);
                    h.TakeDamage(dmg);
                    FloatingDamageNumber.Spawn(hit.collider.transform.position, dmg, true);
                    hitAny = true;
                }
            }

            if (hitAny && IsometricCameraController.Instance != null)
            {
                IsometricCameraController.Instance.Shake(0.14f, 0.12f);
            }
        }

        private Vector3 ResolveAttackForward()
        {
            if (Survival2D.Player.IsometricPlayerController.TryGetMouseAimDirection(transform, Camera.main, out Vector3 aimDir, 1.15f))
            {
                Quaternion rot = Quaternion.LookRotation(aimDir, Vector3.up);
                transform.rotation = rot;
                if (TryGetComponent<Rigidbody>(out var rb)) rb.rotation = rot;
                if (TryGetComponent<Survival2D.Player.IsometricPlayerController>(out var ctrl)) ctrl.LockFacingForAttack(0.24f);
                return aimDir;
            }
            Vector3 f = transform.forward;
            f.y = 0f;
            return f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward;
        }

        private IEnumerator DrawSlashArc(Vector3 forward, Vector3 origin)
        {
            if (slashLineRenderer == null) yield break;

            slashLineRenderer.enabled = true;
            slashLineRenderer.widthCurve = new AnimationCurve(
                new Keyframe(0f, slashWidth * 0.3f),
                new Keyframe(0.5f, slashWidth * 2.2f),
                new Keyframe(1f, slashWidth * 0.3f)
            );
            slashLineRenderer.startWidth = 1f;
            slashLineRenderer.endWidth = 1f;

            float halfArc = attackArcAngle * 0.5f;
            Vector3[] points = new Vector3[arcResolution + 1];
            for (int i = 0; i <= arcResolution; i++)
            {
                float t = (float)i / arcResolution;
                float angle = swingFlip ? Mathf.Lerp(-halfArc, halfArc, t) : Mathf.Lerp(halfArc, -halfArc, t);
                Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * forward;
                points[i] = origin + dir * (attackRange * 0.88f);
            }

            slashLineRenderer.positionCount = points.Length;
            slashLineRenderer.SetPositions(points);

            float elapsed = 0f;
            while (elapsed < slashDuration)
            {
                float progress = elapsed / slashDuration;
                float alpha = 1f - progress;
                slashLineRenderer.startColor = new Color(slashColorStart.r, slashColorStart.g, slashColorStart.b, alpha);
                slashLineRenderer.endColor = new Color(slashColorEnd.r, slashColorEnd.g, slashColorEnd.b, alpha * 0.4f);

                if (weaponPivot != null)
                {
                    float swingAngle = swingFlip ? Mathf.Lerp(-65f, 65f, progress) : Mathf.Lerp(65f, -65f, progress);
                    weaponPivot.localRotation = Quaternion.Euler(0f, swingAngle, 0f);
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            if (weaponPivot != null) weaponPivot.localRotation = Quaternion.identity;
            slashLineRenderer.enabled = false;
        }

        private void SetupLineRenderer()
        {
            if (slashLineRenderer == null)
            {
                slashLineRenderer = GetComponent<LineRenderer>();
                if (slashLineRenderer == null) slashLineRenderer = gameObject.AddComponent<LineRenderer>();
            }

            slashLineRenderer.useWorldSpace = true;
            slashLineRenderer.numCapVertices = 4;
            slashLineRenderer.numCornerVertices = 4;
            slashLineRenderer.positionCount = 0;
            slashLineRenderer.textureMode = LineTextureMode.Stretch;

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");

            if (slashLineRenderer.sharedMaterial == null && unlitShader != null)
            {
                var mat = new Material(unlitShader);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", slashColorStart * 1.8f);
                mat.color = slashColorStart * 1.8f;
                slashLineRenderer.sharedMaterial = mat;
            }
            slashLineRenderer.enabled = false;
        }

        public void SetWeaponPivot(Transform pivot) => weaponPivot = pivot;

        private void PlaySwordSlashSound()
        {
            if (slashAudioSource == null || slashAudioSource.clip == null) return;
            slashAudioSource.Stop();
            slashAudioSource.time = 0f;
            slashAudioSource.Play();
        }

        public bool TriggerSkillThrust()
        {
            if (!ArkonInventoryWindow.IsSwordEquipped) return false;
            PerformThrust();
            return true;
        }

        public bool TriggerSkillWhirlwind()
        {
            if (!ArkonInventoryWindow.IsSwordEquipped) return false;

            swingFlip = !swingFlip;
            Vector3 forward = ResolveAttackForward();
            if (TryGetComponent<Survival2D.Player.IsometricPlayerController>(out var ctrl))
            {
                ctrl.LockMovementForAttack(0.32f);
            }
            TriggerAttackVisuals(false);
            PlaySwordSlashSound();

            Vector3 origin = transform.position + Vector3.up * 1.15f;
            var arcMod = heroAnimator != null ? heroAnimator.GetComponent<Survival2D.Player.OpenSwordArcModifier>() : null;
            SwordSlashTipVfxPool.SpawnAt(origin + forward * 1.35f, arcMod, swingFlip);

            Collider[] hits = Physics.OverlapSphere(origin, attackRange * 1.35f);
            bool hitAny = false;
            foreach (Collider col in hits)
            {
                if (!col.CompareTag(targetTag)) continue;
                if (col.TryGetComponent<Health>(out var h))
                {
                    int dmg = Mathf.RoundToInt(slashDamage * 1.45f) + Random.Range(0, 12);
                    h.TakeDamage(dmg);
                    FloatingDamageNumber.Spawn(col.transform.position, dmg, true);
                    hitAny = true;
                }
            }

            if (hitAny && IsometricCameraController.Instance != null)
            {
                IsometricCameraController.Instance.Shake(0.12f, 0.10f);
            }
            return true;
        }
    }
}
