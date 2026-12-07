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
    /// Keeps the editor scene in sync with the game.
    ///
    /// Almost everything in ARKON is built at runtime (CartoonStyleApplier builds the plaza, grass,
    /// roads, lamp posts; IsometricSpawner spawns the enemies/NPCs), so when play mode stops the saved
    /// scene no longer shows what the player just saw.
    ///
    /// This tool fixes that: while play mode is running it remembers which scene roots already exist in
    /// the saved scene, on exiting play mode it saves every root that was created at runtime into
    /// Assets/_Game/SceneBake/ArkonRuntimeBake.prefab, and when back in edit mode it replaces the
    /// "RuntimeSnapshot" instance inside HadesStyle.unity with that bake and saves the scene.
    ///
    /// Result: press Stop and the Scene view shows the arena exactly as the game left it.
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
        private const string PrefBaseRoots = "ArkonSceneBake.BaseRoots";
        private const string PrefPending = "ArkonSceneBake.Pending";
        private const string PrefSkipHint = "ArkonSceneBake.Skip";

        static ArkonSceneBakeOnStop()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        /// <summary>Enabled by default; stored in EditorPrefs so it survives domain reloads.</summary>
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

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!Enabled) return;

            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    // Captured before the game builds anything, so the list holds only the roots that
                    // are already saved in HadesStyle.unity.
                    RememberBaseRoots();
                    // The baked snapshot is only there for the editor view; drop it before playing so it
                    // never doubles the procedural content inside the running game.
                    DropSnapshotFromScene(markDirty: false);
                    break;

                case PlayModeStateChange.ExitingPlayMode:
                    CaptureRuntimeRoots();
                    break;

                case PlayModeStateChange.EnteredEditMode:
                    if (EditorPrefs.GetBool(PrefPending, false)) ApplyBakeToScene();
                    break;
            }
        }

        /// <summary>Roots that already exist in the saved scene — these must not be duplicated by the bake.</summary>
        private static void RememberBaseRoots()
        {
            var scene = SceneManager.GetActiveScene();
            var names = new List<string>();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == SnapshotRootName) continue;
                names.Add(root.name);
            }
            EditorPrefs.SetString(PrefBaseRoots, string.Join("|", names));
        }

        private static void CaptureRuntimeRoots()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.name != Path.GetFileNameWithoutExtension(ScenePath))
            {
                EditorPrefs.SetBool(PrefPending, false);
                return;
            }

            var baseRoots = new HashSet<string>(
                EditorPrefs.GetString(PrefBaseRoots, string.Empty).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));

            var runtimeRoots = new List<GameObject>();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == SnapshotRootName) continue;
                if (baseRoots.Contains(root.name)) continue;
                if (root.name.StartsWith("~")) continue;
                runtimeRoots.Add(root);
            }

            if (runtimeRoots.Count == 0)
            {
                EditorPrefs.SetBool(PrefPending, false);
                return;
            }

            var holder = new GameObject(SnapshotRootName);
            foreach (var root in runtimeRoots)
            {
                if (root == null) continue;
                root.transform.SetParent(holder.transform, true);
            }

            try
            {
                if (!Directory.Exists(BakeFolder)) Directory.CreateDirectory(BakeFolder);

                // Saving an asset while leaving play mode is allowed, but it can fail if the project is
                // busy; the try/catch keeps play mode exit from ever being blocked by this tool.
                PrefabUtility.SaveAsPrefabAsset(holder, BakePrefabPath, out bool succeeded);
                EditorPrefs.SetBool(PrefPending, succeeded);
                if (!succeeded) Debug.LogWarning("[ArkonSceneBake] nao foi possivel salvar o bake da cena.");
            }
            catch (Exception e)
            {
                EditorPrefs.SetBool(PrefPending, false);
                Debug.LogWarning("[ArkonSceneBake] falha ao capturar a cena: " + e.Message);
            }
        }

        private static void ApplyBakeToScene()
        {
            EditorPrefs.SetBool(PrefPending, false);

            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BakePrefabPath);
            if (prefab == null) return;

            DropSnapshotFromScene(markDirty: false);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.name = SnapshotRootName;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.Refresh();

            Debug.Log("[ArkonSceneBake] cena atualizada com o estado do jogo. Instancias: " + instance.transform.childCount);
        }

        private static void DropSnapshotFromScene(bool markDirty)
        {
            var scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root != null && root.name == SnapshotRootName) UnityEngine.Object.DestroyImmediate(root);
            }
            if (markDirty) EditorSceneManager.MarkSceneDirty(scene);
        }

        [MenuItem("ARKON/Cena/Atualizar cena com o estado do jogo agora", priority = 21)]
        private static void ApplyNow()
        {
            ApplyBakeToScene();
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
