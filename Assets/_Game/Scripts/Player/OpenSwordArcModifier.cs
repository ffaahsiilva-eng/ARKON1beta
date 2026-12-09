using UnityEngine;
using Survival2D.Inventory;

namespace Survival2D.Player
{
    /// <summary>
    /// Post-Animator LateUpdate modifier for Humanoid rigs that keeps the Paladin upright
    /// and overrides Mixamo's downward chop with a wide, chest-height horizontal sword cleave.
    /// </summary>
    public class OpenSwordArcModifier : MonoBehaviour
    {
        [Header("Posture & Guard")]
        [SerializeField] private float idleSpineLiftDegrees = 0f;
        [SerializeField] private float idleHandLiftDegrees = 18f;

        [Header("Right Arm Drop")]
        [SerializeField] private float armDropDegrees = 10f;
        [SerializeField] private float bladeDropBias = 0.12f;

        [Header("Wide Horizontal Slash")]
        [SerializeField] private float slashDuration = 0.34f;

        [Header("Thrust")]
        [SerializeField] private float thrustDuration = 0.34f;

        private Animator anim;
        private Transform playerRoot;
        private IsometricPlayerController playerController;
        private Transform spine;
        private Transform chest;
        private Transform rightUpperArm;
        private Transform rightLowerArm;
        private Transform rightHand;
        private Transform leftUpperArm;
        private Transform leftLowerArm;
        private Transform leftHand;
        private Transform leftFoot;
        private Transform rightFoot;
        private Vector3 visualBaseLocalPos;
        private bool hasVisualBaseLocalPos;
        private Transform swordPivot;
        private Vector3 localBladeDir = Vector3.down;
        private Vector3 localFlatNormal = Vector3.right;
        private Vector3 localGripInPivot = Vector3.zero;
        private Vector3 localTipInPivot = Vector3.down * 1.15f;
        private Transform shieldPivot;
        private Vector3 localShieldNormal = Vector3.forward;
        private Vector3 localShieldUp = Vector3.up;

        private float slashTimer;
        private bool slashFlip;
        private float thrustTimer;
        private float currentFlightPitch = -16f;

        private void Awake()
        {
            CacheBones();
        }

        public void CacheBones()
        {
            playerRoot = transform.parent != null ? transform.parent : transform;
            if (playerController == null && playerRoot != null) playerController = playerRoot.GetComponent<IsometricPlayerController>();
            if (playerRoot != transform && !hasVisualBaseLocalPos)
            {
                visualBaseLocalPos = transform.localPosition;
                hasVisualBaseLocalPos = true;
            }
            if (anim == null) anim = GetComponent<Animator>();
            if (anim != null && anim.isHuman)
            {
                spine = anim.GetBoneTransform(HumanBodyBones.Spine);
                chest = anim.GetBoneTransform(HumanBodyBones.Chest);
                rightUpperArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                rightLowerArm = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                leftUpperArm = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                leftLowerArm = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                leftFoot = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                rightFoot = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            }

            CacheSwordPivot();
            CacheShieldPivot();
        }

        private void CacheSwordPivot()
        {
            swordPivot = null;
            if (rightHand != null)
            {
                swordPivot = rightHand.Find("SwordAttachPivot");
            }
            if (swordPivot == null)
            {
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "SwordAttachPivot")
                    {
                        swordPivot = t;
                        break;
                    }
                }
            }

            if (swordPivot == null) return;

            var mf = swordPivot.GetComponentInChildren<MeshFilter>(true);
            if (mf == null || mf.sharedMesh == null) return;

            Vector3[] verts = mf.sharedMesh.vertices;
            if (verts == null || verts.Length == 0) return;

            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < verts.Length; i++)
            {
                if (verts[i].y < minY) minY = verts[i].y;
                if (verts[i].y > maxY) maxY = verts[i].y;
            }

            float height = Mathf.Max(0.01f, maxY - minY);
            float gripLow = maxY - height * 0.22f;
            float gripHigh = maxY - height * 0.06f;
            float tipCut = minY + height * 0.12f;

            Vector3 gripSum = Vector3.zero; int gripCount = 0;
            Vector3 tipSum = Vector3.zero; int tipCount = 0;
            for (int i = 0; i < verts.Length; i++)
            {
                if (verts[i].y >= gripLow && verts[i].y <= gripHigh) { gripSum += verts[i]; gripCount++; }
                else if (verts[i].y <= tipCut) { tipSum += verts[i]; tipCount++; }
            }

            Vector3 gripMesh = gripCount > 0 ? gripSum / gripCount : new Vector3(0f, maxY - height * 0.14f, 0f);
            Vector3 tipMesh = tipCount > 0 ? tipSum / tipCount : new Vector3(0f, minY, 0f);

            // Convert from mesh local space into swordPivot local space
            Matrix4x4 meshToPivot = swordPivot.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            Vector3 gripPivot = meshToPivot.MultiplyPoint3x4(gripMesh);
            Vector3 tipPivot = meshToPivot.MultiplyPoint3x4(tipMesh);
            Vector3 bladeVec = tipPivot - gripPivot;

            localGripInPivot = gripPivot;
            localTipInPivot = tipPivot;
            if (bladeVec.sqrMagnitude > 0.0001f)
            {
                localBladeDir = bladeVec.normalized;
            }
            localFlatNormal = ComputeFlatNormalFromMesh(swordPivot, mf, localBladeDir);
        }

        private static Vector3 ComputeFlatNormalFromMesh(Transform pivot, MeshFilter mf, Vector3 bladeDirLocal)
        {
            Vector3 orthoA = Vector3.Cross(bladeDirLocal, Mathf.Abs(Vector3.Dot(bladeDirLocal, Vector3.forward)) > 0.9f ? Vector3.right : Vector3.forward).normalized;
            Vector3 orthoB = Vector3.Cross(bladeDirLocal, orthoA).normalized;

            if (pivot == null || mf == null || mf.sharedMesh == null) return orthoA;
            Vector3[] verts = mf.sharedMesh.vertices;
            if (verts == null || verts.Length == 0) return orthoA;

            Matrix4x4 meshToPivot = pivot.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            float minA = float.MaxValue, maxA = float.MinValue;
            float minB = float.MaxValue, maxB = float.MinValue;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 p = meshToPivot.MultiplyPoint3x4(verts[i]);
                float a = Vector3.Dot(p, orthoA);
                float b = Vector3.Dot(p, orthoB);
                if (a < minA) minA = a;
                if (a > maxA) maxA = a;
                if (b < minB) minB = b;
                if (b > maxB) maxB = b;
            }

            // The flat face normal is the axis with the smallest thickness
            return (maxA - minA) <= (maxB - minB) ? orthoA : orthoB;
        }

        public void TriggerSlash(bool flip)
        {
            slashFlip = flip;
            slashTimer = slashDuration;
        }

        public void TriggerThrust()
        {
            thrustTimer = thrustDuration;
        }

        private void LateUpdate()
        {
            if (anim == null || playerRoot == null) CacheBones();
            if (playerRoot == null) return;

            KeepFeetAboveFloor();

            bool hasWings = EquipmentManager.Instance != null && EquipmentManager.Instance.HasWingsEquipped();
            bool isMoving = playerController != null && playerController.MoveInput.sqrMagnitude > 0.01f;
            HeroWingFlapAnimator.IsMovingForward = hasWings && isMoving;
            if (transform != playerRoot)
            {
                // The recline is the flight pose: shoulders back and feet forward with the pair on.
                // Inside the plaza the hero keeps exactly the pose he has without the wings.
                bool inSafe = Survival2D.Core.SafeZone.IsInsideSafePlaza(playerRoot.position, -0.15f);
                if (hasWings && !inSafe)
                {
                    // Idle: recline shoulders back (-16°), feet forward; Moving: lean upper body forward (+18°), feet back
                    float targetPitch = isMoving ? 18f : -16f;
                    currentFlightPitch = Mathf.MoveTowards(currentFlightPitch, targetPitch, Time.deltaTime * 120f);
                    transform.localRotation = Quaternion.Euler(currentFlightPitch, 0f, 0f);
                }
                else
                {
                    currentFlightPitch = 0f;
                    transform.localRotation = Quaternion.identity;
                }
            }

            Vector3 pRight = playerRoot.right;
            Vector3 pUp = playerRoot.up;
            Vector3 pFwd = playerRoot.forward;

            if (Survival2D.Core.SafeZone.IsInsideSafePlaza(playerRoot.position, -0.15f))
            {
                slashTimer = 0f;
                thrustTimer = 0f;
                if (Survival2D.UI.ArkonInventoryWindow.IsSwordEquipped) SheatheSwordOnBack(pRight, pUp, pFwd);
                SheatheShieldOnBack(pRight, pUp, pFwd);
                return;
            }

            bool inSlashState = anim != null &&
                (anim.GetCurrentAnimatorStateInfo(0).IsName("SlashAttack") ||
                 anim.GetNextAnimatorStateInfo(0).IsName("SlashAttack"));

            bool hasWingsOutSafe = EquipmentManager.Instance != null && EquipmentManager.Instance.HasWingsEquipped();
            if (hasWingsOutSafe && slashTimer <= 0f && thrustTimer <= 0f && !inSlashState)
            {
                PositionFlyingCombatArms(pRight, pUp, pFwd);
            }

            PositionShieldOnLeftArm(pRight, pUp, pFwd);

            if (!Survival2D.UI.ArkonInventoryWindow.IsSwordEquipped) return;

            if (slashTimer > 0f || inSlashState)
            {
                if (slashTimer > 0f)
                {
                    slashTimer = Mathf.Max(0f, slashTimer - Time.deltaTime);
                }

                // Let Sword And Shield Slash drive the body, shield arm, and sword arm naturally,
                // while keeping the blade aligned along the forward horizontal/diagonal cutting plane.
                if (swordPivot != null && rightHand != null)
                {
                    Transform pivotOrigin = chest != null ? chest : playerRoot;
                    Vector3 radial = rightHand.position - (pivotOrigin.position + pUp * 0.12f);
                    radial.y = Mathf.Clamp(radial.y, -0.06f, 0.32f);

                    Vector3 handOut = rightHand.TransformDirection(-localBladeDir).normalized;
                    handOut.y = Mathf.Clamp(handOut.y, -0.06f, 0.32f);

                    Vector3 desiredSlashDir = radial.sqrMagnitude > 0.001f
                        ? (radial.normalized * 0.65f + handOut.normalized * 0.35f).normalized
                        : pFwd;

                    if (Vector3.Dot(desiredSlashDir, pFwd) < 0.15f)
                    {
                        Vector3 lateral = Vector3.ProjectOnPlane(desiredSlashDir, pFwd);
                        lateral.y = Mathf.Clamp(lateral.y, -0.05f, 0.25f);
                        desiredSlashDir = (pFwd * 0.72f + (lateral.sqrMagnitude > 0.001f ? lateral.normalized : pRight) * 0.68f).normalized;
                    }

                    Vector3 slashFlatRef = (pUp * 0.88f + pRight * 0.24f).normalized;
                    AimSwordBlade(desiredSlashDir, slashFlatRef);
                }
            }
            else if (thrustTimer > 0f)
            {
                thrustTimer -= Time.deltaTime;
                float p = Mathf.Clamp01(1f - (thrustTimer / thrustDuration));
                float env = Mathf.Sin(p * Mathf.PI);

                if (spine != null) spine.Rotate(pRight, -24f * env, Space.World);

                Vector3 desiredThrustDir = (pFwd + pUp * 0.12f).normalized;
                if (rightUpperArm != null && rightLowerArm != null)
                {
                    Vector3 curUpperDir = (rightLowerArm.position - rightUpperArm.position).normalized;
                    if (curUpperDir.sqrMagnitude > 0.001f)
                    {
                        Quaternion targetRot = Quaternion.FromToRotation(curUpperDir, desiredThrustDir) * rightUpperArm.rotation;
                        rightUpperArm.rotation = Quaternion.Slerp(rightUpperArm.rotation, targetRot, Mathf.Clamp01(env * 1.4f));
                    }
                }
                if (rightHand != null)
                {
                    rightHand.Rotate(pRight, -45f * env, Space.World);
                }

                AimSwordBlade((pFwd * 0.96f + pUp * 0.16f).normalized, pRight);
            }
            else
            {
                bool isIdleState = anim != null && !anim.IsInTransition(0) &&
                    (anim.GetCurrentAnimatorStateInfo(0).IsName("Idle") ||
                     anim.GetCurrentAnimatorStateInfo(0).IsName("CombatIdle") ||
                     anim.GetCurrentAnimatorStateInfo(0).IsName("ArmedCombatIdle"));
                if (isIdleState)
                {
                    // Let Parado_com_arma / IdleLooking drive the arm pose, drop the whole arm a touch
                    // and keep the hilt inside the hand while the steel hangs slightly down.
                    PoseRightArmAndBlade(pRight, pUp, pFwd);
                }
                else
                {
                    // Upright guard while moving: hold the arm forward, still with the wrist and hilt
                    // moving together so the sword never reads as detached from the hand.
                    if (spine != null) spine.Rotate(pRight, -idleSpineLiftDegrees, Space.World);
                    if (rightHand != null)
                    {
                        rightHand.Rotate(pRight, -idleHandLiftDegrees, Space.World);
                        rightHand.Rotate(pFwd, -16f, Space.World);
                    }

                    PoseRightArmAndBlade(pRight, pUp, pFwd);
                }
            }
        }

        /// <summary>
        /// Lowers the right upper arm a little and lets the blade follow the wrist direction, so the
        /// hilt stays seated in the hand instead of aiming at a separate angle.
        /// </summary>
        private void PoseRightArmAndBlade(Vector3 pRight, Vector3 pUp, Vector3 pFwd)
        {
            if (rightUpperArm == null || rightLowerArm == null || rightHand == null) return;

            Vector3 upper = rightLowerArm.position - rightUpperArm.position;
            if (upper.sqrMagnitude > 0.0001f)
            {
                Vector3 axis = Vector3.Cross(upper.normalized, Vector3.up);
                if (axis.sqrMagnitude > 0.0001f)
                {
                    rightUpperArm.Rotate(axis.normalized, -armDropDegrees, Space.World);
                }
            }

            Vector3 wrist = rightHand.position - rightLowerArm.position;
            if (wrist.sqrMagnitude > 0.0001f)
            {
                Vector3 bladeDir = (wrist.normalized * 0.72f + pFwd * 0.30f - pUp * bladeDropBias).normalized;
                AimSwordBlade(bladeDir, pRight);
            }
        }

        private void KeepFeetAboveFloor()
        {
            if (transform == playerRoot || (leftFoot == null && rightFoot == null)) return;

            // Na água o visual afunda de propósito (cintura na linha da água):
            // mantém o afundamento em vez de voltar à posição base e levantar os pés,
            // senão o afundamento seria desfeito todo frame no LateUpdate.
            if (playerController == null && playerRoot != null) playerController = playerRoot.GetComponent<IsometricPlayerController>();
            float waterOffset = playerController != null ? playerController.CurrentWaterOffsetY : 0f;
            if (waterOffset < -0.01f)
            {
                if (hasVisualBaseLocalPos)
                {
                    Vector3 lp = visualBaseLocalPos;
                    lp.y += waterOffset;
                    transform.localPosition = lp;
                }
                return;
            }

            if (hasVisualBaseLocalPos) transform.localPosition = visualBaseLocalPos;

            float minFootY = float.MaxValue;
            if (leftFoot != null) minFootY = Mathf.Min(minFootY, leftFoot.position.y);
            if (rightFoot != null) minFootY = Mathf.Min(minFootY, rightFoot.position.y);

            float targetMinY = playerRoot.position.y + 0.08f;
            if (minFootY < targetMinY)
            {
                transform.position += Vector3.up * (targetMinY - minFootY);
            }
        }

        private void PositionFlyingCombatArms(Vector3 pRight, Vector3 pUp, Vector3 pFwd)
        {
            // Natural human-like sword & shield arm posture when flying outside Safe
            if (rightUpperArm != null && rightLowerArm != null)
            {
                Vector3 targetUpper = (pFwd * 0.22f + pRight * 0.24f - pUp * 0.92f).normalized;
                Vector3 curUpper = (rightLowerArm.position - rightUpperArm.position).normalized;
                if (curUpper.sqrMagnitude > 0.001f)
                {
                    Quaternion goal = Quaternion.FromToRotation(curUpper, targetUpper) * rightUpperArm.rotation;
                    rightUpperArm.rotation = Quaternion.Slerp(rightUpperArm.rotation, goal, 0.58f);
                }
            }
            if (rightLowerArm != null && rightHand != null)
            {
                Vector3 targetFore = (pFwd * 0.88f + pUp * 0.16f).normalized;
                Vector3 curFore = (rightHand.position - rightLowerArm.position).normalized;
                if (curFore.sqrMagnitude > 0.001f)
                {
                    Quaternion goal = Quaternion.FromToRotation(curFore, targetFore) * rightLowerArm.rotation;
                    rightLowerArm.rotation = Quaternion.Slerp(rightLowerArm.rotation, goal, 0.65f);
                }
            }

            if (leftUpperArm != null && leftLowerArm != null)
            {
                Vector3 targetUpperL = (pFwd * 0.20f - pRight * 0.26f - pUp * 0.92f).normalized;
                Vector3 curUpperL = (leftLowerArm.position - leftUpperArm.position).normalized;
                if (curUpperL.sqrMagnitude > 0.001f)
                {
                    Quaternion goal = Quaternion.FromToRotation(curUpperL, targetUpperL) * leftUpperArm.rotation;
                    leftUpperArm.rotation = Quaternion.Slerp(leftUpperArm.rotation, goal, 0.58f);
                }
            }
            if (leftLowerArm != null && leftHand != null)
            {
                Vector3 targetForeL = (pFwd * 0.80f - pRight * 0.18f + pUp * 0.16f).normalized;
                Vector3 curForeL = (leftHand.position - leftLowerArm.position).normalized;
                if (curForeL.sqrMagnitude > 0.001f)
                {
                    Quaternion goal = Quaternion.FromToRotation(curForeL, targetForeL) * leftLowerArm.rotation;
                    leftLowerArm.rotation = Quaternion.Slerp(leftLowerArm.rotation, goal, 0.65f);
                }
            }
        }

        private void SheatheSwordOnBack(Vector3 pRight, Vector3 pUp, Vector3 pFwd)
        {
            if (swordPivot == null) return;
            Transform backAnchor = chest != null ? chest : spine;
            if (backAnchor == null) return;

            Vector3 backBladeDir = (pUp * 0.82f + pRight * 0.52f - pFwd * 0.10f).normalized;
            Vector3 backNormal = Vector3.ProjectOnPlane(-pFwd, backBladeDir);
            if (backNormal.sqrMagnitude > 0.001f)
            {
                Quaternion localFrame = Quaternion.LookRotation(localBladeDir, localFlatNormal);
                Quaternion worldFrame = Quaternion.LookRotation(backBladeDir, backNormal.normalized);
                swordPivot.rotation = worldFrame * Quaternion.Inverse(localFrame);
            }

            Vector3 hiltBackPos = backAnchor.position - pFwd * 0.22f - pUp * 0.20f - pRight * 0.16f;
            swordPivot.position = hiltBackPos - swordPivot.TransformVector(localGripInPivot);
        }

        private void AimSwordBlade(Vector3 desiredWorldDir, Vector3 worldFlatRef)
        {
            if (swordPivot == null || rightHand == null || desiredWorldDir.sqrMagnitude < 0.001f) return;

            Vector3 desired = desiredWorldDir.normalized;
            Vector3 flatRef = Vector3.ProjectOnPlane(worldFlatRef, desired);
            if (flatRef.sqrMagnitude > 0.001f)
            {
                Quaternion localFrame = Quaternion.LookRotation(localBladeDir, localFlatNormal);
                Quaternion worldFrame = Quaternion.LookRotation(desired, flatRef.normalized);
                swordPivot.rotation = worldFrame * Quaternion.Inverse(localFrame);
                swordPivot.position = rightHand.position - swordPivot.TransformVector(localGripInPivot);
            }
        }

        public void CancelAttack()
        {
            slashTimer = 0f;
            thrustTimer = 0f;
        }

        public Vector3 GetSwordTipWorldPosition(Vector3 fallbackPos)
        {
            if (swordPivot != null)
            {
                return swordPivot.TransformPoint(localTipInPivot);
            }
            return fallbackPos;
        }

        public void SetCustomShieldAxis(Transform customPivot, Vector3 shieldNormalLocal, Vector3 shieldUpLocal)
        {
            shieldPivot = customPivot;
            localShieldNormal = shieldNormalLocal.sqrMagnitude > 0.001f ? shieldNormalLocal.normalized : Vector3.forward;
            localShieldUp = shieldUpLocal.sqrMagnitude > 0.001f ? shieldUpLocal.normalized : Vector3.up;
        }

        private void CacheShieldPivot()
        {
            shieldPivot = null;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "ShieldAttachPivot")
                {
                    shieldPivot = t;
                    break;
                }
            }
        }

        private void SheatheShieldOnBack(Vector3 pRight, Vector3 pUp, Vector3 pFwd)
        {
            if (shieldPivot == null) return;
            bool shieldOn = Survival2D.UI.ArkonInventoryWindow.IsShieldEquipped;
            if (shieldPivot.gameObject.activeSelf != shieldOn)
            {
                shieldPivot.gameObject.SetActive(shieldOn);
            }
            if (!shieldOn) return;

            Transform backAnchor = chest != null ? chest : spine;
            if (backAnchor == null) return;

            Vector3 backNormal = (-pFwd * 0.92f + pUp * 0.24f).normalized;
            Quaternion localFrame = Quaternion.LookRotation(localShieldNormal, localShieldUp);
            Quaternion worldFrame = Quaternion.LookRotation(backNormal, pUp);
            shieldPivot.rotation = worldFrame * Quaternion.Inverse(localFrame);
            shieldPivot.position = backAnchor.position - pFwd * 0.44f + pUp * 0.14f + pRight * 0.04f;
        }

        private void PositionShieldOnLeftArm(Vector3 pRight, Vector3 pUp, Vector3 pFwd)
        {
            if (shieldPivot == null) return;
            bool shieldOn = Survival2D.UI.ArkonInventoryWindow.IsShieldEquipped;
            if (shieldPivot.gameObject.activeSelf != shieldOn)
            {
                shieldPivot.gameObject.SetActive(shieldOn);
            }
            if (!shieldOn) return;

            Transform anchor = leftLowerArm != null ? leftLowerArm : leftHand;
            if (anchor == null) return;

            Vector3 armMid = (leftLowerArm != null && leftHand != null)
                ? Vector3.Lerp(leftLowerArm.position, leftHand.position, 0.58f)
                : anchor.position;

            Transform bodyOrigin = chest != null ? chest : playerRoot;
            Vector3 radialOut = armMid - bodyOrigin.position;
            radialOut.y = 0f;
            Vector3 outDir = radialOut.sqrMagnitude > 0.001f ? radialOut.normalized : -pRight;
            bool isBlocking = anim != null && (anim.GetBool("IsBlocking") ||
                anim.GetCurrentAnimatorStateInfo(0).IsName("ShieldImpact") ||
                anim.GetCurrentAnimatorStateInfo(0).IsName("ShieldBlockIdle"));
            Vector3 shieldOutNormal = isBlocking
                ? (pFwd * 0.85f - pRight * 0.25f).normalized
                : (outDir * 0.78f + pFwd * 0.22f).normalized;

            Quaternion localFrame = Quaternion.LookRotation(localShieldNormal, localShieldUp);
            Quaternion worldFrame = Quaternion.LookRotation(shieldOutNormal, pUp);
            shieldPivot.rotation = worldFrame * Quaternion.Inverse(localFrame);
            shieldPivot.position = armMid + shieldOutNormal * 0.08f;
        }

        public void SetCustomSwordAxis(Transform customPivot, Vector3 gripLocalInPivot, Vector3 bladeDirLocalInPivot)
        {
            swordPivot = customPivot;
            localGripInPivot = gripLocalInPivot;
            localBladeDir = bladeDirLocalInPivot.sqrMagnitude > 0.001f ? bladeDirLocalInPivot.normalized : Vector3.down;

            float maxProj = 1.15f;
            if (swordPivot != null)
            {
                var mf = swordPivot.GetComponentInChildren<MeshFilter>(true);
                if (mf != null && mf.sharedMesh != null)
                {
                    Vector3[] verts = mf.sharedMesh.vertices;
                    if (verts != null && verts.Length > 0)
                    {
                        Matrix4x4 meshToPivot = swordPivot.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                        float best = 0f;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            float proj = Vector3.Dot(meshToPivot.MultiplyPoint3x4(verts[i]) - localGripInPivot, localBladeDir);
                            if (proj > best) best = proj;
                        }
                        if (best > 0.1f) maxProj = best;
                    }
                }
                localFlatNormal = ComputeFlatNormalFromMesh(swordPivot, mf, localBladeDir);
            }
            else
            {
                localFlatNormal = ComputeFlatNormalFromMesh(null, null, localBladeDir);
            }
            localTipInPivot = localGripInPivot + localBladeDir * maxProj;
        }
    }
}
