using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Survival2D.Enemies;

namespace Survival2D.Core
{
    /// <summary>
    /// Culls off-camera map props, grass, and NPCs/enemies to keep frame rates above 120 FPS,
    /// and renders a smooth radial darkness vignette that reveals the map around the camera/player as they walk.
    /// </summary>
    [DisallowMultipleComponent]
    public class CameraViewCullerAndFog : MonoBehaviour
    {
        private sealed class CullEntry
        {
            public Transform Root;
            public Renderer[] Renderers;
            public Canvas[] Canvases;
            public Bounds StaticBounds;
            public bool IsDynamic;
            public bool CurrentlyVisible = true;
        }

        private Camera cam;
        private readonly Plane[] frustumPlanes = new Plane[6];
        private readonly List<CullEntry> entries = new List<CullEntry>(512);
        private readonly HashSet<GameObject> trackedObjects = new HashSet<GameObject>();

        private float cullTimer;
        private float rescanTimer = 0.25f;
        private bool scannedStaticProps;

        private RectTransform fogRect;
        private Transform playerTransform;
        private Vector2 smoothedAnchorOffset = Vector2.zero;

        private const float FrustumPadding = 3.6f;

        private void Awake()
        {
            cam = GetComponent<Camera>();
            BuildFogOverlay();
        }

        private void LateUpdate()
        {
            if (cam == null) return;

            rescanTimer -= Time.deltaTime;
            if (rescanTimer <= 0f)
            {
                rescanTimer = 2.5f;
                ScanSceneCullables();
            }

            cullTimer -= Time.deltaTime;
            if (cullTimer <= 0f)
            {
                cullTimer = 0.12f;
                UpdateFrustumCulling();
            }

            UpdateFogOverlay();
        }

        private void BuildFogOverlay()
        {
            var canvasGo = new GameObject("CameraFogOfViewCanvas");
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var fogGo = new GameObject("SmoothFogVignette");
            fogGo.transform.SetParent(canvasGo.transform, false);

            var rawImg = fogGo.AddComponent<RawImage>();
            rawImg.raycastTarget = false;
            rawImg.texture = CreateRadialFogTexture();
            rawImg.color = Color.white;

            fogRect = rawImg.rectTransform;
            fogRect.anchorMin = new Vector2(0.5f, 0.5f);
            fogRect.anchorMax = new Vector2(0.5f, 0.5f);
            fogRect.pivot = new Vector2(0.5f, 0.5f);
            fogRect.sizeDelta = new Vector2(2600f, 1600f);
            fogRect.anchoredPosition = Vector2.zero;
        }

        private static Texture2D CreateRadialFogTexture()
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
                    // Bright clear center (0..0.40), then smooth darkening toward edges outside camera view
                    float t = Mathf.SmoothStep(0.40f, 0.98f, r);
                    float alpha = t * t * 0.76f;
                    tex.SetPixel(x, y, new Color(0.02f, 0.02f, 0.05f, alpha));
                }
            }
            tex.Apply();
            return tex;
        }

        private void UpdateFogOverlay()
        {
            if (fogRect == null || cam == null) return;

            if (playerTransform == null)
            {
                var playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj != null) playerTransform = playerObj.transform;
            }

            Vector2 targetOffset = Vector2.zero;
            if (playerTransform != null)
            {
                Vector3 vp = cam.WorldToViewportPoint(playerTransform.position + Vector3.up * 0.8f);
                targetOffset = new Vector2((vp.x - 0.5f) * 1920f, (vp.y - 0.5f) * 1080f);
            }

            smoothedAnchorOffset = Vector2.Lerp(smoothedAnchorOffset, targetOffset, 7f * Time.deltaTime);

            // Only touch the RectTransform when it actually moved/grew: assigning these every frame
            // dirties the whole canvas (full-screen quad) and forces a rebuild of the UI batch.
            if ((fogRect.anchoredPosition - smoothedAnchorOffset).sqrMagnitude > 0.25f)
            {
                fogRect.anchoredPosition = smoothedAnchorOffset;
            }

            // Scale the bright reveal radius smoothly with camera zoom
            float zoomFactor = cam.orthographic ? Mathf.Clamp(cam.orthographicSize / 8.5f, 0.72f, 1.35f) : 1f;
            float baseW = 2400f * (0.85f + 0.15f * zoomFactor);
            float baseH = 1480f * (0.85f + 0.15f * zoomFactor);
            Vector2 targetSize = new Vector2(baseW, baseH);
            if ((fogRect.sizeDelta - targetSize).sqrMagnitude > 1f)
            {
                fogRect.sizeDelta = targetSize;
            }
        }

        private void ScanSceneCullables()
        {
            // Prune destroyed entries
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].Root == null)
                {
                    entries.RemoveAt(i);
                }
            }

            // 1. Dynamic NPCs / Enemies
            var enemies = FindObjectsByType<IsometricEnemy>();
            for (int i = 0; i < enemies.Length; i++)
            {
                var e = enemies[i];
                if (e == null) continue;
                if (!trackedObjects.Add(e.gameObject)) continue;

                var enemyRenderers = e.GetComponentsInChildren<Renderer>(true);
                // Entry starts as visible, so put the renderers in that state too. A renderer left
                // disabled by a previous cull (or captured that way in the scene bake) would otherwise
                // never be turned back on, because "visible == CurrentlyVisible" short-circuits.
                for (int r = 0; r < enemyRenderers.Length; r++)
                {
                    if (enemyRenderers[r] != null) enemyRenderers[r].enabled = true;
                }

                entries.Add(new CullEntry
                {
                    Root = e.transform,
                    Renderers = enemyRenderers,
                    Canvases = e.GetComponentsInChildren<Canvas>(true),
                    IsDynamic = true,
                    CurrentlyVisible = true
                });
            }

            // 2. Static map props, grass tiles, houses, trees, lamps, walls (scanned ONCE to avoid periodic scene-wide FindObjectsByType hitches)
            if (scannedStaticProps) return;
            scannedStaticProps = true;

            var allTransforms = FindObjectsByType<Transform>();
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null) continue;
                if (!IsCullablePropName(t.name)) continue;

                if (!trackedObjects.Add(t.gameObject)) continue;

                var renderers = t.GetComponentsInChildren<Renderer>(true);
                if (renderers == null || renderers.Length == 0) continue;

                Bounds b = default;
                bool hasBounds = false;
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] == null) continue;
                    if (!hasBounds) { b = renderers[r].bounds; hasBounds = true; }
                    else b.Encapsulate(renderers[r].bounds);
                }
                if (!hasBounds) continue;

                b.Expand(FrustumPadding);
                // Same reason as the dynamic entries: an entry is treated as already visible, so the
                // renderers have to be enabled at scan time or they stay invisible for the whole run.
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] != null) renderers[r].enabled = true;
                }

                entries.Add(new CullEntry
                {
                    Root = t,
                    Renderers = renderers,
                    Canvases = null,
                    StaticBounds = b,
                    IsDynamic = false,
                    CurrentlyVisible = true
                });
            }
        }

        public static bool IsCullablePropName(string n)
        {
            return n.StartsWith("CartoonGrass_")
                || n.StartsWith("MedievalHouse_")
                || n.StartsWith("OuterHouse_")
                || n.StartsWith("MedievalTree_")
                || n.StartsWith("OuterTree_")
                || n.StartsWith("CourtyardWall_")
                || n.StartsWith("CastleWall_")
                || n == "Brazier"
                || n.StartsWith("CourtyardCrate_")
                || n.StartsWith("VillageCrate_")
                || n.StartsWith("CourtyardBench_")
                || n.StartsWith("VillageBench_")
                || n.StartsWith("PlazaStoneStairs_")
                || n.StartsWith("VillageLake_")
                || n.StartsWith("VillageRock_");
        }

        private void UpdateFrustumCulling()
        {
            GeometryUtility.CalculateFrustumPlanes(cam, frustumPlanes);

            for (int i = 0; i < entries.Count; i++)
            {
                CullEntry entry = entries[i];
                if (entry.Root == null) continue;

                Bounds b = entry.IsDynamic
                    ? new Bounds(entry.Root.position + Vector3.up * 1.0f, new Vector3(4.5f, 4.5f, 4.5f))
                    : entry.StaticBounds;

                bool visible = GeometryUtility.TestPlanesAABB(frustumPlanes, b);
                if (visible == entry.CurrentlyVisible) continue;

                entry.CurrentlyVisible = visible;
                if (entry.Renderers != null)
                {
                    for (int r = 0; r < entry.Renderers.Length; r++)
                    {
                        if (entry.Renderers[r] != null) entry.Renderers[r].enabled = visible;
                    }
                }
                if (entry.Canvases != null)
                {
                    for (int c = 0; c < entry.Canvases.Length; c++)
                    {
                        if (entry.Canvases[c] != null) entry.Canvases[c].enabled = visible;
                    }
                }
            }
        }
    }
}
