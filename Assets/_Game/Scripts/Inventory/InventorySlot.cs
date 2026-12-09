using UnityEngine;
using UnityEngine.UI;

namespace Survival2D.Inventory
{
    /// <summary>
    /// Visual representation of a single 8x4 bag grid cell with rarity border, legendary glow,
    /// 3D sword icon or badge, upgrade (+9) tag, stack quantity, and selection highlight.
    /// </summary>
    public class InventorySlot : MonoBehaviour
    {
        public int SlotIndex { get; private set; }
        public RectTransform Rect { get; private set; }

        private Image bgImage;
        private Outline borderOutline;
        private RawImage sword3DIcon;
        private Image fallbackBadge;
        private Text fallbackCode;
        private Text topRightTag;
        private Text bottomRightQty;
        private Image glowOverlay;
        private ItemRarity currentRarity;
        private bool hasItem;
        private bool isSelected;

        public void Build(int index, RectTransform cellRect, InventoryUIController ctrl)
        {
            SlotIndex = index;
            Rect = cellRect;

            bgImage = gameObject.GetComponent<Image>();
            borderOutline = gameObject.AddComponent<Outline>();
            borderOutline.effectColor = new Color(0.24f, 0.27f, 0.36f, 0.90f);
            borderOutline.effectDistance = new Vector2(1.5f, -1.5f);

            // Subtle inner glow for Rare/Epic/Legendary/Selected
            var glowGo = new GameObject("RarityGlow");
            glowGo.transform.SetParent(transform, false);
            glowOverlay = glowGo.AddComponent<Image>();
            glowOverlay.raycastTarget = false;
            Stretch(glowOverlay.rectTransform, 2f);
            glowOverlay.color = Color.clear;

            // Live 3D sword icon
            var swGo = new GameObject("Sword3DIcon");
            swGo.transform.SetParent(transform, false);
            sword3DIcon = swGo.AddComponent<RawImage>();
            sword3DIcon.raycastTarget = false;
            // Centered and sized by aspect in FitIcon, so the art always stays inside the cell.
            sword3DIcon.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            sword3DIcon.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            sword3DIcon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            sword3DIcon.rectTransform.anchoredPosition = Vector2.zero;
            sword3DIcon.rectTransform.sizeDelta = new Vector2(64f, 64f);
            swGo.SetActive(false);

            // Hard guarantee that nothing drawn for the item can escape the slot frame.
            gameObject.AddComponent<RectMask2D>();

            // Fallback styled icon for non-sword items
            var badgeGo = new GameObject("ItemBadge");
            badgeGo.transform.SetParent(transform, false);
            fallbackBadge = badgeGo.AddComponent<Image>();
            fallbackBadge.raycastTarget = false;
            Stretch(fallbackBadge.rectTransform, 8f);
            fallbackCode = CreateLabel("Code", badgeGo.transform, "", 12, TextAnchor.MiddleCenter, Color.white);
            Stretch(fallbackCode.rectTransform, 0f);
            badgeGo.SetActive(false);

            topRightTag = CreateLabel("UpgradeTag", transform, "", 11, TextAnchor.UpperRight, new Color(0.98f, 0.86f, 0.36f, 1f));
            Stretch(topRightTag.rectTransform, 4f);

            bottomRightQty = CreateLabel("QtyTag", transform, "", 12, TextAnchor.LowerRight, Color.white);
            Stretch(bottomRightQty.rectTransform, 4f);

            var handler = gameObject.AddComponent<DragDropHandler>();
            handler.InitBagSlot(ctrl, index);
        }

        private bool isHovered;

        public void Refresh(InventoryItem item, Texture swordTex, Texture shieldTex, bool selected, bool dimmedByFilter, bool hideWhileDragging, Texture elixirTex = null, Texture healthPotTex = null, bool hovered = false, Texture wingsTex = null)
        {
            isHovered = hovered;
            isSelected = selected;
            hasItem = item != null && item.IsValid && !hideWhileDragging;

            if (!hasItem)
            {
                sword3DIcon.gameObject.SetActive(false);
                fallbackBadge.gameObject.SetActive(false);
                topRightTag.text = "";
                bottomRightQty.text = "";
                glowOverlay.color = Color.clear;
                borderOutline.effectColor = selected
                    ? new Color(0.98f, 0.78f, 0.28f, 0.55f)
                    : Color.clear;
                return;
            }

            currentRarity = item.Data.rarity;
            Color rarityCol = ItemData.GetRarityColor(currentRarity);
            borderOutline.effectColor = selected ? Color.white : rarityCol;
            glowOverlay.color = Color.clear;

            if (item.Data.usesLiveSword3DIcon && swordTex != null)
            {
                sword3DIcon.texture = swordTex;
                sword3DIcon.color = dimmedByFilter ? new Color(1f, 1f, 1f, 0.28f) : Color.white;
                sword3DIcon.gameObject.SetActive(true);
                fallbackBadge.gameObject.SetActive(false);
            }
            else if (item.Data.usesLiveShield3DIcon && shieldTex != null)
            {
                sword3DIcon.texture = shieldTex;
                sword3DIcon.color = dimmedByFilter ? new Color(1f, 0.99f, 1f, 0.28f) : Color.white;
                sword3DIcon.gameObject.SetActive(true);
                fallbackBadge.gameObject.SetActive(false);
            }
            else if (item.Data.usesLiveWings3DIcon && wingsTex != null)
            {
                sword3DIcon.texture = wingsTex;
                sword3DIcon.color = dimmedByFilter ? new Color(1f, 1f, 1f, 0.28f) : Color.white;
                sword3DIcon.gameObject.SetActive(true);
                fallbackBadge.gameObject.SetActive(false);
            }
            else if (item.Data.usesLiveElixir3DIcon && elixirTex != null)
            {
                sword3DIcon.texture = elixirTex;
                sword3DIcon.color = dimmedByFilter ? new Color(0.55f, 0.85f, 1f, 0.35f) : new Color(0.82f, 0.95f, 1f, 1f);
                sword3DIcon.gameObject.SetActive(true);
                fallbackBadge.gameObject.SetActive(false);
            }
            else if (item.Data.usesLiveHealthPotion3DIcon && healthPotTex != null)
            {
                sword3DIcon.texture = healthPotTex;
                sword3DIcon.color = dimmedByFilter ? new Color(1f, 0.45f, 0.45f, 0.35f) : Color.white;
                sword3DIcon.gameObject.SetActive(true);
                fallbackBadge.gameObject.SetActive(false);
            }
            else
            {
                sword3DIcon.gameObject.SetActive(false);
                fallbackBadge.color = new Color(rarityCol.r, rarityCol.g, rarityCol.b, dimmedByFilter ? 0.25f : 0.88f);
                fallbackCode.text = item.Data.shortCode;
                fallbackBadge.gameObject.SetActive(true);
            }

            if (!isHovered && fallbackBadge != null)
            {
                fallbackBadge.rectTransform.localRotation = Quaternion.identity;
            }

            topRightTag.text = item.upgradeLevel > 0 ? $"+{item.upgradeLevel}" : "";
            bottomRightQty.text = item.quantity > 1 ? item.quantity.ToString() : "";

            if (sword3DIcon.gameObject.activeSelf)
            {
                sword3DIcon.uvRect = GetContentUv(sword3DIcon.texture);
                FitIcon();
            }
        }

        private Vector2 lastCellSize;
        private static readonly System.Collections.Generic.Dictionary<Texture, Rect> contentUvCache =
            new System.Collections.Generic.Dictionary<Texture, Rect>();

        /// <summary>
        /// The icon textures are rendered by an off-screen camera, so the item does not always sit in
        /// the middle of the square. Read the alpha bounds once per texture and crop the uv rect to
        /// it, which both centers the art and makes it fill the cell evenly.
        /// </summary>
        private static Rect GetContentUv(Texture texture)
        {
            if (texture == null) return new Rect(0f, 0f, 1f, 1f);

            Rect cached;
            if (contentUvCache.TryGetValue(texture, out cached)) return cached;

            Rect result = new Rect(0f, 0f, 1f, 1f);
            RenderTexture rt = texture as RenderTexture;
            if (rt != null && rt.width > 0 && rt.height > 0)
            {
                Texture2D readable = null;
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = rt;
                    readable = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                    readable.ReadPixels(new Rect(0f, 0f, rt.width, rt.height), 0, 0);
                    readable.Apply();

                    int minX = rt.width, minY = rt.height, maxX = -1, maxY = -1;
                    Color32[] pixels = readable.GetPixels32();
                    for (int y = 0; y < rt.height; y++)
                    {
                        int row = y * rt.width;
                        for (int x = 0; x < rt.width; x++)
                        {
                            if (pixels[row + x].a < 10) continue;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }

                    if (maxX > minX && maxY > minY)
                    {
                        int pad = 2;
                        minX = Mathf.Max(0, minX - pad);
                        minY = Mathf.Max(0, minY - pad);
                        maxX = Mathf.Min(rt.width - 1, maxX + pad);
                        maxY = Mathf.Min(rt.height - 1, maxY + pad);
                        result = new Rect(
                            (float)minX / rt.width,
                            (float)minY / rt.height,
                            (float)(maxX - minX + 1) / rt.width,
                            (float)(maxY - minY + 1) / rt.height);
                    }
                }
                catch
                {
                    result = new Rect(0f, 0f, 1f, 1f);
                }
                finally
                {
                    RenderTexture.active = previous;
                    if (readable != null) Destroy(readable);
                }
            }

            contentUvCache[texture] = result;
            return result;
        }

        /// <summary>
        /// Fits the icon inside the slot keeping its aspect ratio, with a small breathing margin so the
        /// art never touches the golden frame (and never bleeds into the neighbour cell).
        /// </summary>
        private void FitIcon()
        {
            if (sword3DIcon == null || Rect == null) return;

            float cellW = Rect.rect.width;
            float cellH = Rect.rect.height;
            if (cellW <= 4f || cellH <= 4f)
            {
                cellW = Rect.sizeDelta.x > 4f ? Rect.sizeDelta.x : 96f;
                cellH = Rect.sizeDelta.y > 4f ? Rect.sizeDelta.y : 96f;
            }

            float maxW = cellW * 0.84f;
            float maxH = cellH * 0.84f;
            Texture tex = sword3DIcon.texture;
            Rect uv = sword3DIcon.uvRect;
            float aspect = 1f;
            if (tex != null && tex.height > 0 && uv.height > 0.0001f)
            {
                aspect = (uv.width * tex.width) / (uv.height * tex.height);
            }
            if (aspect <= 0.0001f) aspect = 1f;

            float w = maxW;
            float h = w / aspect;
            if (h > maxH)
            {
                h = maxH;
                w = h * aspect;
            }

            sword3DIcon.rectTransform.sizeDelta = new Vector2(w, h);
            lastCellSize = new Vector2(cellW, cellH);
        }

        private void Update()
        {
            if (sword3DIcon != null && sword3DIcon.gameObject.activeSelf && Rect != null)
            {
                Vector2 cell = Rect.rect.size;
                if ((cell - lastCellSize).sqrMagnitude > 0.5f) FitIcon();
            }
            if (glowOverlay != null && glowOverlay.color.a > 0f)
            {
                glowOverlay.color = Color.clear;
            }
            if (isHovered && hasItem && fallbackBadge != null && fallbackBadge.gameObject.activeSelf)
            {
                fallbackBadge.rectTransform.Rotate(0f, Time.unscaledDeltaTime * 95f, 0f, Space.Self);
            }
        }

        private static Text CreateLabel(string name, Transform parent, string text, int size, TextAnchor align, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.text = text;
            t.fontSize = size;
            t.fontStyle = FontStyle.Bold;
            t.alignment = align;
            t.color = color;
            t.raycastTarget = false;
            return t;
        }

        private static void Stretch(RectTransform rt, float pad)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(pad, pad);
            rt.offsetMax = new Vector2(-pad, -pad);
        }
    }
}
