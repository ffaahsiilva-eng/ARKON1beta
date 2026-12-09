using System.Collections.Generic;
using UnityEngine;

namespace Survival2D.Player
{
    /// <summary>
    /// Drives the shader-side cloth flutter on the hanging tips of the hero's garment (the tattered
    /// skirt/tabard around the waist). The mask is measured in the mesh's bind space along the
    /// skeleton's own up axis, so it works no matter how the FBX exported its axes, and the amplitude
    /// follows the hero's real speed: it breathes while standing and trails behind every step.
    /// </summary>
    public class HeroGarmentFlutter : MonoBehaviour
    {
        private struct ClothTarget
        {
            public Material material;
        }

        [Header("Amplitude (bind-pose units)")]
        [SerializeField] private float idleStrength = 0.006f;
        [SerializeField] private float runStrength = 0.035f;
        [SerializeField] private float fullSpeed = 4.5f;

        [Header("Fold cycle")]
        [SerializeField] private float idleCycle = 1.4f;
        [SerializeField] private float runCycle = 6.5f;

        [Header("Hem band (fraction of the hips-to-feet distance)")]
        [SerializeField] private float hemTopFraction = 0.06f;
        [SerializeField] private float hemBottomFraction = 0.60f;
        [SerializeField] private float hemPercentile = 0.70f;

        private static readonly int HemFlutterId = Shader.PropertyToID("_HemFlutter");
        private static readonly int HemFlutterSpeedId = Shader.PropertyToID("_HemFlutterSpeed");
        private static readonly int HemFlutterFreqId = Shader.PropertyToID("_HemFlutterFreq");
        private static readonly int HemTrailDirId = Shader.PropertyToID("_HemTrailDir");
        private static readonly int HemCenterId = Shader.PropertyToID("_HemCenter");
        private static readonly int HemAxisId = Shader.PropertyToID("_HemAxis");
        private static readonly int HemTopYId = Shader.PropertyToID("_HemTopY");
        private static readonly int HemBottomYId = Shader.PropertyToID("_HemBottomY");
        private static readonly int HemRadiusMinId = Shader.PropertyToID("_HemRadiusMin");

        private readonly List<ClothTarget> targets = new List<ClothTarget>();
        private Transform meshTransform;
        private Rigidbody body;
        private IsometricPlayerController controller;
        private float strength;
        private float cycle;
        private Vector3 trail = Vector3.back;

        public bool HasTargets => targets.Count > 0;

        public void Initialize(SkinnedMeshRenderer mesh)
        {
            targets.Clear();
            if (mesh == null) return;

            meshTransform = mesh.transform;
            body = GetComponentInParent<Rigidbody>();
            controller = GetComponentInParent<IsometricPlayerController>();

            Mesh shared = mesh.sharedMesh;
            if (shared == null) return;

            Vector3 axis, hipsInMesh, feetInMesh;
            if (!TryMeasureSkeleton(mesh, out axis, out hipsInMesh, out feetInMesh))
            {
                // Fallback: the tallest bounds axis, feet towards the lower end.
                Bounds b = shared.bounds;
                Vector3 size = b.size;
                if (size.z >= size.x && size.z >= size.y) { axis = Vector3.forward; hipsInMesh = b.center + axis * (size.z * 0.18f); feetInMesh = b.center - axis * (size.z * 0.50f); }
                else { axis = Vector3.up; hipsInMesh = b.center + Vector3.up * (size.y * 0.18f); feetInMesh = b.center - Vector3.up * (size.y * 0.50f); }
            }

            Vector3 center = shared.bounds.center;
            float hipsAlong = Vector3.Dot(hipsInMesh - center, axis);
            float feetAlong = Vector3.Dot(feetInMesh - center, axis);
            float topAlong = Mathf.Lerp(hipsAlong, feetAlong, Mathf.Clamp01(hemTopFraction));
            float bottomAlong = Mathf.Lerp(hipsAlong, feetAlong, Mathf.Clamp01(hemBottomFraction));
            if (topAlong < bottomAlong) { float t = topAlong; topAlong = bottomAlong; bottomAlong = t; }

            float radiusMin = ComputeHemRadius(shared, center, axis, topAlong, bottomAlong);

            var materials = mesh.sharedMaterials;
            if (materials == null) return;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || !material.HasProperty(HemFlutterId)) continue;

                material.SetVector(HemAxisId, new Vector4(axis.x, axis.y, axis.z, 0f));
                material.SetVector(HemCenterId, new Vector4(center.x, center.y, center.z, 0f));
                material.SetFloat(HemTopYId, topAlong);
                material.SetFloat(HemBottomYId, bottomAlong);
                material.SetFloat(HemRadiusMinId, radiusMin);
                material.SetFloat(HemFlutterFreqId, 9f);
                material.SetFloat(HemFlutterId, 0f);

                targets.Add(new ClothTarget { material = material });
            }

            strength = idleStrength;
            cycle = idleCycle;
            Apply();
        }

        /// <summary>
        /// Reads the hips, head and feet positions straight from the skin's bind poses. The result is
        /// expressed in the mesh's own space, which is exactly the space the vertex shader sees.
        /// </summary>
        private bool TryMeasureSkeleton(SkinnedMeshRenderer mesh, out Vector3 axis, out Vector3 hipsInMesh, out Vector3 feetInMesh)
        {
            axis = Vector3.up;
            hipsInMesh = Vector3.zero;
            feetInMesh = Vector3.down;

            var anim = GetComponentInParent<Animator>();
            if (anim == null || !anim.isHuman) return false;

            Transform[] bones = mesh.bones;
            Matrix4x4[] binds = mesh.sharedMesh.bindposes;
            if (bones == null || binds == null || bones.Length == 0 || bones.Length != binds.Length) return false;

            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            Transform footL = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform footR = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || head == null) return false;

            int hipsIdx = System.Array.IndexOf(bones, hips);
            int headIdx = System.Array.IndexOf(bones, head);
            int leftIdx = footL != null ? System.Array.IndexOf(bones, footL) : -1;
            int rightIdx = footR != null ? System.Array.IndexOf(bones, footR) : -1;
            if (hipsIdx < 0 || headIdx < 0) return false;

            hipsInMesh = BindOrigin(binds[hipsIdx]);
            Vector3 headInMesh = BindOrigin(binds[headIdx]);

            Vector3 feetSum = Vector3.zero;
            int feetCount = 0;
            if (leftIdx >= 0) { feetSum += BindOrigin(binds[leftIdx]); feetCount++; }
            if (rightIdx >= 0) { feetSum += BindOrigin(binds[rightIdx]); feetCount++; }

            if (feetCount > 0) feetInMesh = feetSum / feetCount;
            else feetInMesh = hipsInMesh + (hipsInMesh - headInMesh) * 2.5f;

            Vector3 up = headInMesh - feetInMesh;
            if (up.sqrMagnitude < 0.000001f) return false;

            axis = up.normalized;
            return true;
        }

        private static Vector3 BindOrigin(Matrix4x4 bindPose)
        {
            return bindPose.inverse.MultiplyPoint3x4(Vector3.zero);
        }

        private float ComputeHemRadius(Mesh mesh, Vector3 center, Vector3 axis, float topAlong, float bottomAlong)
        {
            Bounds bounds = mesh.bounds;
            float fallback = Mathf.Max(bounds.extents.x, Mathf.Max(bounds.extents.y, bounds.extents.z)) * 0.35f;

            Vector3[] vertices = null;
            try { if (mesh.isReadable) vertices = mesh.vertices; }
            catch { vertices = null; }
            if (vertices == null || vertices.Length == 0) return fallback;

            var radii = new List<float>(4096);
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 rel = vertices[i] - center;
                float along = Vector3.Dot(rel, axis);
                if (along > topAlong || along < bottomAlong) continue;
                radii.Add((rel - axis * along).magnitude);
            }

            if (radii.Count < 16) return fallback;

            radii.Sort();
            int index = Mathf.Clamp(Mathf.RoundToInt(radii.Count * hemPercentile), 0, radii.Count - 1);
            return Mathf.Max(fallback * 0.4f, radii[index] * 0.85f);
        }

        private void Update()
        {
            if (targets.Count == 0) return;

            Vector3 velocity = Vector3.zero;
            if (body != null) velocity = body.linearVelocity;
            else if (controller != null)
            {
                Vector3 input = controller.MoveInput;
                velocity = new Vector3(input.x, 0f, input.z) * 4f;
            }
            velocity.y = 0f;

            float speed = velocity.magnitude;
            float t = Mathf.Clamp01(speed / Mathf.Max(0.1f, fullSpeed));

            float targetStrength = Mathf.Lerp(idleStrength, runStrength, t);
            strength = Mathf.Lerp(strength, targetStrength, Time.deltaTime * 6f);
            cycle = Mathf.Lerp(cycle, Mathf.Lerp(idleCycle, runCycle, t), Time.deltaTime * 6f);

            if (speed > 0.12f && meshTransform != null)
            {
                Vector3 local = meshTransform.InverseTransformDirection(velocity / speed);
                if (local.sqrMagnitude > 0.0001f) trail = local.normalized;
            }

            Apply();
        }

        private void Apply()
        {
            if (targets.Count == 0) return;

            for (int i = 0; i < targets.Count; i++)
            {
                Material material = targets[i].material;
                if (material == null || !material.HasProperty(HemFlutterId)) continue;

                material.SetFloat(HemFlutterId, strength);
                material.SetFloat(HemFlutterSpeedId, cycle);
                material.SetVector(HemTrailDirId, new Vector4(trail.x, trail.y, trail.z, 0f));
            }
        }
    }
}
