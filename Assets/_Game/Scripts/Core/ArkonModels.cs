using UnityEngine;

namespace Survival2D.Core
{
    /// <summary>
    /// Central loader for the game's 3D models.
    ///
    /// The original Tripo/GLB models ship with ~1M vertices each, which pinned the GPU at 20 fps.
    /// Optimized copies (decimated, same silhouette and materials) live under Resources/ModelsOpt.
    /// This helper prefers them and falls back to the original asset when a model has no optimized
    /// version, so callers can keep using the plain model name.
    /// </summary>
    public static class ArkonModels
    {
        private const string OriginalFolder = "Models/";
        private const string OptimizedFolder = "ModelsOpt/";

        public static GameObject Load(string resourcePath)
        {
            if (string.IsNullOrEmpty(resourcePath)) return null;

            string name = resourcePath;
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);

            GameObject optimized = Resources.Load<GameObject>(OptimizedFolder + name);
            if (optimized != null) return optimized;

            // Bare names ("PlazaFloor_Tripo") live under Models/, full paths ("NPCs/Npc_X") are used as is.
            if (resourcePath.IndexOf('/') >= 0) return Resources.Load<GameObject>(resourcePath);
            return Resources.Load<GameObject>(OriginalFolder + resourcePath);
        }
    }
}
