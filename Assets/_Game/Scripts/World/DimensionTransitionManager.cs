using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Survival2D.Core;
using Survival2D.Enemies;
using Survival2D.Player;

namespace Survival2D.World
{
    public enum GameDimension
    {
        PedraClara,
        BosqueAurelia,
        TerrasErmas,
        MargemLago,
        EstradaValenfort
    }

    /// <summary>
    /// Automatically transitions the player to another dimension/map with a smooth fade
    /// whenever they cross any of Pedra-Clara's 4 bridges, and provides a glowing return portal back to the city.
    /// </summary>
    public class DimensionTransitionManager : MonoBehaviour
    {
        public static DimensionTransitionManager Instance { get; private set; }
        public static GameDimension CurrentDimension { get; private set; } = GameDimension.PedraClara;

        private Transform playerTransform;
        private Rigidbody playerRb;
        private IsometricPlayerController playerCtrl;

        private Canvas fadeCanvas;
        private CanvasGroup fadeGroup;
        private Text fadeTitleText;
        private Text fadeSubtitleText;

        private bool isTransitioning;
        private float portalCooldown;
        private GameDimension returnOriginGate = GameDimension.BosqueAurelia;

        private readonly List<GameObject> hiddenCityObjects = new List<GameObject>();
        private readonly Dictionary<GameDimension, GameObject> dimensionArenas = new Dictionary<GameDimension, GameObject>();
        private readonly Dictionary<GameDimension, Vector3> returnPortalPositions = new Dictionary<GameDimension, Vector3>();

        private Color defaultFogColor;
        private float defaultFogStart;
        private float defaultFogEnd;
        private Color defaultLightColor;
        private float defaultLightIntensity;
        private Light mainDirLight;
        private bool savedDefaults;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<DimensionTransitionManager>() != null) return;
            var go = new GameObject("ArkonDimensionTransitionManager");
            DontDestroyOnLoad(go);
            go.AddComponent<DimensionTransitionManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            CurrentDimension = GameDimension.PedraClara;
            BuildFadeOverlay();
        }

        private void BuildFadeOverlay()
        {
            var canvasGo = new GameObject("DimensionFadeCanvas");
            canvasGo.transform.SetParent(transform, false);
            fadeCanvas = canvasGo.AddComponent<Canvas>();
            fadeCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            fadeCanvas.sortingOrder = 950;
            canvasGo.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasGo.GetComponent<CanvasScaler>().referenceResolution = new Vector2(1920f, 1080f);

            var bgGo = new GameObject("FadePanel");
            bgGo.transform.SetParent(canvasGo.transform, false);
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.02f, 0.02f, 0.04f, 1f);
            bgImg.raycastTarget = false;
            var rt = bgImg.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            fadeGroup = bgGo.AddComponent<CanvasGroup>();
            fadeGroup.alpha = 0f;
            fadeGroup.blocksRaycasts = false;

            var titleGo = new GameObject("Title");
            titleGo.transform.SetParent(bgGo.transform, false);
            fadeTitleText = titleGo.AddComponent<Text>();
            fadeTitleText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            fadeTitleText.fontSize = 44;
            fadeTitleText.fontStyle = FontStyle.Bold;
            fadeTitleText.alignment = TextAnchor.MiddleCenter;
            fadeTitleText.color = new Color(1f, 0.84f, 0.36f, 1f);
            var trt = fadeTitleText.rectTransform;
            trt.anchorMin = new Vector2(0.1f, 0.48f);
            trt.anchorMax = new Vector2(0.9f, 0.62f);
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            var subGo = new GameObject("Subtitle");
            subGo.transform.SetParent(bgGo.transform, false);
            fadeSubtitleText = subGo.AddComponent<Text>();
            fadeSubtitleText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            fadeSubtitleText.fontSize = 22;
            fadeSubtitleText.alignment = TextAnchor.MiddleCenter;
            fadeSubtitleText.color = new Color(0.85f, 0.90f, 0.96f, 1f);
            var srt = fadeSubtitleText.rectTransform;
            srt.anchorMin = new Vector2(0.1f, 0.38f);
            srt.anchorMax = new Vector2(0.9f, 0.48f);
            srt.offsetMin = Vector2.zero;
            srt.offsetMax = Vector2.zero;
        }

        private void Update()
        {
            if (isTransitioning) return;
            if (portalCooldown > 0f) portalCooldown -= Time.deltaTime;

            if (playerTransform == null)
            {
                var p = GameObject.FindGameObjectWithTag("Player");
                if (p != null)
                {
                    playerTransform = p.transform;
                    playerRb = p.GetComponent<Rigidbody>();
                    playerCtrl = p.GetComponent<IsometricPlayerController>();
                }
                return;
            }

            if (portalCooldown > 0f) return;

            Vector3 pos = playerTransform.position;

            if (CurrentDimension == GameDimension.PedraClara)
            {
                // Detect crossing the outer end of any of the 4 bridges
                if (pos.z <= -35.2f && Mathf.Abs(pos.x) <= 3.2f)
                {
                    StartCoroutine(TransitionToDimension(GameDimension.BosqueAurelia, GameDimension.BosqueAurelia));
                }
                else if (pos.z >= 35.2f && Mathf.Abs(pos.x) <= 3.2f)
                {
                    StartCoroutine(TransitionToDimension(GameDimension.TerrasErmas, GameDimension.TerrasErmas));
                }
                else if (pos.x >= 35.2f && Mathf.Abs(pos.z) <= 3.2f)
                {
                    StartCoroutine(TransitionToDimension(GameDimension.MargemLago, GameDimension.MargemLago));
                }
                else if (pos.x <= -35.2f && Mathf.Abs(pos.z) <= 3.2f)
                {
                    StartCoroutine(TransitionToDimension(GameDimension.EstradaValenfort, GameDimension.EstradaValenfort));
                }
            }
            else if (returnPortalPositions.TryGetValue(CurrentDimension, out Vector3 portalPos))
            {
                Vector3 d = pos - portalPos;
                d.y = 0f;
                if (d.sqrMagnitude <= 4.4f) // within 2.1m of return portal
                {
                    StartCoroutine(TransitionToDimension(GameDimension.PedraClara, returnOriginGate));
                }
            }
        }

        private IEnumerator TransitionToDimension(GameDimension target, GameDimension gateDirection)
        {
            isTransitioning = true;
            portalCooldown = 2.5f;

            if (!savedDefaults)
            {
                savedDefaults = true;
                defaultFogColor = RenderSettings.fogColor;
                defaultFogStart = RenderSettings.fogStartDistance;
                defaultFogEnd = RenderSettings.fogEndDistance;
                mainDirLight = FindAnyObjectByType<Light>();
                if (mainDirLight != null && mainDirLight.type == LightType.Directional)
                {
                    defaultLightColor = mainDirLight.color;
                    defaultLightIntensity = mainDirLight.intensity;
                }
            }

            (string title, string sub) = GetDimensionDisplay(target);
            fadeTitleText.text = title;
            fadeSubtitleText.text = sub;
            if (playerCtrl != null) playerCtrl.CancelAutoMove();

            // Fade Out
            float t = 0f;
            while (t < 1f)
            {
                t += Time.unscaledDeltaTime * 2.6f;
                fadeGroup.alpha = Mathf.Clamp01(t);
                yield return null;
            }

            // Switch environment
            if (target == GameDimension.PedraClara)
            {
                SetAllDimensionsInactive();
                SetCityObjectsActive(true);
                RestoreDefaultAtmosphere();

                Vector3 returnPos = gateDirection switch
                {
                    GameDimension.BosqueAurelia => new Vector3(0f, 0.1f, -25.8f),
                    GameDimension.TerrasErmas => new Vector3(0f, 0.1f, 25.8f),
                    GameDimension.MargemLago => new Vector3(25.8f, 0.1f, 0f),
                    _ => new Vector3(-25.8f, 0.1f, 0f),
                };
                TeleportPlayer(returnPos);
                CurrentDimension = GameDimension.PedraClara;
                IsometricSpawner.Instance?.SetDimensionMode(false, Vector3.zero, 45f);
            }
            else
            {
                returnOriginGate = gateDirection;
                SetCityObjectsActive(false);
                SetAllDimensionsInactive();

                Vector3 arrivalPos = ActivateDimension(target);
                TeleportPlayer(arrivalPos);
                CurrentDimension = target;
            }

            yield return new WaitForSecondsRealtime(0.18f);

            // Fade In
            t = 1f;
            while (t > 0f)
            {
                t -= Time.unscaledDeltaTime * 2.4f;
                fadeGroup.alpha = Mathf.Clamp01(t);
                yield return null;
            }

            isTransitioning = false;
        }

        private void TeleportPlayer(Vector3 worldPos)
        {
            if (playerRb != null)
            {
                playerRb.useGravity = true;
                playerRb.linearVelocity = Vector3.zero;
                playerRb.position = worldPos;
            }
            if (playerTransform != null)
            {
                playerTransform.position = worldPos;
            }
        }

        private void SetCityObjectsActive(bool active)
        {
            if (!active)
            {
                hiddenCityObjects.Clear();
                string[] cityNames =
                {
                    "CityPerimeterAndBackdrop", "CentralPlaza", "CityMoatWater_Root",
                    "FullMeadowGrass_3D", "VillageRocks_Root", "CityGroundCollider",
                    "NPC_CapitaoRowan", "NPC_MercadoraElara", "NPC_FerreiroBorin"
                };
                for (int i = 0; i < cityNames.Length; i++)
                {
                    var obj = GameObject.Find(cityNames[i]);
                    if (obj != null && obj.activeSelf)
                    {
                        obj.SetActive(false);
                        hiddenCityObjects.Add(obj);
                    }
                }
                foreach (var go in FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
                {
                    if (go == null) continue;
                    string n = go.name;
                    if ((n.StartsWith("MedievalHouse") || n.StartsWith("MedievalTree") || n.StartsWith("Courtyard") || n.StartsWith("CastleWall_") || n.StartsWith("Village")) && go.gameObject.activeSelf)
                    {
                        go.gameObject.SetActive(false);
                        hiddenCityObjects.Add(go.gameObject);
                    }
                }
            }
            else
            {
                for (int i = 0; i < hiddenCityObjects.Count; i++)
                {
                    if (hiddenCityObjects[i] != null) hiddenCityObjects[i].SetActive(true);
                }
                hiddenCityObjects.Clear();
            }
        }

        private void SetAllDimensionsInactive()
        {
            var bosque = GameObject.Find("BosqueAurelia_Root");
            if (bosque != null) bosque.SetActive(false);

            foreach (var kv in dimensionArenas)
            {
                if (kv.Value != null) kv.Value.SetActive(false);
            }
        }

        private Vector3 ActivateDimension(GameDimension dim)
        {
            if (dim == GameDimension.BosqueAurelia)
            {
                var bosque = GameObject.Find("BosqueAurelia_Root");
                if (bosque != null) bosque.SetActive(true);

                Vector3 portalPos = new Vector3(0f, 0.1f, -38.5f);
                EnsureReturnPortal(dim, bosque != null ? bosque.transform : null, portalPos);
                returnPortalPositions[dim] = portalPos;

                ApplyDimensionAtmosphere(new Color(0.12f, 0.22f, 0.12f), 55f, 115f, new Color(0.95f, 0.96f, 0.85f), 1.05f);
                IsometricSpawner.Instance?.SetDimensionMode(true, new Vector3(0f, 0f, -61f), 20f);
                return new Vector3(0f, 0.25f, -43.0f);
            }

            Vector3 arenaCenter = dim switch
            {
                GameDimension.TerrasErmas => new Vector3(0f, 0f, 220f),
                GameDimension.MargemLago => new Vector3(220f, 0f, 0f),
                _ => new Vector3(-220f, 0f, 0f),
            };

            if (!dimensionArenas.TryGetValue(dim, out GameObject arena) || arena == null)
            {
                arena = BuildProceduralDimensionArena(dim, arenaCenter);
                dimensionArenas[dim] = arena;
            }
            arena.SetActive(true);

            Vector3 retPortal = arenaCenter + new Vector3(0f, 0.1f, -19.5f);
            EnsureReturnPortal(dim, arena.transform, retPortal);
            returnPortalPositions[dim] = retPortal;

            switch (dim)
            {
                case GameDimension.TerrasErmas:
                    ApplyDimensionAtmosphere(new Color(0.14f, 0.10f, 0.18f), 45f, 105f, new Color(0.92f, 0.78f, 0.98f), 0.95f);
                    break;
                case GameDimension.MargemLago:
                    ApplyDimensionAtmosphere(new Color(0.08f, 0.22f, 0.28f), 50f, 115f, new Color(0.82f, 0.96f, 1.0f), 1.08f);
                    break;
                case GameDimension.EstradaValenfort:
                    ApplyDimensionAtmosphere(new Color(0.24f, 0.18f, 0.10f), 50f, 115f, new Color(1.0f, 0.88f, 0.70f), 1.12f);
                    break;
            }

            IsometricSpawner.Instance?.SetDimensionMode(true, arenaCenter, 19f);
            return arenaCenter + new Vector3(0f, 0.2f, -14.0f);
        }

        private GameObject BuildProceduralDimensionArena(GameDimension dim, Vector3 center)
        {
            var root = new GameObject($"DimensionArena_{dim}");
            root.transform.position = center;

            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "DimensionGround";
            ground.transform.SetParent(root.transform, false);
            ground.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(54f, 1f, 54f);

            Color floorCol = dim switch
            {
                GameDimension.TerrasErmas => new Color(0.22f, 0.18f, 0.24f, 1f),
                GameDimension.MargemLago => new Color(0.18f, 0.36f, 0.34f, 1f),
                _ => new Color(0.46f, 0.38f, 0.22f, 1f),
            };
            Shader sh = Shader.Find("Survival2D/ComicToonURP") ?? Shader.Find("Universal Render Pipeline/Lit");
            var floorMat = new Material(sh);
            if (floorMat.HasProperty("_BaseColor")) floorMat.SetColor("_BaseColor", floorCol);
            floorMat.color = floorCol;
            ground.GetComponent<Renderer>().sharedMaterial = floorMat;

            // Perimeter boundary walls
            for (int side = 0; side < 4; side++)
            {
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = $"DimWall_{side}";
                wall.tag = "Obstacle";
                wall.transform.SetParent(root.transform, false);
                bool alongX = side < 2;
                float sign = (side % 2 == 0) ? 1f : -1f;
                wall.transform.localPosition = alongX ? new Vector3(0f, 1.2f, sign * 25.5f) : new Vector3(sign * 25.5f, 1.2f, 0f);
                wall.transform.localScale = alongX ? new Vector3(52f, 2.4f, 1.2f) : new Vector3(1.2f, 2.4f, 52f);
                wall.GetComponent<Renderer>().sharedMaterial = floorMat;
            }

            // Decorative rocks / trees around arena
            GameObject rockPrefab = Resources.Load<GameObject>("Models/PedraRocha");
            if (rockPrefab != null)
            {
                var rng = new System.Random((int)dim * 9173 + 17);
                for (int i = 0; i < 12; i++)
                {
                    float rx = (float)(rng.NextDouble() * 38.0 - 19.0);
                    float rz = (float)(rng.NextDouble() * 38.0 - 19.0);
                    if (Mathf.Abs(rx) < 4.5f && rz < -10f) continue;
                    var r = Instantiate(rockPrefab, root.transform, false);
                    r.transform.localPosition = new Vector3(rx, 0f, rz);
                    r.transform.localRotation = Quaternion.Euler(0f, rng.Next(0, 360), 0f);
                    r.transform.localScale = Vector3.one * (1.2f + (float)rng.NextDouble() * 1.1f);
                    r.tag = "Obstacle";
                }
            }

            return root;
        }

        private void EnsureReturnPortal(GameDimension dim, Transform parent, Vector3 worldPos)
        {
            string pName = $"ReturnPortal_{dim}";
            if (GameObject.Find(pName) != null) return;

            var portal = new GameObject(pName);
            if (parent != null) portal.transform.SetParent(parent, true);
            portal.transform.position = worldPos;

            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "PortalGlow";
            ring.transform.SetParent(portal.transform, false);
            ring.transform.localScale = new Vector3(3.0f, 0.05f, 3.0f);
            Destroy(ring.GetComponent<Collider>());

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(unlit);
            Color glow = new Color(0.20f, 0.88f, 1.0f, 0.92f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", glow);
            mat.color = glow;
            ring.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private void ApplyDimensionAtmosphere(Color fogCol, float fogStart, float fogEnd, Color lightCol, float lightIntensity)
        {
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogStartDistance = fogStart;
            RenderSettings.fogEndDistance = fogEnd;
            if (mainDirLight != null && mainDirLight.type == LightType.Directional)
            {
                mainDirLight.color = lightCol;
                mainDirLight.intensity = lightIntensity;
            }
        }

        private void RestoreDefaultAtmosphere()
        {
            if (!savedDefaults) return;
            RenderSettings.fogColor = defaultFogColor;
            RenderSettings.fogStartDistance = defaultFogStart;
            RenderSettings.fogEndDistance = defaultFogEnd;
            if (mainDirLight != null && mainDirLight.type == LightType.Directional)
            {
                mainDirLight.color = defaultLightColor;
                mainDirLight.intensity = defaultLightIntensity;
            }
        }

        private static (string title, string sub) GetDimensionDisplay(GameDimension dim)
        {
            return dim switch
            {
                GameDimension.BosqueAurelia => ("BOSQUE DE AURELIA", "DimensÃ£o Sul â€¢ Nv. Recomendado 2"),
                GameDimension.TerrasErmas => ("TERRAS ERMAS DE ARKON", "DimensÃ£o Norte â€¢ Nv. Recomendado 3+"),
                GameDimension.MargemLago => ("MARGEM DO LAGO", "DimensÃ£o Leste â€¢ Nv. Recomendado 2"),
                GameDimension.EstradaValenfort => ("ESTRADA DE VALENFORT", "DimensÃ£o Oeste â€¢ Nv. Recomendado 1"),
                _ => ("PEDRA-CLARA", "Cidade Segura â€¢ Zona Central"),
            };
        }
    }
}
