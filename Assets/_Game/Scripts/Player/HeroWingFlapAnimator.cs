using UnityEngine;

namespace Survival2D.Player
{
    /// <summary>
    /// Flaps the wing pair as one piece around the point where it meets the back.
    ///
    /// The old version cut the mesh into left/right halves and rotated each one around a different
    /// hinge, which tore the wings apart at the spine (the "opening in the middle" look). A real wing
    /// pair bends continuously at the back, so the whole assembly now hinges at the attach point and
    /// only the pitch/roll changes: the seam never separates.
    /// </summary>
    public class HeroWingFlapAnimator : MonoBehaviour
    {
        public static float CurrentFlapEased { get; private set; }
        public static bool IsBlockingPose { get; set; }
        public static bool IsMovingForward { get; set; }

        private const float FlapSpeed = 2.4f;
        private const float OpenLift = 18f;
        private const float ClosedLift = -5f;
        private const float IdleRoll = 2.5f;

        private float flapPhase = Mathf.PI * 0.5f;
        private float currentEased = 1f;
        private Quaternion baseLocalRotation;
        private Vector3 baseLocalPosition;
        private Vector3 baseLocalScale;
        private bool initialized;

        public void Initialize(bool wingspanAlongZ, Transform playerRoot = null, Transform leftShoulder = null, Transform rightShoulder = null)
        {
            if (initialized) return;
            initialized = true;
            baseLocalRotation = transform.localRotation;
            baseLocalPosition = transform.localPosition;
            baseLocalScale = transform.localScale;
        }

        private void Update()
        {
            if (!initialized) return;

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

            // MuOnline-style wing beat: the pair rises and falls smoothly around the back pivot, like a
            // single pair of feathered wings. No yaw, so the two wings never separate at the spine.
            float lift = Mathf.Lerp(ClosedLift, OpenLift, currentEased);
            float roll = Mathf.Sin(flapPhase * 0.5f) * IdleRoll;

            Quaternion flap = Quaternion.Euler(-lift, 0f, roll);
            transform.localRotation = baseLocalRotation * flap;

            // Slight breathing on the vertical scale sells the membrane stretch on the downstroke.
            float breathe = 1f + (currentEased - 0.5f) * 0.04f;
            transform.localScale = new Vector3(baseLocalScale.x, baseLocalScale.y * breathe, baseLocalScale.z);

            Vector3 position = baseLocalPosition;
            position.z += (IsMovingForward ? 0.03f : -0.02f) * currentEased;
            transform.localPosition = position;
        }
    }
}
