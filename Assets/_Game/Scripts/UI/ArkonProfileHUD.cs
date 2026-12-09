using UnityEngine;
using UnityEngine.UI;
using Survival2D.Core;
using Survival2D.Inventory;

namespace Survival2D.UI
{
    /// <summary>
    /// Top-left ARKON character profile HUD displaying the clean pumpkin portrait frame,
    /// live character level (starting at 1), and name directly over the ornate frame.
    /// </summary>
    public class ArkonProfileHUD : MonoBehaviour
    {
        private GameObject hudRoot;
        private Text levelText;
        private Text nameText;
        private Text xpText;
        private Image xpFill;
        private int lastScore;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            if (FindAnyObjectByType<ArkonProfileHUD>() != null) return;
            var go = new GameObject("ArkonProfileHUD");
            DontDestroyOnLoad(go);
            go.AddComponent<ArkonProfileHUD>();
        }

        private void Awake()
        {
            BuildUI();
        }

        private void Start()
        {
            if (GameManager.Instance != null)
            {
                lastScore = GameManager.Instance.Score;
                GameManager.Instance.onScoreChanged.AddListener(OnScoreChanged);
            }
            if (CharacterStats.Instance != null)
            {
                CharacterStats.Instance.OnStatsUpdated += RefreshProfile;
            }
            RefreshProfile();
        }

        private void OnScoreChanged(int newScore)
        {
            lastScore = newScore;
            RefreshProfile();
        }

        private void Update()
        {
            bool hideForScreens = ArkonLoadingScreen.IsShowing || ArkonCharacterSelectScreen.IsShowing;

            if (hudRoot != null && hudRoot.activeSelf == hideForScreens)
            {
                hudRoot.SetActive(!hideForScreens);
            }
        }

        private void BuildUI()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            hudRoot = new GameObject("ProfileRoot");
            hudRoot.transform.SetParent(transform, false);
            var rootRect = hudRoot.AddComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0f, 1f);
            rootRect.anchorMax = new Vector2(0f, 1f);
            rootRect.pivot = new Vector2(0f, 1f);
            rootRect.anchoredPosition = new Vector2(18f, -14f);
            rootRect.sizeDelta = new Vector2(420f, 138f);

            // Clean profile frame image (baked text already removed)
            var frameGo = new GameObject("ProfileFrame");
            frameGo.transform.SetParent(hudRoot.transform, false);
            var frameImg = frameGo.AddComponent<Image>();
            Texture2D tex = Resources.Load<Texture2D>("UI/ArkonProfileFrame");
            if (tex != null)
            {
                frameImg.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                frameImg.preserveAspect = true;
            }
            StretchFull(frameImg.rectTransform);

            // Live level directly centered inside the crimson shield
            levelText = CreateText("LiveLevelText", hudRoot.transform, "Nv. 1", 13, FontStyle.Bold, new Color(0.98f, 0.90f, 0.62f, 1f));
            levelText.horizontalOverflow = HorizontalWrapMode.Overflow;
            levelText.verticalOverflow = VerticalWrapMode.Overflow;
            levelText.rectTransform.anchorMin = new Vector2(0.322f, 0.400f);
            levelText.rectTransform.anchorMax = new Vector2(0.404f, 0.600f);
            levelText.rectTransform.offsetMin = Vector2.zero;
            levelText.rectTransform.offsetMax = Vector2.zero;
            var lvlShadow = levelText.gameObject.AddComponent<Shadow>();
            lvlShadow.effectColor = Color.black;
            lvlShadow.effectDistance = new Vector2(1.5f, -1.5f);

            // Live hero name on the upper half of the ornate nameplate
            nameText = CreateText("LiveNameText", hudRoot.transform, "FabregasZ", 19, FontStyle.Bold, new Color(0.98f, 0.86f, 0.44f, 1f));
            nameText.horizontalOverflow = HorizontalWrapMode.Overflow;
            nameText.verticalOverflow = VerticalWrapMode.Overflow;
            nameText.rectTransform.anchorMin = new Vector2(0.450f, 0.520f);
            nameText.rectTransform.anchorMax = new Vector2(0.930f, 0.700f);
            nameText.rectTransform.offsetMin = Vector2.zero;
            nameText.rectTransform.offsetMax = Vector2.zero;
            var nameShadow = nameText.gameObject.AddComponent<Shadow>();
            nameShadow.effectColor = Color.black;
            nameShadow.effectDistance = new Vector2(1.8f, -1.8f);

            // Experience bar on the lower half of the nameplate: quiet, but it tells the player how
            // close the next level is without opening any menu.
            var barBgGo = new GameObject("XpBarBg");
            barBgGo.transform.SetParent(hudRoot.transform, false);
            var barBg = barBgGo.AddComponent<Image>();
            barBg.color = new Color(0.07f, 0.05f, 0.04f, 0.90f);
            barBg.raycastTarget = false;
            barBg.rectTransform.anchorMin = new Vector2(0.468f, 0.398f);
            barBg.rectTransform.anchorMax = new Vector2(0.795f, 0.478f);
            barBg.rectTransform.offsetMin = Vector2.zero;
            barBg.rectTransform.offsetMax = Vector2.zero;
            var barOutline = barBgGo.AddComponent<Outline>();
            barOutline.effectColor = new Color(0.70f, 0.50f, 0.16f, 0.85f);
            barOutline.effectDistance = new Vector2(1f, -1f);

            var fillGo = new GameObject("XpFill");
            fillGo.transform.SetParent(barBgGo.transform, false);
            xpFill = fillGo.AddComponent<Image>();
            xpFill.color = new Color(0.99f, 0.72f, 0.18f, 1f);
            xpFill.raycastTarget = false;
            xpFill.type = Image.Type.Filled;
            xpFill.fillMethod = Image.FillMethod.Horizontal;
            xpFill.fillOrigin = 0;
            xpFill.fillAmount = 0f;
            xpFill.rectTransform.anchorMin = Vector2.zero;
            xpFill.rectTransform.anchorMax = Vector2.one;
            xpFill.rectTransform.offsetMin = new Vector2(1.5f, 1.5f);
            xpFill.rectTransform.offsetMax = new Vector2(-1.5f, -1.5f);

            xpText = CreateText("XpText", hudRoot.transform, "0 / 300 XP", 10, FontStyle.Bold, new Color(0.86f, 0.74f, 0.44f, 0.98f));
            xpText.horizontalOverflow = HorizontalWrapMode.Overflow;
            xpText.verticalOverflow = VerticalWrapMode.Overflow;
            xpText.alignment = TextAnchor.MiddleLeft;
            xpText.rectTransform.anchorMin = new Vector2(0.800f, 0.380f);
            xpText.rectTransform.anchorMax = new Vector2(0.930f, 0.496f);
            xpText.rectTransform.offsetMin = Vector2.zero;
            xpText.rectTransform.offsetMax = Vector2.zero;
        }

        public void RefreshProfile()
        {
            int lvl = CharacterStats.Instance != null ? CharacterStats.Instance.Level : 1;
            string heroName = CharacterStats.Instance != null ? CharacterStats.Instance.GetHeroName() : "FabregasZ";
            int xp = CharacterStats.Instance != null ? CharacterStats.Instance.currentXP : 0;
            int xpNeeded = CharacterStats.Instance != null ? Mathf.Max(1, CharacterStats.Instance.xpToNextLevel) : 300;

            if (levelText != null) levelText.text = $"Nv. {lvl}";
            if (nameText != null) nameText.text = heroName;
            if (xpText != null) xpText.text = $"{xp} / {xpNeeded} XP";
            if (xpFill != null) xpFill.fillAmount = Mathf.Clamp01((float)xp / xpNeeded);
        }

        private static Text CreateText(string name, Transform parent, string text, int size, FontStyle style, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
