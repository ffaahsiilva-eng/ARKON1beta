using UnityEngine;
using UnityEngine.Rendering;

namespace Survival2D.Player
{
    /// <summary>
    /// Applies the "cosmic" wing look used by the hero preview studio: strips physics helpers,
    /// removes shadow casting and pushes every wing renderer toward an emissive violet/cyan tint.
    /// </summary>
    public static class CosmicWingsVisual
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly Color CoreTint = new Color(0.78f, 0.56f, 1f, 1f);
        private static readonly Color GlowTint = new Color(0.42f, 0.22f, 0.9f, 1f);

        public static void Apply(GameObject wings)
        {
            if (wings == null) return;

            foreach (var collider in wings.GetComponentsInChildren<Collider>(true))
            {
                if (collider != null) Object.Destroy(collider);
            }

            foreach (var renderer in wings.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;

                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                Material[] source = renderer.sharedMaterials;
                if (source == null || source.Length == 0) continue;

                var tinted = new Material[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    Material mat = source[i];
                    if (mat == null)
                    {
                        tinted[i] = null;
                        continue;
                    }

                    Material copy = new Material(mat) { name = mat.name + "_Cosmic" };
                    if (copy.HasProperty(BaseColorId)) copy.SetColor(BaseColorId, CoreTint);
                    if (copy.HasProperty(ColorId)) copy.SetColor(ColorId, CoreTint);
                    if (copy.HasProperty(EmissionColorId))
                    {
                        copy.EnableKeyword("_EMISSION");
                        copy.SetColor(EmissionColorId, GlowTint * 1.6f);
                    }
                    tinted[i] = copy;
                }

                renderer.sharedMaterials = tinted;
            }
        }
    }
}
