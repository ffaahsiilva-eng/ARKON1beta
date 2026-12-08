using UnityEngine;
using Survival2D.Core;

namespace Survival2D.Player
{
    /// <summary>
    /// Keeps the hero's body upright inside the safe plaza.
    ///
    /// The locomotion clips lean the rig on their own: the walk pushes the torso forward and the idle
    /// drops it back, so the hero looks bent over next to the straight-standing NPCs. This reads the
    /// torso axis (hips to chest, so a head turn in the idle does not move it) and rotates the visual
    /// rig until that axis is vertical again. Nothing is applied outside the plaza, so the flight and
    /// combat poses keep their own lean.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class HeroPostureFixer : MonoBehaviour
    {
        /// <summary>Hard cap so a broken bone transform can never flip the model over.</summary>
        private const float MaxCorrection = 45f;
        /// <summary>Corrections below this are noise from the clip and are not worth applying.</summary>
        private const float DeadZone = 0.5f;
        private const float SmoothSpeed = 10f;
        private const float SafeCheckInterval = 0.2f;

        private Transform visualRoot;
        private Transform hips;
        private Transform chest;
        private Transform head;

        private Quaternion lastCorrection = Quaternion.identity;
        private Quaternion appliedCorrection = Quaternion.identity;
        private Quaternion lastAppliedRotation;
        private bool hasCorrection;

        private float safeCheckTimer;
        private bool inSafe;
        private bool ready;

        /// <summary>Angle between the measured torso axis and the vertical, in degrees.</summary>
        public float MeasuredTilt { get; private set; }
        /// <summary>Correction currently applied to the rig, in degrees.</summary>
        public float AppliedTilt { get; private set; }

        /// <summary>Finds the rig of this hero and starts levelling it while it stands in the plaza.</summary>
        public static HeroPostureFixer Attach(GameObject player)
        {
            if (player == null) return null;
            var fixer = player.GetComponent<HeroPostureFixer>();
            if (fixer == null) fixer = player.AddComponent<HeroPostureFixer>();
            fixer.Refresh();
            return fixer;
        }

        /// <summary>Re-binds the bones after the hero model is (re)built at runtime.</summary>
        public void Refresh()
        {
            var animator = GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.isHuman)
            {
                ready = false;
                return;
            }

            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest == null) chest = animator.GetBoneTransform(HumanBodyBones.Spine);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            // The armature root sits at the feet, so rotating it tips the whole pose without lifting
            // the contact points. Rotating the player itself would fight the controller.
            visualRoot = animator.transform != transform ? animator.transform : null;

            ready = hips != null && (chest != null || head != null);
        }

        private void LateUpdate()
        {
            if (!ready)
            {
                Refresh();
                if (!ready) return;
            }

            // Remove last frame's correction before measuring. If the animator rewrote the visual root
            // in the meantime the stored rotation no longer matches, and undoing would corrupt the pose.
            UndoCorrection();

            safeCheckTimer -= Time.deltaTime;
            if (safeCheckTimer <= 0f)
            {
                safeCheckTimer = SafeCheckInterval;
                inSafe = SafeZone.IsInsideSafePlaza(transform.position, -0.15f);
            }

            Transform upper = chest != null ? chest : head;
            Vector3 axis = upper.position - hips.position;
            if (axis.sqrMagnitude < 0.0001f) return;
            axis.Normalize();

            MeasuredTilt = Vector3.Angle(axis, Vector3.up);

            // FromToRotation maps the current torso axis exactly onto the vertical, so the correction
            // never depends on guessing which way the model faces: a forward lean and a backward lean
            // are both straightened, unlike a pitch decomposition that flips with the facing.
            Quaternion wanted = Quaternion.identity;
            if (inSafe && MeasuredTilt > DeadZone)
            {
                wanted = Quaternion.FromToRotation(axis, Vector3.up);
                wanted = Quaternion.RotateTowards(Quaternion.identity, wanted, MaxCorrection);
            }

            float blend = 1f - Mathf.Exp(-SmoothSpeed * Time.deltaTime);
            appliedCorrection = Quaternion.Slerp(appliedCorrection, wanted, blend);
            Quaternion correction = appliedCorrection;
            AppliedTilt = Quaternion.Angle(Quaternion.identity, correction);

            if (AppliedTilt < 0.05f)
            {
                lastCorrection = Quaternion.identity;
                hasCorrection = false;
                return;
            }

            var target = visualRoot != null ? visualRoot : hips;
            target.rotation = correction * target.rotation;

            lastCorrection = correction;
            lastAppliedRotation = target.rotation;
            hasCorrection = true;
        }

        private void UndoCorrection()
        {
            if (!hasCorrection) return;
            var target = visualRoot != null ? visualRoot : hips;
            hasCorrection = false;
            if (target == null) return;

            // The animator may have overwritten the root since the correction was applied; in that case
            // the inverse would tilt a pose that never had the correction, so only undo a live one.
            if (Quaternion.Angle(target.rotation, lastAppliedRotation) > 0.5f) return;
            target.rotation = Quaternion.Inverse(lastCorrection) * target.rotation;
        }

        private void OnDisable()
        {
            UndoCorrection();
        }
    }
}
