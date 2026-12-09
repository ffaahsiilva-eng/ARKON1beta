using UnityEngine;
using UnityEngine.UI;

namespace Survival2D.UI
{
    /// <summary>
    /// Lightweight UI snowfall around the ARKON logo: a masked strip of small flakes that fall, sway
    /// and wrap. It runs on unscaled time so it keeps snowing while the game is paused in a menu, and
    /// it lives in the canvas so it always lines up with the logo at any resolution.
    /// </summary>
    public class ArkonLogoSnow : MonoBehaviour
    {
        public const string BuildStamp = "snow-4";

        private struct Flake
        {
            public RectTransform rect;
            public float x;
            public float y;
            public float speed;
            public float swayAmp;
            public float swayFreq;
            public float phase;
            public float spin;
        }

        private static Sprite flakeSprite;

        private Flake[] flakes;
        private float width;
        private float height;

        public static ArkonLogoSnow Attach(RectTransform parent, Vector2 size, Vector2 anchoredPos,
            int count, float minSize, float maxSize, float minAlpha, float maxAlpha, float minSpeed, float maxSpeed,
            Vector2? pivot = null, string rootName = "LogoSnow")
        {
            if (parent == null) return null;

            Vector2 anchorPivot = pivot ?? new Vector2(0.5f, 1f);
            var go = new GameObject(rootName);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, anchorPivot.y);
            rt.anchorMax = new Vector2(0.5f, anchorPivot.y);
            rt.pivot = anchorPivot;
            rt.sizeDelta = size;
            rt.anchoredPosition = anchoredPos;
            go.AddComponent<RectMask2D>();

            var snow = go.AddComponent<ArkonLogoSnow>();
            snow.Build(size, count, minSize, maxSize, minAlpha, maxAlpha, minSpeed, maxSpeed);
            return snow;
        }

        private void Build(Vector2 size, int count, float minSize, float maxSize,
            float minAlpha, float maxAlpha, float minSpeed, float maxSpeed)
        {
            width = Mathf.Max(1f, size.x);
            height = Mathf.Max(1f, size.y);
            Sprite sprite = GetFlakeSprite();

            flakes = new Flake[Mathf.Max(1, count)];
            for (int i = 0; i < flakes.Length; i++)
            {
                var go = new GameObject("Flake");
                go.transform.SetParent(transform, false);
                var rect = go.AddComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 1f);
                rect.anchorMax = new Vector2(0.5f, 1f);
                rect.pivot = new Vector2(0.5f, 0.5f);

                var img = go.AddComponent<Image>();
                img.sprite = sprite;
                img.raycastTarget = false;
                img.color = new Color(1f, 1f, 1f, Random.Range(minAlpha, maxAlpha));

                float s = Random.Range(minSize, maxSize);
                rect.sizeDelta = new Vector2(s, s);

                var flake = new Flake
                {
                    rect = rect,
                    x = Random.Range(-width * 0.5f, width * 0.5f),
                    y = Random.Range(-height, 0f),
                    speed = Random.Range(minSpeed, maxSpeed),
                    swayAmp = Random.Range(4f, 15f),
                    swayFreq = Random.Range(0.35f, 1.25f),
                    phase = Random.Range(0f, Mathf.PI * 2f),
                    spin = Random.Range(-55f, 55f)
                };
                rect.anchoredPosition = new Vector2(flake.x, flake.y);
                rect.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 180f));
                flakes[i] = flake;
            }
        }

        private void Update()
        {
            if (flakes == null) return;

            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            float t = Time.unscaledTime;

            for (int i = 0; i < flakes.Length; i++)
            {
                Flake f = flakes[i];
                f.y -= f.speed * dt;
                if (f.y < -height * 1.02f)
                {
                    f.y = height * 0.99f;
                    f.x = Random.Range(-width * 0.5f, width * 0.5f);
                }

                float sway = Mathf.Sin(t * f.swayFreq + f.phase) * f.swayAmp;
                f.rect.anchoredPosition = new Vector2(f.x + sway, f.y);
                f.rect.localRotation = Quaternion.Euler(0f, 0f, f.phase * 57f + t * f.spin);
                flakes[i] = f;
            }
        }

        private static Sprite GetFlakeSprite()
        {
            if (flakeSprite != null) return flakeSprite;

            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "LogoSnowFlake"
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    // Mostly solid disc with a thin feather, so the flake still reads at 6 px.
                    float core = Mathf.Clamp01((1f - d) / 0.28f);

                    // Four-point glint that fades out towards the rim.
                    float glint = Mathf.Max(0f, 1f - Mathf.Abs(dx) * 6.5f) +
                                  Mathf.Max(0f, 1f - Mathf.Abs(dy) * 6.5f);
                    glint *= Mathf.Clamp01((1f - d) / 0.9f) * 0.30f;

                    float a = Mathf.Clamp01(core + glint);
                    // Slightly cool white keeps the flakes readable over the warm metal logo.
                    pixels[y * size + x] = new Color(0.93f, 0.97f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            flakeSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
            return flakeSprite;
        }
    }
}
