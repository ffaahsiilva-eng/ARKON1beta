using System.Collections.Generic;
using UnityEngine;

namespace Survival2D.Core
{
    /// <summary>
    /// Builds an emission mask out of a material's own base texture, so only the pixels that match a
    /// colour range glow. Used for the red embers inside the hero's wing feathers and for the orange
    /// flame eye of the pumpkin knight - no extra art needed, the mask follows the existing texture.
    /// </summary>
    public static class EmissiveMask
    {
        private const string EmissionMapId = "_EmissionMap";
        private const string EmissionColorId = "_EmissionColor";
        private const string EmissionBoostId = "_EmissionBoost";

        private static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        public static bool Supports(Material mat)
        {
            return mat != null && mat.HasProperty(EmissionMapId) && mat.HasProperty(EmissionColorId);
        }

        /// <summary>
        /// Paints a glow mask from <paramref name="mat"/>'s base texture. Pixels whose hue/saturation/value
        /// fall inside the range become emissive; everything else stays black so the rest of the material
        /// keeps its normal lighting.
        /// </summary>
        public static bool Apply(Material mat, Color emissionColor, float hueMin, float hueMax,
            float saturationMin, float valueMin, float boost = 1f, bool dilate = true)
        {
            if (!Supports(mat)) return false;

            Texture source = null;
            if (mat.HasProperty("_BaseMap")) source = mat.GetTexture("_BaseMap");
            if (source == null && mat.HasProperty("_MainTex")) source = mat.GetTexture("_MainTex");
            if (source == null) return false;

            Texture2D mask = BuildMask(source, hueMin, hueMax, saturationMin, valueMin, dilate);
            if (mask == null) return false;

            mat.SetTexture(EmissionMapId, mask);
            mat.SetColor(EmissionColorId, emissionColor);
            if (mat.HasProperty(EmissionBoostId)) mat.SetFloat(EmissionBoostId, boost);
            return true;
        }

        public static void ApplyToHierarchy(GameObject root, Color emissionColor, float hueMin, float hueMax,
            float saturationMin, float valueMin, float boost, bool dilate = true)
        {
            if (root == null) return;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var mat in renderer.sharedMaterials)
                {
                    Apply(mat, emissionColor, hueMin, hueMax, saturationMin, valueMin, boost, dilate);
                }
            }
        }

        private static Texture2D BuildMask(Texture source, float hueMin, float hueMax, float saturationMin,
            float valueMin, bool dilate)
        {
            string key = source.GetEntityId().GetHashCode() + "|" + hueMin + "|" + hueMax + "|" + saturationMin + "|" + valueMin + "|" + dilate;
            if (cache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;

            int width = Mathf.Clamp(source.width, 4, 512);
            int height = Mathf.Clamp(source.height, 4, 512);
            Color32[] pixels = ReadPixels(source, width, height);
            if (pixels == null) return null;

            bool wrap = hueMax < hueMin; // red range crosses 0 in HSV space
            var mask = new Color32[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color c = pixels[i];
                Color.RGBToHSV(c, out float h, out float s, out float v);
                bool inRange = wrap ? (h >= hueMin || h <= hueMax) : (h >= hueMin && h <= hueMax);
                // Brightness of the mask also follows the source pixel, so dark creases glow less.
                byte glow = (byte)(inRange && s >= saturationMin && v >= valueMin
                    ? Mathf.Clamp(Mathf.RoundToInt(255f * Mathf.Clamp01(0.55f + v * 0.6f)), 0, 255)
                    : 0);
                mask[i] = new Color32(255, 255, 255, glow);
            }

            if (dilate) mask = Dilate(mask, width, height);

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true, true)
            {
                name = source.name + "_EmissiveMask",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(mask);
            texture.Apply(true, false);

            cache[key] = texture;
            return texture;
        }

        private static Color32[] Dilate(Color32[] src, int width, int height)
        {
            var dst = (Color32[])src.Clone();
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (src[index].a > 0) continue;

                    byte best = 0;
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int ny = y + oy;
                        if (ny < 0 || ny >= height) continue;
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int nx = x + ox;
                            if (nx < 0 || nx >= width) continue;
                            byte a = src[ny * width + nx].a;
                            if (a > best) best = a;
                        }
                    }
                    dst[index] = new Color32(255, 255, 255, (byte)(best * 0.6f));
                }
            }
            return dst;
        }

        private static Color32[] ReadPixels(Texture source, int width, int height)
        {
            RenderTexture rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var readable = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                readable.Apply();
                Color32[] pixels = readable.GetPixels32();
                Object.Destroy(readable);
                return pixels;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }

    /// <summary>Breathes a material's emission like a small flame.</summary>
    public class EmberFlicker : MonoBehaviour
    {
        private Material[] materials;
        private Color baseColor;
        private float speed = 4.5f;
        private float amplitude = 0.25f;
        private float seed;

        public void Initialize(Material[] targetMaterials, Color color, float flickerSpeed = 4.5f, float flickerAmount = 0.25f)
        {
            materials = targetMaterials;
            baseColor = color;
            speed = flickerSpeed;
            amplitude = flickerAmount;
            seed = Random.value * 100f;
        }

        private void Update()
        {
            if (materials == null) return;

            float noise = Mathf.PerlinNoise(seed, Time.time * speed);
            float pulse = 1f + (noise - 0.5f) * 2f * amplitude + Mathf.Sin(Time.time * speed * 2.3f) * 0.06f;
            Color color = baseColor * Mathf.Max(0.25f, pulse);

            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null) materials[i].SetColor("_EmissionColor", color);
            }
        }
    }
}
