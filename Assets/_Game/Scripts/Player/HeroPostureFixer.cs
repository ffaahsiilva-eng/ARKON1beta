using UnityEngine;
using Survival2D.Core;

namespace Survival2D.Player
{
    /// <summary>
    /// Keeps the hero perfectly upright inside the safe plaza.
    ///
    /// The locomotion clips lean the rig by themselves: the walk pushes the torso forward and the
    /// idle drops it back, so next to the straight NPCs the hero looks bent over. This measures the
    /// torso axis (hips to chest) and turns the body until that axis is vertical.
    ///
    /// The rotation happens at the pelvis, so the whole torso comes up straight, and both upper legs
    /// are counter-rotated by the same amount: the legs keep their world orientation and the feet stay
    /// planted instead of swinging with the hip. Nothing is applied outside the plaza, so flight and
    /// combat keep their own poses.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class HeroPostureFixer : MonoBehaviour
    {
        /// <summary>Hard cap so a broken bone transform can never flip the model over.</summary>
        private const float MaxCorrection = 45f;
        /// <summary>Corrections below this are noise from the clip and are not worth applying.</summary>
        private const float DeadZone = 0.3f;
        /// <summary>How fast the correction fades in and out, in units of scale per second.</summary>
        private const float FadeSpeed = 8f;
        private const float SafeCheckInterval = 0.2f;

        private Transform hips;
        private Transform chest;
        private Transform leftLeg;
        private Transform rightLeg;

        private readonly Transform[] tracked = new Transform[3];
        private readonly Quaternion[] before = new Quaternion[3];
        private readonly Quaternion[] after = new Quaternion[3];
        private bool written;

        private bool ready;
        private bool inSafe;
        private float safeCheckTimer;
        private float fade;

        /// <summary>Angle between the torso axis and the vertical before the correction, in degrees.</summary>
        public float MeasuredTilt { get; private set; }
        /// <summary>Angle after the correction, in degrees.</summary>
        public float PostTilt { get; private set; }
        /// <summary>Correction actually applied this frame, in degrees.</summary>
        public float AppliedTilt { get; private set; }

        /// <summary>World-space rotation applied to the body this frame.</summary>
        public Quaternion LastCorrection { get; private set; } = Quaternion.identity;
        /// <summary>World-space point the body turns around (the pelvis).</summary>
        public Vector3 LastPivot { get; private set; }
        /// <summary>True while a correction is being applied.</summary>
        public bool HasCorrection { get; private set; }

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
            leftLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rightLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);

            tracked[0] = hips;
            tracked[1] = leftLeg;
            tracked[2] = rightLeg;

            ready = hips != null && chest != null;
        }

        private void LateUpdate()
        {
            if (!ready)
            {
                Refresh();
                if (!ready) return;
            }

            // The animator rewrites the skeleton every frame, so a correction never accumulates. If it
            // did not run this frame (paused game, timeScale 0), put the bones back before measuring.
            Undo();
            HasCorrection = false;

            safeCheckTimer -= Time.deltaTime;
            if (safeCheckTimer <= 0f)
            {
                safeCheckTimer = SafeCheckInterval;
                inSafe = SafeZone.IsInsideSafePlaza(transform.position, -0.15f);
            }

            fade = Mathf.MoveTowards(fade, inSafe ? 1f : 0f, FadeSpeed * Time.deltaTime);

            Vector3 axis = chest.position - hips.position;
            if (axis.sqrMagnitude < 0.0001f) return;
            MeasuredTilt = Vector3.Angle(axis, Vector3.up);

            if (fade <= 0.001f)
            {
                AppliedTilt = 0f;
                PostTilt = MeasuredTilt;
                LastCorrection = Quaternion.identity;
                return;
            }

            if (MeasuredTilt <= DeadZone)
            {
                AppliedTilt = 0f;
                PostTilt = MeasuredTilt;
                LastCorrection = Quaternion.identity;
                return;
            }

            // FromToRotation maps the measured axis exactly onto the vertical, so a forward lean and a
            // side lean are both straightened, whatever way the hero is facing.
            Quaternion correction = Quaternion.FromToRotation(axis, Vector3.up);
            correction = Quaternion.RotateTowards(Quaternion.identity, correction, MaxCorrection);
            correction = Quaternion.Slerp(Quaternion.identity, correction, fade);

            LastPivot = hips.position;
            CaptureBefore();

            hips.rotation = correction * hips.rotation;

            // The legs are children of the pelvis: take the rotation back out of them so the stance
            // keeps its world orientation and the feet stay on the floor.
            Quaternion undo = Quaternion.Inverse(correction);
            if (leftLeg != null) leftLeg.rotation = undo * leftLeg.rotation;
            if (rightLeg != null) rightLeg.rotation = undo * rightLeg.rotation;

            CaptureAfter();
            written = true;

            LastCorrection = correction;
            AppliedTilt = Quaternion.Angle(Quaternion.identity, correction);
            HasCorrection = AppliedTilt > 0.05f;

            axis = chest.position - hips.position;
            PostTilt = axis.sqrMagnitude < 0.0001f ? 0f : Vector3.Angle(axis, Vector3.up);
        }

        private void CaptureBefore()
        {
            for (int i = 0; i < tracked.Length; i++)
            {
                before[i] = tracked[i] != null ? tracked[i].rotation : Quaternion.identity;
            }
        }

        private void CaptureAfter()
        {
            for (int i = 0; i < tracked.Length; i++)
            {
                after[i] = tracked[i] != null ? tracked[i].rotation : Quaternion.identity;
            }
        }

        private void Undo()
        {
            if (!written) return;
            written = false;

            for (int i = 0; i < tracked.Length; i++)
            {
                var bone = tracked[i];
                if (bone == null) continue;
                // Only undo a bone that still holds exactly what was written; the animator may have
                // replaced the pose in the meantime.
                if (Quaternion.Angle(bone.rotation, after[i]) < 0.5f) bone.rotation = before[i];
            }
        }

        private void OnDisable()
        {
            Undo();
            HasCorrection = false;
            LastCorrection = Quaternion.identity;
        }
    }
}
