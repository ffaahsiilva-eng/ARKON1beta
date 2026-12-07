using System.Collections.Generic;
using UnityEngine;

namespace Survival2D.NPC
{
    /// <summary>
    /// Automatically populates Pedra-Clara's central safe plaza with canonical NPCs:
    /// CapitÃ£o Rowan (Quests), Mercadora Elara (Shop), and Ferreiro Borin (Forge).
    /// </summary>
    public class PedraClaraNpcSpawner : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<PedraClaraNpcSpawner>() != null) return;
            var go = new GameObject("PedraClaraNpcSpawner");
            go.AddComponent<PedraClaraNpcSpawner>();
        }

        private void Start()
        {
            SpawnNpcIfMissing(
                "NPC_CapitaoRowan",
                new Vector3(-5.2f, 0f, 5.2f),
                new Vector3(0f, 225f, 0f),
                "CapitÃ£o Rowan",
                "MissÃµes",
                NpcRole.QuestGiver,
                "Os Tetel estÃ£o rondando cada vez mais perto das muralhas de Pedra-Clara.",
                new Color(0.18f, 0.42f, 0.78f, 1f)
            );

            SpawnNpcIfMissing(
                "NPC_MercadoraElara",
                new Vector3(5.2f, 0f, 5.2f),
                new Vector3(0f, 225f, 0f),
                "Mercadora Elara",
                "Loja da Liga Dourada",
                NpcRole.Merchant,
                "Trouxe suprimentos frescos das caravanas de Aurelia. O que deseja comprar?",
                new Color(0.18f, 0.62f, 0.36f, 1f)
            );

            SpawnNpcIfMissing(
                "NPC_FerreiroBorin",
                new Vector3(5.2f, 0f, -5.2f),
                new Vector3(0f, 315f, 0f),
                "Ferreiro Borin",
                "Forja de Kaldor",
                NpcRole.Blacksmith,
                "AÃ§o bom precisa de martelo firme. Posso temperar sua espada ou escudo.",
                new Color(0.75f, 0.38f, 0.14f, 1f)
            );
        }

        private static void SpawnNpcIfMissing(
            string objName,
            Vector3 pos,
            Vector3 euler,
            string npcName,
            string title,
            NpcRole role,
            string greeting,
            Color cloakColor)
        {
            if (GameObject.Find(objName) != null) return;

            if (Physics.Raycast(pos + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 15f, ~0, QueryTriggerInteraction.Ignore))
                pos.y = hit.point.y;

            var root = new GameObject(objName);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(euler);

            if (objName == "NPC_CapitaoRowan" && TrySpawnModelNpc(root, "NPCs/Npc_CapitaoRowan", "NPCs/CapitaoRowanAnimator", 3.05f, npcName, title, role, greeting))
                return;

            if (objName == "NPC_MercadoraElara" && TrySpawnModelNpc(root, "NPCs/Npc_MercadoraElara", "NPCs/MercadoraElaraAnimator", 3.15f, npcName, title, role, greeting))
                return;

            if (objName == "NPC_FerreiroBorin" && TrySpawnModelNpc(root, "NPCs/Npc_FerreiroBorin", "NPCs/CapitaoRowanAnimator", 3.05f, npcName, title, role, greeting))
                return;

            Shader toonShader = Shader.Find("Survival2D/ComicToonURP") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material bodyMat = new Material(toonShader);
            bodyMat.SetColor("_BaseColor", cloakColor);
            bodyMat.color = cloakColor;

            Material headMat = new Material(toonShader);
            Color skin = new Color(0.88f, 0.72f, 0.58f, 1f);
            headMat.SetColor("_BaseColor", skin);
            headMat.color = skin;

            // Torso
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.92f, 0f);
            body.transform.localScale = new Vector3(0.72f, 0.88f, 0.55f);
            body.GetComponent<Renderer>().sharedMaterial = bodyMat;

            // Head
            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(root.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.75f, 0f);
            head.transform.localScale = Vector3.one * 0.44f;
            Destroy(head.GetComponent<Collider>());
            head.GetComponent<Renderer>().sharedMaterial = headMat;

            var npc = root.AddComponent<NpcInteractable>();
            npc.Initialize(npcName, title, role, greeting);
        }

        private static bool TrySpawnModelNpc(
            GameObject root,
            string modelResource,
            string animResource,
            float targetHeight,
            string npcName,
            string title,
            NpcRole role,
            string greeting)
        {
            GameObject prefab = Survival2D.Core.ArkonModels.Load(modelResource);
            if (prefab == null) return false;

            GameObject model = Instantiate(prefab, root.transform, false);
            model.name = "NpcModel";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            var anim = model.GetComponentInChildren<Animator>();
            bool useHumanoidAnim = anim != null && anim.avatar != null && anim.avatar.isHuman;
            if (useHumanoidAnim)
            {
                var ctrl = !string.IsNullOrEmpty(animResource) ? Resources.Load<RuntimeAnimatorController>(animResource) : null;
                if (ctrl != null) anim.runtimeAnimatorController = ctrl;
                anim.applyRootMotion = false;
                anim.Update(0.02f);
            }
            else
            {
                if (anim != null) anim.enabled = false;
            }

            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.updateWhenOffscreen = true;
            }

            Bounds b = CalculateBounds(model);
            float height = Mathf.Max(0.1f, b.size.y);
            float scale = targetHeight / height;
            Vector3 localCenter = b.center - model.transform.position;
            float localMinY = b.min.y - model.transform.position.y;

            model.transform.localScale = Vector3.one * scale;
            model.transform.localPosition = new Vector3(-localCenter.x * scale, -localMinY * scale, -localCenter.z * scale);

            if (anim != null && anim.isHuman)
            {
                Transform lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                float minFootY = float.MaxValue;
                if (lf != null) minFootY = Mathf.Min(minFootY, lf.position.y);
                if (rf != null) minFootY = Mathf.Min(minFootY, rf.position.y);
                if (minFootY < float.MaxValue)
                {
                    float deltaY = (root.transform.position.y + 0.06f) - minFootY;
                    if (deltaY > 0f)
                        model.transform.position += new Vector3(0f, deltaY, 0f);
                }
            }
            else if (root.name == "NPC_CapitaoRowan")
            {
                AlignTripoFrontToCamera(root.transform, model.transform, 205f);
                ApplyCartoonStyle(model);
            }
            else if (root.name == "NPC_MercadoraElara")
            {
                AlignTripoFrontToCamera(root.transform, model.transform, 225f);
                ApplyCartoonStyle(model);
            }
            else if (root.name == "NPC_FerreiroBorin")
            {
                AlignTripoFrontToCamera(root.transform, model.transform, 315f);
                ApplyCartoonStyle(model);
            }

            if (!useHumanoidAnim)
            {
                var tripoIdle = model.AddComponent<TripoNpcIdleAnimator>();
                tripoIdle.Initialize(root.transform);
            }

            var npcComp = root.AddComponent<NpcInteractable>();
            npcComp.Initialize(npcName, title, role, greeting);
            return true;
        }

        private static void AlignTripoFrontToCamera(Transform root, Transform model, float targetYawDeg)
        {
            Transform lArm = FindChildRecursive(model, "L_Upperarm")
                          ?? FindChildRecursive(model, "LeftUpperArm")
                          ?? FindChildRecursive(model, "upperarm_l");
            Transform rArm = FindChildRecursive(model, "R_Upperarm")
                          ?? FindChildRecursive(model, "RightUpperArm")
                          ?? FindChildRecursive(model, "upperarm_r");
            if (lArm == null || rArm == null) return;

            Vector3 rightDir = rArm.position - lArm.position;
            rightDir.y = 0f;
            if (rightDir.sqrMagnitude < 0.0001f) return;
            rightDir.Normalize();

            Vector3 actualForward = Vector3.Cross(rightDir, Vector3.up).normalized;
            // Camera looks along Yaw = 45 deg (front = 225 deg)
            Vector3 desiredForward = Quaternion.Euler(0f, targetYawDeg, 0f) * Vector3.forward;
            Quaternion delta = Quaternion.FromToRotation(actualForward, desiredForward);
            root.rotation = delta * root.rotation;
        }

        private static void ApplyCartoonStyle(GameObject model)
        {
            Shader toonShader = Shader.Find("Survival2D/ComicToonURP");
            if (toonShader == null) return;

            var renderers = model.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                Material[] mats = rend.sharedMaterials;
                bool changed = false;

                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null) continue;

                    var mat = new Material(toonShader);
                    mat.name = src.name + "_Cartoon100";
                    mat.enableInstancing = true;

                    Texture tex = null;
                    if (src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
                    if (tex == null && src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");
                    if (tex == null && src.HasProperty("baseColorTexture")) tex = src.GetTexture("baseColorTexture");
                    if (tex != null) mat.SetTexture("_BaseMap", tex);

                    Color col = Color.white;
                    if (src.HasProperty("_BaseColor")) col = src.GetColor("_BaseColor");
                    else if (src.HasProperty("_Color")) col = src.GetColor("_Color");
                    else if (src.HasProperty("baseColorFactor")) col = src.GetColor("baseColorFactor");
                    col = new Color(col.r * 1.42f, col.g * 1.32f, col.b * 1.24f, 1f);
                    mat.SetColor("_BaseColor", col);

                    mat.SetColor("_ShadowColor", new Color(0.38f, 0.46f, 0.68f, 1f));
                    mat.SetFloat("_RampThreshold", 0.35f);
                    mat.SetFloat("_RampSmooth", 0.012f);
                    mat.SetFloat("_SpecStrength", 0.25f);
                    mat.SetFloat("_ColorLift", 0.08f);
                    mat.SetFloat("_Saturation", 1.95f);
                    mat.SetFloat("_OutlineWidth", 0.025f);
                    mat.SetColor("_OutlineColor", new Color(0.03f, 0.03f, 0.05f, 1f));
                    mat.SetShaderPassEnabled("SRPDefaultUnlit", true);

                    mats[m] = mat;
                    changed = true;
                }

                if (changed) rend.sharedMaterials = mats;
            }
        }

        private static Transform FindChildRecursive(Transform parent, string targetName)
        {
            if (parent == null) return null;
            if (parent.name == targetName) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                var found = FindChildRecursive(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static Bounds CalculateBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool has = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                if (!has) { b = renderers[i].bounds; has = true; }
                else b.Encapsulate(renderers[i].bounds);
            }
            if (!has) b = new Bounds(go.transform.position, new Vector3(1f, 2f, 1f));
            return b;
        }
    }

    /// <summary>
    /// Gentle, bind-pose-safe idle breathing animation for Tripo GLB NPCs.
    /// Applies small world-space-aligned rotations relative to each bone's natural bind pose
    /// so the character never twists or distorts.
    /// </summary>
    public class TripoNpcIdleAnimator : MonoBehaviour
    {
        private Transform rootTransform;
        private Transform spineBone;
        private Transform chestBone;
        private Transform headBone;
        private Transform leftArmBone;
        private Transform rightArmBone;

        private Quaternion spineBaseRot;
        private Quaternion chestBaseRot;
        private Quaternion headBaseRot;
        private Quaternion leftArmBaseRot;
        private Quaternion rightArmBaseRot;
        private Vector3 modelBaseLocalPos;
        private float phaseOffset;
        private bool initialized;

        public void Initialize(Transform root)
        {
            rootTransform = root;
            spineBone = FindBone(transform, "Spine01");
            chestBone = FindBone(transform, "Spine02");
            headBone = FindBone(transform, "Head");
            leftArmBone = FindBone(transform, "L_Upperarm");
            rightArmBone = FindBone(transform, "R_Upperarm");

            if (spineBone != null) spineBaseRot = spineBone.localRotation;
            if (chestBone != null) chestBaseRot = chestBone.localRotation;
            if (headBone != null) headBaseRot = headBone.localRotation;
            if (leftArmBone != null) leftArmBaseRot = leftArmBone.localRotation;
            if (rightArmBone != null) rightArmBaseRot = rightArmBone.localRotation;

            modelBaseLocalPos = transform.localPosition;
            phaseOffset = Random.Range(0f, Mathf.PI * 2f);
            initialized = true;
        }

        private void LateUpdate()
        {
            if (!initialized || rootTransform == null) return;

            float t = Time.time * 1.9f + phaseOffset;
            float breath = Mathf.Sin(t);
            float slowLook = Mathf.Sin(t * 0.45f);

            // Subtle vertical breathing on the model root
            transform.localPosition = modelBaseLocalPos + new Vector3(0f, breath * 0.012f, 0f);

            // Apply small pitch/yaw offsets around root's right/up axes converted to each bone's parent local space
            ApplyOffset(spineBone, spineBaseRot, rootTransform.right, breath * 1.6f);
            ApplyOffset(chestBone, chestBaseRot, rootTransform.right, breath * 2.0f);
            ApplyOffset(headBone, headBaseRot, rootTransform.up, slowLook * 4.5f);
            ApplyOffset(leftArmBone, leftArmBaseRot, rootTransform.forward, breath * 1.8f);
            ApplyOffset(rightArmBone, rightArmBaseRot, rootTransform.forward, -breath * 1.8f);
        }

        private static void ApplyOffset(Transform bone, Quaternion baseRot, Vector3 worldAxis, float angleDeg)
        {
            if (bone == null || bone.parent == null) return;
            Vector3 localAxis = bone.parent.InverseTransformDirection(worldAxis).normalized;
            bone.localRotation = Quaternion.AngleAxis(angleDeg, localAxis) * baseRot;
        }

        private static Transform FindBone(Transform parent, string boneName)
        {
            if (parent.name == boneName) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                var found = FindBone(parent.GetChild(i), boneName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
