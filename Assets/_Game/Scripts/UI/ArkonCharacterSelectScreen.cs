using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Survival2D.UI
{
    /// <summary>
    /// Character selection screen showing only owned account characters standing on the bottom-left
    /// cobblestone floor (expanding rightward as new characters are unlocked/purchased).
    /// </summary>
    public class ArkonCharacterSelectScreen : MonoBehaviour
    {
        public struct AccountCharacterInfo
        {
            public string id;
            public string name;
            public string className;
            public string modelResource;
        }

        private static readonly List<AccountCharacterInfo> AccountCharacters = new List<AccountCharacterInfo>
        {
            new AccountCharacterInfo { id = "arkon_pumpkin", name = "FabregasZ", className = "Cavaleiro AbÃ³bora", modelResource = null },
            new AccountCharacterInfo { id = "arkon_char_inicial", name = "Kaelen", className = "GuardiÃ£o de Arkon", modelResource = "Models/CharInicial" }
        };

        public static int SelectedSlotIndex { get; private set; } = 0;
        public static string SelectedCharacterId { get; private set; } = "arkon_pumpkin";
        public static string SelectedCharacterName { get; private set; } = "FabregasZ";
        public static string SelectedCharacterClass { get; private set; } = "Cavaleiro AbÃ³bora";
        public static string SelectedCharacterModelResource { get; private set; } = null;

        public static void AddAccountCharacter(string id, string charName, string className)
        {
            for (int i = 0; i < AccountCharacters.Count; i++)
            {
                if (AccountCharacters[i].id == id) return;
            }
            AccountCharacters.Add(new AccountCharacterInfo { id = id, name = charName, className = className, modelResource = null });
        }

        private float prevTimeScale = 1f;
        private CanvasGroup rootGroup;
        private RectTransform bgRect;
        private readonly List<RectTransform> slotRoots = new List<RectTransform>();
        private Button startButton;
        private Image startButtonBg;
        private bool startButtonUsesArt;
        private Text statusPrompt;
        private CanvasGroup startButtonGroup;
        private HeroPreviewStudio studio;
        private readonly List<HeroPreviewStudio> slotStudios = new List<HeroPreviewStudio>();
        private AudioSource lobbyMusicSource;

        private int selectedIndex = -1;
        private bool startingGame;
        private float fadeOutTimer;
        private float animTime;
        private const float FadeOutDuration = 0.42f;

        public static ArkonCharacterSelectScreen Show(float restoredTimeScale)
        {
            var go = new GameObject("ArkonCharacterSelectScreen");
            DontDestroyOnLoad(go);
            var screen = go.AddComponent<ArkonCharacterSelectScreen>();
            screen.prevTimeScale = restoredTimeScale > 0.01f ? restoredTimeScale : 1f;
            Time.timeScale = 0f;
            return screen;
        }

        private void Awake()
        {
            IsShowing = true;
            EnsureEventSystem();
            studio = HeroPreviewStudio.Create(new Vector3(450f, -200f, 450f), 640, 860, "CharSelectIdle");
            // Keep the lobby preview live: without this the hero camera + Animator stay off
            // (they only run while the inventory is open) and the hero looks frozen.
            if (studio != null) studio.LivePreview = true;
            BuildUI();

            AudioClip lobbyClip = Resources.Load<AudioClip>("Audio/LobbyTheme");
            if (lobbyClip != null)
            {
                lobbyMusicSource = gameObject.AddComponent<AudioSource>();
                lobbyMusicSource.clip = lobbyClip;
                lobbyMusicSource.loop = true;
                lobbyMusicSource.spatialBlend = 0f;
                lobbyMusicSource.volume = 0.65f;
                lobbyMusicSource.ignoreListenerPause = true;
                lobbyMusicSource.Play();
            }
        }

        public static bool IsShowing { get; private set; }

        private static void EnsureEventSystem()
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
            canvas.sortingOrder = 10000;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            rootGroup = gameObject.AddComponent<CanvasGroup>();
            rootGroup.alpha = 0f;

            var backdrop = CreateImage("Backdrop", transform, Color.black);
            StretchFull(backdrop.rectTransform);

            Texture2D bgTex = Resources.Load<Texture2D>("UI/ArkonCharSelectBg");
            if (bgTex != null)
            {
                var bgGo = new GameObject("GothicBackground");
                bgGo.transform.SetParent(transform, false);
                var raw = bgGo.AddComponent<RawImage>();
                raw.texture = bgTex;
                raw.color = new Color(0.92f, 0.92f, 0.96f, 1f);
                raw.raycastTarget = false;
                bgRect = raw.rectTransform;
                StretchFull(bgRect, 0f);
                bgRect.localScale = Vector3.one;
            }

            var topShade = CreateImage("TopShade", transform, new Color(0f, 0f, 0f, 0.42f));
            topShade.rectTransform.anchorMin = new Vector2(0f, 0.88f);
            topShade.rectTransform.anchorMax = Vector2.one;
            topShade.rectTransform.offsetMin = Vector2.zero;
            topShade.rectTransform.offsetMax = Vector2.zero;
            topShade.raycastTarget = false;

            // Header banner art ("SELECIONE O PERSONAGEM") replaces the text title.
            // Falls back to the text title if the banner art fails to load.
            Sprite titleSprite = LoadBannerSprite("UI/LobbyBannerSelecionePersonagem");
            if (titleSprite != null)
            {
                var titleGo = new GameObject("HeaderBanner");
                titleGo.transform.SetParent(transform, false);
                var titleImg = titleGo.AddComponent<Image>();
                titleImg.sprite = titleSprite;
                titleImg.raycastTarget = false;
                var titleRt = titleImg.rectTransform;
                titleRt.anchorMin = new Vector2(0.5f, 1f);
                titleRt.anchorMax = new Vector2(0.5f, 1f);
                titleRt.pivot = new Vector2(0.5f, 1f);
                titleRt.anchoredPosition = new Vector2(0f, -8f);
                titleRt.sizeDelta = new Vector2(720f, 240f);
            }
            else
            {
                var title = CreateText("HeaderTitle", transform, "SELECIONE SEU PERSONAGEM", 30, FontStyle.Bold, new Color(0.96f, 0.84f, 0.52f, 1f));
                title.rectTransform.anchorMin = new Vector2(0.5f, 1f);
                title.rectTransform.anchorMax = new Vector2(0.5f, 1f);
                title.rectTransform.pivot = new Vector2(0.5f, 1f);
                title.rectTransform.anchoredPosition = new Vector2(0f, -20f);
                title.rectTransform.sizeDelta = new Vector2(820f, 46f);
                var titleShadow = title.gameObject.AddComponent<Shadow>();
                titleShadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
                titleShadow.effectDistance = new Vector2(2f, -2f);
            }

            // Spawn owned account characters on bottom-left floor, expanding to the right
            slotStudios.Clear();
            for (int i = 0; i < AccountCharacters.Count; i++)
            {
                HeroPreviewStudio s = i == 0
                    ? studio
                    : HeroPreviewStudio.CreateForModel(new Vector3(450f + i * 240f, -200f, 450f), AccountCharacters[i].modelResource, 640, 860);
                if (s != null) s.LivePreview = true;
                slotStudios.Add(s);
                BuildCharacterFloorSlot(i);
            }

            statusPrompt = CreateText(
                "SelectionPrompt",
                transform,
                "Clique no personagem para selecionar",
                22,
                FontStyle.Bold,
                new Color(0.86f, 0.86f, 0.90f, 1f)
            );
            statusPrompt.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            statusPrompt.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            statusPrompt.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            statusPrompt.rectTransform.anchoredPosition = new Vector2(0f, 200f);
            statusPrompt.rectTransform.sizeDelta = new Vector2(900f, 36f);

            var btnGo = new GameObject("StartGameButton");
            btnGo.transform.SetParent(transform, false);
            var btnRect = btnGo.AddComponent<RectTransform>();
            btnRect.anchorMin = new Vector2(0.5f, 0f);
            btnRect.anchorMax = new Vector2(0.5f, 0f);
            btnRect.pivot = new Vector2(0.5f, 0.5f);
            btnRect.anchoredPosition = new Vector2(0f, 80f);
            btnRect.sizeDelta = new Vector2(450f, 150f);

            startButtonGroup = btnGo.AddComponent<CanvasGroup>();
            startButtonGroup.alpha = 0.35f;

            // Start button art ("INICIAR JOGO" banner) replaces the brown box + text label.
            // Falls back to the old box + label if the art fails to load.
            Sprite startSprite = LoadBannerSprite("UI/LobbyBotaoIniciarJogo");
            startButtonUsesArt = startSprite != null;
            startButtonBg = btnGo.AddComponent<Image>();
            if (startButtonUsesArt)
            {
                startButtonBg.sprite = startSprite;
                startButtonBg.color = Color.white;
            }
            else
            {
                startButtonBg.color = new Color(0.25f, 0.14f, 0.08f, 0.92f);
                var btnOutline = btnGo.AddComponent<Outline>();
                btnOutline.effectColor = new Color(0.95f, 0.72f, 0.24f, 0.95f);
                btnOutline.effectDistance = new Vector2(2.5f, -2.5f);
            }

            startButton = btnGo.AddComponent<Button>();
            startButton.interactable = false;
            startButton.targetGraphic = startButtonBg;
            startButton.onClick.AddListener(OnStartGameClicked);

            if (!startButtonUsesArt)
            {
                var startLabel = CreateText("StartLabel", btnGo.transform, "INICIAR JOGO", 30, FontStyle.Bold, new Color(0.98f, 0.88f, 0.56f, 1f));
                StretchFull(startLabel.rectTransform);
                var lblShadow = startLabel.gameObject.AddComponent<Shadow>();
                lblShadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
                lblShadow.effectDistance = new Vector2(2f, -2f);
            }
        }

        private void BuildCharacterFloorSlot(int index)
        {
            var slotGo = new GameObject($"CharSlot_{index + 1}");
            slotGo.transform.SetParent(transform, false);
            var slotRect = slotGo.AddComponent<RectTransform>();
            slotRect.anchorMin = new Vector2(0f, 0f);
            slotRect.anchorMax = new Vector2(0f, 0f);
            slotRect.pivot = new Vector2(0.5f, 0f);
            // Bottom-left cobblestone floor for first character, additional characters placed to the right
            slotRect.anchoredPosition = new Vector2(340f + index * 270f, 68f);
            slotRect.sizeDelta = new Vector2(360f, 490f);

            var hitImg = slotGo.AddComponent<Image>();
            hitImg.color = new Color(0f, 0f, 0f, 0.001f);
            var btn = slotGo.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            int captured = index;
            btn.onClick.AddListener(() => SelectCharacter(captured));

            var shadowGo = new GameObject("FloorContactShadow");
            shadowGo.transform.SetParent(slotRect, false);
            var shadowImg = shadowGo.AddComponent<Image>();
            shadowImg.sprite = CreateSoftShadowSprite();
            shadowImg.color = new Color(0f, 0f, 0f, 0.62f);
            shadowImg.raycastTarget = false;
            var shadowRt = shadowImg.rectTransform;
            shadowRt.anchorMin = new Vector2(0.5f, 0f);
            shadowRt.anchorMax = new Vector2(0.5f, 0f);
            shadowRt.pivot = new Vector2(0.5f, 0.5f);
            shadowRt.anchoredPosition = new Vector2(0f, 22f);
            shadowRt.sizeDelta = new Vector2(180f, 44f);

            var heroGo = new GameObject("Live3DCharacter");
            heroGo.transform.SetParent(slotRect, false);
            var heroRaw = heroGo.AddComponent<RawImage>();
            HeroPreviewStudio slotStudio = index < slotStudios.Count ? slotStudios[index] : studio;
            heroRaw.texture = slotStudio != null ? slotStudio.HeroTexture : null;
            heroRaw.raycastTarget = false;
            StretchFull(heroRaw.rectTransform);

            slotRoots.Add(slotRect);
        }

        private void SelectCharacter(int index)
        {
            if (startingGame || index < 0 || index >= AccountCharacters.Count) return;
            selectedIndex = index;
            SelectedSlotIndex = index;
            SelectedCharacterId = AccountCharacters[index].id;
            SelectedCharacterName = AccountCharacters[index].name;
            SelectedCharacterClass = AccountCharacters[index].className;
            SelectedCharacterModelResource = AccountCharacters[index].modelResource;

            if (statusPrompt != null)
            {
                statusPrompt.text = $"Selecionado: {SelectedCharacterName} ({SelectedCharacterClass})";
                statusPrompt.color = new Color(0.98f, 0.88f, 0.52f, 1f);
            }

            if (startButton != null)
            {
                startButton.interactable = true;
                // With the banner art the button stays white; the red tint is only for the old box style.
                if (!startButtonUsesArt) startButtonBg.color = new Color(0.76f, 0.24f, 0.10f, 0.98f);
                startButtonGroup.alpha = 1f;
            }

            // Selection spotlight + breathing on the chosen hero.
            for (int i = 0; i < slotStudios.Count; i++)
            {
                if (slotStudios[i] != null) slotStudios[i].SetSelected(i == index);
            }
        }

        private void OnStartGameClicked()
        {
            if (startingGame || selectedIndex < 0) return;
            ApplySelectedCharacterModelToPlayer();
            startingGame = true;
            fadeOutTimer = 0f;
            rootGroup.blocksRaycasts = false;
        }

        private static void ApplySelectedCharacterModelToPlayer()
        {
            if (string.IsNullOrEmpty(SelectedCharacterModelResource)) return;
            var player = GameObject.FindGameObjectWithTag("Player");
            if (player == null) return;

            GameObject prefab = Survival2D.Core.ArkonModels.Load(SelectedCharacterModelResource);
            if (prefab == null) return;

            // Hide original character body renderers while keeping sword, shield, wings, and shadow intact
            foreach (var r in player.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string n = r.transform.root.name;
                bool keep = false;
                Transform cur = r.transform;
                while (cur != null && cur != player.transform)
                {
                    if (cur.name == "SwordAttachPivot" || cur.name == "ShieldAttachPivot" || cur.name == "WingsAttachPivot" || cur.name == "PlayerRoundShadow")
                    {
                        keep = true;
                        break;
                    }
                    cur = cur.parent;
                }
                if (!keep) r.enabled = false;
            }

            var existingCustom = player.transform.Find("CustomSelectedHeroVisual");
            if (existingCustom != null) Destroy(existingCustom.gameObject);

            var inst = Instantiate(prefab, player.transform, false);
            inst.name = "CustomSelectedHeroVisual";
            inst.layer = player.layer;

            Bounds b = new Bounds(inst.transform.position, Vector3.zero);
            bool hasB = false;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                r.gameObject.layer = player.layer;
                if (!hasB) { b = r.bounds; hasB = true; }
                else b.Encapsulate(r.bounds);
            }
            float h = hasB ? Mathf.Max(0.1f, b.size.y) : 1f;
            float scale = 2.15f / h;
            Quaternion rot = (hasB && b.size.x < b.size.z) ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            Vector3 localCenter = hasB ? rot * (b.center - inst.transform.position) : Vector3.zero;
            float localMinY = hasB ? (b.min.y - inst.transform.position.y) : 0f;
            inst.transform.localScale = Vector3.one * scale;
            inst.transform.localRotation = rot;
            inst.transform.localPosition = hasB
                ? new Vector3(-localCenter.x * scale, -localMinY * scale, -localCenter.z * scale)
                : Vector3.zero;
            foreach (var col in inst.GetComponentsInChildren<Collider>(true)) Destroy(col);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            animTime += dt;

            for (int i = 0; i < slotRoots.Count; i++)
            {
                if (slotRoots[i] == null) continue;
                float targetScale = (selectedIndex == i) ? 1.07f : 1f;
                float next = Mathf.Lerp(slotRoots[i].localScale.x, targetScale, dt * 10f);
                slotRoots[i].localScale = new Vector3(next, next, 1f);
            }

            if (startingGame)
            {
                fadeOutTimer += dt;
                float a = 1f - Mathf.Clamp01(fadeOutTimer / FadeOutDuration);
                rootGroup.alpha = a;
                if (lobbyMusicSource != null) lobbyMusicSource.volume = 0.65f * a;
                if (fadeOutTimer >= FadeOutDuration)
                {
                    if (lobbyMusicSource != null) lobbyMusicSource.Stop();
                    Time.timeScale = prevTimeScale;
                    Destroy(gameObject);
                }
                return;
            }

            rootGroup.alpha = Mathf.MoveTowards(rootGroup.alpha, 1f, dt * 3.5f);

            if (selectedIndex >= 0 && startButton != null)
            {
                float pulse = 1f + Mathf.Sin(animTime * 4f) * 0.03f;
                startButton.transform.localScale = Vector3.one * pulse;

                if (Keyboard.current != null &&
                    (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
                {
                    OnStartGameClicked();
                }
            }
        }

        private void OnDestroy()
        {
            IsShowing = false;
            for (int i = 0; i < slotStudios.Count; i++)
            {
                if (slotStudios[i] != null) Destroy(slotStudios[i].gameObject);
            }
            slotStudios.Clear();
            if (studio != null) Destroy(studio.gameObject);
        }

        // Loads a lobby banner sprite. Prefers the real PNG sprite (if the image
        // was added to Resources), otherwise decodes the embedded base64 text asset
        // (UI/<name>B64.txt) that carries the same image. Returns null if neither exists.
        private static Sprite LoadBannerSprite(string resourceName)
        {
            Sprite sprite = Resources.Load<Sprite>(resourceName);
            if (sprite != null) return sprite;
            TextAsset b64 = Resources.Load<TextAsset>(resourceName + "B64");
            if (b64 == null) return null;
            try
            {
                byte[] png = Convert.FromBase64String(b64.text);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(png)) return null;
                return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            catch
            {
                return null;
            }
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

        private static Sprite CreateSoftShadowSprite()
        {
            const int w = 64, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            {
                float ny = (y / (float)(h - 1)) * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x / (float)(w - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - Mathf.SmoothStep(0.25f, 1.0f, r));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
        }
    }
}
