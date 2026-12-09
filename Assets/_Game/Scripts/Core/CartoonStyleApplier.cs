using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Survival2D.Enemies;

namespace Survival2D.Core
{
    /// <summary>
    /// Applies a unified cartoon cel-shaded look (Survival2D/ComicToonURP with crisp ink outlines)
    /// to the Player, all Monsters, Houses, and Trees, and places a soft round shadow under the Player's feet.
    /// </summary>
    public class CartoonStyleApplier : MonoBehaviour
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int GltfTexId = Shader.PropertyToID("baseColorTexture");

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int GltfColorId = Shader.PropertyToID("baseColorFactor");

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int GltfEmissiveId = Shader.PropertyToID("emissiveFactor");

        private static readonly int ShadowColorId = Shader.PropertyToID("_ShadowColor");
        private static readonly int RampThresholdId = Shader.PropertyToID("_RampThreshold");
        private static readonly int RampSmoothId = Shader.PropertyToID("_RampSmooth");
        private static readonly int SpecStrengthId = Shader.PropertyToID("_SpecStrength");
        private static readonly int ColorLiftId = Shader.PropertyToID("_ColorLift");
        private static readonly int SaturationId = Shader.PropertyToID("_Saturation");
        private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");
        private static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");

        private static readonly int WingFlutterId = Shader.PropertyToID("_WingFlutter");
        private static readonly int WingFlutterSpeedId = Shader.PropertyToID("_WingFlutterSpeed");
        private static readonly int WingFlutterFreqId = Shader.PropertyToID("_WingFlutterFreq");
        private static readonly int WingSpanId = Shader.PropertyToID("_WingSpan");
        private static readonly int WingTipTopId = Shader.PropertyToID("_WingTipTop");
        private static readonly int WingTipHeightId = Shader.PropertyToID("_WingTipHeight");

        private Shader comicToonShader;
        private Material shadowMat;
        private Material playerCircleMat;
        private Material lampCoreMat;
        private Material lampHaloMat;
        private Material lampGroundPoolMat;
        private Transform playerTransform;
        private Transform playerShadow;
        private Transform playerGroundCircle;
        private readonly HashSet<GameObject> stylizedObjects = new HashSet<GameObject>();
        private readonly List<Transform> lampHalos = new List<Transform>();
        private readonly Dictionary<string, Material> toonMatCache = new Dictionary<string, Material>();
        private static readonly Dictionary<Mesh, Mesh> simplifiedMeshCache = new Dictionary<Mesh, Mesh>();
        private float rescanTimer = 1.5f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            if (FindAnyObjectByType<CartoonStyleApplier>() != null) return;
            var go = new GameObject("CartoonStyleApplier");
            DontDestroyOnLoad(go);
            go.AddComponent<CartoonStyleApplier>();
        }

        private void Start()
        {
            OptimizeForHighFps();
            comicToonShader = Shader.Find("Survival2D/ComicToonURP");
            RenderSettings.ambientSkyColor = new Color(0.54f, 0.60f, 0.76f);
            CreateRoundShadowMaterial();
            ApplyToAllSceneEntities();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            stylizedObjects.Clear();
            lampHalos.Clear();
            playerTransform = null;
            rescanTimer = 1.0f;

            OptimizeForHighFps();
            if (comicToonShader == null) comicToonShader = Shader.Find("Survival2D/ComicToonURP");
            RenderSettings.ambientSkyColor = new Color(0.54f, 0.60f, 0.76f);
            if (shadowMat == null) CreateRoundShadowMaterial();
            ApplyToAllSceneEntities();
        }

        private static void OptimizeForHighFps()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            QualitySettings.antiAliasing = 2;
            QualitySettings.shadows = UnityEngine.ShadowQuality.All;
            QualitySettings.shadowResolution = UnityEngine.ShadowResolution.Medium;
            QualitySettings.shadowCascades = 1;
            QualitySettings.shadowDistance = 28f;
            QualitySettings.pixelLightCount = 2;
            QualitySettings.asyncUploadTimeSlice = 4;
            QualitySettings.asyncUploadBufferSize = 32;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.msaaSampleCount = 2;
                urp.shadowCascadeCount = 1;
                urp.shadowDistance = 28f;
                // Nada neste projeto amostra _CameraDepthTexture/_CameraOpaqueTexture, e liga-los
                // forca um passo de geometria inteiro (DepthOnly) + copia de tela por frame.
                urp.supportsCameraDepthTexture = false;
                urp.supportsCameraOpaqueTexture = false;
                urp.maxAdditionalLightsCount = 4;
            }
        }

        private void Update()
        {
            rescanTimer -= Time.deltaTime;
            if (rescanTimer <= 0f)
            {
                rescanTimer = 3.5f;
                ApplyToEnemies();
                if (playerTransform != null)
                {
                    int pLayer = LayerMask.NameToLayer("Player");
                    int targetLayer = pLayer >= 0 ? pLayer : CharacterOcclusionSilhouette.PlayerLayerIndex;
                    if (playerTransform.gameObject.layer != targetLayer)
                    {
                        playerTransform.gameObject.layer = targetLayer;
                    }
                    EnableCharacterOcclusionStencil(playerTransform.gameObject);
                }
            }
        }

        private void LateUpdate()
        {
            if (playerTransform == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null)
                {
                    playerTransform = p.transform;
                    EnsureRoundShadow(playerTransform, "PlayerRoundShadow", 1.65f, ref playerShadow);
                    EnsurePlayerGroundCircle();
                }
            }

            if (playerTransform != null && playerShadow != null)
            {
                Vector3 pos = playerTransform.position;
                float groundY = pos.y;
                if (Physics.Raycast(pos + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!hit.collider.CompareTag("Player")) groundY = hit.point.y;
                }
                playerShadow.position = new Vector3(pos.x, groundY + 0.035f, pos.z);
                if (playerGroundCircle != null)
                {
                    playerGroundCircle.Rotate(0f, 0f, -52f * Time.deltaTime, Space.Self);
                }
            }

            if (lampHalos.Count > 0)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Quaternion camRot = cam.transform.rotation;
                    for (int i = lampHalos.Count - 1; i >= 0; i--)
                    {
                        if (lampHalos[i] == null)
                        {
                            lampHalos.RemoveAt(i);
                            continue;
                        }
                        lampHalos[i].rotation = camRot;
                    }
                }
            }
        }

        private void ApplyToAllSceneEntities()
        {
            // 1. Player + Round Shadow
            var player = GameObject.FindGameObjectWithTag("Player");
            if (player != null)
            {
                playerTransform = player.transform;
                int pLayer = LayerMask.NameToLayer("Player");
                player.layer = pLayer >= 0 ? pLayer : CharacterOcclusionSilhouette.PlayerLayerIndex;
                EnsureRoundShadow(playerTransform, "PlayerRoundShadow", 1.65f, ref playerShadow);
                EnsurePlayerGroundCircle();
                foreach (var occ in player.GetComponentsInChildren<CharacterOcclusionSilhouette>(true))
                {
                    Destroy(occ);
                }
                AttachHeroSword(player);
                RestoreOriginalOpaqueLit(player);
                StylizeHierarchy(player, colorTint: new Color(1.38f, 1.24f, 1.12f, 1f), saturation: 1.85f, outlineWidth: 0.024f, rampSmooth: 0.015f);
                ApplyVibrantPlayerCartoonParams(player);
                AttachHeroShield(player);
                AttachHeroWings(player);
                AttachHeroGarmentFlutter(player);
                EnableCharacterOcclusionStencil(player);
            }

            // 2. All Monsters
            ApplyToEnemies();

            // 3. Unify outer ground with the stone tile texture, build elevated 3D plaza + 4 stairs, walls, and grass
            UnifyGroundToStoneTiles();
            BuildElevatedPlazaAndStairs();
            ReplaceBraziersWithLampPosts();
            ReplacePlazaCratesWithTripoModel();
            ReplacePlazaBenchesWithTripoModel();
            ReplaceWallsWithMuroBaixo();
            EnsureCityMoatWater();
            OrganizeVillageHouses();
            ApplyRoadBrickTextureAndHousePaths();
            var oldLake = GameObject.Find("VillageLake_Root");
            if (oldLake != null) Destroy(oldLake);
            EnsureRuntimeGrassNearTrees();
            ScatterCartoonRocksOnGrass();
            EnsureBosqueAureliaMap();
            ShrinkAmbientParticles();

            // 4. All Houses, Trees, Walls & Grounds (Unified colorful hand-drawn cartoon look)
            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null) continue;
                string n = t.name;
                if (n.StartsWith("MedievalHouse") || n.StartsWith("OuterHouse") || n.StartsWith("BackdropHouse") || n.Contains("CartoonHouse"))
                {
                    StylizeHierarchy(t.gameObject, colorTint: new Color(1.24f, 1.12f, 0.96f, 1f), saturation: 1.68f, outlineWidth: 0.028f, rampSmooth: 0.022f);
                }
                else if (n.StartsWith("MedievalTree") || n.StartsWith("OuterTree") || n.Contains("CartoonTree"))
                {
                    StylizeHierarchy(t.gameObject, colorTint: new Color(1.18f, 1.16f, 0.96f, 1f), saturation: 1.65f, outlineWidth: 0.026f, rampSmooth: 0.022f);
                }
                else if (n.StartsWith("CourtyardWall_") || n.StartsWith("CastleWall_") || n.StartsWith("Wall_"))
                {
                    StylizeHierarchy(t.gameObject, colorTint: new Color(1.16f, 1.10f, 1.06f, 1f), saturation: 1.58f, outlineWidth: 0.020f, rampSmooth: 0.022f);
                }
                else if (n == "VillageMeadow" || n == "BackdropBase")
                {
                    StylizeHierarchy(t.gameObject, colorTint: new Color(1.0f, 1.0f, 1.0f, 1f), saturation: 1.0f, outlineWidth: 0f, rampSmooth: 0.025f);
                    var r = t.GetComponent<Renderer>();
                    if (r != null)
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        foreach (var gm in r.sharedMaterials)
                        {
                            if (gm == null) continue;
                            if (gm.HasProperty(BaseMapId)) gm.SetTexture(BaseMapId, Texture2D.whiteTexture);
                            gm.mainTexture = Texture2D.whiteTexture;
                            if (gm.HasProperty(BaseColorId)) gm.SetColor(BaseColorId, new Color(0.58f, 0.52f, 0.16f, 1f));
                            if (gm.HasProperty(ColorLiftId)) gm.SetFloat(ColorLiftId, 0f);
                        }
                    }
                }
                else if (n.StartsWith("StonePath_") || n == "DungeonFloor" || n == "ArenaFloor")
                {
                    StylizeHierarchy(t.gameObject, colorTint: new Color(1.12f, 1.12f, 1.08f, 1f), saturation: 1.55f, outlineWidth: 0f, rampSmooth: 0.025f);
                    var r = t.GetComponent<Renderer>();
                    if (r != null) r.shadowCastingMode = ShadowCastingMode.Off;
                }
            }

            // 5. Everything past the four bridges is gone: no houses, trees, monsters or ground out there.
            ClearExteriorBeyondBridges();
        }

        /// <summary>
        /// Deletes the scenery and monsters that sit outside the four gates/bridges and blacks out the
        /// camera so the world ends at the bridge tips. The plaza, walls, gates and bridges stay.
        /// </summary>
        private void ClearExteriorBeyondBridges()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            // Keep box: the whole city, from the central plaza out to the four gates. Everything past the
            // gates is wilderness and goes away; the gates and bridges are exempted by name in
            // PruneOutside so the world visibly ends at the bridge tips.
            float cityHalf = SafeZone.CityGateHalfExtent + 1.5f;
            var keep = new Bounds(new Vector3(0f, 0f, 0f), new Vector3(cityHalf * 2f, 30f, cityHalf * 2f));

            // The map's own backdrop ground (110x110) is what made the wilderness visible, so it goes.
            // VillageMeadow stays: it is the city floor the grass, lamps and paths sit on.
            string[] exteriorGround = { "Ground", "DungeonFloor", "ArenaFloor", "BackdropBase", "VillageLake_Root", "VillageLake", "MapaBosque_Root", "MapaBosque" };
            for (int i = 0; i < exteriorGround.Length; i++)
            {
                GameObject go = GameObject.Find(exteriorGround[i]);
                if (go != null) Destroy(go);
            }

            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                PruneOutside(roots[i].transform, keep);
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.008f, 0.009f, 0.014f, 1f);
            }
        }

        private void PruneOutside(Transform t, Bounds keep)
        {
            if (t == null || t.gameObject == null) return;
            if (IsProtectedTransform(t)) return;

            // Bridges and gates survive wherever they are: the world ends exactly at their tips.
            string name = t.name;
            if (name.Contains("Ponte") || name.Contains("Portao")) return;

            if (TryGetSubtreeBounds(t, out Bounds bounds))
            {
                // Anything whose own centre sits past the walls is gone, even if its box still touches
                // the wall line - that is the grass belt and the stone paths that used to hug the
                // courtyard and showed as scenery in the dark.
                var centre = new Vector3(bounds.center.x, keep.center.y, bounds.center.z);
                if (!keep.Contains(centre))
                {
                    Destroy(t.gameObject);
                    return;
                }
            }

            for (int i = t.childCount - 1; i >= 0; i--)
            {
                PruneOutside(t.GetChild(i), keep);
            }
        }

        private static bool IsProtectedTransform(Transform t)
        {
            if (t.CompareTag("Player") || t.CompareTag("MainCamera")) return true;
            if (t.GetComponent<Camera>() != null || t.GetComponent<Canvas>() != null) return true;
            if (t.GetComponent<CartoonStyleApplier>() != null) return true;
            if (t.GetComponentInChildren<Camera>(true) != null) return true;

            var player = GameObject.FindGameObjectWithTag("Player");
            if (player != null && (t == player.transform || t.IsChildOf(player.transform))) return true;
            return false;
        }

        /// <summary>Bounds of everything renderable/collidable below the transform, in world space.</summary>
        private static bool TryGetSubtreeBounds(Transform t, out Bounds bounds)
        {
            bool has = false;
            bounds = new Bounds(t.position, Vector3.zero);

            foreach (var r in t.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || !r.enabled) continue;
                if (!has) { bounds = r.bounds; has = true; }
                else bounds.Encapsulate(r.bounds);
            }
            foreach (var c in t.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || !c.enabled) continue;
                if (!has) { bounds = c.bounds; has = true; }
                else bounds.Encapsulate(c.bounds);
            }
            return has;
        }

        private void UnifyGroundToStoneTiles()
        {
            var plazaFloor = GameObject.Find("CentralPlazaFloor");
            if (plazaFloor == null) plazaFloor = GameObject.Find("StonePath_North");
            if (plazaFloor == null) return;

            var plazaRend = plazaFloor.GetComponent<Renderer>();
            if (plazaRend == null || plazaRend.sharedMaterial == null) return;

            Material plazaMat = plazaRend.sharedMaterial;
            Texture stoneTex = plazaMat.HasProperty(BaseMapId) ? plazaMat.GetTexture(BaseMapId) : plazaMat.mainTexture;
            if (stoneTex == null) return;

            string[] groundNames = { "DungeonFloor", "ArenaFloor", "Ground" };
            for (int i = 0; i < groundNames.Length; i++)
            {
                var groundObj = GameObject.Find(groundNames[i]);
                if (groundObj == null) continue;

                var rend = groundObj.GetComponent<Renderer>();
                if (rend == null) continue;

                Material newMat = new Material(plazaMat);
                newMat.name = groundNames[i] + "_StoneTiles";
                if (newMat.HasProperty(BaseMapId)) newMat.SetTexture(BaseMapId, stoneTex);
                newMat.mainTexture = stoneTex;
                if (newMat.HasProperty(BaseColorId)) newMat.SetColor(BaseColorId, new Color(0.88f, 0.90f, 0.96f, 1f));

                // Match tile density to CentralPlazaFloor (20m = 6 tiles)
                float sx = groundObj.transform.lossyScale.x;
                float sy = groundObj.transform.lossyScale.y;
                float tileScaleX = Mathf.Max(1f, Mathf.Round(sx * 0.3f));
                float tileScaleY = Mathf.Max(1f, Mathf.Round(sy * 0.3f));
                newMat.mainTextureScale = new Vector2(tileScaleX, tileScaleY);

                rend.sharedMaterial = newMat;
            }
        }

        private void BuildElevatedPlazaAndStairs()
        {
            const float plazaHeight = 0.24f;
            if (GameObject.Find("ElevatedPlazaRoot") != null) return;

            GameObject floorPrefab = Survival2D.Core.ArkonModels.Load("PlazaFloor_Tripo");
            if (floorPrefab == null) return;

            var root = new GameObject("ElevatedPlazaRoot");

            // 1. Hide old flat CentralPlazaFloor quad
            var oldFloor = GameObject.Find("CentralPlazaFloor");
            if (oldFloor != null) oldFloor.SetActive(false);

            // 2. Measure and spawn elevated 20.6x20.6 plaza floor with top at y = plazaHeight
            Bounds fb = MeasureBounds(floorPrefab);
            GameObject floorInst = Instantiate(floorPrefab, root.transform);
            floorInst.name = "ElevatedPlazaFloor_3D";
            float sx = 20.6f / Mathf.Max(0.1f, fb.size.x);
            float sz = 20.6f / Mathf.Max(0.1f, fb.size.z);
            float sy = plazaHeight / Mathf.Max(0.1f, fb.size.y);
            floorInst.transform.localScale = new Vector3(sx, sy, sz);
            floorInst.transform.position = new Vector3(
                -fb.center.x * sx,
                plazaHeight - fb.max.y * sy,
                -fb.center.z * sz
            );
            StylizeHierarchy(floorInst, Color.white, 1.35f, 0.012f, 0.05f);

            float floorTopY = plazaHeight;
            if (TryMeasureWorldRendererBounds(floorInst, out Bounds actualFloorBounds))
            {
                floorTopY = actualFloorBounds.max.y;
            }
            else
            {
                actualFloorBounds = new Bounds(new Vector3(0f, plazaHeight * 0.5f, 0f), new Vector3(20.6f, plazaHeight, 20.6f));
            }

            foreach (var col in floorInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
            var floorCol = floorInst.AddComponent<BoxCollider>();
            floorCol.center = floorInst.transform.InverseTransformPoint(actualFloorBounds.center);
            floorCol.size = new Vector3(
                actualFloorBounds.size.x / Mathf.Max(0.001f, sx),
                actualFloorBounds.size.y / Mathf.Max(0.001f, sy),
                actualFloorBounds.size.z / Mathf.Max(0.001f, sz)
            );

            // 3. Elevate all CentralPlaza props (walls, braziers, crates, benches, magic circle) above the floor
            var plazaObj = GameObject.Find("CentralPlaza");
            if (plazaObj != null)
            {
                Vector3 p = plazaObj.transform.position;
                plazaObj.transform.position = new Vector3(p.x, floorTopY + 0.02f, p.z);

                for (int i = 0; i < plazaObj.transform.childCount; i++)
                {
                    Transform child = plazaObj.transform.GetChild(i);
                    if (child == null) continue;
                    if (TryMeasureWorldRendererBounds(child.gameObject, out Bounds childBounds) && childBounds.min.y < floorTopY + 0.01f)
                    {
                        child.position += Vector3.up * ((floorTopY + 0.01f) - childBounds.min.y);
                    }
                }
            }

            // 4. Elevate Player if starting inside the safe plaza
            if (playerTransform != null && SafeZone.IsInsideSafePlaza(playerTransform.position, 0.2f))
            {
                playerTransform.position = new Vector3(playerTransform.position.x, floorTopY + 0.08f, playerTransform.position.z);
            }

            // 5. Build 4 stone staircases with the exact same texture/material as the plaza floor
            BuildMatchingPlazaStairs(root.transform, floorInst, floorTopY);
        }

        private static void BuildMatchingPlazaStairs(Transform parent, GameObject floorInst, float floorTopY)
        {
            Renderer floorRend = floorInst != null ? floorInst.GetComponentInChildren<Renderer>() : null;
            Material stairMat = floorRend != null && floorRend.sharedMaterial != null
                ? new Material(floorRend.sharedMaterial)
                : null;
            if (stairMat != null)
            {
                stairMat.name = "Mat_PlazaMatchingStairs";
                stairMat.mainTextureScale = new Vector2(2.4f, 0.45f);
                if (stairMat.HasProperty(BaseMapId))
                {
                    stairMat.SetTextureScale(BaseMapId, new Vector2(2.4f, 0.45f));
                }
            }

            const float stairWidth = 8.6f;
            const float stepDepth = 0.60f;
            float[] stepHeightRatios = { 0.80f, 0.52f, 0.25f };
            float[] stepZCenters = { 0.25f, 0.85f, 1.45f };

            (string name, Vector3 pos, float yaw)[] gateways =
            {
                ("PlazaStoneStairs_North", new Vector3(0f, 0f, 10.30f), 0f),
                ("PlazaStoneStairs_South", new Vector3(0f, 0f, -10.30f), 180f),
                ("PlazaStoneStairs_East",  new Vector3(10.30f, 0f, 0f), 90f),
                ("PlazaStoneStairs_West",  new Vector3(-10.30f, 0f, 0f), -90f),
            };

            for (int g = 0; g < gateways.Length; g++)
            {
                var gw = gateways[g];
                var holder = new GameObject(gw.name);
                holder.transform.SetParent(parent, false);
                holder.transform.position = gw.pos;
                holder.transform.rotation = Quaternion.Euler(0f, gw.yaw, 0f);

                for (int s = 0; s < stepHeightRatios.Length; s++)
                {
                    float h = Mathf.Max(0.04f, floorTopY * stepHeightRatios[s]);
                    var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    step.name = $"Step_{s + 1}";
                    step.transform.SetParent(holder.transform, false);
                    step.transform.localPosition = new Vector3(0f, h * 0.5f, stepZCenters[s]);
                    step.transform.localScale = new Vector3(stairWidth, h, stepDepth);

                    var stepCol = step.GetComponent<Collider>();
                    if (stepCol != null) Destroy(stepCol);

                    var stepRend = step.GetComponent<Renderer>();
                    if (stepRend != null && stairMat != null)
                    {
                        stepRend.sharedMaterial = stairMat;
                    }
                }

                // Smooth walkable ramp collider from outer road (y=0 at +Z) up to plaza top (y=floorTopY at -Z)
                const float rampDepth = 1.90f;
                float slopeDeg = Mathf.Atan2(floorTopY, rampDepth) * Mathf.Rad2Deg;
                float rampLen = Mathf.Sqrt(rampDepth * rampDepth + floorTopY * floorTopY) + 0.2f;

                var rampGo = new GameObject("WalkRampCollider");
                rampGo.transform.SetParent(holder.transform, false);
                rampGo.transform.localPosition = new Vector3(0f, floorTopY * 0.5f - 0.08f, 0.90f);
                rampGo.transform.localRotation = Quaternion.Euler(slopeDeg, 0f, 0f);
                var rampCol = rampGo.AddComponent<BoxCollider>();
                rampCol.size = new Vector3(stairWidth, 0.16f, rampLen);
            }
        }

        private static bool TryMeasureWorldRendererBounds(GameObject go, out Bounds bounds)
        {
            bounds = default;
            bool hasBounds = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                if (!hasBounds)
                {
                    bounds = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return hasBounds;
        }

        private static Bounds MeasureBounds(GameObject prefab)
        {
            var probe = Instantiate(prefab);
            probe.transform.position = Vector3.zero;
            probe.transform.rotation = Quaternion.identity;
            probe.transform.localScale = Vector3.one;
            Bounds b = new Bounds(Vector3.zero, Vector3.one);
            bool hasB = false;
            foreach (var r in probe.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (!hasB) { b = r.bounds; hasB = true; }
                else b.Encapsulate(r.bounds);
            }
            Destroy(probe);
            return b;
        }

        private void ReplaceBraziersWithLampPosts()
        {
            GameObject lampPrefab = Survival2D.Core.ArkonModels.Load("StreetLamp_Tripo");
            if (lampPrefab == null) return;

            EnsureLampGlowMaterials();
            Bounds lb = MeasureBounds(lampPrefab);
            const float targetHeight = 3.5f;
            float scale = targetHeight / Mathf.Max(0.1f, lb.size.y);
            float lampTopY = (lb.max.y - lb.min.y) * scale * 0.88f;

            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform brazier = allTransforms[i];
                if (brazier == null || brazier.name != "Brazier") continue;
                if (brazier.Find("StreetLamp_3D") != null) continue;

                // Remove old geometric stand & flame sphere
                Transform oldStand = brazier.Find("Stand");
                if (oldStand != null) Destroy(oldStand.gameObject);
                Transform oldFlame = brazier.Find("Flame");
                if (oldFlame != null) Destroy(oldFlame.gameObject);

                // Spawn 3D street lamp post flush with brazier base (y = 0 local)
                GameObject lampInst = Instantiate(lampPrefab, brazier, false);
                lampInst.name = "StreetLamp_3D";
                lampInst.transform.localScale = Vector3.one * scale;
                lampInst.transform.localPosition = new Vector3(-lb.center.x * scale, -lb.min.y * scale, -lb.center.z * scale);
                foreach (var col in lampInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
                StylizeHierarchy(lampInst, Color.white, 1.25f, 0.015f, 0.05f);

                // Clean trunk collider on brazier root
                var cap = brazier.GetComponent<CapsuleCollider>();
                if (cap == null) cap = brazier.gameObject.AddComponent<CapsuleCollider>();
                cap.center = new Vector3(0f, targetHeight * 0.5f, 0f);
                cap.radius = 0.28f;
                cap.height = targetHeight;

                // Configure warm point light at lamp head
                Transform fireLightTf = brazier.Find("FireLight");
                GameObject lightObj = fireLightTf != null ? fireLightTf.gameObject : new GameObject("FireLight");
                if (fireLightTf == null) lightObj.transform.SetParent(brazier, false);
                lightObj.transform.localPosition = new Vector3(0f, lampTopY, 0f);

                var ptLight = lightObj.GetComponent<Light>();
                if (ptLight == null) ptLight = lightObj.AddComponent<Light>();
                ptLight.type = LightType.Point;
                ptLight.color = new Color(1f, 0.76f, 0.36f);
                ptLight.intensity = 16f;
                ptLight.range = 13f;
                ptLight.shadows = LightShadows.None;
                if (lightObj.GetComponent<TorchFlicker>() == null) lightObj.AddComponent<TorchFlicker>();

                // Emissive glowing core inside the lantern
                var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                core.name = "LampGlowCore";
                core.transform.SetParent(brazier, false);
                core.transform.localPosition = new Vector3(0f, lampTopY, 0f);
                core.transform.localScale = Vector3.one * 0.24f;
                var coreCol = core.GetComponent<Collider>();
                if (coreCol != null) Destroy(coreCol);
                var coreRend = core.GetComponent<Renderer>();
                if (coreRend != null && lampCoreMat != null)
                {
                    coreRend.sharedMaterial = lampCoreMat;
                    coreRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    coreRend.receiveShadows = false;
                }

                // Soft additive halo billboard around the lantern
                var halo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                halo.name = "LampLightHalo";
                halo.transform.SetParent(brazier, false);
                halo.transform.localPosition = new Vector3(0f, lampTopY, 0f);
                halo.transform.localScale = Vector3.one * 2.35f;
                var haloCol = halo.GetComponent<Collider>();
                if (haloCol != null) Destroy(haloCol);
                var haloRend = halo.GetComponent<Renderer>();
                if (haloRend != null && lampHaloMat != null)
                {
                    haloRend.sharedMaterial = lampHaloMat;
                    haloRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    haloRend.receiveShadows = false;
                }
                lampHalos.Add(halo.transform);

                // Warm light pool on the ground beneath the post
                var pool = GameObject.CreatePrimitive(PrimitiveType.Quad);
                pool.name = "LampGroundPool";
                pool.transform.SetParent(brazier, false);
                pool.transform.localPosition = new Vector3(0f, 0.035f, 0f);
                pool.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                pool.transform.localScale = Vector3.one * 5.2f;
                var poolCol = pool.GetComponent<Collider>();
                if (poolCol != null) Destroy(poolCol);
                var poolRend = pool.GetComponent<Renderer>();
                if (poolRend != null && lampGroundPoolMat != null)
                {
                    poolRend.sharedMaterial = lampGroundPoolMat;
                    poolRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    poolRend.receiveShadows = false;
                }
            }
        }

        private void ReplacePlazaCratesWithTripoModel()
        {
            GameObject propPrefab = Survival2D.Core.ArkonModels.Load("PlazaCrate_Tripo");
            if (propPrefab == null) return;

            Bounds cb = MeasureBounds(propPrefab);
            const float targetHeight = 2.3f;
            float scale = targetHeight / Mathf.Max(0.1f, cb.size.y);

            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform crate = allTransforms[i];
                if (crate == null) continue;
                if (!crate.name.StartsWith("CourtyardCrate_") && !crate.name.StartsWith("VillageCrate_")) continue;
                if (crate.Find("PlazaProp_3D") != null) continue;

                // Remove primitive wooden crate parts
                for (int c = crate.childCount - 1; c >= 0; c--)
                {
                    Transform child = crate.GetChild(c);
                    if (child != null && (child.name == "Inner" || child.name == "BandTop" || child.name == "BandBot"))
                    {
                        Destroy(child.gameObject);
                    }
                }

                GameObject propInst = Instantiate(propPrefab, crate, false);
                propInst.name = "PlazaProp_3D";
                propInst.transform.localScale = Vector3.one * scale;
                propInst.transform.localPosition = new Vector3(-cb.center.x * scale, -cb.min.y * scale, -cb.center.z * scale);
                foreach (var col in propInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
                StylizeHierarchy(propInst, Color.white, 1.25f, 0.015f, 0.05f);

                var box = crate.GetComponent<BoxCollider>();
                if (box == null) box = crate.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, targetHeight * 0.5f, 0f);
                box.size = new Vector3(
                    Mathf.Max(0.45f, cb.size.x * scale),
                    targetHeight,
                    Mathf.Max(0.45f, cb.size.z * scale)
                );
            }
        }

        private void ReplacePlazaBenchesWithTripoModel()
        {
            GameObject benchPrefab = Survival2D.Core.ArkonModels.Load("PlazaBench_Tripo");
            if (benchPrefab == null) return;

            Bounds bb = MeasureBounds(benchPrefab);
            bool lengthAlongZ = bb.size.z > bb.size.x * 1.15f;
            float longest = Mathf.Max(0.1f, Mathf.Max(bb.size.x, bb.size.z));
            float shortest = Mathf.Max(0.1f, Mathf.Min(bb.size.x, bb.size.z));
            const float targetLength = 2.2f;
            float scale = targetLength / longest;
            float height = bb.size.y * scale;
            float depth = shortest * scale;

            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform bench = allTransforms[i];
                if (bench == null) continue;
                if (!bench.name.StartsWith("CourtyardBench_") && !bench.name.StartsWith("VillageBench_")) continue;
                if (bench.Find("PlazaBench_3D") != null) continue;

                // Remove primitive wooden bench parts
                for (int c = bench.childCount - 1; c >= 0; c--)
                {
                    Transform child = bench.GetChild(c);
                    if (child != null && (child.name == "Seat" || child.name == "Backrest" || child.name == "LegL" || child.name == "LegR"))
                    {
                        Destroy(child.gameObject);
                    }
                }

                GameObject benchInst = Instantiate(benchPrefab, bench, false);
                benchInst.name = "PlazaBench_3D";
                benchInst.transform.localScale = Vector3.one * scale;
                benchInst.transform.localRotation = lengthAlongZ ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
                Vector3 localOffset = benchInst.transform.localRotation * new Vector3(-bb.center.x * scale, 0f, -bb.center.z * scale);
                benchInst.transform.localPosition = new Vector3(localOffset.x, -bb.min.y * scale, localOffset.z);
                foreach (var col in benchInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
                StylizeHierarchy(benchInst, Color.white, 1.25f, 0.015f, 0.05f);

                var box = bench.GetComponent<BoxCollider>();
                if (box == null) box = bench.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, height * 0.5f, 0f);
                box.size = new Vector3(targetLength, height, Mathf.Max(0.55f, depth));
            }
        }

        private void EnsureLampGlowMaterials()
        {
            if (lampHaloMat != null) return;

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Unlit/Transparent");

            const int size = 128;
            var radialTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float ny = (y / (float)(size - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float t = Mathf.Clamp01(1f - Mathf.SmoothStep(0.05f, 0.94f, r));
                    float falloff = t * t * (0.65f + 0.35f * t);
                    radialTex.SetPixel(x, y, new Color(1f, 0.85f, 0.45f, falloff));
                }
            }
            radialTex.Apply();

            lampCoreMat = new Material(unlitShader) { name = "Mat_LampGlowCore" };
            lampCoreMat.SetColor(BaseColorId, new Color(3.2f, 2.2f, 0.75f, 1f));
            lampCoreMat.color = new Color(3.2f, 2.2f, 0.75f, 1f);

            lampHaloMat = CreateAdditiveGlowMaterial("Mat_LampLightHalo", radialTex, new Color(1f, 0.78f, 0.35f, 0.72f));
            lampGroundPoolMat = CreateAdditiveGlowMaterial("Mat_LampGroundPool", radialTex, new Color(1f, 0.72f, 0.28f, 0.34f));
        }

        private static Material CreateAdditiveGlowMaterial(string matName, Texture2D tex, Color tint)
        {
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Unlit/Transparent");

            var mat = new Material(unlitShader) { name = matName };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            mat.SetInt("_Cull", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 20;
            mat.SetTexture(BaseMapId, tex);
            mat.SetColor(BaseColorId, tint);
            mat.mainTexture = tex;
            mat.color = tint;
            return mat;
        }

        private static void SplitWallColliderForGate(Transform wall, bool worldAlongX, float worldLen, float halfGap)
        {
            var oldCol = wall.GetComponent<BoxCollider>();
            if (oldCol == null) return;
            Bounds cb = oldCol.bounds;
            Destroy(oldCol);

            float sideLen = (worldLen * 0.5f) - halfGap;
            if (sideLen <= 0.25f) return;

            float sideOffset = halfGap + sideLen * 0.5f;
            float thick = Mathf.Max(0.8f, worldAlongX ? cb.size.z : cb.size.x);
            float height = Mathf.Max(1.5f, cb.size.y);

            for (int dir = -1; dir <= 1; dir += 2)
            {
                var sideObj = new GameObject($"{wall.name}_Col{(dir < 0 ? "L" : "R")}");
                sideObj.transform.SetParent(wall.parent, false);
                sideObj.transform.position = cb.center + (worldAlongX ? new Vector3(dir * sideOffset, 0f, 0f) : new Vector3(0f, 0f, dir * sideOffset));
                var bc = sideObj.AddComponent<BoxCollider>();
                bc.size = worldAlongX ? new Vector3(sideLen, height, thick) : new Vector3(thick, height, sideLen);
            }
        }

        private void SpawnPerimeterGateAtCenter(Transform parent, string wallName, Bounds wb, bool worldAlongX, float groundY)
        {
            string gateName = wallName + "_PortaoEntrada";
            if (parent != null && parent.Find(gateName) != null) return;

            GameObject gatePrefab = Survival2D.Core.ArkonModels.Load("PortaoEntrada");
            if (gatePrefab == null) return;

            Bounds gb = MeasureBounds(gatePrefab);
            float modelSpan = Mathf.Max(0.2f, Mathf.Max(gb.size.x, gb.size.z));
            float targetSpan = 6.8f;
            float scale = targetSpan / modelSpan;

            var gate = Instantiate(gatePrefab, parent, false);
            gate.name = gateName;
            bool modelAlongZ = gb.size.z >= gb.size.x;
            bool rotate90 = (worldAlongX && modelAlongZ) || (!worldAlongX && !modelAlongZ);
            gate.transform.localScale = Vector3.one * scale;
            gate.transform.rotation = rotate90 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;

            Vector3 centerOff = gate.transform.rotation * new Vector3(-gb.center.x * scale, 0f, -gb.center.z * scale);
            gate.transform.position = new Vector3(wb.center.x + centerOff.x, groundY - gb.min.y * scale, wb.center.z + centerOff.z);

            foreach (var col in gate.GetComponentsInChildren<Collider>(true)) Destroy(col);
            StylizeHierarchy(gate, colorTint: new Color(1.16f, 1.10f, 1.06f, 1f), saturation: 1.58f, outlineWidth: 0.022f, rampSmooth: 0.022f);
        }

        private void SpawnPerimeterBridgeAtCenter(Transform parent, string wallName, Bounds wb, bool worldAlongX, float groundY)
        {
            string bridgeName = wallName + "_Ponte";
            if (parent != null && parent.Find(bridgeName) != null) return;

            GameObject bridgePrefab = Survival2D.Core.ArkonModels.Load("Ponte");
            if (bridgePrefab == null) return;

            Bounds pb = MeasureBounds(bridgePrefab);
            float modelLen = Mathf.Max(0.2f, Mathf.Max(pb.size.x, pb.size.z));
            float modelWidth = Mathf.Max(0.2f, Mathf.Min(pb.size.x, pb.size.z));
            float scale = 7.6f / modelLen;
            if (modelWidth * scale > 5.6f)
            {
                scale = 5.6f / modelWidth;
            }

            var bridge = Instantiate(bridgePrefab, parent, false);
            bridge.name = bridgeName;

            // Bridge length should run perpendicular to the wall (along Z when wall is along X, along X when wall is along Z)
            bool modelAlongZ = pb.size.z >= pb.size.x;
            bool rotate90 = worldAlongX ? !modelAlongZ : modelAlongZ;
            float scaleY = scale * 0.85f;
            bridge.transform.localScale = new Vector3(scale, scaleY, scale);
            bridge.transform.rotation = rotate90 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;

            float scaledLen = modelLen * scale;
            float scaledWidth = modelWidth * scale;
            Vector3 outwardDir = worldAlongX
                ? new Vector3(0f, 0f, wb.center.z >= 0f ? 1f : -1f)
                : new Vector3(wb.center.x >= 0f ? 1f : -1f, 0f, 0f);

            // Start the bridge right at the end of the stone street extending outward,
            // with its base seated cleanly at ground level.
            Vector3 centerOff = bridge.transform.rotation * new Vector3(-pb.center.x * scale, 0f, -pb.center.z * scale);
            Vector3 startAnchor = new Vector3(wb.center.x, 0f, wb.center.z) + outwardDir * (scaledLen * 0.5f - 0.15f);
            bridge.transform.position = new Vector3(startAnchor.x + centerOff.x, groundY - pb.min.y * scaleY - 0.05f, startAnchor.z + centerOff.z);

            foreach (var col in bridge.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var mf in bridge.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                SafeZone.RegisterBridgeSurface(mc);
            }

            // Invisible side railing colliders so the player cannot exit off the sides of the bridge
            Vector3 sideAxis = worldAlongX ? Vector3.right : Vector3.forward;
            float sideOffset = Mathf.Max(1.4f, scaledWidth * 0.5f - 0.25f);
            for (int side = -1; side <= 1; side += 2)
            {
                var rail = new GameObject($"{bridgeName}_Rail{(side < 0 ? "L" : "R")}");
                rail.transform.SetParent(parent, false);
                rail.tag = "Obstacle";
                rail.transform.position = new Vector3(startAnchor.x, groundY + 1.1f, startAnchor.z) + sideAxis * (side * sideOffset);
                var bc = rail.AddComponent<BoxCollider>();
                bc.size = worldAlongX
                    ? new Vector3(0.45f, 2.4f, scaledLen - 0.4f)
                    : new Vector3(scaledLen - 0.4f, 2.4f, 0.45f);
            }

            StylizeHierarchy(bridge, colorTint: new Color(1.12f, 1.08f, 1.04f, 1f), saturation: 1.45f, outlineWidth: 0.020f, rampSmooth: 0.022f);
        }

        private void ReplaceWallsWithMuroBaixo()
        {
            GameObject wallPrefab = Survival2D.Core.ArkonModels.Load("MuroBaixo");
            if (wallPrefab == null)
            {
                ApplyWallTexture();
                return;
            }

            Bounds mb = MeasureBounds(wallPrefab);
            float modelLen = Mathf.Max(0.1f, Mathf.Max(mb.size.x, mb.size.z));
            float modelThick = Mathf.Max(0.05f, Mathf.Min(mb.size.x, mb.size.z));
            float modelHeight = Mathf.Max(0.1f, mb.size.y);
            bool modelAlongZ = mb.size.z >= mb.size.x;

            var allTransforms = FindObjectsByType<Transform>();
            var wallTargets = new List<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null) continue;
                string n = t.name;
                if (!n.StartsWith("CourtyardWall_") && !n.StartsWith("CastleWall_") && !n.StartsWith("Wall_")) continue;
                if (n.Contains("_MuroVisual")) continue;
                wallTargets.Add(t);
            }

            for (int i = 0; i < wallTargets.Count; i++)
            {
                Transform wall = wallTargets[i];
                if (wall == null) continue;
                string visualName = wall.name + "_MuroVisual";
                if (wall.parent != null && wall.parent.Find(visualName) != null) continue;

                var oldRend = wall.GetComponent<Renderer>();
                Bounds wb = oldRend != null ? oldRend.bounds : new Bounds(wall.position, wall.lossyScale);
                if (oldRend != null) Destroy(oldRend);
                var oldMf = wall.GetComponent<MeshFilter>();
                if (oldMf != null) Destroy(oldMf);

                bool worldAlongX = wb.size.x >= wb.size.z;
                float worldLen = Mathf.Max(wb.size.x, wb.size.z);
                float worldThick = Mathf.Max(0.55f, Mathf.Min(wb.size.x, wb.size.z));
                float worldHeight = Mathf.Max(0.8f, wb.size.y);
                float wallBottomY = wb.min.y;

                var holder = new GameObject(visualName);
                holder.transform.SetParent(wall.parent, false);
                holder.transform.position = new Vector3(wb.center.x, wallBottomY, wb.center.z);
                holder.transform.rotation = Quaternion.identity;
                holder.transform.localScale = Vector3.one;

                int segments = Mathf.Max(1, Mathf.RoundToInt(worldLen / 5.5f));
                float segLen = worldLen / segments;
                float scaleLen = segLen / modelLen;
                float scaleThick = worldThick / modelThick;
                float scaleH = worldHeight / modelHeight;

                bool isOuterPerimeter = wall.name.StartsWith("CastleWall_");
                float gateHalfGap = isOuterPerimeter ? 3.2f : 0f;

                if (isOuterPerimeter)
                {
                    SplitWallColliderForGate(wall, worldAlongX, worldLen, gateHalfGap);
                    SpawnPerimeterGateAtCenter(wall.parent, wall.name, wb, worldAlongX, wallBottomY);
                    SpawnPerimeterBridgeAtCenter(wall.parent, wall.name, wb, worldAlongX, wallBottomY);
                }

                for (int s = 0; s < segments; s++)
                {
                    float offset = -worldLen * 0.5f + segLen * (s + 0.5f);
                    if (isOuterPerimeter && Mathf.Abs(offset) <= gateHalfGap)
                    {
                        continue;
                    }
                    GameObject seg = Instantiate(wallPrefab, holder.transform, false);
                    seg.name = $"MuroSeg_{s}";

                    bool rotate90 = (worldAlongX && modelAlongZ) || (!worldAlongX && !modelAlongZ);
                    seg.transform.localRotation = rotate90 ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
                    seg.transform.localScale = modelAlongZ
                        ? new Vector3(scaleThick, scaleH, scaleLen)
                        : new Vector3(scaleLen, scaleH, scaleThick);

                    Vector3 centerOff = seg.transform.localRotation * new Vector3(
                        -mb.center.x * seg.transform.localScale.x,
                        0f,
                        -mb.center.z * seg.transform.localScale.z
                    );
                    seg.transform.localPosition = new Vector3(
                        (worldAlongX ? offset : 0f) + centerOff.x,
                        -mb.min.y * scaleH,
                        (worldAlongX ? 0f : offset) + centerOff.z
                    );

                    foreach (var col in seg.GetComponentsInChildren<Collider>(true)) Destroy(col);
                    StylizeHierarchy(seg, colorTint: new Color(1.32f, 1.26f, 1.20f, 1f), saturation: 1.75f, outlineWidth: 0.024f, rampSmooth: 0.020f);
                    foreach (var r in seg.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r == null) continue;
                        foreach (var gm in r.sharedMaterials)
                        {
                            if (gm != null && gm.HasProperty(ColorLiftId)) gm.SetFloat(ColorLiftId, 0.08f);
                        }
                    }
                }
            }
        }

        private void OrganizeVillageHouses()
        {
            (string name, Vector3 pos, float yaw)[] villageLayout =
            {
                ("MedievalHouse_NW_1", new Vector3(-10.5f, 0f,  17.5f),   0f),
                ("MedievalHouse_NW_2", new Vector3(-18.5f, 0f,  17.5f),   0f),
                ("MedievalHouse_NE_1", new Vector3( 10.5f, 0f,  17.5f),   0f),
                ("MedievalHouse_SE_1", new Vector3( 10.5f, 0f, -17.5f), 180f),
                ("MedievalHouse_SE_2", new Vector3( 18.5f, 0f, -17.5f), 180f),
                ("MedievalHouse_SW_1", new Vector3(-10.5f, 0f, -17.5f), 180f),
            };

            var housePositions = new List<Vector3>(villageLayout.Length);
            for (int i = 0; i < villageLayout.Length; i++)
            {
                var h = GameObject.Find(villageLayout[i].name);
                if (h == null) continue;
                h.transform.position = villageLayout[i].pos;
                h.transform.rotation = Quaternion.Euler(0f, villageLayout[i].yaw, 0f);
                housePositions.Add(villageLayout[i].pos);
            }

            // Nudge any tree that would clip into a relocated house
            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null || !t.name.StartsWith("MedievalTree_")) continue;
                Vector3 tp = t.position;
                for (int h = 0; h < housePositions.Count; h++)
                {
                    Vector3 diff = tp - housePositions[h];
                    diff.y = 0f;
                    float dist = diff.magnitude;
                    if (dist < 4.8f)
                    {
                        Vector3 pushDir = dist > 0.01f ? diff.normalized : Vector3.forward;
                        tp = housePositions[h] + pushDir * 5.2f;
                        tp.y = t.position.y;
                        t.position = tp;
                    }
                }
            }
        }

        private void ApplyRoadBrickTextureAndHousePaths()
        {
            var plazaFloorObj = GameObject.Find("ElevatedPlazaFloor_3D");
            Renderer plazaRend = plazaFloorObj != null ? plazaFloorObj.GetComponentInChildren<Renderer>() : null;
            Material plazaMat = plazaRend != null ? plazaRend.sharedMaterial : null;
            if (plazaMat == null) return;

            Texture plazaTex = plazaMat.HasProperty(BaseMapId) ? plazaMat.GetTexture(BaseMapId) : plazaMat.mainTexture;
            if (plazaTex != null) plazaTex.wrapMode = TextureWrapMode.Repeat;

            Material CreateRoadMat(string matName, float width, float length)
            {
                Material mat = new Material(plazaMat) { name = matName };
                Vector2 tile = new Vector2(
                    Mathf.Max(1f, Mathf.Round(width * 0.16f)),
                    Mathf.Max(1f, Mathf.Round(length * 0.16f))
                );
                mat.mainTextureScale = tile;
                if (mat.HasProperty(BaseMapId)) mat.SetTextureScale(BaseMapId, tile);
                if (comicToonShader != null && mat.shader == comicToonShader)
                {
                    mat.SetFloat(OutlineWidthId, 0f);
                    mat.SetShaderPassEnabled("SRPDefaultUnlit", false);
                }
                return mat;
            }

            // 1. Update the 4 main avenues with the new brick texture
            string[] mainRoads = { "StonePath_North", "StonePath_South", "StonePath_East", "StonePath_West" };
            for (int i = 0; i < mainRoads.Length; i++)
            {
                var road = GameObject.Find(mainRoads[i]);
                if (road == null) continue;
                var rend = road.GetComponent<Renderer>();
                if (rend == null) continue;
                Vector3 ls = road.transform.lossyScale;
                rend.sharedMaterial = CreateRoadMat(mainRoads[i] + "_Brick", ls.x, ls.y);
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // 2. Build connecting brick paths from the main avenues to every house
            if (GameObject.Find("HousePaths_Root") != null) return;
            var pathRoot = new GameObject("HousePaths_Root");

            void CreatePathQuad(string name, Vector3 pos, float w, float l)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = name;
                q.transform.SetParent(pathRoot.transform, false);
                q.transform.position = pos;
                q.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                q.transform.localScale = new Vector3(w, l, 1f);
                var col = q.GetComponent<Collider>();
                if (col != null) Destroy(col);
                var r = q.GetComponent<Renderer>();
                if (r != null)
                {
                    r.sharedMaterial = CreateRoadMat(name + "_Mat", w, l);
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = true;
                }
            }

            // North side street connecting StonePath_North to NW_1, NW_2, and NE_1
            CreatePathQuad("HousePath_North_West", new Vector3(-11.25f, 0.014f,  13.8f), 16.5f, 2.8f);
            CreatePathQuad("HousePath_North_East", new Vector3(  7.75f, 0.014f,  13.8f),  9.5f, 2.8f);
            CreatePathQuad("HouseSpur_NW_2",       new Vector3(-18.50f, 0.015f,  15.3f),  2.6f, 2.2f);
            CreatePathQuad("HouseSpur_NW_1",       new Vector3(-10.50f, 0.015f,  15.3f),  2.6f, 2.2f);
            CreatePathQuad("HouseSpur_NE_1",       new Vector3( 10.50f, 0.015f,  15.3f),  2.6f, 2.2f);

            // South side street connecting StonePath_South to SW_1, SE_1, and SE_2
            CreatePathQuad("HousePath_South_West", new Vector3( -7.75f, 0.014f, -13.8f),  9.5f, 2.8f);
            CreatePathQuad("HousePath_South_East", new Vector3( 11.25f, 0.014f, -13.8f), 16.5f, 2.8f);
            CreatePathQuad("HouseSpur_SW_1",       new Vector3(-10.50f, 0.015f, -15.3f),  2.6f, 2.2f);
            CreatePathQuad("HouseSpur_SE_1",       new Vector3( 10.50f, 0.015f, -15.3f),  2.6f, 2.2f);
            CreatePathQuad("HouseSpur_SE_2",       new Vector3( 18.50f, 0.015f, -15.3f),  2.6f, 2.2f);
        }

        private static bool IsOverlappingHousePath(float x, float z)
        {
            if (Mathf.Abs(z - 13.8f) < 1.9f && (x >= -19.8f && x <= 12.8f)) return true;
            if (Mathf.Abs(z + 13.8f) < 1.9f && (x >= -12.8f && x <= 19.8f)) return true;
            return false;
        }

        private static readonly Vector3 VillageLakePos = new Vector3(20.5f, 0f, 11.5f);

        private void BuildVillageLake()
        {
            if (GameObject.Find("VillageLake_Root") != null) return;
            GameObject lakePrefab = Survival2D.Core.ArkonModels.Load("VillageLake_Tripo");
            if (lakePrefab == null) return;

            var root = new GameObject("VillageLake_Root");
            root.transform.position = VillageLakePos;
            root.tag = "Obstacle";

            Bounds lb = MeasureBounds(lakePrefab);
            float maxHoriz = Mathf.Max(0.1f, Mathf.Max(lb.size.x, lb.size.z));
            const float targetWidth = 9.5f;
            float scaleXZ = targetWidth / maxHoriz;
            float scaleY = scaleXZ * 0.45f;

            GameObject lakeInst = Instantiate(lakePrefab, root.transform, false);
            lakeInst.name = "VillageLake_3D";
            lakeInst.transform.localScale = new Vector3(scaleXZ, scaleY, scaleXZ);
            lakeInst.transform.localPosition = new Vector3(
                -lb.center.x * scaleXZ,
                -lb.min.y * scaleY - 0.10f,
                -lb.center.z * scaleXZ
            );
            foreach (var col in lakeInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
            SimplifyHierarchyMeshes(lakeInst, 90);
            StylizeHierarchy(lakeInst, colorTint: new Color(1.22f, 1.24f, 1.26f, 1f), saturation: 1.70f, outlineWidth: 0.022f, rampSmooth: 0.020f);

            var lakeCol = root.AddComponent<BoxCollider>();
            lakeCol.center = new Vector3(0f, 0.75f, 0f);
            lakeCol.size = new Vector3(6.8f, 1.5f, 6.0f);

            // Nudge any tree inside the lake footprint to the shoreline
            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null || !t.name.StartsWith("MedievalTree_")) continue;
                Vector3 diff = t.position - VillageLakePos;
                diff.y = 0f;
                float dist = diff.magnitude;
                if (dist < 5.5f)
                {
                    Vector3 pushDir = dist > 0.01f ? diff.normalized : new Vector3(1f, 0f, -1f).normalized;
                    Vector3 np = VillageLakePos + pushDir * 6.0f;
                    np.y = t.position.y;
                    t.position = np;
                }
            }
        }

        private void ApplySafePlazaFloorTexture()
        {
            Texture2D safeTex = Resources.Load<Texture2D>("Textures/PlazaSafeFloor");
            if (safeTex == null) return;

            safeTex.wrapMode = TextureWrapMode.Repeat;
            var plazaFloor = GameObject.Find("CentralPlazaFloor");
            if (plazaFloor == null) return;

            var rend = plazaFloor.GetComponent<Renderer>();
            if (rend == null || rend.sharedMaterial == null) return;

            Material newMat = new Material(rend.sharedMaterial);
            newMat.name = "PlazaSafeFloor_Custom";
            if (newMat.HasProperty(BaseMapId)) newMat.SetTexture(BaseMapId, safeTex);
            newMat.mainTexture = safeTex;
            if (newMat.HasProperty(BaseColorId)) newMat.SetColor(BaseColorId, new Color(0.95f, 0.95f, 0.95f, 1f));
            newMat.mainTextureScale = new Vector2(6f, 6f);
            rend.sharedMaterial = newMat;
        }

        private void ApplyWallTexture()
        {
            Texture2D wallTex = Resources.Load<Texture2D>("Textures/WallShingle");
            if (wallTex == null) return;

            wallTex.wrapMode = TextureWrapMode.Repeat;
            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null) continue;
                string n = t.name;
                if (!n.StartsWith("CourtyardWall_") && !n.StartsWith("CastleWall_") && !n.StartsWith("Wall_")) continue;

                var rend = t.GetComponent<Renderer>();
                if (rend == null || rend.sharedMaterial == null) continue;

                Material newMat = new Material(rend.sharedMaterial);
                newMat.name = n + "_WoodShingle";
                if (newMat.HasProperty(BaseMapId)) newMat.SetTexture(BaseMapId, wallTex);
                newMat.mainTexture = wallTex;
                if (newMat.HasProperty(BaseColorId)) newMat.SetColor(BaseColorId, new Color(0.95f, 0.92f, 0.90f, 1f));

                float longest = Mathf.Max(t.lossyScale.x, t.lossyScale.z);
                float tileX = Mathf.Max(1f, Mathf.Round(longest * 0.45f));
                newMat.mainTextureScale = new Vector2(tileX, 1f);
                rend.sharedMaterial = newMat;
            }
        }

        private void EnsureBosqueAureliaMap()
        {
            if (GameObject.Find("BosqueAurelia_Root") != null) return;

            GameObject bosquePrefab = Survival2D.Core.ArkonModels.Load("MapaBosque");
            if (bosquePrefab == null) return;

            Bounds mb = MeasureBounds(bosquePrefab);
            float maxHoriz = Mathf.Max(0.5f, Mathf.Max(mb.size.x, mb.size.z));
            const float targetMapSize = 52.0f;
            float scale = targetMapSize / maxHoriz;
            float scaledX = mb.size.x * scale;
            float scaledZ = mb.size.z * scale;

            var root = new GameObject("BosqueAurelia_Root");
            float centerZ = -35.6f - (scaledZ * 0.5f);
            root.transform.position = new Vector3(0f, 0f, centerZ);

            // Safety net ground collider underneath the 3D map
            var groundCol = root.AddComponent<BoxCollider>();
            groundCol.size = new Vector3(scaledX + 10f, 2f, scaledZ + 10f);
            groundCol.center = new Vector3(0f, -1.6f, 0f);

            var bosqueInst = Instantiate(bosquePrefab, root.transform, false);
            bosqueInst.name = "MapaBosque_3D";
            bosqueInst.transform.localScale = Vector3.one * scale;
            // Rotate 90 deg so the stone entrance gate faces +Z directly toward the South bridge
            bosqueInst.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            Vector3 centerOff = bosqueInst.transform.localRotation * new Vector3(-mb.center.x * scale, 0f, -mb.center.z * scale);
            bosqueInst.transform.localPosition = new Vector3(
                centerOff.x,
                -mb.min.y * scale,
                centerOff.z
            );

            // Clear any outer houses, trees, grass, or rocks overlapping the Bosque de Aurelia footprint
            float minBosqueZ = -34.6f;
            float maxBosqueDepth = -35.6f - scaledZ - 3.0f;
            float halfBosqueX = scaledX * 0.5f + 3.0f;
            var sceneTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < sceneTransforms.Length; i++)
            {
                Transform t = sceneTransforms[i];
                if (t == null || t == root.transform || t.IsChildOf(root.transform)) continue;
                string n = t.name;
                if (!n.StartsWith("OuterHouse_S") && !n.StartsWith("OuterTree_S")
                    && !n.StartsWith("CartoonGrass_") && !n.StartsWith("VillageRock_"))
                {
                    continue;
                }
                Vector3 p = t.position;
                if (p.z <= minBosqueZ && p.z >= maxBosqueDepth && Mathf.Abs(p.x) <= halfBosqueX)
                {
                    Destroy(t.gameObject);
                }
            }

            foreach (var col in bosqueInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
            var meshColliders = new System.Collections.Generic.List<MeshCollider>();
            foreach (var mf in bosqueInst.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                meshColliders.Add(mc);
            }

            // Trim BackdropBase so it stops at z = -35.2f and never pokes through MapaBosque's lower courtyards
            var backdrop = GameObject.Find("BackdropBase");
            if (backdrop != null)
            {
                backdrop.transform.localScale = new Vector3(110f, 90.2f, 1f);
                backdrop.transform.position = new Vector3(0f, backdrop.transform.position.y, 9.9f);
            }

            // Sample the entrance road (+Z side) so the threshold aligns flush with the South bridge at y = 0.02f
            float entranceFloorY = float.MaxValue;
            Vector3[] entranceSamples =
            {
                new Vector3(0f, 0f, scaledZ * 0.44f),
                new Vector3(0f, 0f, scaledZ * 0.38f),
                new Vector3(0f, 0f, scaledZ * 0.30f),
                new Vector3(0f, 0f, 0f),
            };
            for (int s = 0; s < entranceSamples.Length; s++)
            {
                Ray ray = new Ray(root.transform.position + entranceSamples[s] + Vector3.up * 25f, Vector3.down);
                for (int c = 0; c < meshColliders.Count; c++)
                {
                    if (meshColliders[c].Raycast(ray, out RaycastHit hit, 50f))
                    {
                        if (hit.point.y < entranceFloorY) entranceFloorY = hit.point.y;
                    }
                }
            }
            if (entranceFloorY < float.MaxValue)
            {
                Vector3 lp = bosqueInst.transform.localPosition;
                lp.y += (0.02f - entranceFloorY);
                bosqueInst.transform.localPosition = lp;
            }

            StylizeHierarchy(bosqueInst, colorTint: new Color(1.38f, 1.34f, 1.24f, 1f), saturation: 1.55f, outlineWidth: 0.022f, rampSmooth: 0.022f);
        }

        private void EnsureCityMoatWater()
        {
            if (GameObject.Find("CityMoatWater_Root") != null) return;

            Shader waterShader = Shader.Find("Survival2D/CartoonWaterURP");
            if (waterShader == null) return;

            var waterMat = new Material(waterShader);
            waterMat.name = "Mat_HighQualityCartoonWater";
            waterMat.enableInstancing = true;

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Survival2D/ComicToonURP");
            Material bedMat = litShader != null ? new Material(litShader) : null;
            if (bedMat != null)
            {
                Color bedCol = new Color(0.03f, 0.14f, 0.24f, 1f);
                if (bedMat.HasProperty("_BaseColor")) bedMat.SetColor("_BaseColor", bedCol);
                bedMat.color = bedCol;
            }

            var root = new GameObject("CityMoatWater_Root");
            root.transform.position = Vector3.zero;

            Mesh waterMesh = BuildSubdividedQuadMesh(24, 6);
            CreateMoatStrip(root.transform, "Moat_North", waterMesh, waterMat, bedMat, new Vector3(0f, 0.038f, 31.8f), new Vector2(69.6f, 6.0f));
            CreateMoatStrip(root.transform, "Moat_South", waterMesh, waterMat, bedMat, new Vector3(0f, 0.038f, -31.8f), new Vector2(69.6f, 6.0f));
            CreateMoatStrip(root.transform, "Moat_East",  waterMesh, waterMat, bedMat, new Vector3(31.8f, 0.038f, 0f), new Vector2(6.0f, 57.6f));
            CreateMoatStrip(root.transform, "Moat_West",  waterMesh, waterMat, bedMat, new Vector3(-31.8f, 0.038f, 0f), new Vector2(6.0f, 57.6f));
        }

        private static void CreateMoatStrip(Transform parent, string name, Mesh mesh, Material waterMat, Material bedMat, Vector3 pos, Vector2 size)
        {
            if (bedMat != null)
            {
                var bed = GameObject.CreatePrimitive(PrimitiveType.Quad);
                bed.name = name + "_Bed";
                bed.transform.SetParent(parent, false);
                bed.transform.position = new Vector3(pos.x, -1.25f, pos.z);
                bed.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                bed.transform.localScale = new Vector3(size.x, size.y, 1f);
                Destroy(bed.GetComponent<Collider>());
                var br = bed.GetComponent<MeshRenderer>();
                br.sharedMaterial = bedMat;
                br.shadowCastingMode = ShadowCastingMode.Off;
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = new Vector3(size.x, 1f, size.y);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = waterMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static Mesh BuildSubdividedQuadMesh(int segX, int segZ)
        {
            var mesh = new Mesh { name = "SubdividedWaterPlane" };
            int vxCount = (segX + 1) * (segZ + 1);
            var verts = new Vector3[vxCount];
            var uvs = new Vector2[vxCount];
            var normals = new Vector3[vxCount];

            int idx = 0;
            for (int z = 0; z <= segZ; z++)
            {
                float tz = z / (float)segZ;
                for (int x = 0; x <= segX; x++)
                {
                    float tx = x / (float)segX;
                    verts[idx] = new Vector3(tx - 0.5f, 0f, tz - 0.5f);
                    uvs[idx] = new Vector2(tx, tz);
                    normals[idx] = Vector3.up;
                    idx++;
                }
            }

            var tris = new int[segX * segZ * 6];
            int t = 0;
            for (int z = 0; z < segZ; z++)
            {
                for (int x = 0; x < segX; x++)
                {
                    int bl = z * (segX + 1) + x;
                    int br = bl + 1;
                    int tl = bl + (segX + 1);
                    int tr = tl + 1;

                    tris[t++] = bl; tris[t++] = tl; tris[t++] = tr;
                    tris[t++] = bl; tris[t++] = tr; tris[t++] = br;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.normals = normals;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void EnsureRuntimeGrassNearTrees()
        {
            if (GameObject.Find("FullMeadowGrass_3D") != null) return;

            var oldClusters = GameObject.Find("CartoonGrassClusters");
            if (oldClusters != null) Destroy(oldClusters);

            GameObject grassPrefab = Survival2D.Core.ArkonModels.Load("CartoonGrass_Tripo");
            if (grassPrefab == null) return;

            var grassRoot = new GameObject("FullMeadowGrass_3D");
            var rng = new System.Random(20261202);

            Bounds b = MeasureBounds(grassPrefab);
            float baseWidth = Mathf.Max(0.1f, Mathf.Max(b.size.x, b.size.z));

            Material[] sharedGrassMats = null;
            Material[] sharedOuterGrassMats = null;
            Mesh[] sharedGrassMeshes = null;
            int idx = 0;

            void SpawnGrassTile(float px, float pz, float tileWidth, float baseY)
            {
                bool isOuter = Mathf.Abs(px) >= 29.0f || Mathf.Abs(pz) >= 29.0f;
                float s = tileWidth / baseWidth;
                GameObject inst = Instantiate(grassPrefab, grassRoot.transform);
                inst.name = $"CartoonGrass_{idx++}";
                inst.transform.localScale = Vector3.one * s;
                inst.transform.rotation = Quaternion.Euler(0f, rng.Next(0, 4) * 90f, 0f);
                // Sink the brown dirt base (~48% of height) underneath the ground plane so only grass blades show
                inst.transform.position = new Vector3(px, baseY - (b.min.y + b.size.y * 0.48f) * s, pz);

                foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                {
                    Destroy(col);
                }

                var grassFilters = inst.GetComponentsInChildren<MeshFilter>(true);
                if (sharedGrassMeshes == null)
                {
                    SimplifyHierarchyMeshes(inst, 48);
                    sharedGrassMeshes = new Mesh[grassFilters.Length];
                    for (int gf = 0; gf < grassFilters.Length; gf++)
                    {
                        sharedGrassMeshes[gf] = grassFilters[gf] != null ? grassFilters[gf].sharedMesh : null;
                    }
                }
                else
                {
                    for (int gf = 0; gf < grassFilters.Length && gf < sharedGrassMeshes.Length; gf++)
                    {
                        if (grassFilters[gf] != null && sharedGrassMeshes[gf] != null)
                            grassFilters[gf].sharedMesh = sharedGrassMeshes[gf];
                    }
                }

                if (sharedGrassMats == null)
                {
                    StylizeHierarchy(inst, colorTint: new Color(2.35f, 1.88f, 1.15f, 1f), saturation: 1.18f, outlineWidth: 0f, rampSmooth: 0.025f);
                    var firstRend = inst.GetComponentInChildren<Renderer>();
                    if (firstRend != null)
                    {
                        sharedGrassMats = firstRend.sharedMaterials;
                        sharedOuterGrassMats = new Material[sharedGrassMats.Length];
                        for (int m = 0; m < sharedGrassMats.Length; m++)
                        {
                            Material gm = sharedGrassMats[m];
                            if (gm == null) continue;
                            gm.enableInstancing = true;
                            if (gm.HasProperty(ColorLiftId)) gm.SetFloat(ColorLiftId, 0.14f);
                            if (gm.HasProperty(ShadowColorId)) gm.SetColor(ShadowColorId, new Color(0.68f, 0.58f, 0.34f, 1f));
                            if (gm.HasProperty(RampThresholdId)) gm.SetFloat(RampThresholdId, 0.36f);
                            if (gm.HasProperty(SpecStrengthId)) gm.SetFloat(SpecStrengthId, 0.10f);
                            if (gm.HasProperty("_WindStrength")) gm.SetFloat("_WindStrength", 0.085f);
                            if (gm.HasProperty("_WindSpeed")) gm.SetFloat("_WindSpeed", 2.1f);

                            // Lighter green grass variant for all grass outside the gates (not white/snow)
                            var ogm = new Material(gm);
                            ogm.name = gm.name + "_OuterLight";
                            ogm.enableInstancing = true;
                            if (ogm.HasProperty(BaseColorId))
                            {
                                Color c = ogm.GetColor(BaseColorId);
                                ogm.SetColor(BaseColorId, new Color(c.r * 0.96f, c.g * 1.38f, c.b * 0.92f, 1f));
                            }
                            if (ogm.HasProperty(SaturationId)) ogm.SetFloat(SaturationId, 1.08f);
                            if (ogm.HasProperty(ColorLiftId)) ogm.SetFloat(ColorLiftId, 0.20f);
                            if (ogm.HasProperty(ShadowColorId)) ogm.SetColor(ShadowColorId, new Color(0.72f, 0.78f, 0.44f, 1f));
                            if (ogm.HasProperty(RampThresholdId)) ogm.SetFloat(RampThresholdId, 0.28f);
                            sharedOuterGrassMats[m] = ogm;
                        }
                    }
                }

                Material[] targetMats = isOuter && sharedOuterGrassMats != null ? sharedOuterGrassMats : sharedGrassMats;
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    if (targetMats != null) r.sharedMaterials = targetMats;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = true;
                }
            }

            // 1. Fill all 4 inner green quadrants (including under all houses) right up to road & plaza edges without overlapping floors
            const float innerTileWidth = 4.40f;
            const float halfInner = innerTileWidth * 0.5f;
            float[] innerCoords = { 5.10f, 8.85f, 12.55f, 16.05f, 19.55f, 23.05f, 26.55f };
            for (int ix = 0; ix < innerCoords.Length; ix++)
            {
                float ax = innerCoords[ix];
                for (int iz = 0; iz < innerCoords.Length; iz++)
                {
                    float az = innerCoords[iz];
                    // Skip any tile whose footprint would overlap the 20.6x20.6 plaza floor (+-10.30f)
                    if (ax - halfInner < 10.32f && az - halfInner < 10.32f) continue;

                    // Keep connecting house paths clear of grass blades
                    if (!IsOverlappingHousePath(ax, az)) SpawnGrassTile(ax, az, innerTileWidth, 0.010f);
                    if (!IsOverlappingHousePath(-ax, az)) SpawnGrassTile(-ax, az, innerTileWidth, 0.010f);
                    if (!IsOverlappingHousePath(ax, -az)) SpawnGrassTile(ax, -az, innerTileWidth, 0.010f);
                    if (!IsOverlappingHousePath(-ax, -az)) SpawnGrassTile(-ax, -az, innerTileWidth, 0.010f);
                }
            }

            // Fill narrow strips between plaza wall (+-10.30f) and HousePath streets (+-12.40f) & street ends
            for (float bx = -21.5f; bx <= -4.1f; bx += 1.90f) SpawnGrassTile(bx,  11.35f, 2.40f, 0.010f);
            for (float bx =   4.1f; bx <= 14.2f; bx += 1.90f) SpawnGrassTile(bx,  11.35f, 2.40f, 0.010f);
            for (float bx = -14.2f; bx <= -4.1f; bx += 1.90f) SpawnGrassTile(bx, -11.35f, 2.40f, 0.010f);
            for (float bx =   4.1f; bx <= 21.5f; bx += 1.90f) SpawnGrassTile(bx, -11.35f, 2.40f, 0.010f);
            SpawnGrassTile( 13.75f,  13.60f, 2.65f, 0.010f);
            SpawnGrassTile(-13.75f, -13.60f, 2.65f, 0.010f);
            SpawnGrassTile(-20.85f,  13.60f, 2.65f, 0.010f);
            SpawnGrassTile( 20.85f, -13.60f, 2.65f, 0.010f);

            // 2. Fill outer green backdrop around the perimeter walls (including under outer houses)
            const float outerStep = 7.40f;
            const float outerTileWidth = 8.40f;
            for (float gx = -43.5f; gx <= 43.5f; gx += outerStep)
            {
                for (float gz = -43.5f; gz <= 43.5f; gz += outerStep)
                {
                    if (Mathf.Abs(gx) < 30.8f && Mathf.Abs(gz) < 30.8f) continue;
                    SpawnGrassTile(gx, gz, outerTileWidth, 0.005f);
                }
            }
        }

        private void ScatterCartoonRocksOnGrass()
        {
            if (GameObject.Find("VillageRocks_Root") != null) return;
            GameObject rockPrefab = Survival2D.Core.ArkonModels.Load("PedraRocha");
            if (rockPrefab == null) return;

            var root = new GameObject("VillageRocks_Root");
            Bounds rb = MeasureBounds(rockPrefab);
            float baseWidth = Mathf.Max(0.1f, Mathf.Max(rb.size.x, rb.size.z));

            // 14 curated rock spots across all 4 green quadrants (well clear of roads, paths, houses, plaza, and lake)
            (Vector2 pos, float width, float yaw)[] rockSpots =
            {
                // NW quadrant
                (new Vector2( -6.8f,  23.8f), 1.65f,  25f),
                (new Vector2(-24.2f,  22.5f), 2.25f, 110f),
                (new Vector2(-23.5f,   7.2f), 1.35f, 200f),
                // NE quadrant (around park & lake shoreline)
                (new Vector2( 24.5f,  23.2f), 2.10f,  55f),
                (new Vector2( 14.8f,  23.5f), 1.20f, 145f),
                (new Vector2( 25.4f,   7.0f), 1.55f, 280f),
                (new Vector2( 14.5f,   6.8f), 1.10f,  15f),
                // SE quadrant
                (new Vector2( 24.5f, -23.8f), 2.30f,  95f),
                (new Vector2(  6.8f, -22.8f), 1.40f, 310f),
                (new Vector2( 22.8f,  -7.2f), 1.75f, 175f),
                // SW quadrant
                (new Vector2(-23.5f, -23.0f), 2.20f,  40f),
                (new Vector2(-17.8f, -18.5f), 1.15f, 230f),
                (new Vector2( -6.8f, -23.5f), 1.50f, 130f),
                (new Vector2(-23.8f,  -7.4f), 1.85f, 340f),
            };

            Material[] sharedRockMats = null;
            for (int i = 0; i < rockSpots.Length; i++)
            {
                var spot = rockSpots[i];
                float scale = spot.width / baseWidth;

                var holder = new GameObject($"VillageRock_{i}");
                holder.transform.SetParent(root.transform, false);
                holder.transform.position = new Vector3(spot.pos.x, 0.08f, spot.pos.y);
                holder.transform.rotation = Quaternion.Euler(0f, spot.yaw, 0f);
                holder.tag = "Obstacle";

                GameObject rockInst = Instantiate(rockPrefab, holder.transform, false);
                rockInst.name = "PedraRocha_3D";
                rockInst.transform.localScale = Vector3.one * scale;
                rockInst.transform.localPosition = new Vector3(-rb.center.x * scale, -rb.min.y * scale, -rb.center.z * scale);
                foreach (var col in rockInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
                SimplifyHierarchyMeshes(rockInst, 52);

                if (sharedRockMats == null)
                {
                    StylizeHierarchy(rockInst, colorTint: new Color(1.25f, 1.24f, 1.22f, 1f), saturation: 1.45f, outlineWidth: 0.022f, rampSmooth: 0.020f);
                    var firstRend = rockInst.GetComponentInChildren<Renderer>();
                    if (firstRend != null) sharedRockMats = firstRend.sharedMaterials;
                }
                else
                {
                    foreach (var r in rockInst.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r != null) r.sharedMaterials = sharedRockMats;
                    }
                }

                var sph = holder.AddComponent<SphereCollider>();
                sph.radius = spot.width * 0.38f;
                sph.center = new Vector3(0f, rb.size.y * scale * 0.45f, 0f);
            }
        }

        private void ShrinkAmbientParticles()
        {
            var systems = FindObjectsByType<ParticleSystem>();
            for (int i = 0; i < systems.Length; i++)
            {
                var ps = systems[i];
                if (ps == null) continue;
                string n = ps.gameObject.name;
                if (n.Contains("Ambient") || n.Contains("Firefl") || n.Contains("Spark"))
                {
                    var main = ps.main;
                    main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.065f);
                }
            }
        }

        private void RestoreOriginalOpaqueLit(GameObject root)
        {
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) return;

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer) continue;
                if (r.gameObject.name.Contains("RoundShadow")) continue;

                Material[] mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null) continue;

                    Texture tex = src.HasProperty(BaseMapId) ? src.GetTexture(BaseMapId)
                                : (src.HasProperty(MainTexId) ? src.GetTexture(MainTexId)
                                : (src.HasProperty(GltfTexId) ? src.GetTexture(GltfTexId) : src.mainTexture));

                    var lit = new Material(litShader);
                    lit.name = src.name + "_OriginalOpaque";
                    if (tex != null)
                    {
                        lit.SetTexture(BaseMapId, tex);
                        lit.mainTexture = tex;
                    }
                    lit.SetColor(BaseColorId, Color.white);
                    lit.SetFloat("_Surface", 0f);
                    lit.SetFloat("_AlphaClip", 0f);
                    lit.SetInt("_ZWrite", 1);
                    lit.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Back);
                    lit.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    lit.DisableKeyword("_ALPHATEST_ON");
                    lit.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
                    if (src.HasProperty(EmissionColorId))
                    {
                        Color emis = src.GetColor(EmissionColorId);
                        if (emis.maxColorComponent > 0.01f)
                        {
                            lit.EnableKeyword("_EMISSION");
                            lit.SetColor(EmissionColorId, emis);
                        }
                    }
                    mats[m] = lit;
                }
                r.sharedMaterials = mats;
            }
        }

        private void ApplyToEnemies()
        {
            var enemies = FindObjectsByType<IsometricEnemy>();
            for (int i = 0; i < enemies.Length; i++)
            {
                var e = enemies[i];
                if (e == null) continue;
                if (stylizedObjects.Contains(e.gameObject)) continue;

                int eLayer = LayerMask.NameToLayer("Enemy");
                e.gameObject.layer = eLayer >= 0 ? eLayer : CharacterOcclusionSilhouette.EnemyLayerIndex;
                StylizeHierarchy(e.gameObject, colorTint: new Color(1.14f, 1.04f, 1.08f, 1f), saturation: 1.62f, outlineWidth: 0.032f, rampSmooth: 0.030f);
                EnableCharacterOcclusionStencil(e.gameObject);
                Transform dummy = null;
                if (e.transform.Find("EnemyRoundShadow") == null)
                {
                    EnsureRoundShadow(e.transform, "EnemyRoundShadow", 1.35f, ref dummy, parentToTarget: true);
                }
            }
        }

        private void AttachHeroSword(GameObject player)
        {
            if (player == null) return;
            GameObject swordPrefab = Survival2D.Core.ArkonModels.Load("HeroSword_Tripo");
            if (swordPrefab == null) return;

            Animator anim = player.GetComponentInChildren<Animator>();
            Transform rightHand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            Transform swordPivot = null;
            foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "SwordAttachPivot") { swordPivot = t; }
                else if (rightHand == null && t.name.Contains("RightHand")) { rightHand = t; }
            }

            if (rightHand == null && swordPivot != null) rightHand = swordPivot.parent;
            if (rightHand == null) return;

            if (swordPivot == null)
            {
                var pGo = new GameObject("SwordAttachPivot");
                swordPivot = pGo.transform;
                swordPivot.SetParent(rightHand, false);
            }

            swordPivot.gameObject.layer = player.layer;
            swordPivot.gameObject.SetActive(true);
            for (int c = swordPivot.childCount - 1; c >= 0; c--)
            {
                GameObject oldChild = swordPivot.GetChild(c).gameObject;
                oldChild.SetActive(false);
                Destroy(oldChild);
            }

            float parentScale = Mathf.Max(0.001f, rightHand.lossyScale.x);
            Bounds sb = MeasureBounds(swordPrefab);
            Vector3 hiltLocal = new Vector3(sb.center.x, sb.min.y + sb.size.y * 0.16f, sb.min.z + sb.size.z * 0.16f);
            Vector3 tipLocal = new Vector3(sb.center.x, sb.max.y - sb.size.y * 0.05f, sb.max.z - sb.size.z * 0.05f);
            Vector3 hiltToTip = tipLocal - hiltLocal;
            float swordLen = Mathf.Max(0.1f, hiltToTip.magnitude);
            float worldScale = 1.45f / swordLen;

            swordPivot.localScale = Vector3.one * (worldScale / parentScale);
            swordPivot.localRotation = Quaternion.identity;
            swordPivot.localPosition = Vector3.zero;

            GameObject swordInst = Instantiate(swordPrefab, swordPivot, false);
            swordInst.name = "HeroSwordMesh";
            swordInst.transform.localScale = Vector3.one;
            // Align hilt->tip along -Y and flip 180Â° around blade axis so the curved cutting edge faces forward/outward
            Quaternion alignRot = Quaternion.AngleAxis(180f, Vector3.down) * Quaternion.FromToRotation(hiltToTip.normalized, Vector3.down);
            swordInst.transform.localRotation = alignRot;
            swordInst.transform.localPosition = -(alignRot * hiltLocal);

            foreach (var col in swordInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var r in swordInst.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.gameObject.layer = player.layer;
            }

            var arcMod = player.GetComponentInChildren<Survival2D.Player.OpenSwordArcModifier>(true);
            if (arcMod != null)
            {
                arcMod.SetCustomSwordAxis(swordPivot, Vector3.zero, Vector3.down);
            }

            Survival2D.UI.ArkonInventoryWindow.SetSwordEquippedState(true);
            Survival2D.Inventory.EquipmentManager.Instance?.SyncPlayerAppearance();
        }

        private void AttachHeroShield(GameObject player)
        {
            if (player == null) return;
            GameObject shieldPrefab = Survival2D.Core.ArkonModels.Load("HeroShield_Tripo");
            if (shieldPrefab == null) return;

            Animator anim = player.GetComponentInChildren<Animator>();
            Transform leftLowerArm = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftLowerArm) : null;
            Transform leftHand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            Transform shieldPivot = null;
            foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "ShieldAttachPivot") { shieldPivot = t; }
                else if (leftLowerArm == null && (t.name.Contains("LeftForeArm") || t.name.Contains("LeftLowerArm"))) { leftLowerArm = t; }
                else if (leftHand == null && t.name.Contains("LeftHand")) { leftHand = t; }
            }

            Transform anchor = leftLowerArm != null ? leftLowerArm : leftHand;
            if (anchor == null && shieldPivot != null) anchor = shieldPivot.parent;
            if (anchor == null) return;

            if (shieldPivot == null)
            {
                var pGo = new GameObject("ShieldAttachPivot");
                shieldPivot = pGo.transform;
                shieldPivot.SetParent(anchor, false);
            }
            else if (shieldPivot.parent != anchor)
            {
                shieldPivot.SetParent(anchor, false);
            }

            shieldPivot.gameObject.layer = player.layer;
            shieldPivot.gameObject.SetActive(true);
            for (int c = shieldPivot.childCount - 1; c >= 0; c--)
            {
                GameObject oldChild = shieldPivot.GetChild(c).gameObject;
                oldChild.SetActive(false);
                Destroy(oldChild);
            }

            float parentScale = Mathf.Max(0.001f, anchor.lossyScale.x);
            Bounds sb = MeasureBounds(shieldPrefab);
            float maxDim = Mathf.Max(sb.size.x, Mathf.Max(sb.size.y, sb.size.z));
            float worldScale = 1.15f / Mathf.Max(0.1f, maxDim);

            shieldPivot.localScale = Vector3.one * (worldScale / parentScale);
            shieldPivot.localRotation = Quaternion.identity;
            shieldPivot.localPosition = Vector3.zero;

            GameObject shieldInst = Instantiate(shieldPrefab, shieldPivot, false);
            shieldInst.name = "HeroShieldMesh";
            shieldInst.transform.localScale = Vector3.one;
            shieldInst.transform.localRotation = Quaternion.identity;
            shieldInst.transform.localPosition = -sb.center;

            foreach (var col in shieldInst.GetComponentsInChildren<Collider>(true)) Destroy(col);
            foreach (var r in shieldInst.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.gameObject.layer = player.layer;
            }
            StylizeHierarchy(shieldInst, colorTint: Color.white, saturation: 1.0f, outlineWidth: 0.026f, rampSmooth: 0.012f);

            // Determine thinnest axis (shield face normal) and tallest axis (shield up)
            Vector3 localNormal = Vector3.forward;
            if (sb.size.x <= sb.size.y && sb.size.x <= sb.size.z) localNormal = Vector3.right;
            else if (sb.size.y <= sb.size.x && sb.size.y <= sb.size.z) localNormal = Vector3.up;

            Vector3 localUp = Vector3.up;
            if (localNormal == Vector3.up)
            {
                localUp = sb.size.z >= sb.size.x ? Vector3.forward : Vector3.right;
            }
            else if (sb.size.z > sb.size.y && localNormal != Vector3.forward)
            {
                localUp = Vector3.forward;
            }
            else if (sb.size.x > sb.size.y && localNormal != Vector3.right)
            {
                localUp = Vector3.right;
            }

            var arcMod = player.GetComponentInChildren<Survival2D.Player.OpenSwordArcModifier>(true);
            if (arcMod != null)
            {
                // glTFast 4+ converts glTF's right-handed space to Unity's left-handed space by
                // inverting the X axis, so the shield's decorated face ends up on the opposite
                // side of the thinnest axis in Unity space (the sword needed the same 180Â° flip
                // so its cutting edge faces forward/outward). Mirror the assumed face normal
                // across the YZ plane, or the modifier would point the back of the shield outward.
                Vector3 faceNormal = new Vector3(-localNormal.x, localNormal.y, localNormal.z);
                arcMod.SetCustomShieldAxis(shieldPivot, faceNormal, localUp);
            }

            Survival2D.UI.ArkonInventoryWindow.SetShieldEquippedState(true);
        }

        private void AttachHeroWings(GameObject player)
        {
            if (player == null) return;
            GameObject wingsPrefab = Survival2D.Core.ArkonModels.Load("AsasInicial");
            if (wingsPrefab == null) return;

            Transform wingsPivot = player.transform.Find("WingsAttachPivot");
            if (wingsPivot == null)
            {
                foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "WingsAttachPivot") { wingsPivot = t; break; }
                }
            }

            if (wingsPivot == null)
            {
                var pGo = new GameObject("WingsAttachPivot");
                wingsPivot = pGo.transform;
                wingsPivot.SetParent(player.transform, false);
            }
            else if (wingsPivot.parent != player.transform)
            {
                wingsPivot.SetParent(player.transform, false);
            }

            wingsPivot.gameObject.layer = player.layer;
            wingsPivot.gameObject.SetActive(true);
            for (int c = wingsPivot.childCount - 1; c >= 0; c--)
            {
                GameObject oldChild = wingsPivot.GetChild(c).gameObject;
                oldChild.SetActive(false);
                Destroy(oldChild);
            }

            Bounds wb = MeasureBounds(wingsPrefab);
            bool wingspanAlongZ = wb.size.z >= wb.size.x;
            float span = Mathf.Max(0.2f, Mathf.Max(wb.size.x, wb.size.z));
            float worldScale = 2.15f / span;

            // Tucked against the back: the pair rides on the shoulder blades instead of floating a
            // hand's width behind the body, which is what made it look detached while running.
            wingsPivot.localScale = Vector3.one * worldScale;
            wingsPivot.localRotation = Quaternion.Euler(-14f, 0f, 0f);
            wingsPivot.localPosition = new Vector3(0f, 1.44f, -0.10f);

            GameObject wingsInst = Instantiate(wingsPrefab, wingsPivot, false);
            wingsInst.name = "HeroWingsMesh";
            wingsInst.transform.localScale = Vector3.one;
            wingsInst.transform.localRotation = wingspanAlongZ ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            Vector3 rotatedCenter = wingsInst.transform.localRotation * wb.center;
            wingsInst.transform.localPosition = -rotatedCenter;

            foreach (var col in wingsInst.GetComponentsInChildren<Collider>(true)) Destroy(col);

            // A wing beat opens and closes the pair: each half has to rotate around its own hinge on
            // the spine. Keeping the pair as one rigid mesh can only pitch it forward/back over the
            // shoulders. The split shares the seam line, so the two halves stay joined at the back.
            Transform leftWing, rightWing;
            SplitWingPair(wingsInst, wingsPivot, out leftWing, out rightWing);

            foreach (var r in wingsPivot.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null) r.gameObject.layer = player.layer;
            }
            StylizeHierarchy(wingsPivot.gameObject, colorTint: Color.white, saturation: 1f, outlineWidth: 0.018f, rampSmooth: 0.024f);

            // The halves flap as two panels. The softness has to come from the feathers, so the toon
            // shader gets a cloth flutter that is pinned on the spine and grows towards the tips.
            ApplyWingFlutter(wingsPivot);

            // The cosmic wing texture already paints red cracks between the feathers; masking them and
            // pushing the emission turns those veins into small embers without touching the rest.
            // Thresholds are strict on purpose: anything looser catches the dark maroon body of the
            // feathers and the whole wing blows out into a flat glow.
            var emberColor = new Color(2.0f, 0.28f, 0.09f, 1f);
            EmissiveMask.ApplyToHierarchy(wingsPivot.gameObject, emberColor, 0.94f, 0.045f, 0.72f, 0.50f, 1.8f);
            var emberMats = new System.Collections.Generic.List<Material>();
            foreach (var emberRenderer in wingsPivot.GetComponentsInChildren<Renderer>(true))
            {
                if (emberRenderer == null) continue;
                foreach (var mat in emberRenderer.sharedMaterials)
                {
                    if (mat != null && EmissiveMask.Supports(mat)) emberMats.Add(mat);
                }
            }
            if (emberMats.Count > 0)
            {
                var flicker = wingsPivot.gameObject.AddComponent<Survival2D.Core.EmberFlicker>();
                flicker.Initialize(emberMats.ToArray(), emberColor, 4.2f, 0.28f);
            }

            var flap = wingsPivot.GetComponent<Survival2D.Player.HeroWingFlapAnimator>()
                    ?? wingsPivot.gameObject.AddComponent<Survival2D.Player.HeroWingFlapAnimator>();
            flap.Initialize(leftWing, rightWing, FindTorsoBone(player), player.transform);
        }

        /// <summary>
        /// Wires the shader-side cloth flutter to the hero's body mesh so the hanging garment tips
        /// follow the walk. The bind-pose mask is measured once here; the material instance is fed
        /// every frame by <see cref="Survival2D.Player.HeroGarmentFlutter"/>.
        /// </summary>
        private void AttachHeroGarmentFlutter(GameObject player)
        {
            if (player == null) return;

            Transform rig = player.transform.Find("HeroFbxVisual");
            if (rig == null)
            {
                foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                {
                    if (t != null && t.name == "HeroFbxVisual") { rig = t; break; }
                }
            }
            if (rig == null) return;

            SkinnedMeshRenderer body = null;
            int best = -1;
            foreach (var smr in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                string n = smr.gameObject.name.ToLowerInvariant();
                if (n.Contains("wing") || n.Contains("sword") || n.Contains("shield")) continue;
                int count = smr.sharedMesh.vertexCount;
                if (count > best) { best = count; body = smr; }
            }
            if (body == null) return;

            var flutter = body.GetComponent<Survival2D.Player.HeroGarmentFlutter>();
            if (flutter == null) flutter = body.gameObject.AddComponent<Survival2D.Player.HeroGarmentFlutter>();
            flutter.Initialize(body);
        }

        /// <summary>
        /// Upper spine of the hero, used so the wings lean with the torso instead of standing bolt
        /// upright behind a running body.
        /// </summary>
        private static Transform FindTorsoBone(GameObject player)
        {
            if (player == null) return null;

            var animator = player.GetComponentInChildren<Animator>(true);
            if (animator != null && animator.isHuman)
            {
                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                if (chest != null) return chest;
                Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
                if (spine != null) return spine;
            }

            Transform fallback = null;
            foreach (var t in player.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("spine02") || n.Contains("spine2") || n == "chest") return t;
                if (fallback == null && (n.Contains("spine01") || n.Contains("spine1") || n.Contains("spine"))) fallback = t;
            }
            return fallback;
        }

        /// <summary>
        /// Enables the shader-side cloth flutter on the wing materials only. The mask is pinned at the
        /// hinge and at the upper wing, so just the hanging feathers at the bottom tips trail behind the
        /// flap like loose fabric.
        /// </summary>
        public static void ApplyWingFlutter(Transform wingsPivot)
        {
            if (wingsPivot == null) return;

            float halfSpan = 0.0001f;
            float minY = 0f, maxY = 0f;
            bool first = true;
            foreach (var filter in wingsPivot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter == null || filter.sharedMesh == null) continue;
                Bounds bounds = filter.sharedMesh.bounds;
                halfSpan = Mathf.Max(halfSpan, bounds.extents.x);
                if (first)
                {
                    minY = bounds.min.y;
                    maxY = bounds.max.y;
                    first = false;
                }
                else
                {
                    minY = Mathf.Min(minY, bounds.min.y);
                    maxY = Mathf.Max(maxY, bounds.max.y);
                }
            }

            // Only the bottom slice of the wing is allowed to move: it starts fading in a bit above the
            // lowest feathers and reaches full strength at the very tips.
            float height = Mathf.Max(0.0001f, maxY - minY);
            float tipTop = minY + height * 0.46f;
            float tipHeight = height * 0.46f;

            foreach (var wingRenderer in wingsPivot.GetComponentsInChildren<Renderer>(true))
            {
                if (wingRenderer == null) continue;
                foreach (var mat in wingRenderer.sharedMaterials)
                {
                    if (mat == null || !mat.HasProperty(WingFlutterId)) continue;
                    mat.SetFloat(WingSpanId, halfSpan);
                    mat.SetFloat(WingTipTopId, tipTop);
                    mat.SetFloat(WingTipHeightId, tipHeight);
                    mat.SetFloat(WingFlutterId, 0.055f);
                    mat.SetFloat(WingFlutterSpeedId, 5.2f);
                    mat.SetFloat(WingFlutterFreqId, 6.5f);
                }
            }
        }

        /// <summary>
        /// Replaces the single wing mesh with two halves that meet exactly at the spine. Both halves
        /// keep the original vertices in the pivot's own space, so rotating a half spins it around the
        /// seam line and the pair never separates at the back.
        /// </summary>
        public static void SplitWingPair(GameObject wingsInst, Transform wingsPivot,
            out Transform leftWing, out Transform rightWing)
        {
            leftWing = null;
            rightWing = null;

            if (wingsInst == null) return;

            var sourceFilter = wingsInst.GetComponentInChildren<MeshFilter>(true);
            var sourceRenderer = sourceFilter != null ? sourceFilter.GetComponent<MeshRenderer>() : null;
            Mesh source = sourceFilter != null ? sourceFilter.sharedMesh : null;

            if (source == null || sourceRenderer == null)
            {
                // Unknown mesh layout: keep the pair whole (it still flaps, just not split).
                rightWing = wingsInst.transform;
                return;
            }

            Quaternion rotation = wingsInst.transform.localRotation;
            Vector3 offset = wingsInst.transform.localPosition;
            Vector3 scale = wingsInst.transform.localScale;
            Material[] materials = sourceRenderer.sharedMaterials;
            int layer = sourceRenderer.gameObject.layer;

            leftWing = BuildWingHalf(source, rotation, offset, scale, false, materials, layer, wingsPivot, "HeroWingLeft",
                sourceRenderer.shadowCastingMode, sourceRenderer.receiveShadows);
            rightWing = BuildWingHalf(source, rotation, offset, scale, true, materials, layer, wingsPivot, "HeroWingRight",
                sourceRenderer.shadowCastingMode, sourceRenderer.receiveShadows);

            if (leftWing == null || rightWing == null)
            {
                // Could not build one of the halves - fall back to the whole mesh rather than an
                // invisible wing.
                if (leftWing != null) Destroy(leftWing.gameObject);
                if (rightWing != null) Destroy(rightWing.gameObject);
                leftWing = null;
                rightWing = wingsInst.transform;
                return;
            }

            if (Application.isPlaying) Destroy(wingsInst);
            else DestroyImmediate(wingsInst);
        }

        private static Transform BuildWingHalf(Mesh source, Quaternion rotation, Vector3 offset, Vector3 scale,
            bool positiveSide, Material[] materials, int layer, Transform parent, string name,
            ShadowCastingMode shadowMode, bool receiveShadows)
        {
            Vector3[] vertices = source.vertices;
            if (vertices == null || vertices.Length == 0) return null;

            int count = vertices.Length;
            var positions = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                positions[i] = rotation * Vector3.Scale(vertices[i], scale) + offset;
            }

            int subMeshCount = Mathf.Max(1, source.subMeshCount);
            var keptTriangles = new List<int>[subMeshCount];
            bool any = false;

            for (int s = 0; s < subMeshCount; s++)
            {
                int[] triangles = source.GetTriangles(s);
                var keep = new List<int>(triangles.Length);
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    float averageX = (positions[triangles[t]].x + positions[triangles[t + 1]].x + positions[triangles[t + 2]].x) / 3f;
                    if ((averageX >= 0f) == positiveSide)
                    {
                        keep.Add(triangles[t]);
                        keep.Add(triangles[t + 1]);
                        keep.Add(triangles[t + 2]);
                        any = true;
                    }
                }
                keptTriangles[s] = keep;
            }

            if (!any) return null;

            var remap = new int[count];
            for (int i = 0; i < count; i++) remap[i] = -1;

            var outVertices = new List<Vector3>(count / 2);
            for (int s = 0; s < subMeshCount; s++)
            {
                var keep = keptTriangles[s];
                for (int i = 0; i < keep.Count; i++)
                {
                    int index = keep[i];
                    if (remap[index] >= 0) continue;
                    remap[index] = outVertices.Count;
                    outVertices.Add(positions[index]);
                }
            }

            var mesh = new Mesh { name = source.name + (positiveSide ? "_Right" : "_Left") };
            if (outVertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(outVertices);

            Vector3[] normals = source.normals;
            if (normals != null && normals.Length == count)
            {
                var outNormals = new Vector3[outVertices.Count];
                for (int i = 0; i < count; i++)
                {
                    if (remap[i] >= 0) outNormals[remap[i]] = rotation * normals[i];
                }
                mesh.SetNormals(outNormals);
            }

            Vector4[] tangents = source.tangents;
            if (tangents != null && tangents.Length == count)
            {
                var outTangents = new Vector4[outVertices.Count];
                for (int i = 0; i < count; i++)
                {
                    if (remap[i] < 0) continue;
                    Vector3 dir = rotation * new Vector3(tangents[i].x, tangents[i].y, tangents[i].z);
                    outTangents[remap[i]] = new Vector4(dir.x, dir.y, dir.z, tangents[i].w);
                }
                mesh.SetTangents(outTangents);
            }

            Vector2[] uv = source.uv;
            if (uv != null && uv.Length == count)
            {
                var outUv = new Vector2[outVertices.Count];
                for (int i = 0; i < count; i++)
                {
                    if (remap[i] >= 0) outUv[remap[i]] = uv[i];
                }
                mesh.SetUVs(0, outUv);
            }

            Color[] colors = source.colors;
            if (colors != null && colors.Length == count)
            {
                var outColors = new Color[outVertices.Count];
                for (int i = 0; i < count; i++)
                {
                    if (remap[i] >= 0) outColors[remap[i]] = colors[i];
                }
                mesh.SetColors(outColors);
            }

            mesh.subMeshCount = subMeshCount;
            for (int s = 0; s < subMeshCount; s++)
            {
                var keep = keptTriangles[s];
                var remapped = new int[keep.Count];
                for (int i = 0; i < keep.Count; i++) remapped[i] = remap[keep[i]];
                mesh.SetTriangles(remapped, s, false);
            }

            if (normals == null || normals.Length != count) mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = shadowMode;
            renderer.receiveShadows = receiveShadows;

            return go.transform;
        }

        private void ApplyVibrantPlayerCartoonParams(GameObject player)
        {
            if (player == null) return;
            var renderers = player.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader != comicToonShader) continue;
                    mat.SetFloat(ColorLiftId, 0.03f);
                    mat.SetColor(ShadowColorId, new Color(0.28f, 0.22f, 0.34f, 1f));
                    mat.SetFloat(RampThresholdId, 0.34f);
                    mat.SetFloat(SpecStrengthId, 0.26f);
                }
            }
        }

        private void EnableCharacterOcclusionStencil(GameObject root)
        {
            if (root == null) return;
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (!r.gameObject.name.Contains("RoundShadow"))
                {
                    r.gameObject.layer = root.layer;
                }
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = true;
                }
                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader != comicToonShader) continue;
                    mat.renderQueue = (int)RenderQueue.Geometry;
                    mat.SetFloat("_StencilRef", 1f);
                    mat.SetFloat("_StencilWriteMask", 1f);
                    mat.SetFloat("_StencilComp", (float)CompareFunction.Always);
                    mat.SetFloat("_StencilPass", (float)StencilOp.Replace);
                }
            }
        }

        private void StylizeHierarchy(GameObject root, Color colorTint, float saturation, float outlineWidth, float rampSmooth)
        {
            if (root == null || comicToonShader == null) return;
            stylizedObjects.Add(root);

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                if (r.gameObject.name.Contains("RoundShadow")) continue;

                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null) continue;

                    if (src.shader == comicToonShader)
                    {
                        src.SetFloat(ColorLiftId, 0f);
                        src.SetFloat(SaturationId, saturation);
                        src.SetFloat(OutlineWidthId, Mathf.Max(src.GetFloat(OutlineWidthId), outlineWidth));
                        src.SetFloat(RampSmoothId, Mathf.Min(src.GetFloat(RampSmoothId), rampSmooth));
                        continue;
                    }

                    // Convert PBR / Lit / glTF material into vibrant ComicToonURP preserving texture & color
                    Material toon = ConvertToComicToon(src, colorTint, saturation, outlineWidth, rampSmooth);
                    if (toon != null)
                    {
                        mats[m] = toon;
                        changed = true;
                    }
                }

                if (changed)
                {
                    r.sharedMaterials = mats;
                }
            }
        }

        private Material ConvertToComicToon(Material src, Color colorTint, float saturation, float outlineWidth, float rampSmooth)
        {
            string cacheKey = $"{src.GetEntityId()}_{colorTint.r:F2}_{colorTint.g:F2}_{colorTint.b:F2}_{saturation:F2}_{outlineWidth:F3}_{rampSmooth:F3}";
            if (toonMatCache.TryGetValue(cacheKey, out Material cached) && cached != null)
            {
                return cached;
            }

            var mat = new Material(comicToonShader);
            mat.name = src.name + "_Cartoon";
            mat.enableInstancing = true;

            Texture tex = null;
            if (src.HasProperty(BaseMapId)) tex = src.GetTexture(BaseMapId);
            if (tex == null && src.HasProperty(MainTexId)) tex = src.GetTexture(MainTexId);
            if (tex == null && src.HasProperty(GltfTexId)) tex = src.GetTexture(GltfTexId);
            if (tex != null)
            {
                mat.SetTexture(BaseMapId, tex);
                Vector2 scale = src.HasProperty(BaseMapId) ? src.GetTextureScale(BaseMapId) : src.mainTextureScale;
                Vector2 offset = src.HasProperty(BaseMapId) ? src.GetTextureOffset(BaseMapId) : src.mainTextureOffset;
                mat.SetTextureScale(BaseMapId, scale);
                mat.SetTextureOffset(BaseMapId, offset);
            }

            Color col = Color.white;
            if (src.HasProperty(BaseColorId)) col = src.GetColor(BaseColorId);
            else if (src.HasProperty(ColorId)) col = src.GetColor(ColorId);
            else if (src.HasProperty(GltfColorId)) col = src.GetColor(GltfColorId);
            col = new Color(col.r * colorTint.r, col.g * colorTint.g, col.b * colorTint.b, 1f);
            mat.SetColor(BaseColorId, col);

            Color emis = Color.black;
            if (src.HasProperty(EmissionColorId)) emis = src.GetColor(EmissionColorId);
            else if (src.HasProperty(GltfEmissiveId)) emis = src.GetColor(GltfEmissiveId);
            mat.SetColor(EmissionColorId, emis);

            mat.SetColor(ShadowColorId, new Color(0.36f, 0.44f, 0.66f, 1f));
            mat.SetFloat(RampThresholdId, 0.38f);
            mat.SetFloat(RampSmoothId, rampSmooth);
            mat.SetFloat(SpecStrengthId, 0.22f);
            mat.SetFloat(ColorLiftId, 0.05f);
            mat.SetFloat(SaturationId, saturation);
            mat.SetFloat(OutlineWidthId, outlineWidth);
            mat.SetColor(OutlineColorId, new Color(0.03f, 0.03f, 0.05f, 1f));
            mat.SetShaderPassEnabled("SRPDefaultUnlit", outlineWidth > 0.0001f);

            toonMatCache[cacheKey] = mat;
            return mat;
        }

        private static void SimplifyHierarchyMeshes(GameObject root, int gridResolution)
        {
            if (root == null) return;
            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null) continue;
                mf.sharedMesh = SimplifyMesh(mf.sharedMesh, gridResolution);
            }
        }

        private static Mesh SimplifyMesh(Mesh src, int gridResolution)
        {
            // Only a fallback for meshes the build-time decimator did not touch. Running it on the
            // already-optimized meshes (grass ~5k, rocks ~6k, lake ~18k verts) melted their silhouettes
            // and smeared the textures, which is exactly what made the scene look bad after the perf pass.
            if (src == null || !src.isReadable || src.vertexCount < 80000 || src.subMeshCount != 1) return src;
            if (simplifiedMeshCache.TryGetValue(src, out Mesh cached) && cached != null) return cached;

            Vector3[] verts = src.vertices;
            Vector3[] norms = src.normals;
            Vector2[] uvs = src.uv;
            int[] tris = src.triangles;
            if (verts == null || tris == null || tris.Length < 3) return src;

            bool hasNorms = norms != null && norms.Length == verts.Length;
            bool hasUvs = uvs != null && uvs.Length == verts.Length;

            Bounds b = src.bounds;
            float maxExtent = Mathf.Max(0.001f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
            float invCell = gridResolution / maxExtent;
            Vector3 bMin = b.min;

            var cellToIndex = new Dictionary<long, int>(verts.Length / 4);
            var sumPos = new List<Vector3>(verts.Length / 4);
            var sumNorm = new List<Vector3>(verts.Length / 4);
            var sumUv = new List<Vector2>(verts.Length / 4);
            var counts = new List<int>(verts.Length / 4);
            var remap = new int[verts.Length];

            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                int cx = Mathf.Clamp((int)((v.x - bMin.x) * invCell), 0, 2047);
                int cy = Mathf.Clamp((int)((v.y - bMin.y) * invCell), 0, 2047);
                int cz = Mathf.Clamp((int)((v.z - bMin.z) * invCell), 0, 2047);
                long key = ((long)cx << 24) | ((long)cy << 12) | (long)cz;

                if (!cellToIndex.TryGetValue(key, out int newIdx))
                {
                    newIdx = sumPos.Count;
                    cellToIndex[key] = newIdx;
                    sumPos.Add(v);
                    sumNorm.Add(hasNorms ? norms[i] : Vector3.up);
                    sumUv.Add(hasUvs ? uvs[i] : Vector2.zero);
                    counts.Add(1);
                }
                else
                {
                    sumPos[newIdx] += v;
                    if (hasNorms) sumNorm[newIdx] += norms[i];
                    if (hasUvs) sumUv[newIdx] += uvs[i];
                    counts[newIdx]++;
                }
                remap[i] = newIdx;
            }

            int vCount = sumPos.Count;
            var newVerts = new Vector3[vCount];
            var newNorms = new Vector3[vCount];
            var newUvs = new Vector2[vCount];
            for (int i = 0; i < vCount; i++)
            {
                float inv = 1f / counts[i];
                newVerts[i] = sumPos[i] * inv;
                newNorms[i] = sumNorm[i].sqrMagnitude > 0.0001f ? sumNorm[i].normalized : Vector3.up;
                newUvs[i] = sumUv[i] * inv;
            }

            var newTris = new List<int>(tris.Length / 2);
            for (int i = 0; i < tris.Length; i += 3)
            {
                int i0 = remap[tris[i]];
                int i1 = remap[tris[i + 1]];
                int i2 = remap[tris[i + 2]];
                if (i0 == i1 || i1 == i2 || i2 == i0) continue;
                newTris.Add(i0);
                newTris.Add(i1);
                newTris.Add(i2);
            }

            if (newTris.Count < 3) return src;

            var mesh = new Mesh
            {
                name = src.name + "_LOD",
                indexFormat = vCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(newVerts);
            mesh.SetNormals(newNorms);
            if (hasUvs) mesh.SetUVs(0, newUvs);
            mesh.SetTriangles(newTris, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);

            simplifiedMeshCache[src] = mesh;
            return mesh;
        }

        private void CreateRoundShadowMaterial()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float ny = (y / (float)(size - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    // Crisp dark cartoon contact shadow (solid center, tight soft rim)
                    float alpha = Mathf.Clamp01(1f - Mathf.SmoothStep(0.68f, 0.98f, r)) * 0.82f;
                    tex.SetPixel(x, y, new Color(0.02f, 0.02f, 0.03f, alpha));
                }
            }
            tex.Apply();

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Unlit/Transparent");
            shadowMat = new Material(unlitShader);
            shadowMat.name = "Mat_CartoonRoundShadow";
            shadowMat.SetFloat("_Surface", 1f);
            shadowMat.SetFloat("_Blend", 0f);
            shadowMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            shadowMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            shadowMat.SetInt("_ZWrite", 0);
            shadowMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            shadowMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
            shadowMat.SetTexture("_BaseMap", tex);
            shadowMat.SetColor("_BaseColor", Color.white);
            shadowMat.mainTexture = tex;
            shadowMat.color = Color.white;
        }

        private void EnsureRoundShadow(Transform target, string shadowName, float diameter, ref Transform shadowOut, bool parentToTarget = false)
        {
            if (target == null || shadowMat == null) return;
            if (shadowOut != null) return;

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = shadowName;
            if (quad.TryGetComponent<Collider>(out var col))
            {
                col.enabled = false;
                Destroy(col);
            }

            if (parentToTarget)
            {
                quad.transform.SetParent(target, false);
                quad.transform.localPosition = new Vector3(0f, 0.042f, 0f);
            }
            else
            {
                quad.transform.position = new Vector3(target.position.x, 0.042f, target.position.z);
                DontDestroyOnLoad(quad);
            }

            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(diameter, diameter * 0.82f, 1f);

            var rend = quad.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = shadowMat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            shadowOut = quad.transform;
        }

        private void EnsurePlayerGroundCircle()
        {
            if (playerShadow == null || playerGroundCircle != null) return;

            if (playerCircleMat == null)
            {
                const int size = 256;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };

                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float nx = (x / (float)(size - 1)) * 2f - 1f;
                        float ny = (y / (float)(size - 1)) * 2f - 1f;
                        float r = Mathf.Sqrt(nx * nx + ny * ny);
                        float theta = Mathf.Atan2(ny, nx);

                        // Outer brush-stroke ring
                        float ringNoise = 0.03f * Mathf.Sin(theta * 5f) + 0.018f * Mathf.Cos(theta * 11f);
                        float outerRing = Mathf.Exp(-Mathf.Pow((r - (0.83f + ringNoise)) / 0.055f, 2f));
                        float midRing = Mathf.Exp(-Mathf.Pow((r - (0.68f - ringNoise * 0.6f)) / 0.035f, 2f)) * 0.65f;

                        // Inner 4-point sweeping diamond / petal strokes
                        float diamondDist = Mathf.Abs(nx) + Mathf.Abs(ny);
                        float diamondArc = Mathf.Exp(-Mathf.Pow((diamondDist - 0.72f) / 0.075f, 2f)) * (0.55f + 0.45f * Mathf.Sin(theta * 4f + 1.2f));

                        // 4 corner nodes
                        float node1 = Mathf.Exp(-((nx - 0.68f) * (nx - 0.68f) + ny * ny) / 0.004f);
                        float node2 = Mathf.Exp(-((nx + 0.68f) * (nx + 0.68f) + ny * ny) / 0.004f);
                        float node3 = Mathf.Exp(-(nx * nx + (ny - 0.68f) * (ny - 0.68f)) / 0.004f);
                        float node4 = Mathf.Exp(-(nx * nx + (ny + 0.68f) * (ny + 0.68f)) / 0.004f);
                        float nodes = Mathf.Clamp01(node1 + node2 + node3 + node4);

                        // Inner center swirl ring
                        float innerRing = Mathf.Exp(-Mathf.Pow((r - 0.25f) / 0.045f, 2f)) * (0.5f + 0.5f * Mathf.Cos(theta * 2f));

                        float strokeAlpha = Mathf.Clamp01(outerRing + midRing + diamondArc * 0.85f + nodes * 0.9f + innerRing * 0.75f);
                        float softShadowFill = Mathf.Clamp01(1f - Mathf.SmoothStep(0.35f, 0.94f, r)) * 0.28f;

                        // Black shadow strokes matching g72-circulo-no-chao
                        Color strokeCol = new Color(0.02f, 0.02f, 0.03f, strokeAlpha * 0.90f);
                        Color shadowCol = new Color(0.01f, 0.01f, 0.02f, softShadowFill);
                        Color finalCol = Color.Lerp(shadowCol, strokeCol, strokeAlpha);
                        finalCol.a = Mathf.Clamp01(Mathf.Max(softShadowFill, strokeAlpha * 0.90f));
                        if (r > 0.97f) finalCol.a = 0f;

                        tex.SetPixel(x, y, finalCol);
                    }
                }
                tex.Apply();

                Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
                if (unlitShader == null) unlitShader = Shader.Find("Unlit/Transparent");
                playerCircleMat = new Material(unlitShader) { name = "Mat_PlayerGroundCircle" };
                playerCircleMat.SetFloat("_Surface", 1f);
                playerCircleMat.SetFloat("_Blend", 0f);
                playerCircleMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                playerCircleMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                playerCircleMat.SetInt("_ZWrite", 0);
                playerCircleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                playerCircleMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 12;
                playerCircleMat.SetTexture(BaseMapId, tex);
                playerCircleMat.SetColor(BaseColorId, Color.white);
                playerCircleMat.mainTexture = tex;
                playerCircleMat.color = Color.white;
            }

            var circleQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            circleQuad.name = "PlayerGroundCircleEffect";
            if (circleQuad.TryGetComponent<Collider>(out var cCol))
            {
                cCol.enabled = false;
                Destroy(cCol);
            }
            circleQuad.transform.SetParent(playerShadow, false);
            circleQuad.transform.localPosition = new Vector3(0f, 0f, -0.006f);
            circleQuad.transform.localRotation = Quaternion.identity;
            circleQuad.transform.localScale = new Vector3(1.18f, 1.18f, 1f);

            var rend = circleQuad.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = playerCircleMat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            playerGroundCircle = circleQuad.transform;
        }
    }
}
