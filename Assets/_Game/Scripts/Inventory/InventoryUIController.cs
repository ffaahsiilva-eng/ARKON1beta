using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Survival2D.UI;

namespace Survival2D.Inventory
{
    /// <summary>
    /// Full functional ARKON Inventory UI matching the exact 5-slot emblem + 6x4 grid reference design
    /// with live Drag & Drop, Rarity glow, Hover Comparison Tooltip, Right-Click Context Menu,
    /// Filter Tabs, and JSON Persistence.
    /// </summary>
    public class InventoryUIController : MonoBehaviour
    {
        public static InventoryUIController Instance { get; private set; }

        private enum BagFilter { Todos, Consumiveis, Outros }

        private struct EquipAnchorDef
        {
            public EquipSlotType type;
            public Vector2 min;
            public Vector2 max;
        }

        private static readonly EquipAnchorDef[] EquipAnchors =
        {
            new EquipAnchorDef { type = EquipSlotType.Asas,         min = new Vector2(0.168f, 0.618f), max = new Vector2(0.318f, 0.798f) },
            new EquipAnchorDef { type = EquipSlotType.Arma,         min = new Vector2(0.062f, 0.394f), max = new Vector2(0.212f, 0.576f) },
            new EquipAnchorDef { type = EquipSlotType.Escudo,       min = new Vector2(0.285f, 0.394f), max = new Vector2(0.432f, 0.576f) },
            new EquipAnchorDef { type = EquipSlotType.AnelEsquerdo, min = new Vector2(0.100f, 0.172f), max = new Vector2(0.242f, 0.344f) },
            new EquipAnchorDef { type = EquipSlotType.AnelDireito,  min = new Vector2(0.256f, 0.172f), max = new Vector2(0.398f, 0.344f) },
        };

        private InventoryManager invMgr;
        private EquipmentManager equipMgr;
        private CharacterStats statsMgr;
        private CurrencyManager currencyMgr;
        private HeroPreviewStudio studio;

        private Canvas rootCanvas;
        private GameObject windowRoot;
        private CanvasGroup windowGroup;
        private RectTransform mainFrameRect;
        private bool isOpen;
        private float openAnimT;

        private readonly Dictionary<BagFilter, Outline> filterOutlines = new Dictionary<BagFilter, Outline>();
        private readonly Dictionary<BagFilter, Image> filterFills = new Dictionary<BagFilter, Image>();
        private readonly Dictionary<BagFilter, Image> filterFrames = new Dictionary<BagFilter, Image>();
        private BagFilter activeFilter = BagFilter.Todos;
        private readonly List<InventorySlot> bagSlots = new List<InventorySlot>();
        private readonly Dictionary<EquipSlotType, EquipmentSlot> equipSlots = new Dictionary<EquipSlotType, EquipmentSlot>();

        private ItemTooltip tooltip;
        private RawImage dragGhost;
        private GameObject contextMenuRoot;
        private Text contextEquipBtnLabel;

        private int selectedBagIndex = -1;
        private EquipSlotType selectedEquipType = EquipSlotType.None;
        private int hoveredBagIndex = -1;
        private EquipSlotType hoveredEquipType = EquipSlotType.None;
        private bool isDragging;
        private bool dragFromEquip;
        private int dragBagIndex = -1;
        private EquipSlotType dragEquipType = EquipSlotType.None;
        private int contextBagIndex = -1;
        private EquipSlotType contextEquipType = EquipSlotType.None;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<InventoryUIController>() != null) return;
            var go = new GameObject("ArkonInventorySystem");
            DontDestroyOnLoad(go);
            go.AddComponent<InventoryUIController>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            EnsureEventSystem();
            ItemDatabase.EnsureInitialized();

            currencyMgr = gameObject.AddComponent<CurrencyManager>();
            statsMgr = gameObject.AddComponent<CharacterStats>();
            invMgr = gameObject.AddComponent<InventoryManager>();
            equipMgr = gameObject.AddComponent<EquipmentManager>();

            if (!invMgr.LoadAll(equipMgr, currencyMgr))
            {
                equipMgr.InitializeDefaults();
                invMgr.SaveAll();
            }

            invMgr.OnInventoryChanged += RefreshAllUI;
            equipMgr.OnEquipmentChanged += _ => RefreshAllUI();

            BuildUI();
            windowRoot.SetActive(false);
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        public void EnsureStudio()
        {
            if (studio == null)
            {
                studio = HeroPreviewStudio.Create(new Vector3(480f, -200f, 480f), 256, 256);
            }
        }

        private void Update()
        {
            if (Keyboard.current != null)
            {
                if (ArkonLoadingScreen.IsShowing || ArkonCharacterSelectScreen.IsShowing)
                {
                    if (isOpen) SetOpen(false);
                }
                else
                {
                    if (Keyboard.current.iKey.wasPressedThisFrame)
                    {
                        SetOpen(!isOpen);
                    }
                    else if (isOpen && Keyboard.current.escapeKey.wasPressedThisFrame)
                    {
                        SetOpen(false);
                    }
                }
            }

            if (windowRoot != null && windowRoot.activeSelf)
            {
                float target = isOpen ? 1f : 0f;
                openAnimT = Mathf.MoveTowards(openAnimT, target, Time.unscaledDeltaTime * 8f);
                float eased = 1f - Mathf.Pow(1f - openAnimT, 2.2f);
                windowGroup.alpha = eased;
                float scale = Mathf.Lerp(0.93f, 1f, eased);
                mainFrameRect.localScale = new Vector3(scale, scale, 1f);

                if (!isOpen && openAnimT <= 0.01f)
                {
                    windowRoot.SetActive(false);
                }
            }
        }

        public bool IsOpen => isOpen;

        public void Toggle() => SetOpen(!isOpen);

        public void SetOpen(bool open)
        {
            isOpen = open;
            HideContextMenu();
            tooltip?.Hide();

            if (open)
            {
                windowRoot.SetActive(true);
                EnsureStudio();
                statsMgr.Recalculate(equipMgr);
                RefreshAllUI();
            }
        }

        private void BuildUI()
        {
            rootCanvas = gameObject.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 8600;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            windowRoot = new GameObject("InventoryWindowRoot");
            windowRoot.transform.SetParent(transform, false);
            StretchFull(windowRoot.AddComponent<RectTransform>());
            windowGroup = windowRoot.AddComponent<CanvasGroup>();
            windowGroup.alpha = 0f;

            // Transparent frame using ArkonInventoryBg.png (no black dim backdrop behind window)
            var frameGo = new GameObject("InventoryFrame");
            frameGo.transform.SetParent(windowRoot.transform, false);
            var frameImg = frameGo.AddComponent<Image>();
            Texture2D bgTex = Resources.Load<Texture2D>("UI/ArkonInventoryBg");
            if (bgTex != null)
            {
                frameImg.sprite = Sprite.Create(bgTex, new Rect(0, 0, bgTex.width, bgTex.height), new Vector2(0.5f, 0.5f));
                frameImg.preserveAspect = true;
            }
            else
            {
                frameImg.color = new Color(0.05f, 0.05f, 0.08f, 0.98f);
            }

            mainFrameRect = frameImg.rectTransform;
            mainFrameRect.anchorMin = new Vector2(0.5f, 0.5f);
            mainFrameRect.anchorMax = new Vector2(0.5f, 0.5f);
            mainFrameRect.pivot = new Vector2(0.5f, 0.5f);
            mainFrameRect.sizeDelta = new Vector2(1125f, 750f);

            // Close Button [X] overlay
            var closeGo = new GameObject("CloseButton");
            closeGo.transform.SetParent(mainFrameRect, false);
            var closeImg = closeGo.AddComponent<Image>();
            closeImg.color = new Color(0f, 0f, 0f, 0.001f);
            closeImg.rectTransform.anchorMin = new Vector2(0.930f, 0.892f);
            closeImg.rectTransform.anchorMax = new Vector2(0.986f, 0.968f);
            closeImg.rectTransform.offsetMin = Vector2.zero;
            closeImg.rectTransform.offsetMax = Vector2.zero;
            closeGo.AddComponent<Button>().onClick.AddListener(() => SetOpen(false));

            BuildEquipmentSlots(mainFrameRect);
            BuildFilterTabs(mainFrameRect);
            BuildBagGrid(mainFrameRect);
            BuildContextMenu(windowRoot.transform);

            tooltip = ItemTooltip.Create(windowRoot.transform, rootCanvas);

            var ghostGo = new GameObject("DragGhostIcon");
            ghostGo.transform.SetParent(windowRoot.transform, false);
            dragGhost = ghostGo.AddComponent<RawImage>();
            dragGhost.raycastTarget = false;
            dragGhost.rectTransform.sizeDelta = new Vector2(76f, 76f);
            ghostGo.SetActive(false);
        }

        private void BuildEquipmentSlots(Transform parent)
        {
            for (int i = 0; i < EquipAnchors.Length; i++)
            {
                var def = EquipAnchors[i];
                var sGo = new GameObject($"EquipSlot_{def.type}");
                sGo.transform.SetParent(parent, false);
                var img = sGo.AddComponent<Image>();
                img.color = new Color(0f, 0f, 0f, 0.001f);
                img.rectTransform.anchorMin = def.min;
                img.rectTransform.anchorMax = def.max;
                img.rectTransform.offsetMin = Vector2.zero;
                img.rectTransform.offsetMax = Vector2.zero;

                var slotComp = sGo.AddComponent<EquipmentSlot>();
                slotComp.Build(def.type, "", img.rectTransform, this);
                equipSlots[def.type] = slotComp;
            }
        }

        private void BuildFilterTabs(Transform parent)
        {
            Sprite glowSprite = CreateTabGlowSprite();

            (BagFilter f, Vector2 min, Vector2 max)[] tabs =
            {
                (BagFilter.Todos,       new Vector2(0.492f, 0.768f), new Vector2(0.625f, 0.832f)),
                (BagFilter.Consumiveis, new Vector2(0.635f, 0.768f), new Vector2(0.798f, 0.832f)),
                (BagFilter.Outros,      new Vector2(0.808f, 0.768f), new Vector2(0.952f, 0.832f)),
            };

            for (int i = 0; i < tabs.Length; i++)
            {
                var tGo = new GameObject($"Filter_{tabs[i].f}");
                tGo.transform.SetParent(parent, false);
                var img = tGo.AddComponent<Image>();
                img.color = Color.clear;
                img.rectTransform.anchorMin = tabs[i].min;
                img.rectTransform.anchorMax = tabs[i].max;
                // The highlight lives inside the tab's painted frame instead of eating its border.
                img.rectTransform.offsetMin = new Vector2(5f, 5f);
                img.rectTransform.offsetMax = new Vector2(-5f, -5f);
                filterFills[tabs[i].f] = img;

                // Crisp golden-yellow border + inner glow overlay (matching the selected "Itens" style)
                var frameGo = new GameObject("GlowFrame");
                frameGo.transform.SetParent(tGo.transform, false);
                var frameImg = frameGo.AddComponent<Image>();
                frameImg.sprite = glowSprite;
                frameImg.type = Image.Type.Sliced;
                frameImg.color = Color.clear;
                frameImg.raycastTarget = false;
                StretchFull(frameImg.rectTransform, 5f);
                filterFrames[tabs[i].f] = frameImg;

                var outl = frameGo.AddComponent<Outline>();
                outl.effectColor = Color.clear;
                outl.effectDistance = new Vector2(2.2f, -2.2f);
                filterOutlines[tabs[i].f] = outl;

                // Invisible raycast target on root so clicks always register even when fill is Color.clear
                var hitGo = new GameObject("HitArea");
                hitGo.transform.SetParent(tGo.transform, false);
                var hitImg = hitGo.AddComponent<Image>();
                hitImg.color = new Color(0f, 0f, 0f, 0.001f);
                StretchFull(hitImg.rectTransform);

                var captured = tabs[i].f;
                int tabIndex = i;
                var btn = hitGo.AddComponent<Button>();
                btn.targetGraphic = hitImg;
                btn.onClick.AddListener(() =>
                {
                    activeFilter = captured;
                    selectedBagIndex = -1;
                    invMgr.SetActiveTab(tabIndex);
                    RefreshAllUI();
                });
            }
        }

        private static Sprite CreateTabGlowSprite()
        {
            const int size = 32;
            const int border = 3;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int dx = Mathf.Min(x, size - 1 - x);
                    int dy = Mathf.Min(y, size - 1 - y);
                    int d = Mathf.Min(dx, dy);

                    if (d < border)
                    {
                        // Bright golden-yellow outer rim
                        tex.SetPixel(x, y, new Color(1f, 0.88f, 0.28f, 1f));
                    }
                    else
                    {
                        // Soft amber inner glow fading toward center
                        float t = Mathf.Clamp01((d - border) / 7f);
                        float a = Mathf.Lerp(0.42f, 0.08f, t);
                        tex.SetPixel(x, y, new Color(1f, 0.65f, 0.08f, a));
                    }
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(8, 8, 8, 8));
        }

        private void BuildBagGrid(Transform parent)
        {
            const float gridLeft = 0.494f;
            const float gridRight = 0.950f;
            const float gridBottom = 0.132f;
            const float gridTop = 0.742f;

            float cellW = (gridRight - gridLeft) / InventoryManager.Columns;
            float cellH = (gridTop - gridBottom) / invMgr.Rows;
            const float padX = 0.003f;
            const float padY = 0.005f;

            for (int r = 0; r < invMgr.Rows; r++)
            {
                for (int c = 0; c < InventoryManager.Columns; c++)
                {
                    int idx = r * InventoryManager.Columns + c;
                    var cellImg = CreateImage($"BagCell_{idx}", parent, new Color(0f, 0f, 0f, 0.001f));
                    float minX = gridLeft + c * cellW + padX;
                    float maxX = gridLeft + (c + 1) * cellW - padX;
                    float maxY = gridTop - r * cellH - padY;
                    float minY = gridTop - (r + 1) * cellH + padY;

                    cellImg.rectTransform.anchorMin = new Vector2(minX, minY);
                    cellImg.rectTransform.anchorMax = new Vector2(maxX, maxY);
                    cellImg.rectTransform.offsetMin = Vector2.zero;
                    cellImg.rectTransform.offsetMax = Vector2.zero;

                    var slotComp = cellImg.gameObject.AddComponent<InventorySlot>();
                    slotComp.Build(idx, cellImg.rectTransform, this);
                    bagSlots.Add(slotComp);
                }
            }
        }

        private void BuildContextMenu(Transform parent)
        {
            contextMenuRoot = new GameObject("ContextMenu");
            contextMenuRoot.transform.SetParent(parent, false);
            var rect = contextMenuRoot.AddComponent<RectTransform>();
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(165f, 74f);
            var bg = contextMenuRoot.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.06f, 0.10f, 0.98f);
            contextMenuRoot.AddComponent<Outline>().effectColor = new Color(0.88f, 0.66f, 0.24f, 0.95f);

            var eqBtn = CreateContextBtn(contextMenuRoot.transform, "Equipar / Desequipar", 0f, () =>
            {
                if (contextEquipType != EquipSlotType.None) equipMgr.TryUnequipToBag(contextEquipType);
                else if (contextBagIndex >= 0) UseOrEquipBagSlot(contextBagIndex);
                HideContextMenu();
            });
            contextEquipBtnLabel = eqBtn.GetComponentInChildren<Text>();

            CreateContextBtn(contextMenuRoot.transform, "Fechar", -34f, HideContextMenu);
            contextMenuRoot.SetActive(false);
        }

        private static Button CreateContextBtn(Transform parent, string label, float yOffset, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject($"Ctx_{label}");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.10f, 0.13f, 0.20f, 0.96f);
            img.rectTransform.anchorMin = new Vector2(0f, 1f);
            img.rectTransform.anchorMax = new Vector2(1f, 1f);
            img.rectTransform.pivot = new Vector2(0.5f, 1f);
            img.rectTransform.anchoredPosition = new Vector2(0f, yOffset - 4f);
            img.rectTransform.sizeDelta = new Vector2(-8f, 30f);
            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(onClick);
            var txt = CreateText("Txt", go.transform, label, 13, FontStyle.Bold, Color.white);
            StretchFull(txt.rectTransform);
            return btn;
        }

        public void RefreshAllUI()
        {
            foreach (var kvp in filterOutlines)
            {
                bool active = kvp.Key == activeFilter;
                kvp.Value.effectColor = active
                    ? new Color(1.0f, 0.72f, 0.12f, 0.65f)
                    : Color.clear;

                if (filterFrames.TryGetValue(kvp.Key, out var frameImg))
                {
                    frameImg.color = active
                        ? new Color(1.0f, 0.86f, 0.25f, 0.96f)
                        : Color.clear;
                }

                if (filterFills.TryGetValue(kvp.Key, out var fillImg))
                {
                    if (kvp.Key == BagFilter.Todos)
                    {
                        // Dim the baked yellow glow on "Itens" when another tab is selected
                        fillImg.color = active ? Color.clear : new Color(0.05f, 0.05f, 0.07f, 0.56f);
                    }
                    else
                    {
                        fillImg.color = active ? new Color(1.0f, 0.66f, 0.08f, 0.20f) : Color.clear;
                    }
                }
            }

            Texture swordLiveTex = studio != null ? studio.SwordTexture : null;
            Texture swordStaticTex = studio != null ? studio.SwordStaticTexture : null;
            Texture shieldLiveTex = studio != null ? studio.ShieldTexture : null;
            Texture shieldStaticTex = studio != null ? studio.ShieldStaticTexture : null;
            Texture wingsLiveTex = studio != null ? studio.WingsTexture : null;
            Texture wingsStaticTex = studio != null ? studio.WingsStaticTexture : null;
            Texture elixirLiveTex = studio != null ? studio.ElixirTexture : null;
            Texture elixirStaticTex = studio != null ? studio.ElixirStaticTexture : null;
            Texture healthPotLiveTex = studio != null ? studio.HealthPotionTexture : null;
            Texture healthPotStaticTex = studio != null ? studio.HealthPotionStaticTexture : null;
            if (studio != null) studio.SetSwordEquipped(equipMgr.HasWeaponEquipped());

            foreach (var kvp in equipSlots)
            {
                bool sel = selectedEquipType == kvp.Key;
                bool hov = hoveredEquipType == kvp.Key;
                bool hideDrag = isDragging && dragFromEquip && dragEquipType == kvp.Key;
                kvp.Value.Refresh(
                    equipMgr.GetEquipped(kvp.Key),
                    hov ? swordLiveTex : swordStaticTex,
                    hov ? shieldLiveTex : shieldStaticTex,
                    sel,
                    hideDrag,
                    hov ? wingsLiveTex : wingsStaticTex);
            }

            for (int i = 0; i < bagSlots.Count; i++)
            {
                InventoryItem item = invMgr.GetSlot(i);
                bool sel = selectedBagIndex == i;
                bool hov = hoveredBagIndex == i;
                bool hideDrag = isDragging && !dragFromEquip && dragBagIndex == i;
                bagSlots[i].Refresh(
                    item,
                    hov ? swordLiveTex : swordStaticTex,
                    hov ? shieldLiveTex : shieldStaticTex,
                    sel,
                    false,
                    hideDrag,
                    hov ? elixirLiveTex : elixirStaticTex,
                    hov ? healthPotLiveTex : healthPotStaticTex,
                    hov,
                    hov ? wingsLiveTex : wingsStaticTex);
            }
        }

        private void UseOrEquipBagSlot(int bagIdx)
        {
            var item = invMgr.GetSlot(bagIdx);
            if (item == null || !item.IsValid) return;

            if (item.Data.IsEquippable)
            {
                equipMgr.TryEquipFromBag(bagIdx);
                return;
            }

            if (item.Data.category == ItemCategory.Consumivel)
            {
                if (item.Data.hpBonus > 0)
                {
                    var player = GameObject.FindGameObjectWithTag("Player");
                    if (player != null && player.TryGetComponent<Survival2D.Core.Health>(out var h))
                        h.Heal(item.Data.hpBonus);
                }
                if (item.Data.attackBonus > 0 || item.Data.strengthBonus > 0)
                {
                    CharacterStats.Instance?.AddPermanentPower(item.Data.attackBonus, item.Data.strengthBonus);
                }

                item.quantity--;
                if (item.quantity <= 0) invMgr.RemoveAt(bagIdx);
                invMgr.SaveAll();
                RefreshAllUI();
            }
        }

        private bool MatchesFilter(InventoryItem item)
        {
            if (activeFilter == BagFilter.Todos) return true;
            if (activeFilter == BagFilter.Consumiveis)
                return item.Data.category == ItemCategory.Consumivel || item.Data.category == ItemCategory.Pergaminho;
            return item.Data.category != ItemCategory.Consumivel && item.Data.category != ItemCategory.Pergaminho && !item.Data.IsEquippable;
        }

        public void OnSelectBagSlot(int idx)
        {
            HideContextMenu();
            selectedBagIndex = idx;
            selectedEquipType = EquipSlotType.None;
            RefreshAllUI();
        }

        public void OnSelectEquipSlot(EquipSlotType type)
        {
            HideContextMenu();
            selectedEquipType = type;
            selectedBagIndex = -1;
            RefreshAllUI();
        }

        public void OnHoverBagSlot(int idx)
        {
            hoveredBagIndex = idx;
            hoveredEquipType = EquipSlotType.None;
            var item = invMgr.GetSlot(idx);
            if (item == null || !item.IsValid)
            {
                studio?.SetSwordHoverSpin(false);
                studio?.SetShieldHoverSpin(false);
                studio?.SetWingsHoverSpin(false);
                studio?.SetElixirHoverSpin(false);
                studio?.SetHealthPotionHoverSpin(false);
                tooltip.Hide();
                RefreshAllUI();
                return;
            }
            studio?.SetSwordHoverSpin(item.Data.usesLiveSword3DIcon);
            studio?.SetShieldHoverSpin(item.Data.usesLiveShield3DIcon);
            studio?.SetWingsHoverSpin(item.Data.usesLiveWings3DIcon);
            studio?.SetElixirHoverSpin(item.Data.usesLiveElixir3DIcon);
            studio?.SetHealthPotionHoverSpin(item.Data.usesLiveHealthPotion3DIcon);
            RefreshAllUI();
            InventoryItem equippedCompare = item.Data.IsEquippable ? equipMgr.GetEquipped(item.Data.equipSlot) : null;
            tooltip.Show(item, equippedCompare);
        }

        public void OnHoverEquipSlot(EquipSlotType type)
        {
            hoveredBagIndex = -1;
            hoveredEquipType = type;
            var item = equipMgr.GetEquipped(type);
            if (item == null || !item.IsValid)
            {
                studio?.SetSwordHoverSpin(false);
                studio?.SetShieldHoverSpin(false);
                studio?.SetWingsHoverSpin(false);
                studio?.SetElixirHoverSpin(false);
                studio?.SetHealthPotionHoverSpin(false);
                tooltip.Hide();
                RefreshAllUI();
                return;
            }
            studio?.SetSwordHoverSpin(item.Data.usesLiveSword3DIcon);
            studio?.SetShieldHoverSpin(item.Data.usesLiveShield3DIcon);
            studio?.SetWingsHoverSpin(item.Data.usesLiveWings3DIcon);
            studio?.SetElixirHoverSpin(item.Data.usesLiveElixir3DIcon);
            studio?.SetHealthPotionHoverSpin(item.Data.usesLiveHealthPotion3DIcon);
            RefreshAllUI();
            tooltip.Show(item, null);
        }

        public void OnHoverExit()
        {
            hoveredBagIndex = -1;
            hoveredEquipType = EquipSlotType.None;
            studio?.SetSwordHoverSpin(false);
            studio?.SetShieldHoverSpin(false);
            studio?.SetWingsHoverSpin(false);
            studio?.SetElixirHoverSpin(false);
            studio?.SetHealthPotionHoverSpin(false);
            RefreshAllUI();
            tooltip?.Hide();
        }

        public void OnRightClickBagSlot(int idx, Vector2 screenPos)
        {
            var item = invMgr.GetSlot(idx);
            if (item == null || !item.IsValid) return;
            contextBagIndex = idx;
            contextEquipType = EquipSlotType.None;
            contextEquipBtnLabel.text = item.Data.IsEquippable ? "Equipar" : "Usar";
            ShowContextMenu(screenPos);
        }

        public void OnRightClickEquipSlot(EquipSlotType type, Vector2 screenPos)
        {
            var item = equipMgr.GetEquipped(type);
            if (item == null || !item.IsValid) return;
            contextEquipType = type;
            contextBagIndex = -1;
            contextEquipBtnLabel.text = "Desequipar";
            ShowContextMenu(screenPos);
        }

        private void ShowContextMenu(Vector2 screenPos)
        {
            var rootRect = windowRoot.GetComponent<RectTransform>();
            Camera uiCam = rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? rootCanvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rootRect, screenPos, uiCam, out Vector2 local))
            {
                contextMenuRoot.GetComponent<RectTransform>().anchoredPosition = local;
            }
            contextMenuRoot.SetActive(true);
        }

        private void HideContextMenu()
        {
            if (contextMenuRoot != null) contextMenuRoot.SetActive(false);
        }

        public bool TryBeginDrag(bool fromEquip, int bagIdx, EquipSlotType eqType, Vector2 screenPos)
        {
            InventoryItem item = fromEquip ? equipMgr.GetEquipped(eqType) : invMgr.GetSlot(bagIdx);
            if (item == null || !item.IsValid) return false;

            isDragging = true;
            dragFromEquip = fromEquip;
            dragBagIndex = bagIdx;
            dragEquipType = eqType;
            hoveredBagIndex = -1;
            hoveredEquipType = EquipSlotType.None;

            HideContextMenu();
            tooltip.Hide();
            studio?.SetSwordHoverSpin(false);
            studio?.SetShieldHoverSpin(false);
            studio?.SetWingsHoverSpin(false);
            studio?.SetElixirHoverSpin(false);
            studio?.SetHealthPotionHoverSpin(false);

            dragGhost.texture = studio != null
                ? (item.Data.usesLiveWings3DIcon ? (Texture)studio.WingsTexture
                    : (item.Data.usesLiveShield3DIcon ? (Texture)studio.ShieldTexture : studio.SwordTexture))
                : null;
            dragGhost.gameObject.SetActive(true);
            UpdateDrag(screenPos);
            RefreshAllUI();
            return true;
        }

        public void UpdateDrag(Vector2 screenPos)
        {
            if (!isDragging || dragGhost == null) return;
            var rootRect = windowRoot.GetComponent<RectTransform>();
            Camera uiCam = rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? rootCanvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rootRect, screenPos, uiCam, out Vector2 local))
            {
                dragGhost.rectTransform.anchoredPosition = local;
            }
        }

        public void EndDrag(Vector2 screenPos)
        {
            if (!isDragging) return;
            isDragging = false;
            dragGhost.gameObject.SetActive(false);

            Camera uiCam = rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? rootCanvas.worldCamera : null;

            foreach (var kvp in equipSlots)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(kvp.Value.Rect, screenPos, uiCam))
                {
                    if (!dragFromEquip) equipMgr.TryEquipFromBag(dragBagIndex, kvp.Key);
                    RefreshAllUI();
                    return;
                }
            }

            for (int i = 0; i < bagSlots.Count; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(bagSlots[i].Rect, screenPos, uiCam))
                {
                    if (dragFromEquip) equipMgr.TryUnequipToBag(dragEquipType, i);
                    else invMgr.MoveOrSwap(dragBagIndex, i);
                    RefreshAllUI();
                    return;
                }
            }

            RefreshAllUI();
        }

        private void OnDestroy()
        {
            if (studio != null) Destroy(studio.gameObject);
        }

        private static Image CreateImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            return img;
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
            t.supportRichText = true;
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
