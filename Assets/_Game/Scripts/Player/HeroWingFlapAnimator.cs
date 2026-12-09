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
    [DefaultExecutionOrder(150)]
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

        private static readonly int WingFlutterPhaseId = Shader.PropertyToID("_WingFlutterPhase");
        private static readonly int WingFlutterSpeedId = Shader.PropertyToID("_WingFlutterSpeed");

        private Transform leftWing;
        private Transform rightWing;
        private Transform torso;
        private Transform root;
        private HeroPostureFixer postureFixer;
        private Quaternion torsoBindRotation = Quaternion.identity;
        private Quaternion basePivotRotation = Quaternion.identity;
        private Vector3 basePivotPosition;
        private Quaternion bodyLean = Quaternion.identity;
        private Quaternion leftBaseRotation = Quaternion.identity;
        private Quaternion rightBaseRotation = Quaternion.identity;

        private Material[] flutterMaterials = System.Array.Empty<Material>();
        private float flutterSpeed = 5.2f;
        private float flutterPhase;

        private float flapPhase = Mathf.PI * 0.5f;
        private float currentEased = 1f;
        private bool initialized;

        /// <summary>
        /// <paramref name="leftWing"/> and <paramref name="rightWing"/> are the two halves, both
        /// parented to the pivot that sits on the spine, with the span along local X.
        /// <paramref name="torso"/> is the upper spine bone: the pair leans with the body instead of
        /// standing bolt upright behind a running character.
        /// </summary>
        public void Initialize(Transform leftWing, Transform rightWing, Transform torso = null, Transform root = null)
        {
            if (initialized) return;
            initialized = true;

            this.leftWing = leftWing;
            this.rightWing = rightWing;
            this.torso = torso;
            this.root = root;
            postureFixer = root != null ? root.GetComponent<HeroPostureFixer>() : GetComponentInParent<HeroPostureFixer>();
            if (leftWing != null) leftBaseRotation = leftWing.localRotation;
            if (rightWing != null) rightBaseRotation = rightWing.localRotation;

            if (this.torso != null && this.root != null)
            {
                torsoBindRotation = Quaternion.Inverse(this.root.rotation) * this.torso.rotation;
            }

            basePivotRotation = transform.localRotation;
            basePivotPosition = transform.localPosition;

            // The cloth flutter lives in the vertex shader and is fed by this clock, so the feathers
            // trail the beat instead of running on their own timeline.
            var mats = new System.Collections.Generic.List<Material>(4);
            CollectFlutterMaterial(leftWing, mats);
            CollectFlutterMaterial(rightWing, mats);
            flutterMaterials = mats.ToArray();
            if (flutterMaterials.Length > 0)
            {
                float speed = flutterMaterials[0].GetFloat(WingFlutterSpeedId);
                if (speed > 0.01f) flutterSpeed = speed;
            }
        }

        private static void CollectFlutterMaterial(Transform wing, System.Collections.Generic.List<Material> into)
        {
            if (wing == null) return;
            foreach (var renderer in wing.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (mat != null && mat.HasProperty(WingFlutterPhaseId) && !into.Contains(mat)) into.Add(mat);
                }
            }
        }

        private void LateUpdate()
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

            UpdateBodyLean();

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

            // Feathers keep waving while the pair moves, and they lag the beat a little so the tips
            // read as loose cloth instead of painted-on geometry.
            if (flutterMaterials.Length > 0)
            {
                flutterPhase += Time.deltaTime * flutterSpeed;
                float phase = flutterPhase - currentEased * 0.9f;
                for (int i = 0; i < flutterMaterials.Length; i++)
                {
                    var mat = flutterMaterials[i];
                    if (mat != null) mat.SetFloat(WingFlutterPhaseId, phase);
                }
            }

            // The posture fixer turns the spine to stand the torso up, and the wings hang off the
            // player root instead of the rig - without this they would stay behind and sit crooked.
            // Applied last, around the exact waist point the fixer used.
            ApplyPostureCorrection();
        }

        /// <summary>
        /// Copies the posture correction onto the wing pivot so the pair travels with the levelled
        /// torso. Rebuilt from the base pose every frame, so it never accumulates.
        /// </summary>
        private void ApplyPostureCorrection()
        {
            transform.localPosition = basePivotPosition;

            if (postureFixer == null)
            {
                postureFixer = root != null ? root.GetComponent<HeroPostureFixer>() : GetComponentInParent<HeroPostureFixer>();
            }
            if (postureFixer == null || !postureFixer.HasCorrection) return;

            Quaternion correction = postureFixer.LastCorrection;
            Vector3 pivot = postureFixer.LastPivot;

            transform.rotation = correction * transform.rotation;
            transform.position = pivot + correction * (transform.position - pivot);
        }

        /// <summary>
        /// Follows the torso with a fraction of its rotation: running pitches the chest forward, so the
        /// pair has to lean too or it looks glued to thin air behind the back. Smoothed and capped so a
        /// hard bend in the animation never throws the wings over the head.
        /// </summary>
        private void UpdateBodyLean()
        {
            if (torso == null || root == null) return;

            // Measure the torso as the clip left it. The posture fixer is not animation: it levels the
            // spine, and the wings pick that same rotation up afterwards (ApplyPostureCorrection). Using
            // the corrected torso here would count it twice and tilt the pair past the back.
            Quaternion torsoWorld = torso.rotation;
            if (postureFixer != null && postureFixer.HasCorrection)
            {
                torsoWorld = Quaternion.Inverse(postureFixer.LastCorrection) * torsoWorld;
            }

            Quaternion torsoLocal = Quaternion.Inverse(root.rotation) * torsoWorld;
            Quaternion lean = torsoLocal * Quaternion.Inverse(torsoBindRotation);

            // Keep the forward/back and side tilt, drop the twist. The idle turns the chest to look
            // around, and following that yaw swings one wing forward and the other back — which reads
            // as the pair sitting crooked on the back from the isometric camera.
            Vector3 tilt = lean.eulerAngles;
            lean = Quaternion.Euler(Mathf.DeltaAngle(0f, tilt.x), 0f, Mathf.DeltaAngle(0f, tilt.z));

            lean = Quaternion.Slerp(Quaternion.identity, lean, 0.45f);
            lean = Quaternion.RotateTowards(Quaternion.identity, lean, 24f);

            bodyLean = Quaternion.Slerp(bodyLean, lean, Time.deltaTime * 8f);
            transform.localRotation = basePivotRotation * bodyLean;
        }
    }
}
