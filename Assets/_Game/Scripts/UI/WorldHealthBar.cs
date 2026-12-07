using UnityEngine;
using UnityEngine.UI;
using Survival2D.Core;

namespace Survival2D.UI
{
    /// <summary>
    /// World-space health bar rendered directly above enemies (matches the thin red bars in the video).
    /// </summary>
    public class WorldHealthBar : MonoBehaviour
    {
        [SerializeField] private float width = 1.0f;
        [SerializeField] private float height = 0.065f;
        [SerializeField] private Vector3 offset = new Vector3(0f, 1.9f, 0f);
        [SerializeField] private string monsterName = "Tetel";
        [SerializeField] private int monsterLevel = 1;

        private Transform fillTransform;
        private Transform barRoot;
        private Health targetHealth;
        private Camera mainCamera;

        private void Awake()
        {
            height = Mathf.Min(height, 0.065f);
            if (string.IsNullOrWhiteSpace(monsterName)) monsterName = "Tetel";
            if (monsterLevel < 1) monsterLevel = 1;
            mainCamera = Camera.main;
            BuildBarVisuals();
        }

        private void Start()
        {
            targetHealth = GetComponentInParent<Health>();
            if (targetHealth != null)
            {
                targetHealth.onHealthChanged.AddListener(UpdateBar);
                UpdateBar(targetHealth.CurrentHealth, targetHealth.MaxHealth);
            }
        }

        private void LateUpdate()
        {
            if (barRoot == null) return;
            if (mainCamera == null) mainCamera = Camera.main;
            if (mainCamera != null)
            {
                barRoot.position = transform.parent != null ? transform.parent.position + offset : transform.position + offset;
                barRoot.rotation = mainCamera.transform.rotation;
            }
        }

        private void UpdateBar(int current, int max)
        {
            if (fillTransform == null || max <= 0) return;
            float ratio = Mathf.Clamp01((float)current / max);
            fillTransform.localScale = new Vector3(width * ratio, height, 1f);
            fillTransform.localPosition = new Vector3(-width * 0.5f * (1f - ratio), 0f, -0.01f);
        }

        private void BuildBarVisuals()
        {
            barRoot = new GameObject("HPBar_Root").transform;
            barRoot.SetParent(transform, false);

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");

            // Background / ink border
            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "BG";
            var colBg = bg.GetComponent<Collider>();
            if (colBg != null)
            {
                colBg.enabled = false;
                if (Application.isPlaying) Destroy(colBg); else DestroyImmediate(colBg);
            }
            bg.transform.SetParent(barRoot, false);
            bg.transform.localScale = new Vector3(width + 0.04f, height + 0.035f, 1f);
            var bgMat = new Material(unlitShader);
            bgMat.SetColor("_BaseColor", new Color(0.06f, 0.06f, 0.08f, 0.95f));
            bgMat.color = new Color(0.06f, 0.06f, 0.08f, 0.95f);
            var bgRend = bg.GetComponent<Renderer>();
            bgRend.sharedMaterial = bgMat;
            bgRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bgRend.receiveShadows = false;

            // Red health fill
            GameObject fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.name = "Fill";
            var colFill = fill.GetComponent<Collider>();
            if (colFill != null)
            {
                colFill.enabled = false;
                if (Application.isPlaying) Destroy(colFill); else DestroyImmediate(colFill);
            }
            fill.transform.SetParent(barRoot, false);
            fill.transform.localScale = new Vector3(width, height, 1f);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            var fillMat = new Material(unlitShader);
            Color redCol = new Color(0.9f, 0.2f, 0.22f, 1f);
            fillMat.SetColor("_BaseColor", redCol);
            fillMat.color = redCol;
            var fillRend = fill.GetComponent<Renderer>();
            fillRend.sharedMaterial = fillMat;
            fillRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fillRend.receiveShadows = false;

            fillTransform = fill.transform;

            // Monster name and level label above the health bar (crisp white text + black outline)
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            string labelText = $"Nv. {monsterLevel}  {monsterName}";
            float labelY = height * 0.5f + 0.16f;

            GameObject canvasObj = new GameObject("LabelCanvas");
            canvasObj.transform.SetParent(barRoot, false);
            canvasObj.transform.localPosition = new Vector3(0f, labelY, -0.02f);
            canvasObj.transform.localScale = Vector3.one * 0.0085f;

            var canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 25;

            var canvasRect = canvasObj.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(420f, 80f);

            GameObject textObj = new GameObject("LabelText");
            textObj.transform.SetParent(canvasObj.transform, false);
            var textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var uiText = textObj.AddComponent<Text>();
            uiText.text = labelText;
            uiText.font = font;
            uiText.fontSize = 36;
            uiText.fontStyle = FontStyle.Bold;
            uiText.alignment = TextAnchor.MiddleCenter;
            uiText.color = Color.white;
            uiText.horizontalOverflow = HorizontalWrapMode.Overflow;
            uiText.verticalOverflow = VerticalWrapMode.Overflow;
            uiText.raycastTarget = false;

            var outline = textObj.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 1f);
            outline.effectDistance = new Vector2(2.2f, -2.2f);
            outline.useGraphicAlpha = true;

            var shadow = textObj.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
            shadow.effectDistance = new Vector2(2f, -2f);
        }
    }
}
