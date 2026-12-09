using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ARKON.Tools
{
    /// <summary>
    /// Keeps the editor view showing the game exactly as it was when play mode stopped.
    ///
    /// Everything in ARKON is assembled at runtime (CartoonStyleApplier builds the plaza, grass, roads,
    /// lamp posts and restyles the ground; IsometricSpawner spawns the enemies; the HUD/portrait/bars
    /// live in a DontDestroyOnLoad scene), so the saved scene used to look nothing like the game.
    ///
    /// On stop, the whole play-mode hierarchy - main scene roots, runtime roots and DontDestroyOnLoad
    /// roots - is saved into Assets/_Game/SceneBake/ArkonRuntimeBake.prefab. The scene then deactivates
    /// its own roots and instantiates that bake as "RuntimeSnapshot", so the Scene and Game views show
    /// the game as it was: arena, NPCs, player, HUD, everything.
    ///
    /// Right before the next Play the snapshot is removed and the original roots are re-enabled (and the
    /// scene saved), so the running game never renders duplicated geometry.
    ///
    /// Toggle: ARKON/Cena/Sincronizar cena ao parar o Play  (on by default)
    /// </summary>
    [InitializeOnLoad]
    public static class ArkonSceneBakeOnStop
    {
        private const string BakeFolder = "Assets/_Game/SceneBake";
        private const string BakePrefabPath = BakeFolder + "/ArkonRuntimeBake.prefab";
        private const string ScenePath = "Assets/_Game/Scenes/HadesStyle.unity";
        private const string SnapshotRootName = "RuntimeSnapshot";

        private const string PrefEnabled = "ArkonSceneBake.Enabled";
        private const string PrefPending = "ArkonSceneBake.Pending";
        private const string PrefBaseStates = "ArkonSceneBake.BaseStates";

        static ArkonSceneBakeOnStop()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.delayCall += EnsureSnapshotOnLoad;
        }

        /// <summary>
        /// The stopped-game snapshot is the only thing that makes the saved scene look like the game -
        /// the scene's own roots are assembled at runtime and are empty in edit mode. Unity reopens the
        /// scene on every domain reload, so without this the Game view went back to an empty white
        /// rectangle after the first script compile. Re-apply the bake whenever the scene opens without it.
        /// </summary>
        private static void EnsureSnapshotOnLoad()
        {
            if (!Enabled) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;

            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root != null && root.name == SnapshotRootName) return;
            }

            if (AssetDatabase.LoadAssetAtPath<GameObject>(BakePrefabPath) == null) return;
            ApplyBakeToScene();
        }

        private static bool Enabled
        {
            get => EditorPrefs.GetBool(PrefEnabled, true);
            set => EditorPrefs.SetBool(PrefEnabled, value);
        }

        [MenuItem("ARKON/Cena/Sincronizar cena ao parar o Play", priority = 20)]
        private static void Toggle()
        {
            Enabled = !Enabled;
            Debug.Log("[ArkonSceneBake] sincronizacao ao parar o play: " + (Enabled ? "LIGADA" : "DESLIGADA"));
        }

        [MenuItem("ARKON/Cena/Sincronizar cena ao parar o Play", validate = true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked("ARKON/Cena/Sincronizar cena ao parar o Play", Enabled);
            return true;
        }

        [MenuItem("ARKON/Cena/Atualizar cena com o estado do jogo agora", priority = 21)]
        private static void ApplyNow()
        {
            ApplyBakeToScene();
        }

        [MenuItem("ARKON/Cena/Remover snapshot da cena", priority = 22)]
        private static void RemoveNow()
        {
            RestoreSceneRoots();
            EditorPrefs.SetBool(PrefPending, false);
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!Enabled) return;

            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    // Never let the snapshot into the running game.
                    RestoreSceneRoots();
                    break;

                case PlayModeStateChange.ExitingPlayMode:
                    CaptureWholeGame();
                    break;

                case PlayModeStateChange.EnteredEditMode:
                    if (EditorPrefs.GetBool(PrefPending, false)) ApplyBakeToScene();
                    break;
            }
        }

        // ------------------------------------------------------------------ capture

        private static void CaptureWholeGame()
        {
            var active = SceneManager.GetActiveScene();
            if (active.name != Path.GetFileNameWithoutExtension(ScenePath))
            {
                EditorPrefs.SetBool(PrefPending, false);
                return;
            }

            var holder = new GameObject(SnapshotRootName);
            int moved = 0;

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null || root == holder) continue;
                    if (root.name == SnapshotRootName) continue;
                    // The loading overlay is not part of the game world.
                    if (root.name.IndexOf("LoadingScreen", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    try
                    {
                        root.transform.SetParent(holder.transform, true);
                        moved++;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[ArkonSceneBake] nao foi possivel mover '" + root.name + "': " + e.Message);
                    }
                }
            }

            if (moved == 0)
            {
                UnityEngine.Object.DestroyImmediate(holder);
                EditorPrefs.SetBool(PrefPending, false);
                return;
            }

            // Play mode creates a lot of Materials and Textures in memory. A prefab that points at those
            // saves them as null references, which is why the stopped scene used to render magenta.
            // Everything that is not a real asset gets copied into Assets/_Game/SceneBake first.
            int materials = PersistRuntimeMaterials(holder);
            int meshes = PersistRuntimeMeshes(holder);
            int scripts = StripMissingScripts(holder);
            int overlays = StripRuntimeOverlays(holder);

            // The view-frustum culler disables out-of-camera grass, houses, trees and NPCs during play.
            // Saving that state would make the snapshot — and the next session started from it — show
            // bald patches all over the map, because the culler considers its entries visible and never
            // re-enables a renderer it did not disable itself.
            int revived = RestoreCulledRenderers(holder);

            // A session started from a scene that was saved in the baked state (roots still hidden in the
            // file, with no saved EditorPrefs to restore them) builds almost nothing. Saving that would
            // replace the good snapshot with an empty one, and every later session would start from it:
            // the game then runs with no camera and no player. Only accept a capture that actually has
            // the game in it.
            var captureCameras = holder.GetComponentsInChildren<Camera>(true);
            var captureRenderers = holder.GetComponentsInChildren<Renderer>(true);
            if (captureCameras.Length == 0 || captureRenderers.Length < 100)
            {
                UnityEngine.Object.DestroyImmediate(holder);
                EditorPrefs.SetBool(PrefPending, false);
                Debug.LogWarning("[ArkonSceneBake] captura ignorada: a sessao nao montou o jogo (" + moved +
                                 " raizes, " + captureCameras.Length + " cameras, " +
                                 captureRenderers.Length + " renderers). Bake anterior mantido.");
                return;
            }

            try
            {
                if (!Directory.Exists(BakeFolder)) Directory.CreateDirectory(BakeFolder);

                // Saving an asset while leaving play mode is supported; the try/catch guarantees that a
                // failure here can never block the play mode exit itself.
                PrefabUtility.SaveAsPrefabAsset(holder, BakePrefabPath, out bool succeeded);
                EditorPrefs.SetBool(PrefPending, succeeded);

                if (succeeded)
                {
                    Debug.Log("[ArkonSceneBake] " + moved + " raizes capturadas em " + BakePrefabPath +
                              " (" + materials + " materiais, " + revived + " renderers reativados, " +
                              overlays + " overlays removidos e " + scripts + " scripts invalidos ajustados)");
                }
                else
                {
                    Debug.LogWarning("[ArkonSceneBake] nao foi possivel salvar o bake da cena.");
                }
            }
            catch (Exception e)
            {
                EditorPrefs.SetBool(PrefPending, false);
                Debug.LogWarning("[ArkonSceneBake] falha ao capturar a cena: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ capture helpers

        private const string MaterialFolder = BakeFolder + "/Materials";
        private const string TextureFolder = BakeFolder + "/Textures";
        private const string MeshFolder = BakeFolder + "/Meshes";

        /// <summary>
        /// Removes the runtime-generated screen overlays from the snapshot.
        ///
        /// The frustum culler builds "CameraFogOfViewCanvas" at play start with a Texture2D created in
        /// memory. A prefab cannot hold that texture, so the saved RawImage falls back to the white
        /// default texture and the edit-mode Game view shows nothing but a white rectangle. The canvas
        /// is rebuilt every time the game starts, so it does not belong in the snapshot.
        /// </summary>
        private static int StripRuntimeOverlays(GameObject holder)
        {
            int removed = 0;
            var canvases = holder.GetComponentsInChildren<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                var canvas = canvases[i];
                if (canvas == null) continue;
                if (canvas.name != "CameraFogOfViewCanvas") continue;
                UnityEngine.Object.DestroyImmediate(canvas.gameObject);
                removed++;
            }
            return removed;
        }

        /// <summary>
        /// Turns back on every renderer the frustum culler switched off during the play session.
        /// The culler tracks grass, houses, trees, walls and NPCs and only touches them again when the
        /// frustum state changes, so a renderer saved as disabled stays invisible forever.
        /// </summary>
        private static int RestoreCulledRenderers(GameObject holder)
        {
            int revived = 0;
            var renderers = holder.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || r.enabled) continue;
                if (!IsUnderCulledProp(r.transform)) continue;
                r.enabled = true;
                revived++;
            }
            return revived;
        }

        private static bool IsUnderCulledProp(Transform t)
        {
            for (Transform current = t; current != null; current = current.parent)
            {
                if (Survival2D.Core.CameraViewCullerAndFog.IsCullablePropName(current.name)) return true;
                if (current.name == SnapshotRootName) return false;
            }
            return false;
        }

        /// <summary>
        /// Copies every material (and its in-memory textures) that play mode created into real assets,
        /// so the baked prefab points at files instead of at objects that die with the play session.
        /// </summary>
        private static int PersistRuntimeMaterials(GameObject holder)
        {
            EnsureAssetFolder(MaterialFolder);
            EnsureAssetFolder(TextureFolder);

            var converted = new Dictionary<Material, Material>();
            int count = 0;

            foreach (var renderer in holder.GetComponentsInChildren<Renderer>(true))
            {
                var mats = renderer.sharedMaterials;
                bool dirty = false;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null || AssetDatabase.Contains(mat)) continue;

                    if (!converted.TryGetValue(mat, out Material asset))
                    {
                        // Reuse the asset from a previous bake when the name matches, otherwise every stop
                        // would pile up a fresh copy of the same material. The reused asset is refreshed
                        // from the live material, so a look that changed between bakes cannot go stale.
                        string path = MaterialFolder + "/" + SanitizeFileName(mat.name) + ".mat";
                        asset = AssetDatabase.LoadAssetAtPath<Material>(path);
                        if (asset == null)
                        {
                            asset = new Material(mat) { name = mat.name };
                            PersistTextures(asset);
                            AssetDatabase.CreateAsset(asset, path);
                            count++;
                        }
                        else
                        {
                            if (asset.shader != mat.shader) asset.shader = mat.shader;
                            asset.CopyPropertiesFromMaterial(mat);
                            PersistTextures(asset);
                        }
                        converted[mat] = asset;
                    }

                    mats[i] = asset;
                    dirty = true;
                }

                if (dirty) renderer.sharedMaterials = mats;
            }

            if (count > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return count;
        }

        /// <summary>
        /// Play mode builds some meshes on the fly (the two wing halves are cut from the wing mesh at
        /// runtime). A prefab that points at those saves them as null, which is why the stopped scene
        /// lost the wings. Copy every non-asset mesh into the bake folder and point the filter at it.
        /// </summary>
        private static int PersistRuntimeMeshes(GameObject holder)
        {
            EnsureAssetFolder(MeshFolder);
            int count = 0;

            foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter == null) continue;

                Mesh mesh = filter.sharedMesh;
                if (mesh == null || AssetDatabase.Contains(mesh)) continue;

                string path = MeshFolder + "/" + SanitizeFileName(mesh.name) + ".asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (existing != null)
                {
                    filter.sharedMesh = existing;
                    continue;
                }

                Mesh copy = UnityEngine.Object.Instantiate(mesh);
                copy.name = mesh.name;
                AssetDatabase.CreateAsset(copy, path);
                filter.sharedMesh = copy;
                count++;
            }

            if (count > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return count;
        }

        private static void PersistTextures(Material mat)
        {
            Shader shader = mat.shader;
            if (shader == null) return;

            int properties = shader.GetPropertyCount();
            for (int p = 0; p < properties; p++)
            {
                if (shader.GetPropertyType(p) != UnityEngine.Rendering.ShaderPropertyType.Texture) continue;

                string property = shader.GetPropertyName(p);
                if (!mat.HasProperty(property)) continue;

                Texture tex = mat.GetTexture(property);
                if (tex == null || AssetDatabase.Contains(tex)) continue;
                if (!(tex is Texture2D tex2D) || !tex2D.isReadable) continue;

                string path = TextureFolder + "/" + SanitizeFileName(tex2D.name) + ".asset";
                var copy = new Texture2D(tex2D.width, tex2D.height, tex2D.format, tex2D.mipmapCount > 1);
                copy.name = tex2D.name + "_bake";
                copy.SetPixels32(tex2D.GetPixels32());
                copy.Apply(true, false);

                var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (existing != null)
                {
                    UnityEngine.Object.DestroyImmediate(copy);
                    mat.SetTexture(property, existing);
                    continue;
                }

                AssetDatabase.CreateAsset(copy, path);
                mat.SetTexture(property, copy);
            }
        }

        private static int StripMissingScripts(GameObject holder)
        {
            int removed = 0;
            foreach (var go in holder.GetComponentsInChildren<Transform>(true))
            {
                int before = go.GetComponents<Component>().Length;
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go.gameObject);
                removed += before - go.GetComponents<Component>().Length;
            }
            return removed;
        }

        private static void EnsureAssetFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) name = "material";
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }
            string result = sb.ToString();
            return result.Length > 120 ? result.Substring(0, 120) : result;
        }

        // ------------------------------------------------------------------ apply

        private static void ApplyBakeToScene()
        {
            EditorPrefs.SetBool(PrefPending, false);

            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BakePrefabPath);
            if (prefab == null) return;

            RemoveSnapshotObjects();

            // Hide the scene's own roots so the baked game is what the editor shows, and remember which
            // of them were already inactive so the restore step puts everything back exactly as it was.
            var states = new List<string>();
            bool anyActive = false;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null || root.name == SnapshotRootName) continue;
                states.Add(root.name + "|" + (root.activeSelf ? "1" : "0"));
                if (root.activeSelf) anyActive = true;
            }

            if (!anyActive)
            {
                // Nothing in the scene is on: this is not a game view worth freezing, and saving these
                // states would leave the next Play with an empty world.
                Debug.LogWarning("[ArkonSceneBake] cena sem raizes ativas; snapshot nao aplicado.");
                return;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null || root.name == SnapshotRootName) continue;
                if (root.activeSelf) root.SetActive(false);
            }
            EditorPrefs.SetString(PrefBaseStates, string.Join(";", states));

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.name = SnapshotRootName;
            ActivateSnapshotCamera(instance);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.Refresh();

            Debug.Log("[ArkonSceneBake] cena atualizada com o jogo parado. Objetos: " + instance.transform.childCount);
        }

        /// <summary>
        /// The capture happens while play mode is shutting down, so the baked camera usually comes back
        /// disabled - Camera.Render() still works for the preview image, but an editor Game view with no
        /// enabled camera is just a blank white rectangle. Turn the snapshot cameras on, make them the
        /// top-most ones and give them the game's dark clear so the stopped scene is what you see.
        /// </summary>
        private static void ActivateSnapshotCamera(GameObject snapshot)
        {
            if (snapshot == null) return;

            var cameras = snapshot.GetComponentsInChildren<Camera>(true);
            if (cameras.Length == 0) return;

            Camera main = null;
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null && cameras[i].CompareTag("MainCamera")) { main = cameras[i]; break; }
            }
            if (main == null) main = cameras[0];

            // Only the game camera may render. The icon studio (sword, shield, wings, potions) keeps
            // half a dozen cameras that were enabled during play - if any of them renders last, the Game
            // view shows its empty showcase, which is exactly the blank white rectangle.
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera cam = cameras[i];
                if (cam == null) continue;
                cam.enabled = cam == main;
            }

            if (main == null) return;
            main.enabled = true;
            main.targetTexture = null;
            main.cullingMask = ~0;
            main.clearFlags = CameraClearFlags.SolidColor;
            main.backgroundColor = new Color(0.008f, 0.009f, 0.014f, 1f);
            main.depth = 20f;
        }

        /// <summary>Removes the snapshot and re-enables everything the scene had before the bake.</summary>
        private static void RestoreSceneRoots()
        {
            var scene = SceneManager.GetActiveScene();
            bool changed = false;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root != null && root.name == SnapshotRootName)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                    changed = true;
                }
            }

            string states = EditorPrefs.GetString(PrefBaseStates, string.Empty);
            if (!string.IsNullOrEmpty(states))
            {
                // A list where every entry is "hidden" is not a real saved state: it means the bake was
                // taken from a session that had already lost its roots (and then wrote them all back as
                // inactive). Restoring it would keep the game switched off forever.
                bool anyVisible = false;
                foreach (string entry in states.Split(';'))
                {
                    int bar = entry.LastIndexOf('|');
                    if (bar > 0 && entry[bar + 1] == '1') { anyVisible = true; break; }
                }

                foreach (string entry in states.Split(';'))
                {
                    int bar = entry.LastIndexOf('|');
                    if (bar <= 0) continue;

                    string name = entry.Substring(0, bar);
                    bool active = anyVisible && entry[bar + 1] == '1';

                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root == null || root.name != name) continue;
                        if (root.activeSelf != active) { root.SetActive(active); changed = true; }
                        break;
                    }
                }
                EditorPrefs.DeleteKey(PrefBaseStates);
            }
            else
            {
                // The remembered states only live in EditorPrefs, so they are gone after an editor
                // restart or a fresh checkout - while the scene on disk may still be saved in the
                // baked state, with its real roots hidden. Left alone, Play then starts an empty
                // scene (no camera, no player, "no audio listeners" every frame). With nothing to
                // restore, turn every root back on so the game is built as usual.
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null || root.name == SnapshotRootName) continue;
                    if (!root.activeSelf) { root.SetActive(true); changed = true; }
                }
            }

            if (changed && scene.isLoaded)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }

        private static void RemoveSnapshotObjects()
        {
            var scene = EditorSceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root != null && root.name == SnapshotRootName) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        public static void EnableBatch()
        {
            Enabled = true;
            EditorApplication.Exit(0);
        }

        public static void DisableBatch()
        {
            Enabled = false;
            EditorApplication.Exit(0);
        }
    }
}
