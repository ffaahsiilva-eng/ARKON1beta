using UnityEngine;

namespace Survival2D.Player
{
    /// <summary>
    /// Opens and closes the wing pair around the spine, the way a bird beats its wings.
    ///
    /// The wings are two halves that share the hinge line at the back: each half rotates around the
    /// character's forward axis, one clockwise and the other counter-clockwise, so both tips rise and
    /// fall together. The pivot sits exactly on the seam, which is what keeps the pair from tearing
    /// apart at the spine (rotating the whole pair around that line, or pitching it forward, only made
    /// the wings swing back and forth over the shoulders).
    /// </summary>
    public class HeroWingFlapAnimator : MonoBehaviour
    {
        public static float CurrentFlapEased { get; private set; }
        public static bool IsBlockingPose { get; set; }
        public static bool IsMovingForward { get; set; }

        private const float FlapSpeed = 2.4f;
        /// <summary>Wings swept back against the body: closed.</summary>
        private const float ClosedYaw = 60f;
        /// <summary>Wings fanned out to the sides: open. Kept horizontal, no lifting.</summary>
        private const float OpenYaw = 0f;
        /// <summary>Tiny vertical life on the beat, so the pair does not look like a rigid gate.</summary>
        private const float TiltAngle = 3f;

        private Transform leftWing;
        private Transform rightWing;
        private Quaternion leftBaseRotation = Quaternion.identity;
        private Quaternion rightBaseRotation = Quaternion.identity;

        private float flapPhase = Mathf.PI * 0.5f;
        private float currentEased = 1f;
        private bool initialized;

        /// <summary>
        /// <paramref name="leftWing"/> and <paramref name="rightWing"/> are the two halves, both
        /// parented to the pivot that sits on the spine, with the span along local X.
        /// </summary>
        public void Initialize(Transform leftWing, Transform rightWing)
        {
            if (initialized) return;
            initialized = true;

            this.leftWing = leftWing;
            this.rightWing = rightWing;
            if (leftWing != null) leftBaseRotation = leftWing.localRotation;
            if (rightWing != null) rightBaseRotation = rightWing.localRotation;
        }

        private void Update()
        {
            if (!initialized || (leftWing == null && rightWing == null)) return;

            if (IsBlockingPose)
            {
                currentEased = Mathf.MoveTowards(currentEased, 1f, Time.deltaTime * 5f);
            }
            else
            {
                float speed = IsMovingForward ? FlapSpeed * 1.45f : FlapSpeed;
                flapPhase += Time.deltaTime * speed;
                float cycle = 0.5f + 0.5f * Mathf.Sin(flapPhase);
                currentEased = Mathf.SmoothStep(0f, 1f, cycle);
            }

            CurrentFlapEased = currentEased;

            // The pair opens and closes in the horizontal plane: yaw around the spine sweeps the wings
            // back against the body and fans them out to the sides again, staying level with the
            // shoulders. Vertical rotation (lift) is what made them swing up like a pair of arms.
            float yaw = Mathf.Lerp(ClosedYaw, OpenYaw, currentEased);
            float tilt = (currentEased - 0.5f) * 2f * TiltAngle;

            if (rightWing != null)
            {
                rightWing.localRotation = rightBaseRotation * Quaternion.Euler(0f, yaw, tilt);
            }
            if (leftWing != null)
            {
                leftWing.localRotation = leftBaseRotation * Quaternion.Euler(0f, -yaw, -tilt);
            }
        }
    }
}
