using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Survival2D.UI
{
    /// <summary>
    /// Animated medieval loading & title screen using ArkonLoadingScreen.jpg.
    /// Pauses gameplay at startup, plays a smooth Ken Burns zoom + rising fire embers + progress bar (0..100%),
    /// and reveals a glowing PLAY button to start the game with a smooth fade-out.
    /// </summary>
    public class ArkonLoadingScreen : MonoBehaviour
    {
        private const string ResourcePath = "UI/ArkonLoadingScreen";
        private const string LogoResourcePath = "UI/ArkonTitleLogo";
        private const float LoadDuration = 2.0f;
        private const float FadeOutDuration = 0.45f;

        private CanvasGroup rootGroup;
        private RectTransform bgRect;
        private RectTransform logoRect;
        private RectTransform shimmerRect;
        private Image progressFill;
        private Text loadingLabel;
        private GameObject loadingBarRoot;
        private GameObject playButtonRoot;
        private RectTransform playButtonRect;
        private CanvasGroup playButtonGroup;

        private struct Ember
        {
            public RectTransform rect;
            public Image img;
            public float speed;
            public float drift;
            public float phase;
            public float maxAlpha;
        }
        private readonly List<Ember> embers = new List<Ember>();

        private float loadProgress;
        private bool loadComplete;
        private bool startingGame;
        private float fadeOutTimer;
        private float prevTimeScale = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void SpawnOnGameStart()
        {
            if (FindAnyObjectByType<ArkonLoadingScreen>() != null) return;
            var go = new GameObject("ArkonLoadingScreenCanvas");
            go.AddComponent<ArkonLoadingScreen>();
        }

        private void Awake()
        {
#if !UNITY_EDITOR
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
#endif
            prevTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            Time.timeScale = 0f;
            IsShowing = true;

            EnsureEventSystem();
            BuildUI();
        }

        public static bool IsShowing { get; private set; }

        private void OnDestroy()
        {
            IsShowing = false;
        }

        private void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        private void BuildUI()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 999;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();
            rootGroup = gameObject.AddComponent<CanvasGroup>();
            rootGroup.alpha = 1f;
            rootGroup.blocksRaycasts = true;

            // 1. Dark backdrop
            var blackBg = CreateImage("Backdrop", transform, new Color(0.03f, 0.03f, 0.05f, 1f));
            StretchFull(blackBg.rectTransform);

            // 2. Arkon Splash Art with AspectRatioFitter (EnvelopeParent) + Ken Burns zoom
            Texture2D splashTex = Resources.Load<Texture2D>(ResourcePath);
            var artGo = new GameObject("SplashArt");
            artGo.transform.SetParent(transform, false);
            var rawImg = artGo.AddComponent<RawImage>();
            rawImg.texture = splashTex;
            rawImg.color = Color.white;
            bgRect = rawImg.rectTransform;
            StretchFull(bgRect);

            if (splashTex != null)
            {
                var fitter = artGo.AddComponent<AspectRatioFitter>();
                fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fitter.aspectRatio = (float)splashTex.width / Mathf.Max(1, splashTex.height);
            }

            // 3. Subtle dark bottom vignette so loading bar & Play button stand out cleanly
            var bottomGrad = CreateImage("BottomVignette", transform, new Color(0.02f, 0.02f, 0.04f, 0.62f));
            bottomGrad.rectTransform.anchorMin = new Vector2(0f, 0f);
            bottomGrad.rectTransform.anchorMax = new Vector2(1f, 0.25f);
            bottomGrad.rectTransform.offsetMin = Vector2.zero;
            bottomGrad.rectTransform.offsetMax = Vector2.zero;
            bottomGrad.raycastTarget = false;

            // 3b. Centered ARKON Title Logo in front of background
            Texture2D logoTex = Resources.Load<Texture2D>(LogoResourcePath);
            if (logoTex != null)
            {
                float logoWidth = 860f;
                float logoHeight = logoWidth * ((float)logoTex.height / Mathf.Max(1, logoTex.width));

                // Snow drifting behind and in front of the metal lettering, so the flakes wrap the
                // logo instead of looking like a flat sticker on top of it.
                ArkonLogoSnow.Attach(transform as RectTransform,
                    new Vector2(logoWidth + 340f, logoHeight + 260f), Vector2.zero,
                    96, 7f, 17f, 0.45f, 0.92f, 30f, 72f, new Vector2(0.5f, 0.5f), "LogoSnowTitleBack");

                var logoGo = new GameObject("ArkonTitleLogo");
                logoGo.transform.SetParent(transform, false);
                var logoImg = logoGo.AddComponent<RawImage>();
                logoImg.texture = logoTex;
                logoImg.color = Color.white;
                logoImg.raycastTarget = false;

                logoRect = logoImg.rectTransform;
                logoRect.anchorMin = new Vector2(0.5f, 0.5f);
                logoRect.anchorMax = new Vector2(0.5f, 0.5f);
                logoRect.pivot = new Vector2(0.5f, 0.5f);
                logoRect.anchoredPosition = Vector2.zero;
                logoRect.sizeDelta = new Vector2(logoWidth, logoHeight);

                ArkonLogoSnow.Attach(transform as RectTransform,
                    new Vector2(logoWidth + 260f, logoHeight + 220f), Vector2.zero,
                    44, 4f, 10f, 0.55f, 0.98f, 38f, 84f, new Vector2(0.5f, 0.5f), "LogoSnowTitleFront");
            }

            // 4. Floating fire embers overlay
            CreateEmbers(28);

            // 5. Loading Bar Container (bottom center)
            loadingBarRoot = new GameObject("LoadingBarRoot");
            loadingBarRoot.transform.SetParent(transform, false);
            var barRect = loadingBarRoot.AddComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0.5f, 0f);
            barRect.anchorMax = new Vector2(0.5f, 0f);
            barRect.pivot = new Vector2(0.5f, 0.5f);
            barRect.anchoredPosition = new Vector2(0f, 92f);
            barRect.sizeDelta = new Vector2(760f, 64f);

            // Outer ornate gold frame
            var outerFrame = CreateImage("Frame", loadingBarRoot.transform, new Color(0.82f, 0.60f, 0.20f, 0.95f));
            StretchFull(outerFrame.rectTransform);

            // Inner dark track
            var track = CreateImage("Track", outerFrame.rectTransform, new Color(0.08f, 0.05f, 0.05f, 0.96f));
            StretchFull(track.rectTransform, 4f);

            // Progress Fill (bright molten gold -> fiery orange)
            progressFill = CreateImage("Fill", track.rectTransform, new Color(0.95f, 0.62f, 0.14f, 1f));
            progressFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            progressFill.rectTransform.anchorMax = new Vector2(0f, 1f);
            progressFill.rectTransform.offsetMin = new Vector2(2f, 2f);
            progressFill.rectTransform.offsetMax = new Vector2(-2f, -2f);
            progressFill.rectTransform.pivot = new Vector2(0f, 0.5f);

            // Shimmer highlight inside bar
            var shimmer = CreateImage("Shimmer", progressFill.rectTransform, new Color(1f, 0.95f, 0.7f, 0.45f));
            shimmerRect = shimmer.rectTransform;
            shimmerRect.anchorMin = new Vector2(0f, 0f);
            shimmerRect.anchorMax = new Vector2(0f, 1f);
            shimmerRect.sizeDelta = new Vector2(46f, 0f);

            // Loading percentage text
            loadingLabel = CreateText("LoadingText", loadingBarRoot.transform, "CARREGANDO ARKON... 0%", 24, FontStyle.Bold, new Color(1f, 0.92f, 0.72f, 1f));
            loadingLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            loadingLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
            loadingLabel.rectTransform.anchoredPosition = new Vector2(0f, 26f);
            loadingLabel.rectTransform.sizeDelta = new Vector2(0f, 36f);

            // 6. Stylized Medieval PLAY Button (revealed at 100%)
            playButtonRoot = new GameObject("PlayButtonRoot");
            playButtonRoot.transform.SetParent(transform, false);
            playButtonRect = playButtonRoot.AddComponent<RectTransform>();
            playButtonRect.anchorMin = new Vector2(0.5f, 0f);
            playButtonRect.anchorMax = new Vector2(0.5f, 0f);
            playButtonRect.pivot = new Vector2(0.5f, 0.5f);
            playButtonRect.anchoredPosition = new Vector2(0f, 108f);
            playButtonGroup = playButtonRoot.AddComponent<CanvasGroup>();
            playButtonGroup.alpha = 0f;

            Texture2D playBtnTex = Resources.Load<Texture2D>("UI/ArkonPlayButton");
            var btn = playButtonRoot.AddComponent<Button>();
            if (playBtnTex != null)
            {
                float btnWidth = 450f;
                float btnHeight = btnWidth * ((float)playBtnTex.height / Mathf.Max(1, playBtnTex.width));
                playButtonRect.sizeDelta = new Vector2(btnWidth, btnHeight);

                var playRaw = playButtonRoot.AddComponent<RawImage>();
                playRaw.texture = playBtnTex;
                playRaw.color = Color.white;
                btn.targetGraphic = playRaw;

                var colors = btn.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1f, 0.95f, 0.85f, 1f);
                colors.pressedColor = new Color(0.78f, 0.72f, 0.68f, 1f);
                btn.colors = colors;
            }
            else
            {
                playButtonRect.sizeDelta = new Vector2(360f, 88f);
                var btnBorder = CreateImage("Border", playButtonRoot.transform, new Color(0.95f, 0.72f, 0.24f, 1f));
                StretchFull(btnBorder.rectTransform);

                var btnBg = CreateImage("ButtonBg", btnBorder.rectTransform, new Color(0.56f, 0.10f, 0.10f, 1f));
                StretchFull(btnBg.rectTransform, 5f);
                btn.targetGraphic = btnBg;

                var colors = btn.colors;
                colors.normalColor = new Color(0.62f, 0.11f, 0.11f, 1f);
                colors.highlightedColor = new Color(0.84f, 0.18f, 0.14f, 1f);
                colors.pressedColor = new Color(0.42f, 0.07f, 0.07f, 1f);
                btn.colors = colors;

                var btnLabel = CreateText("PlayText", btnBg.rectTransform, "PLAY", 38, FontStyle.Bold, new Color(1f, 0.93f, 0.70f, 1f));
                StretchFull(btnLabel.rectTransform);
                var outline = btnLabel.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0.15f, 0.04f, 0.02f, 0.95f);
                outline.effectDistance = new Vector2(2f, -2f);
            }
            btn.onClick.AddListener(OnPlayClicked);

            playButtonRoot.SetActive(false);
        }

        private void CreateEmbers(int count)
        {
            for (int i = 0; i < count; i++)
            {
                var eImg = CreateImage($"Ember_{i}", transform, new Color(1f, 0.58f, 0.14f, 0.8f));
                eImg.raycastTarget = false;
                var rt = eImg.rectTransform;
                float size = Random.Range(4f, 10f);
                rt.sizeDelta = new Vector2(size, size);
                rt.anchoredPosition = new Vector2(Random.Range(-920f, 920f), Random.Range(-540f, 540f));

                embers.Add(new Ember
                {
                    rect = rt,
                    img = eImg,
                    speed = Random.Range(42f, 115f),
                    drift = Random.Range(14f, 40f),
                    phase = Random.Range(0f, Mathf.PI * 2f),
                    maxAlpha = Random.Range(0.45f, 0.95f)
                });
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float t = Time.unscaledTime;

            // Keep background static (no Ken Burns zoom or pan) while keeping rising embers below
            if (logoRect != null)
            {
                float logoZoom = 1.0f + (0.5f - 0.5f * Mathf.Cos(t * 0.45f)) * 0.055f;
                logoRect.localScale = Vector3.one * logoZoom;
            }

            // Animate rising fire embers
            for (int i = 0; i < embers.Count; i++)
            {
                var e = embers[i];
                Vector2 p = e.rect.anchoredPosition;
                p.y += e.speed * dt;
                p.x += Mathf.Sin(t * 1.8f + e.phase) * e.drift * dt;
                if (p.y > 580f)
                {
                    p.y = -580f;
                    p.x = Random.Range(-920f, 920f);
                }
                e.rect.anchoredPosition = p;
                float flicker = 0.55f + 0.45f * Mathf.Sin(t * 5.0f + e.phase);
                e.img.color = new Color(1f, 0.60f, 0.16f, e.maxAlpha * flicker);
            }

            if (startingGame)
            {
                fadeOutTimer += dt;
                float a = 1f - Mathf.Clamp01(fadeOutTimer / FadeOutDuration);
                rootGroup.alpha = a;
                if (fadeOutTimer >= FadeOutDuration)
                {
                    Destroy(gameObject);
                }
                return;
            }

            if (!loadComplete)
            {
                loadProgress = Mathf.Min(1f, loadProgress + dt / LoadDuration);
                float eased = 1f - Mathf.Pow(1f - loadProgress, 2.2f);
                if (progressFill != null)
                {
                    progressFill.rectTransform.anchorMax = new Vector2(eased, 1f);
                }
                if (shimmerRect != null)
                {
                    shimmerRect.anchoredPosition = new Vector2(Mathf.Repeat(t * 420f, 740f), 0f);
                }
                if (loadingLabel != null)
                {
                    loadingLabel.text = $"CARREGANDO ARKON... {Mathf.RoundToInt(eased * 100f)}%";
                }

                if (loadProgress >= 1f)
                {
                    loadComplete = true;
                    loadingBarRoot.SetActive(false);
                    playButtonRoot.SetActive(true);
                }
            }
            else
            {
                // Fade in + subtle pulse on PLAY button
                playButtonGroup.alpha = Mathf.MoveTowards(playButtonGroup.alpha, 1f, dt * 3.5f);
                float pulse = 1f + Mathf.Sin(t * 3.6f) * 0.035f;
                playButtonRect.localScale = Vector3.one * pulse;

                if (Keyboard.current != null &&
                    (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
                {
                    OnPlayClicked();
                }
            }
        }

        private void OnPlayClicked()
        {
            if (startingGame || !loadComplete) return;
            startingGame = true;
            fadeOutTimer = 0f;
            rootGroup.blocksRaycasts = false;
            ArkonCharacterSelectScreen.Show(prevTimeScale);
        }

        private static Image CreateImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            return img;
        }

        private static Text CreateText(string name, Transform parent, string text, int fontSize, FontStyle style, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        private static void StretchFull(RectTransform rt, float padding = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padding, padding);
            rt.offsetMax = new Vector2(-padding, -padding);
        }
    }
}
