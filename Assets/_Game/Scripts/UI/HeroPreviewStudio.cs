using UnityEngine;
using Survival2D.Player;

namespace Survival2D.UI
{
    /// <summary>
    /// Renders a live 3D preview of the actual in-game Player character (with Animator in UnscaledTime)
    /// and a 3D icon of the equipped sword into transparent ARGB32 RenderTextures.
    /// </summary>
    public class HeroPreviewStudio : MonoBehaviour
    {
        public RenderTexture HeroTexture { get; private set; }
        public RenderTexture SwordTexture { get; private set; }
        public RenderTexture SwordStaticTexture { get; private set; }
        public RenderTexture ShieldTexture { get; private set; }
        public RenderTexture ShieldStaticTexture { get; private set; }
        public RenderTexture WingsTexture { get; private set; }
        public RenderTexture WingsStaticTexture { get; private set; }
        public RenderTexture ElixirTexture { get; private set; }
        public RenderTexture ElixirStaticTexture { get; private set; }
        public RenderTexture HealthPotionTexture { get; private set; }
        public RenderTexture HealthPotionStaticTexture { get; private set; }

        private GameObject stageRoot;
        private GameObject heroClone;
        private Transform heroSwordPivot;
        private Transform playerSwordPivot;
        private Animator cloneAnim;
        private Vector3 heroBaseCamOffset;
        private Vector3 heroCenterTarget;
        private float zoomFactor = 1f;

        private Camera heroCam;
        private Camera swordCam;
        private Transform swordShowcase;
        private GameObject swordIconClone;
        private Quaternion swordBaseLocalRot;
        private Vector3 swordCenterWorld;
        private bool isSwordHoverSpinning;

        private Camera shieldCam;
        private Transform shieldShowcase;
        private GameObject shieldIconClone;
        private Quaternion shieldBaseLocalRot;
        private Vector3 shieldCenterWorld;
        private bool isShieldHoverSpinning;

        private Camera wingsCam;
        private Transform wingsShowcase;
        private GameObject wingsIconClone;
        private Quaternion wingsBaseLocalRot;
        private Vector3 wingsCenterWorld;
        private bool isWingsHoverSpinning;

        private Camera elixirCam;
        private Transform elixirShowcase;
        private GameObject elixirIconClone;
        private Quaternion elixirBaseLocalRot;
        private Vector3 elixirCenterWorld;
        private bool isElixirHoverSpinning;

        private Camera healthPotionCam;
        private Transform healthPotionShowcase;
        private GameObject healthPotionIconClone;
        private Quaternion healthPotionBaseLocalRot;
        private Vector3 healthPotionCenterWorld;
        private bool isHealthPotionHoverSpinning;

        private string initialAnimState = "Idle";
        private string customHeroModelResource;

        // Lobby live preview: keep the hero camera + Animator running even with the inventory closed.
        // Only the character select screen sets this; the inventory studio keeps the default (false).
        public bool LivePreview { get; set; }

        // Selection spotlight + breathing, driven by the character select screen.
        private Light selectionSpot;
        private float selectionGlow;
        private bool selectionGlowTarget;
        private bool breathingEnabled;
        private float breathTime;
        private Transform spineBone;
        private Transform chestBone;
        private Vector3 chestBaseScale = Vector3.one;
        private bool chestBaseScaleCached;

        // Shield facing in the hero preview clone: OpenSwordArcModifier is destroyed in the
        // clone, so nothing orients the shield pivot â€” it keeps the forearm bone's orientation
        // and the decorated face can end up pointing backwards. We orient it like the in-game
        // arm pose (see OpenSwordArcModifier.PositionShieldOnLeftArm).
        private Transform cloneShieldPivot;
        private Transform cloneShieldChest;
        private Transform cloneShieldLeftLowerArm;
        private Transform cloneShieldLeftHand;
        private Vector3 cloneShieldNormal = Vector3.forward;
        private Vector3 cloneShieldUp = Vector3.up;

        public static HeroPreviewStudio Create(Vector3 stageOffset, int heroWidth = 512, int heroHeight = 768, string animState = "Idle")
        {
            var go = new GameObject("HeroPreviewStudio");
            var studio = go.AddComponent<HeroPreviewStudio>();
            studio.initialAnimState = string.IsNullOrEmpty(animState) ? "Idle" : animState;
            studio.Initialize(stageOffset, heroWidth, heroHeight);
            return studio;
        }

        public static HeroPreviewStudio CreateForModel(Vector3 stageOffset, string modelResource, int heroWidth = 512, int heroHeight = 768)
        {
            var go = new GameObject("HeroPreviewStudio_Custom");
            var studio = go.AddComponent<HeroPreviewStudio>();
            studio.initialAnimState = "Idle";
            studio.customHeroModelResource = modelResource;
            studio.Initialize(stageOffset, heroWidth, heroHeight);
            return studio;
        }

        private void Initialize(Vector3 stageOffset, int heroWidth, int heroHeight)
        {
            stageRoot = new GameObject("PreviewStageRoot");
            stageRoot.transform.SetParent(transform, false);
            stageRoot.transform.position = stageOffset;

            HeroTexture = new RenderTexture(heroWidth, heroHeight, 24, RenderTextureFormat.ARGB32);
            HeroTexture.Create();

            SwordTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            SwordTexture.Create();

            SwordStaticTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            SwordStaticTexture.Create();

            ShieldTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            ShieldTexture.Create();

            ShieldStaticTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            ShieldStaticTexture.Create();

            WingsTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            WingsTexture.Create();

            WingsStaticTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            WingsStaticTexture.Create();

            ElixirTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            ElixirTexture.Create();

            ElixirStaticTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            ElixirStaticTexture.Create();

            HealthPotionTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            HealthPotionTexture.Create();

            HealthPotionStaticTexture = new RenderTexture(256, 256, 16, RenderTextureFormat.ARGB32);
            HealthPotionStaticTexture.Create();

            // Local studio Point light (never affects the main arena lighting like a Directional light)
            var keyLightGo = new GameObject("StudioKeyLight");
            keyLightGo.transform.SetParent(stageRoot.transform, false);
            keyLightGo.transform.localPosition = new Vector3(1.2f, 2.2f, 2.5f);
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Point;
            keyLight.range = 12f;
            keyLight.intensity = 14f;
            keyLight.color = new Color(1f, 0.94f, 0.86f);

            // Selection spotlight: warm light from above-front, off until the hero is selected.
            var spotGo = new GameObject("StudioSelectionSpot");
            spotGo.transform.SetParent(stageRoot.transform, false);
            spotGo.transform.localPosition = new Vector3(0f, 3.4f, 2.6f);
            selectionSpot = spotGo.AddComponent<Light>();
            selectionSpot.type = LightType.Spot;
            selectionSpot.range = 12f;
            selectionSpot.spotAngle = 48f;
            selectionSpot.intensity = 0f;
            selectionSpot.color = new Color(1f, 0.78f, 0.42f);
            spotGo.transform.LookAt(stageRoot.transform.position + Vector3.up * 1.1f);

            // Hero Camera (isolated far from main arena)
            var hCamGo = new GameObject("HeroPreviewCam");
            hCamGo.transform.SetParent(stageRoot.transform, false);
            heroCam = hCamGo.AddComponent<Camera>();
            heroCam.clearFlags = CameraClearFlags.SolidColor;
            heroCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            heroCam.allowHDR = false;
            heroCam.allowMSAA = false;
            heroCam.nearClipPlane = 0.1f;
            heroCam.farClipPlane = 18f;
            heroCam.fieldOfView = 30f;
            heroCam.targetTexture = HeroTexture;

            // Sword Icon Camera
            var sCamGo = new GameObject("SwordPreviewCam");
            sCamGo.transform.SetParent(stageRoot.transform, false);
            swordCam = sCamGo.AddComponent<Camera>();
            swordCam.clearFlags = CameraClearFlags.SolidColor;
            swordCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            swordCam.nearClipPlane = 0.05f;
            swordCam.farClipPlane = 12f;
            swordCam.fieldOfView = 28f;
            swordCam.targetTexture = SwordTexture;
            swordCam.enabled = false; // Rendered on demand / once

            // Shield Icon Camera
            var shCamGo = new GameObject("ShieldPreviewCam");
            shCamGo.transform.SetParent(stageRoot.transform, false);
            shieldCam = shCamGo.AddComponent<Camera>();
            shieldCam.clearFlags = CameraClearFlags.SolidColor;
            shieldCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            shieldCam.nearClipPlane = 0.05f;
            shieldCam.farClipPlane = 12f;
            shieldCam.fieldOfView = 28f;
            shieldCam.targetTexture = ShieldTexture;
            shieldCam.enabled = false;

            // Wings Icon Camera
            var wCamGo = new GameObject("WingsPreviewCam");
            wCamGo.transform.SetParent(stageRoot.transform, false);
            wingsCam = wCamGo.AddComponent<Camera>();
            wingsCam.clearFlags = CameraClearFlags.SolidColor;
            wingsCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            wingsCam.nearClipPlane = 0.05f;
            wingsCam.farClipPlane = 12f;
            wingsCam.fieldOfView = 28f;
            wingsCam.targetTexture = WingsTexture;
            wingsCam.enabled = false;

            // Blue Power Elixir Icon Camera
            var elCamGo = new GameObject("ElixirPreviewCam");
            elCamGo.transform.SetParent(stageRoot.transform, false);
            elixirCam = elCamGo.AddComponent<Camera>();
            elixirCam.clearFlags = CameraClearFlags.SolidColor;
            elixirCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            elixirCam.nearClipPlane = 0.05f;
            elixirCam.farClipPlane = 12f;
            elixirCam.fieldOfView = 28f;
            elixirCam.targetTexture = ElixirTexture;
            elixirCam.enabled = false;

            // Red Health/Blood Potion Icon Camera
            var hpCamGo = new GameObject("HealthPotionPreviewCam");
            hpCamGo.transform.SetParent(stageRoot.transform, false);
            healthPotionCam = hpCamGo.AddComponent<Camera>();
            healthPotionCam.clearFlags = CameraClearFlags.SolidColor;
            healthPotionCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            healthPotionCam.nearClipPlane = 0.05f;
            healthPotionCam.farClipPlane = 12f;
            healthPotionCam.fieldOfView = 28f;
            healthPotionCam.targetTexture = HealthPotionTexture;
            healthPotionCam.enabled = false;

            CloneFromPlayer();
        }

        public void CloneFromPlayer()
        {
            string overrideModel = !string.IsNullOrEmpty(customHeroModelResource)
                ? customHeroModelResource
                : ArkonCharacterSelectScreen.SelectedCharacterModelResource;

            if (!string.IsNullOrEmpty(overrideModel))
            {
                CloneCustomModel(overrideModel);
                return;
            }

            var player = GameObject.FindGameObjectWithTag("Player");
            if (player == null) return;

            var playerAnim = player.GetComponentInChildren<Animator>(true);
            if (playerAnim == null) return;

            playerSwordPivot = FindSwordPivot(playerAnim.transform);

            if (heroClone != null) Destroy(heroClone);

            heroClone = Instantiate(playerAnim.gameObject, stageRoot.transform);
            heroClone.name = "HeroPreviewClone";
            heroClone.transform.localPosition = Vector3.zero;
            heroClone.transform.localRotation = Quaternion.identity;

            // Remove any physics/audio/occlusion/gameplay modifiers if present
            foreach (var col in heroClone.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var rb in heroClone.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
            foreach (var occ in heroClone.GetComponentsInChildren<Survival2D.Core.CharacterOcclusionSilhouette>(true)) Destroy(occ);
            foreach (var arc in heroClone.GetComponentsInChildren<OpenSwordArcModifier>(true)) Destroy(arc);

            // Force clean original opaque URP/Lit on all preview renderers (no outline, no transparency)
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader != null)
            {
                foreach (var rend in heroClone.GetComponentsInChildren<Renderer>(true))
                {
                    if (rend == null) continue;
                    if (rend is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                    Material[] mats = rend.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null) continue;
                        var mat = new Material(litShader);
                        Texture tex = mats[m].HasProperty("_BaseMap") ? mats[m].GetTexture("_BaseMap")
                                    : (mats[m].HasProperty("_MainTex") ? mats[m].GetTexture("_MainTex") : mats[m].mainTexture);
                        if (tex != null)
                        {
                            mat.SetTexture("_BaseMap", tex);
                            mat.mainTexture = tex;
                        }
                        mat.SetColor("_BaseColor", Color.white);
                        mat.SetFloat("_Surface", 0f);
                        mat.SetFloat("_AlphaClip", 0f);
                        mat.SetInt("_ZWrite", 1);
                        mat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Back);
                        mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        mat.DisableKeyword("_ALPHATEST_ON");
                        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
                        mats[m] = mat;
                    }
                    rend.sharedMaterials = mats;
                }
            }

            cloneAnim = heroClone.GetComponent<Animator>();
            if (cloneAnim != null)
            {
                cloneAnim.enabled = true;
                cloneAnim.applyRootMotion = false;
                cloneAnim.updateMode = AnimatorUpdateMode.UnscaledTime;
                cloneAnim.SetFloat("Speed", 0f);
                PlayState(initialAnimState);
                cloneAnim.Update(0.02f);
            }

            heroSwordPivot = FindSwordPivot(heroClone.transform);
            bool weaponEquipped = Survival2D.Inventory.EquipmentManager.Instance == null || Survival2D.Inventory.EquipmentManager.Instance.HasWeaponEquipped();
            if (playerSwordPivot != null) playerSwordPivot.gameObject.SetActive(weaponEquipped);
            if (heroSwordPivot != null) heroSwordPivot.gameObject.SetActive(false);

            GroundCloneFeet();
            FrameHeroCamera();
            BuildSwordIconSnapshot();
            BuildShieldIconSnapshot();
            BuildWingsIconSnapshot();
            BuildElixirIconSnapshot();
            BuildHealthPotionIconSnapshot();
            CacheCloneShield();
            OrientCloneShield();
        }

        private void CloneCustomModel(string modelResource)
        {
            GameObject prefab = Survival2D.Core.ArkonModels.Load(modelResource);
            if (prefab == null) return;

            if (heroClone != null) Destroy(heroClone);

            heroClone = Instantiate(prefab, stageRoot.transform);
            heroClone.name = "HeroPreviewClone_Custom";
            heroClone.transform.localPosition = Vector3.zero;
            heroClone.transform.localRotation = Quaternion.identity;
            heroClone.transform.localScale = Vector3.one;

            foreach (var col in heroClone.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var rb in heroClone.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);

            Bounds b = MeasureBounds(heroClone);
            if (b.size.x < b.size.z)
            {
                heroClone.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                b = MeasureBounds(heroClone);
            }
            float h = Mathf.Max(0.1f, b.size.y);
            float scale = 2.15f / h;
            Vector3 localCenter = b.center - heroClone.transform.position;
            float localMinY = b.min.y - heroClone.transform.position.y;
            heroClone.transform.localScale = Vector3.one * scale;
            heroClone.transform.localPosition = new Vector3(-localCenter.x * scale, -localMinY * scale + 0.10f, -localCenter.z * scale);

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader != null)
            {
                foreach (var rend in heroClone.GetComponentsInChildren<Renderer>(true))
                {
                    if (rend == null) continue;
                    Material[] mats = rend.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] == null) continue;
                        var mat = new Material(litShader);
                        Texture tex = mats[m].HasProperty("_BaseMap") ? mats[m].GetTexture("_BaseMap")
                                    : (mats[m].HasProperty("_MainTex") ? mats[m].GetTexture("_MainTex") : mats[m].mainTexture);
                        if (tex != null)
                        {
                            mat.SetTexture("_BaseMap", tex);
                            mat.mainTexture = tex;
                        }
                        mat.SetColor("_BaseColor", Color.white);
                        mats[m] = mat;
                    }
                    rend.sharedMaterials = mats;
                }
            }

            cloneAnim = heroClone.GetComponentInChildren<Animator>();
            FrameHeroCamera();
        }

        private void GroundCloneFeet()
        {
            if (heroClone == null || stageRoot == null || cloneAnim == null || !cloneAnim.isHuman) return;
            Transform lf = cloneAnim.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rf = cloneAnim.GetBoneTransform(HumanBodyBones.RightFoot);
            if (lf == null && rf == null) return;

            heroClone.transform.localPosition = Vector3.zero;
            float minFootY = float.MaxValue;
            if (lf != null) minFootY = Mathf.Min(minFootY, lf.position.y);
            if (rf != null) minFootY = Mathf.Min(minFootY, rf.position.y);
            float targetFootY = stageRoot.transform.position.y + 0.10f;
            if (minFootY < float.MaxValue)
            {
                heroClone.transform.position += Vector3.up * (targetFootY - minFootY);
            }
        }

        private void FrameHeroCamera()
        {
            if (heroClone == null || heroCam == null) return;

            Bounds b = MeasureBounds(heroClone);
            float footY = b.min.y;
            float headY = b.max.y;

            if (cloneAnim != null && cloneAnim.isHuman)
            {
                Transform lf = cloneAnim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rf = cloneAnim.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform hd = cloneAnim.GetBoneTransform(HumanBodyBones.Head);
                if (lf != null || rf != null)
                {
                    float minF = float.MaxValue;
                    if (lf != null) minF = Mathf.Min(minF, lf.position.y);
                    if (rf != null) minF = Mathf.Min(minF, rf.position.y);
                    footY = minF - 0.14f;
                }
                if (hd != null)
                {
                    headY = Mathf.Max(headY, hd.position.y + 0.45f);
                }
            }

            float height = Mathf.Max(1.6f, headY - footY);
            float halfVisHeight = height * 0.56f;
            float dist = halfVisHeight / Mathf.Tan(heroCam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float centerY = footY + halfVisHeight * 0.92f;

            heroCenterTarget = new Vector3(b.center.x, centerY, b.center.z);
            heroBaseCamOffset = new Vector3(0f, 0.04f, dist);
            ApplyHeroCameraTransform();
        }

        public void AdjustZoom(float scrollDelta)
        {
            zoomFactor = Mathf.Clamp(zoomFactor - scrollDelta * 0.12f, 0.65f, 1.45f);
            ApplyHeroCameraTransform();
        }

        private void ApplyHeroCameraTransform()
        {
            if (heroCam == null) return;
            heroCam.transform.position = heroCenterTarget + heroBaseCamOffset * zoomFactor;
            heroCam.transform.LookAt(heroCenterTarget);
        }

        private void BuildSwordIconSnapshot()
        {
            if (heroSwordPivot == null || swordCam == null) return;

            if (swordShowcase != null) Destroy(swordShowcase.gameObject);

            var holder = new GameObject("SwordShowcase");
            holder.transform.SetParent(stageRoot.transform, false);
            holder.transform.localPosition = new Vector3(32f, 0f, 0f);
            swordShowcase = holder.transform;

            var sLightGo = new GameObject("SwordKeyLight");
            sLightGo.transform.SetParent(swordShowcase, false);
            sLightGo.transform.localPosition = new Vector3(0.8f, 1.4f, 3.0f);
            var sLight = sLightGo.AddComponent<Light>();
            sLight.type = LightType.Point;
            sLight.range = 12f;
            sLight.intensity = 8f;
            sLight.color = new Color(1f, 0.95f, 0.88f);

            var swordMesh = heroSwordPivot.Find("HeroSwordMesh");
            GameObject src = swordMesh != null ? swordMesh.gameObject : null;
            if (src == null)
            {
                // Fall back to the densest renderer under the pivot, so a stray trail/line renderer or
                // an empty pivot object never ends up as the inventory icon.
                int best = -1;
                foreach (var mf in heroSwordPivot.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    if (mf.sharedMesh.vertexCount > best)
                    {
                        best = mf.sharedMesh.vertexCount;
                        src = mf.gameObject;
                    }
                }
                if (src == null)
                {
                    var smr = heroSwordPivot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    if (smr != null) src = smr.gameObject;
                }
            }
            if (src == null) return;

            swordIconClone = Instantiate(src, swordShowcase);
            swordIconClone.name = "SwordIconClone";
            swordIconClone.SetActive(true);
            swordIconClone.transform.localPosition = Vector3.zero;
            swordIconClone.transform.localScale = Vector3.one;

            PrepareIconClone(swordIconClone);

            // Measured pose: with the blade model as exported, a 270 degree yaw shows the sword broadside;
            // the extra turn is the classic inventory diagonal.
            swordIconClone.transform.localRotation = Quaternion.Euler(0f, 270f + 14f, 0f);
            swordBaseLocalRot = swordIconClone.transform.localRotation;

            Bounds sb = MeasureBounds(swordIconClone);
            swordCenterWorld = sb.center;
            FitIconCamera(swordCam, sb);
            swordCam.Render();
            if (SwordStaticTexture != null) Graphics.CopyTexture(SwordTexture, SwordStaticTexture);
        }

        private static void FitIconCamera(Camera cam, Bounds bounds)
        {
            float halfExtent = Mathf.Max(0.10f, Mathf.Max(bounds.extents.x, bounds.extents.y));
            float dist = (halfExtent * 1.16f) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            cam.transform.position = bounds.center + new Vector3(0f, 0f, dist);
            cam.transform.LookAt(bounds.center);
        }

        /// <summary>
        /// Icon cameras have no stencil setup, so strip the player's occlusion stencil and the
        /// gameplay-only passes; otherwise an item can render as a silhouette or not at all. Culling is
        /// turned off as well, so an icon can never disappear because its face ended up turned away.
        /// </summary>
        private static void PrepareIconClone(GameObject root, float outlineWidth = 0.010f)
        {
            if (root == null) return;

            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                var mats = renderer.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    var mat = new Material(mats[m]);

                    // The icon must read exactly like the character does in the world: cel bands, ink
                    // outline and the same comic palette. Raw prefab materials (shield, potions) are
                    // converted here; the sword already arrives stylised and is kept as is.
                    Material toon = BuildIconToonMaterial(mat, outlineWidth);
                    if (toon != null) mat = toon;

                    if (mat.HasProperty("_StencilRef")) mat.SetFloat("_StencilRef", 0f);
                    if (mat.HasProperty("_StencilComp")) mat.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
                    if (mat.HasProperty("_StencilPass")) mat.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Keep);
                    if (mat.HasProperty("_StencilWriteMask")) mat.SetFloat("_StencilWriteMask", 0f);
                    if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                    mats[m] = mat;
                }
                renderer.sharedMaterials = mats;
            }
        }

        /// <summary>
        /// Converts a raw prefab material into the same cartoon shader the hero wears, carrying the
        /// albedo texture and tint over. Materials that are already comic-toon are returned untouched.
        /// </summary>
        private static Material BuildIconToonMaterial(Material src, float outlineWidth)
        {
            if (src == null) return null;
            Shader toon = Shader.Find("Survival2D/ComicToonURP");
            if (toon == null) return null;
            if (src.shader == toon) return src;

            var mat = new Material(toon) { name = src.name + "_IconToon" };

            Texture tex = null;
            if (src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
            if (tex == null && src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");
            if (tex == null && src.HasProperty("baseColorTexture")) tex = src.GetTexture("baseColorTexture");
            if (tex == null) tex = src.mainTexture;
            if (tex != null) mat.SetTexture("_BaseMap", tex);

            Color baseColor = Color.white;
            if (src.HasProperty("baseColorFactor")) baseColor *= src.GetColor("baseColorFactor");
            else if (src.HasProperty("_BaseColor")) baseColor *= src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color")) baseColor *= src.GetColor("_Color");
            baseColor.a = 1f;

            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_ShadowColor", new Color(0.40f, 0.40f, 0.56f, 1f));
            mat.SetFloat("_RampThreshold", 0.34f);
            mat.SetFloat("_RampSmooth", 0.10f);
            mat.SetFloat("_SpecStrength", 0.32f);
            mat.SetFloat("_ColorLift", 0.10f);
            mat.SetFloat("_Saturation", 1.30f);
            mat.SetFloat("_OutlineWidth", Mathf.Max(0.0005f, outlineWidth));
            mat.SetColor("_OutlineColor", new Color(0.04f, 0.03f, 0.05f, 1f));
            mat.SetShaderPassEnabled("SRPDefaultUnlit", true);
            return mat;
        }

        /// <summary>
        /// Bounds straight from the renderers' local bounds, so they are correct the same frame a
        /// rotation is applied (Renderer.bounds can lag behind transform changes).
        /// </summary>
        private static Bounds MeasureBounds(GameObject root)
        {
            bool has = false;
            Bounds total = new Bounds(root.transform.position, Vector3.zero);

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;

                Bounds local = r.localBounds;
                Matrix4x4 matrix = r.transform.localToWorldMatrix;
                Vector3 center = local.center;
                Vector3 extents = local.extents;

                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3(
                        center.x + ((i & 1) == 0 ? -extents.x : extents.x),
                        center.y + ((i & 2) == 0 ? -extents.y : extents.y),
                        center.z + ((i & 4) == 0 ? -extents.z : extents.z));
                    Vector3 world = matrix.MultiplyPoint3x4(corner);

                    if (!has) { total = new Bounds(world, Vector3.zero); has = true; }
                    else total.Encapsulate(world);
                }
            }

            if (!has) total = new Bounds(root.transform.position, Vector3.one * 0.5f);
            return total;
        }

        private void BuildShieldIconSnapshot()
        {
            if (shieldCam == null) return;

            GameObject shieldPrefab = Survival2D.Core.ArkonModels.Load("HeroShield_Tripo");
            if (shieldPrefab == null) return;

            if (shieldShowcase != null) Destroy(shieldShowcase.gameObject);

            var holder = new GameObject("ShieldShowcase");
            holder.transform.SetParent(stageRoot.transform, false);
            holder.transform.localPosition = new Vector3(48f, 0f, 0f);
            shieldShowcase = holder.transform;

            var shLightGo = new GameObject("ShieldKeyLight");
            shLightGo.transform.SetParent(shieldShowcase, false);
            shLightGo.transform.localPosition = new Vector3(0.8f, 1.4f, 3.0f);
            var shLight = shLightGo.AddComponent<Light>();
            shLight.type = LightType.Point;
            shLight.range = 12f;
            shLight.intensity = 8f;
            shLight.color = new Color(1f, 0.95f, 0.88f);

            shieldIconClone = Instantiate(shieldPrefab, shieldShowcase);
            shieldIconClone.SetActive(true);
            shieldIconClone.transform.localPosition = Vector3.zero;
            shieldIconClone.transform.localScale = Vector3.one;
            PrepareIconClone(shieldIconClone);

            // Measured pose: the shield model faces its own -X, so a 90 degree yaw puts the painted face
            // (and the boss) at the camera, upright, point down.
            shieldIconClone.transform.localRotation = Quaternion.Euler(0f, 90f + 12f, 0f);
            shieldBaseLocalRot = shieldIconClone.transform.localRotation;

            Bounds sb = MeasureBounds(shieldIconClone);
            shieldCenterWorld = sb.center;
            float halfExtent = Mathf.Max(0.22f, Mathf.Max(sb.extents.x, sb.extents.y));
            float dist = (halfExtent * 1.15f) / Mathf.Tan(shieldCam.fieldOfView * 0.5f * Mathf.Deg2Rad);

            shieldCam.transform.position = sb.center + new Vector3(0f, 0f, dist);
            shieldCam.transform.LookAt(sb.center);
            shieldCam.Render();
            if (ShieldStaticTexture != null) Graphics.CopyTexture(ShieldTexture, ShieldStaticTexture);
        }

        private void BuildWingsIconSnapshot()
        {
            if (wingsCam == null) return;

            // The hero wears the AsasInicial pair. The icon used to ask for "CosmicWings3D", which does
            // not exist in the project, so the ASA slot stayed empty. Build the icon from the same pair
            // the character uses and give it the same toon + ember look.
            GameObject wingsPrefab = Survival2D.Core.ArkonModels.Load("AsasInicial");
            if (wingsPrefab == null) return;

            if (wingsShowcase != null) Destroy(wingsShowcase.gameObject);

            var holder = new GameObject("WingsShowcase");
            holder.transform.SetParent(stageRoot.transform, false);
            holder.transform.localPosition = new Vector3(112f, 0f, 0f);
            wingsShowcase = holder.transform;

            var wLightGo = new GameObject("WingsKeyLight");
            wLightGo.transform.SetParent(wingsShowcase, false);
            wLightGo.transform.localPosition = new Vector3(0.9f, 1.4f, 2.4f);
            var wLight = wLightGo.AddComponent<Light>();
            wLight.type = LightType.Point;
            wLight.range = 12f;
            wLight.intensity = 8f;
            wLight.color = new Color(1f, 0.95f, 0.88f);

            // A cool rim from behind separates the near-black cosmic feathers from the dark slot.
            var rimGo = new GameObject("WingsRimLight");
            rimGo.transform.SetParent(wingsShowcase, false);
            rimGo.transform.localPosition = new Vector3(-1.1f, 1.1f, -1.9f);
            var rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Point;
            rim.range = 12f;
            rim.intensity = 9f;
            rim.color = new Color(0.50f, 0.62f, 1f);

            wingsIconClone = Instantiate(wingsPrefab, wingsShowcase);
            wingsIconClone.SetActive(true);
            wingsIconClone.transform.localPosition = Vector3.zero;
            wingsIconClone.transform.localScale = Vector3.one;

            // The GLB comes in its own units and may span along Z. Normalise it to roughly the size the
            // hero wears and turn the pair broadside to the icon camera, exactly like the character
            // attachment does - otherwise the icon shows the wings edge-on (a thin, invisible sliver).
            Bounds rawBounds = MeasureBounds(wingsIconClone);
            float rawSpan = Mathf.Max(rawBounds.size.x, Mathf.Max(rawBounds.size.y, rawBounds.size.z));
            if (rawSpan > 0.01f)
            {
                wingsIconClone.transform.localScale = Vector3.one * (2.3f / rawSpan);
            }
            if (rawBounds.size.z >= rawBounds.size.x)
            {
                wingsIconClone.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            }

            PrepareIconClone(wingsIconClone);

            // Same ember veins the hero has: mask painted from the wing texture, so only the red cracks
            // glow. The icon gets a little more boost because it is rendered tiny and unlit otherwise.
            var emberColor = new Color(2.0f, 0.28f, 0.09f, 1f);
            foreach (var wingRenderer in wingsIconClone.GetComponentsInChildren<Renderer>(true))
            {
                if (wingRenderer == null) continue;

                var mats = wingRenderer.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;

                    Material toon = BuildWingsIconMaterial(mats[m]);
                    if (toon == null) continue;

                    Survival2D.Core.EmissiveMask.Apply(toon, emberColor, 0.94f, 0.045f, 0.72f, 0.50f, 2.4f);
                    mats[m] = toon;
                }
                wingRenderer.sharedMaterials = mats;
            }

            // A wing pair is symmetric, so its own orientation is already the display pose; a slight
            // yaw keeps it from looking pasted flat.
            Quaternion iconOrientation = wingsIconClone.transform.localRotation;
            wingsBaseLocalRot = iconOrientation * Quaternion.Euler(0f, 12f, 0f);
            wingsIconClone.transform.localRotation = wingsBaseLocalRot;

            Bounds wb = MeasureBounds(wingsIconClone);
            wingsCenterWorld = wb.center;
            FitIconCamera(wingsCam, wb);

            wingsCam.Render();
            if (WingsStaticTexture != null) Graphics.CopyTexture(WingsTexture, WingsStaticTexture);
        }

        /// <summary>
        /// Toon version of a wing material for the inventory icon. The hero gets this conversion from
        /// CartoonStyleApplier at spawn; the icon is built from the raw prefab, so it has to ask for the
        /// same shader itself. Values are lifted a bit so the near-black feathers still read at 256px.
        /// </summary>
        private static Material BuildWingsIconMaterial(Material src)
        {
            Shader toon = Shader.Find("Survival2D/ComicToonURP");
            if (toon == null || src == null) return null;

            var mat = new Material(toon) { name = src.name + "_WingIcon" };

            Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : null;
            if (tex == null && src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");
            // The wings come straight out of the glTF importer, which keeps the albedo in
            // "baseColorTexture" instead of _BaseMap. Missing this is what made the icon render as a
            // flat white silhouette of a wing instead of the crimson cosmic feathers.
            if (tex == null && src.HasProperty("baseColorTexture")) tex = src.GetTexture("baseColorTexture");
            if (tex == null) tex = src.mainTexture;
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            Debug.Log("[WingsIcon] origem=" + src.name + " tex=" + (tex != null ? tex.name : "NULA"));

            Color baseColor = new Color(1.0f, 1.0f, 1.05f, 1f);
            if (src.HasProperty("baseColorFactor")) baseColor *= src.GetColor("baseColorFactor");
            else if (src.HasProperty("_BaseColor")) baseColor *= src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color")) baseColor *= src.GetColor("_Color");
            baseColor.a = 1f;
            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_ShadowColor", new Color(0.42f, 0.40f, 0.62f, 1f));
            mat.SetFloat("_RampThreshold", 0.32f);
            mat.SetFloat("_RampSmooth", 0.16f);
            mat.SetFloat("_SpecStrength", 0.40f);
            mat.SetFloat("_ColorLift", 0.12f);
            mat.SetFloat("_Saturation", 1.20f);
            mat.SetFloat("_OutlineWidth", 0.012f);
            mat.SetColor("_OutlineColor", new Color(0.03f, 0.02f, 0.03f, 1f));
            mat.EnableKeyword("_EMISSION");
            mat.SetShaderPassEnabled("SRPDefaultUnlit", true);
            return mat;
        }

        private void BuildElixirIconSnapshot()
        {
            if (elixirCam == null) return;

            GameObject elixirPrefab = Survival2D.Core.ArkonModels.Load("ElixirPower_Tripo");
            if (elixirPrefab == null) return;

            if (elixirShowcase != null) Destroy(elixirShowcase.gameObject);

            var holder = new GameObject("ElixirShowcase");
            holder.transform.SetParent(stageRoot.transform, false);
            holder.transform.localPosition = new Vector3(72f, 0f, 0f);
            elixirShowcase = holder.transform;

            var elLightGo = new GameObject("ElixirKeyLight");
            elLightGo.transform.SetParent(elixirShowcase, false);
            elLightGo.transform.localPosition = new Vector3(0.6f, 1.3f, 2.4f);
            var elLight = elLightGo.AddComponent<Light>();
            elLight.type = LightType.Point;
            elLight.range = 10f;
            elLight.intensity = 13f;
            elLight.color = new Color(0.55f, 0.85f, 1f);

            elixirIconClone = Instantiate(elixirPrefab, elixirShowcase);
            elixirIconClone.SetActive(true);
            elixirIconClone.transform.localPosition = Vector3.zero;
            elixirBaseLocalRot = Quaternion.Euler(12f, -24f, 0f);
            elixirIconClone.transform.localRotation = elixirBaseLocalRot;
            elixirIconClone.transform.localScale = Vector3.one;

            PrepareIconClone(elixirIconClone, 0.003f);

            foreach (var r in elixirIconClone.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (var m in r.materials)
                {
                    if (m == null) continue;
                    Color blueCol = new Color(0.42f, 0.78f, 1f, 1f);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", blueCol);
                    if (m.HasProperty("_Color")) m.SetColor("_Color", blueCol);
                    if (m.HasProperty("baseColorFactor")) m.SetColor("baseColorFactor", blueCol);
                }
            }

            Bounds eb = MeasureBounds(elixirIconClone);
            elixirCenterWorld = eb.center;
            float halfExtent = Mathf.Max(0.02f, Mathf.Max(eb.extents.x, eb.extents.y));
            float dist = (halfExtent * 1.25f) / Mathf.Tan(elixirCam.fieldOfView * 0.5f * Mathf.Deg2Rad);

            elixirCam.transform.position = eb.center + new Vector3(0f, 0f, dist);
            elixirCam.transform.LookAt(eb.center);
            elixirCam.Render();
            if (ElixirStaticTexture != null) Graphics.CopyTexture(ElixirTexture, ElixirStaticTexture);
        }

        private void BuildHealthPotionIconSnapshot()
        {
            if (healthPotionCam == null) return;

            GameObject potPrefab = Survival2D.Core.ArkonModels.Load("ElixirPower_Tripo");
            if (potPrefab == null) return;

            if (healthPotionShowcase != null) Destroy(healthPotionShowcase.gameObject);

            var holder = new GameObject("HealthPotionShowcase");
            holder.transform.SetParent(stageRoot.transform, false);
            holder.transform.localPosition = new Vector3(96f, 0f, 0f);
            healthPotionShowcase = holder.transform;

            var hpLightGo = new GameObject("HealthPotionKeyLight");
            hpLightGo.transform.SetParent(healthPotionShowcase, false);
            hpLightGo.transform.localPosition = new Vector3(0.6f, 1.3f, 2.4f);
            var hpLight = hpLightGo.AddComponent<Light>();
            hpLight.type = LightType.Point;
            hpLight.range = 10f;
            hpLight.intensity = 13f;
            hpLight.color = new Color(1f, 0.35f, 0.35f);

            healthPotionIconClone = Instantiate(potPrefab, healthPotionShowcase);
            healthPotionIconClone.SetActive(true);
            healthPotionIconClone.transform.localPosition = Vector3.zero;
            healthPotionBaseLocalRot = Quaternion.Euler(12f, -24f, 0f);
            healthPotionIconClone.transform.localRotation = healthPotionBaseLocalRot;
            healthPotionIconClone.transform.localScale = Vector3.one;

            PrepareIconClone(healthPotionIconClone, 0.003f);

            foreach (var r in healthPotionIconClone.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (var m in r.materials)
                {
                    if (m == null) continue;
                    Color redCol = new Color(1f, 0.22f, 0.24f, 1f);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", redCol);
                    if (m.HasProperty("_Color")) m.SetColor("_Color", redCol);
                    if (m.HasProperty("baseColorFactor")) m.SetColor("baseColorFactor", redCol);
                }
            }

            Bounds hb = MeasureBounds(healthPotionIconClone);
            healthPotionCenterWorld = hb.center;
            float halfExtent = Mathf.Max(0.02f, Mathf.Max(hb.extents.x, hb.extents.y));
            float dist = (halfExtent * 1.25f) / Mathf.Tan(healthPotionCam.fieldOfView * 0.5f * Mathf.Deg2Rad);

            healthPotionCam.transform.position = hb.center + new Vector3(0f, 0f, dist);
            healthPotionCam.transform.LookAt(hb.center);
            healthPotionCam.Render();
            if (HealthPotionStaticTexture != null) Graphics.CopyTexture(HealthPotionTexture, HealthPotionStaticTexture);
        }

        public void SetSwordHoverSpin(bool hovering)
        {
            if (isSwordHoverSpinning == hovering) return;
            isSwordHoverSpinning = hovering;
            if (!hovering && swordIconClone != null && swordCam != null)
            {
                swordIconClone.transform.localPosition = Vector3.zero;
                swordIconClone.transform.localRotation = swordBaseLocalRot;
                swordCam.Render();
            }
        }

        public void SetShieldHoverSpin(bool hovering)
        {
            if (isShieldHoverSpinning == hovering) return;
            isShieldHoverSpinning = hovering;
            if (!hovering && shieldIconClone != null && shieldCam != null)
            {
                shieldIconClone.transform.localPosition = Vector3.zero;
                shieldIconClone.transform.localRotation = shieldBaseLocalRot;
                shieldCam.Render();
            }
        }

        public void SetWingsHoverSpin(bool hovering)
        {
            if (isWingsHoverSpinning == hovering) return;
            isWingsHoverSpinning = hovering;
            if (!hovering && wingsIconClone != null && wingsCam != null)
            {
                wingsIconClone.transform.localPosition = Vector3.zero;
                wingsIconClone.transform.localRotation = wingsBaseLocalRot;
                wingsCam.Render();
            }
        }

        public void SetElixirHoverSpin(bool hovering)
        {
            if (isElixirHoverSpinning == hovering) return;
            isElixirHoverSpinning = hovering;
            if (!hovering && elixirIconClone != null && elixirCam != null)
            {
                elixirIconClone.transform.localPosition = Vector3.zero;
                elixirIconClone.transform.localRotation = elixirBaseLocalRot;
                elixirCam.Render();
            }
        }

        public void SetHealthPotionHoverSpin(bool hovering)
        {
            if (isHealthPotionHoverSpinning == hovering) return;
            isHealthPotionHoverSpinning = hovering;
            if (!hovering && healthPotionIconClone != null && healthPotionCam != null)
            {
                healthPotionIconClone.transform.localPosition = Vector3.zero;
                healthPotionIconClone.transform.localRotation = healthPotionBaseLocalRot;
                healthPotionCam.Render();
            }
        }

        private void Update()
        {
            bool invOpen = Survival2D.Inventory.InventoryUIController.Instance != null &&
                           Survival2D.Inventory.InventoryUIController.Instance.IsOpen;
            // In the lobby the inventory is closed, so without LivePreview the hero camera
            // and the Animator would stay off and the preview would look frozen.
            bool previewActive = invOpen || LivePreview;
            if (heroCam != null && heroCam.enabled != previewActive)
            {
                heroCam.enabled = previewActive;
            }
            if (cloneAnim != null && cloneAnim.enabled != previewActive)
            {
                cloneAnim.enabled = previewActive;
            }

            // Selection spotlight fade-in/out (unscaled time: the lobby runs with timeScale 0).
            if (selectionSpot != null)
            {
                selectionGlow = Mathf.MoveTowards(selectionGlow, selectionGlowTarget ? 1f : 0f, Time.unscaledDeltaTime * 2.5f);
                float pulse = 1f + Mathf.Sin(Time.unscaledTime * 2f) * 0.05f;
                selectionSpot.intensity = selectionGlow * 30f * pulse;
            }

            if (breathingEnabled)
            {
                breathTime += Time.unscaledDeltaTime;
            }

            if (!invOpen) return;

            if (isSwordHoverSpinning && swordIconClone != null && swordCam != null)
            {
                swordIconClone.transform.RotateAround(swordCenterWorld, Vector3.up, Time.unscaledDeltaTime * 55f);
                swordCam.Render();
            }
            if (isShieldHoverSpinning && shieldIconClone != null && shieldCam != null)
            {
                shieldIconClone.transform.RotateAround(shieldCenterWorld, Vector3.up, Time.unscaledDeltaTime * 55f);
                shieldCam.Render();
            }
            if (isWingsHoverSpinning && wingsIconClone != null && wingsCam != null)
            {
                wingsIconClone.transform.RotateAround(wingsCenterWorld, Vector3.up, Time.unscaledDeltaTime * 55f);
                wingsCam.Render();
            }
            if (isElixirHoverSpinning && elixirIconClone != null && elixirCam != null)
            {
                elixirIconClone.transform.RotateAround(elixirCenterWorld, Vector3.up, Time.unscaledDeltaTime * 55f);
                elixirCam.Render();
            }
            if (isHealthPotionHoverSpinning && healthPotionIconClone != null && healthPotionCam != null)
            {
                healthPotionIconClone.transform.RotateAround(healthPotionCenterWorld, Vector3.up, Time.unscaledDeltaTime * 55f);
                healthPotionCam.Render();
            }
        }

        private void LateUpdate()
        {
            ApplyBreathing();
            OrientCloneShield();

            if (Survival2D.Inventory.InventoryUIController.Instance == null ||
                !Survival2D.Inventory.InventoryUIController.Instance.IsOpen)
            {
                return;
            }
            GroundCloneFeet();
        }

        /// <summary>
        /// Subtle breathing layered on top of the Animator (runs after it every frame):
        /// the chest rises and falls, ~3.6 s per breath. Only active while the hero is selected.
        /// </summary>
        private void ApplyBreathing()
        {
            if (!breathingEnabled || cloneAnim == null || heroClone == null) return;

            float breath = Mathf.Sin(breathTime * (Mathf.PI * 2f / 3.6f));
            float breatheIn = breath * 0.5f + 0.5f; // 0..1

            if (spineBone == null)
            {
                spineBone = cloneAnim.GetBoneTransform(HumanBodyBones.Spine);
            }
            if (chestBone == null)
            {
                chestBone = cloneAnim.GetBoneTransform(HumanBodyBones.Chest);
                if (chestBone != null && !chestBaseScaleCached)
                {
                    chestBaseScale = chestBone.localScale;
                    chestBaseScaleCached = true;
                }
            }

            if (spineBone != null)
            {
                spineBone.localRotation *= Quaternion.Euler(breath * 1.4f, 0f, 0f);
            }
            if (chestBone != null)
            {
                float expand = 1f + breatheIn * 0.02f;
                chestBone.localScale = new Vector3(
                    chestBaseScale.x * expand,
                    chestBaseScale.y * (1f + breatheIn * 0.012f),
                    chestBaseScale.z * expand);
            }
        }

        /// <summary>
        /// Finds the shield pivot in the hero clone and works out the shield's face normal in
        /// pivot space, using the same thinnest-axis rule as CartoonStyleApplier.AttachHeroShield.
        /// The face normal is mirrored across the YZ plane because glTFast 4+ inverts the X axis
        /// when converting glTF to Unity space, so the decorated face sits on the opposite side
        /// of the thinnest axis (same reason the sword needed its 180Â° flip).
        /// </summary>
        private void CacheCloneShield()
        {
            cloneShieldPivot = null;
            cloneShieldChest = null;
            cloneShieldLeftLowerArm = null;
            cloneShieldLeftHand = null;
            if (heroClone == null || cloneAnim == null || !cloneAnim.isHuman) return;

            foreach (Transform t in heroClone.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "ShieldAttachPivot") { cloneShieldPivot = t; break; }
            }
            if (cloneShieldPivot == null) return;

            cloneShieldChest = cloneAnim.GetBoneTransform(HumanBodyBones.Chest);
            cloneShieldLeftLowerArm = cloneAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            cloneShieldLeftHand = cloneAnim.GetBoneTransform(HumanBodyBones.LeftHand);

            Vector3 meshSize = Vector3.zero;
            var mf = cloneShieldPivot.GetComponentInChildren<MeshFilter>(true);
            if (mf != null && mf.sharedMesh != null)
            {
                meshSize = mf.sharedMesh.bounds.size;
            }
            else
            {
                var smr = cloneShieldPivot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr != null && smr.sharedMesh != null) meshSize = smr.sharedMesh.bounds.size;
            }
            if (meshSize == Vector3.zero) return;

            Vector3 axisNormal = Vector3.forward;
            if (meshSize.x <= meshSize.y && meshSize.x <= meshSize.z) axisNormal = Vector3.right;
            else if (meshSize.y <= meshSize.x && meshSize.y <= meshSize.z) axisNormal = Vector3.up;

            Vector3 axisUp = Vector3.up;
            if (axisNormal == Vector3.up)
            {
                axisUp = meshSize.z >= meshSize.x ? Vector3.forward : Vector3.right;
            }
            else if (meshSize.z > meshSize.y && axisNormal != Vector3.forward)
            {
                axisUp = Vector3.forward;
            }
            else if (meshSize.x > meshSize.y && axisNormal != Vector3.right)
            {
                axisUp = Vector3.right;
            }

            cloneShieldNormal = new Vector3(-axisNormal.x, axisNormal.y, axisNormal.z);
            cloneShieldUp = axisUp;
        }

        /// <summary>
        /// Keeps the clone's shield facing outward from the body (same pose as in-game), so the
        /// decorated face shows in the lobby / inventory preview instead of the back of the shield.
        /// </summary>
        private void OrientCloneShield()
        {
            if (cloneShieldPivot == null || cloneAnim == null || heroClone == null) return;

            Transform bodyOrigin = cloneShieldChest != null ? cloneShieldChest : heroClone.transform;
            Vector3 armMid = cloneShieldPivot.position;
            if (cloneShieldLeftLowerArm != null && cloneShieldLeftHand != null)
            {
                armMid = Vector3.Lerp(cloneShieldLeftLowerArm.position, cloneShieldLeftHand.position, 0.58f);
            }
            else if (cloneShieldLeftLowerArm != null)
            {
                armMid = cloneShieldLeftLowerArm.position;
            }

            Vector3 radialOut = armMid - bodyOrigin.position;
            radialOut.y = 0f;
            Vector3 pFwd = heroClone.transform.forward;
            Vector3 pUp = heroClone.transform.up;
            Vector3 outDir = radialOut.sqrMagnitude > 0.001f ? radialOut.normalized : -heroClone.transform.right;
            Vector3 shieldOutNormal = (outDir * 0.78f + pFwd * 0.22f).normalized;

            Quaternion localFrame = Quaternion.LookRotation(cloneShieldNormal, cloneShieldUp);
            Quaternion worldFrame = Quaternion.LookRotation(shieldOutNormal, pUp);
            cloneShieldPivot.rotation = worldFrame * Quaternion.Inverse(localFrame);
            cloneShieldPivot.position = armMid + shieldOutNormal * 0.08f;
        }

        public void PlayState(string stateName)
        {
            if (cloneAnim == null || string.IsNullOrEmpty(stateName)) return;
            int hash = Animator.StringToHash(stateName);
            if (cloneAnim.HasState(0, hash))
            {
                cloneAnim.Play(hash, 0, 0f);
            }
            else
            {
                cloneAnim.Play("Idle", 0, 0f);
            }
        }

        /// <summary>Turns the selection spotlight and the breathing motion on or off (lobby selection).</summary>
        public void SetSelected(bool selected)
        {
            selectionGlowTarget = selected;
            breathingEnabled = selected;
            if (!selected)
            {
                breathTime = 0f;
                if (chestBone != null)
                {
                    chestBone.localScale = chestBaseScale;
                }
            }
        }

        public void SetSwordEquipped(bool equipped)
        {
            if (playerSwordPivot != null)
            {
                playerSwordPivot.gameObject.SetActive(equipped);
            }
            if (heroSwordPivot != null)
            {
                heroSwordPivot.gameObject.SetActive(equipped);
            }
        }

        public bool IsSwordEquipped()
        {
            if (playerSwordPivot != null) return playerSwordPivot.gameObject.activeSelf;
            return true;
        }

        public void RotatePreview(float deltaYaw)
        {
            if (heroClone != null)
            {
                heroClone.transform.Rotate(Vector3.up, deltaYaw, Space.World);
            }
        }

        private static Transform FindSwordPivot(Transform root)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "SwordAttachPivot") return t;
            }
            return null;
        }

        private void OnDestroy()
        {
            if (HeroTexture != null)
            {
                HeroTexture.Release();
                Destroy(HeroTexture);
            }
            if (SwordTexture != null)
            {
                SwordTexture.Release();
                Destroy(SwordTexture);
            }
            if (SwordStaticTexture != null)
            {
                SwordStaticTexture.Release();
                Destroy(SwordStaticTexture);
            }
            if (ShieldTexture != null)
            {
                ShieldTexture.Release();
                Destroy(ShieldTexture);
            }
            if (ShieldStaticTexture != null)
            {
                ShieldStaticTexture.Release();
                Destroy(ShieldStaticTexture);
            }
            if (WingsTexture != null)
            {
                WingsTexture.Release();
                Destroy(WingsTexture);
            }
            if (WingsStaticTexture != null)
            {
                WingsStaticTexture.Release();
                Destroy(WingsStaticTexture);
            }
        }
    }
}
