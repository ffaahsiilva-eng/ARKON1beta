using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARKON.Tools
{
    /// <summary>
    /// Bakes low-poly copies of the heavyweight Tripo/GLB meshes (the models ship with ~1M vertices
    /// each: CartoonTree = 1.060.251, CartoonGrass = 597.715, CartoonHouse = 1.018.955,
    /// Player_Sword = 1.012.379) and wires the game onto them.
    ///
    /// Two things happen:
    ///  1. Scene objects and prefabs that reference Assets/_Game/Models/*.glb get their MeshFilter
    ///     repointed to the baked mesh, and the scene is re-saved.
    ///  2. Every model under Assets/_Game/Resources/Models (loaded by Resources.Load at runtime) gets an
    ///     optimized prefab under Assets/_Game/Resources/ModelsOpt, which ArkonModels.Load prefers.
    ///
    /// Vertex-cluster decimation collapses every vertex inside a 3D cell into one averaged vertex
    /// (position, normal, UV, color), keeping the silhouette and shading while cutting triangles
    /// by ~20-40x.
    ///
    /// Menu: ARKON/Otimizacao/Decimar meshes pesados
    /// Batch: -executeMethod ARKON.Tools.ArkonMeshDecimator.RunBatch
    /// </summary>
    public static class ArkonMeshDecimator
    {
        private const string OutDir = "Assets/_Game/Meshes/Decimated";
        private const string ResourcesModels = "Assets/_Game/Resources/Models";
        private const string OptimizedModels = "Assets/_Game/Resources/ModelsOpt";
        private const string ScenePath = "Assets/_Game/Scenes/HadesStyle.unity";

        private const long MinTrisToConsider = 20_000;

        // Tripo GLBs split a character into many sub-meshes whose Mesh.name is empty, so naming the bake
        // after the mesh put every part into the same .asset file and made all renderers share one part.
        private static readonly HashSet<string> usedOutPaths = new HashSet<string>();

        private static string MeshKey(string sourcePath, Mesh m)
        {
            if (m == null) return sourcePath + "|0";
            return sourcePath + "|" + LocalId(m).ToString("X");
        }

        private static long LocalId(Object obj)
        {
            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out _, out long id) ? id : 0;
        }

        private static readonly Dictionary<string, int> Budgets = new Dictionary<string, int>
        {
            { "CartoonGrass_Tripo", 5_000 },
            { "CartoonTree_Tripo", 20_000 },
            { "CartoonHouse_Tripo", 20_000 },
            { "Player_Sword", 60_000 },
            { "CharInicial", 60_000 },
            { "Npc_CapitaoRowan", 30_000 },
            { "Npc_MercadoraElara", 30_000 },
            { "Npc_FerreiroBorin", 10_000 },
            { "MapaBosque", 30_000 },
            { "VillageLake_Tripo", 18_000 },
            { "PedraRocha", 6_000 },
            { "HeroSword_Tripo", 8_000 },
            { "HeroShield_Tripo", 8_000 },
            { "AsasInicial", 30_000 },
            { "PlazaFloor_Tripo", 8_000 },
            { "StreetLamp_Tripo", 6_000 },
            { "PlazaCrate_Tripo", 4_000 },
            { "PlazaBench_Tripo", 6_000 },
            { "PlazaStairs_Tripo", 6_000 },
            { "MuroBaixo", 8_000 },
            { "Ponte", 10_000 },
            { "PortaoEntrada", 10_000 },
        };

        private static int Budget(string name)
        {
            if (Budgets.TryGetValue(name, out int b)) return b;
            foreach (var kv in Budgets)
            {
                if (name.Contains(kv.Key)) return kv.Value;
            }
            return 15_000;
        }

        [MenuItem("ARKON/Otimizacao/Decimar meshes pesados")]
        public static void RunMenu()
        {
            Run();
            EditorUtility.DisplayDialog("ARKON", "Decimacao concluida. Veja ARKON_DECIMATE_REPORT.txt e o Console.", "OK");
        }

        public static void RunBatch()
        {
            Run();
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }

        /// <summary>Same bake as the menu item, without the dialog. Used by the live editor harness.</summary>
        public static void RunSilent()
        {
            Run();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void Run()
        {
            if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
            if (!Directory.Exists(OptimizedModels)) Directory.CreateDirectory(OptimizedModels);

            usedOutPaths.Clear();

            var report = new System.Text.StringBuilder();
            var baked = new Dictionary<Mesh, Mesh>();      // original mesh -> decimated mesh
            var bakedByKey = new Dictionary<string, Mesh>(); // scene key -> decimated mesh

            BakeSceneMeshes(baked, bakedByKey, report);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            int prefabs = RewirePrefabs(bakedByKey, report);
            int scene = RewireScene(bakedByKey, report);
            int optimized = BakeResourcePrefabs(report);

            report.AppendLine();
            report.AppendLine("prefabs com mesh trocada: " + prefabs);
            report.AppendLine("renderers trocados na cena: " + scene);
            report.AppendLine("prefabs otimizados em Resources/ModelsOpt: " + optimized);

            File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "ARKON_DECIMATE_REPORT.txt"), report.ToString());
            Debug.Log("[ArkonMeshDecimator]\n" + report);
        }

        // ------------------------------------------------------------ scene-side meshes

        private static void BakeSceneMeshes(Dictionary<Mesh, Mesh> baked, Dictionary<string, Mesh> bakedByKey, System.Text.StringBuilder report)
        {
            var seen = new HashSet<Mesh>();
            string[] guids = AssetDatabase.FindAssets("t:Mesh", new[] { "Assets/_Game" });

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/_Game/Models/")) continue;

                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (!(asset is Mesh src)) continue;
                    if (!seen.Add(src)) continue;
                    if (!NeedsDecimation(src)) continue;

                    Mesh dec = Bake(src, path, report);
                    if (dec == null) continue;

                    baked[src] = dec;
                    bakedByKey[MeshKey(path, src)] = dec;
                }
            }
        }

        private static bool NeedsDecimation(Mesh src)
        {
            if (src.blendShapeCount > 0) return false;
            if (!src.isReadable) return false;
            long tris = TriCount(src);
            if (tris < MinTrisToConsider) return false;
            string baseName = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(src));
            int budget = Budget(string.IsNullOrEmpty(baseName) ? src.name : baseName);
            return budget * 3 < src.vertexCount;
        }

        private static Mesh Bake(Mesh src, string sourcePath, System.Text.StringBuilder report, int budgetOverride = 0)
        {
            string baseName = Path.GetFileNameWithoutExtension(sourcePath);
            string meshName = string.IsNullOrEmpty(src.name) ? "mesh" : src.name;
            string outPath = OutDir + "/" + Sanitize(baseName + "_" + meshName) + "_dec.asset";
            if (!usedOutPaths.Add(outPath))
            {
                outPath = OutDir + "/" + Sanitize(baseName + "_" + meshName + "_" + LocalId(src).ToString("X")) + "_dec.asset";
                usedOutPaths.Add(outPath);
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int budget = budgetOverride > 0 ? budgetOverride : Budget(baseName);
            Mesh dec = Decimate(src, budget);
            sw.Stop();
            if (dec == null) return null;

            // Updating the existing asset in place keeps its GUID, so every prefab, scene object and
            // MeshCollider that was already pointing at it keeps working.
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(outPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(dec, existing);
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(outPath, ImportAssetOptions.ForceUpdate);

                report.AppendLine("atualizado: " + baseName + "/" + meshName + ": " + src.vertexCount.ToString("N0") +
                                  " verts -> " + existing.vertexCount.ToString("N0") + " verts (" + sw.ElapsedMilliseconds + " ms)");
                return existing;
            }

            dec.name = baseName + "_dec";
            AssetDatabase.CreateAsset(dec, outPath);
            AssetDatabase.ImportAsset(outPath);

            report.AppendLine(baseName + "/" + meshName + ": " + src.vertexCount.ToString("N0") + " verts / " +
                              TriCount(src).ToString("N0") + " tris  ->  " + dec.vertexCount.ToString("N0") + " verts / " +
                              TriCount(dec).ToString("N0") + " tris   (" + sw.ElapsedMilliseconds + " ms)");
            return dec;
        }

        // ------------------------------------------------------------ rewiring

        private static int RewirePrefabs(Dictionary<string, Mesh> baked, System.Text.StringBuilder report)
        {
            int changed = 0;
            var sourcePaths = new HashSet<string>();
            foreach (var key in baked.Keys)
            {
                int bar = key.LastIndexOf('|');
                sourcePaths.Add(key.Substring(0, bar));
            }
            if (sourcePaths.Count == 0) return 0;

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith(OptimizedModels + "/")) continue;

                bool depends = false;
                foreach (var dep in AssetDatabase.GetDependencies(path, false))
                {
                    if (sourcePaths.Contains(dep)) { depends = true; break; }
                }
                if (!depends) continue;

                var contents = PrefabUtility.LoadPrefabContents(path);
                if (contents == null) continue;

                bool dirty = Swap(contents, baked);
                if (dirty)
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    changed++;
                    report.AppendLine("prefab: " + path);
                }
                PrefabUtility.UnloadPrefabContents(contents);
            }

            AssetDatabase.SaveAssets();
            return changed;
        }

        private static int RewireScene(Dictionary<string, Mesh> baked, System.Text.StringBuilder report)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int hits = 0;

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = mf.sharedMesh;
                    if (m == null) continue;
                    if (baked.TryGetValue(MeshKey(AssetDatabase.GetAssetPath(m), m), out Mesh dec))
                    {
                        mf.sharedMesh = dec;
                        hits++;
                    }
                }

                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var m = smr.sharedMesh;
                    if (m == null) continue;
                    if (baked.TryGetValue(MeshKey(AssetDatabase.GetAssetPath(m), m), out Mesh dec))
                    {
                        smr.sharedMesh = dec;
                        hits++;
                    }
                }
            }

            if (hits > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                report.AppendLine("cena salva com " + hits + " renderers otimizados");
            }
            return hits;
        }

        private static bool Swap(GameObject root, Dictionary<string, Mesh> baked)
        {
            bool dirty = false;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = mf.sharedMesh;
                if (m == null) continue;
                if (baked.TryGetValue(MeshKey(AssetDatabase.GetAssetPath(m), m), out Mesh dec))
                {
                    mf.sharedMesh = dec;
                    dirty = true;
                }
            }
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var m = smr.sharedMesh;
                if (m == null) continue;
                if (baked.TryGetValue(MeshKey(AssetDatabase.GetAssetPath(m), m), out Mesh dec))
                {
                    smr.sharedMesh = dec;
                    dirty = true;
                }
            }
            return dirty;
        }

        // ------------------------------------------------------------ runtime-loaded models

        private static int BakeResourcePrefabs(System.Text.StringBuilder report)
        {
            int made = 0;
            var cache = new Dictionary<string, Mesh>();

            foreach (string folder in new[] { ResourcesModels, "Assets/_Game/Resources/NPCs" })
            {
                if (!Directory.Exists(folder)) continue;

                foreach (string file in Directory.GetFiles(folder))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".glb" && ext != ".gltf" && ext != ".fbx") continue;

                    string glbPath = file.Replace('\\', '/');
                    string name = Path.GetFileNameWithoutExtension(glbPath);
                    string outPath = OptimizedModels + "/" + name + ".prefab";

                    var modelRoot = AssetDatabase.LoadAssetAtPath<GameObject>(glbPath);
                    if (modelRoot == null) continue;

                    var instance = Object.Instantiate(modelRoot);
                    instance.name = name;

                    // Tripo models arrive split into many parts (Rowan has 16). The budget is per model,
                    // so it has to be shared between the parts instead of handing every part the full
                    // count - otherwise a 16-part NPC ends up heavier than the original.
                    int parts = CountMeshParts(instance);
                    int perPart = Mathf.Max(1200, Budget(name) / Mathf.Max(1, parts));

                    int swapped = 0;
                    foreach (var mf in instance.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (ReplaceMesh(mf.sharedMesh, glbPath, perPart, cache, out Mesh dec))
                        {
                            mf.sharedMesh = dec;
                            swapped++;
                        }
                    }
                    foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (ReplaceMesh(smr.sharedMesh, glbPath, perPart, cache, out Mesh dec))
                        {
                            smr.sharedMesh = dec;
                            swapped++;
                        }
                    }

                    int colliders = 0;
                    foreach (var col in instance.GetComponentsInChildren<MeshCollider>(true))
                    {
                        if (col.sharedMesh != null && ReplaceMesh(col.sharedMesh, glbPath, perPart, cache, out Mesh dec))
                        {
                            col.sharedMesh = dec;
                            colliders++;
                        }
                    }

                    if (swapped == 0 && colliders == 0)
                    {
                        Object.DestroyImmediate(instance);
                        // A stale optimized prefab is worse than none: it still points at meshes baked by
                        // an older rule (the skinned NPCs, for instance). Drop it so the loader falls back
                        // to the original model.
                        if (AssetDatabase.LoadAssetAtPath<GameObject>(outPath) != null)
                        {
                            AssetDatabase.DeleteAsset(outPath);
                            report.AppendLine("ModelsOpt/" + name + ".prefab removido (usa o original)");
                        }
                        else
                        {
                            report.AppendLine("sem alteracao (mantido original): " + name);
                        }
                        continue;
                    }

                    PrefabUtility.SaveAsPrefabAsset(instance, outPath);
                    Object.DestroyImmediate(instance);
                    made++;
                    report.AppendLine("ModelsOpt/" + name + ".prefab  (" + swapped + " meshes, " + colliders + " colliders)");
                }
            }

            AssetDatabase.SaveAssets();
            return made;
        }

        private static bool ReplaceMesh(Mesh src, string sourcePath, int budget, Dictionary<string, Mesh> cache, out Mesh dec)
        {
            dec = null;
            if (src == null) return false;

            string key = MeshKey(sourcePath, src);
            if (cache.TryGetValue(key, out dec) && dec != null) return true;

            if (!NeedsDecimation(src)) return false;

            var report = new System.Text.StringBuilder();
            dec = Bake(src, sourcePath, report, budget);
            if (dec == null) return false;

            cache[key] = dec;
            return true;
        }

        private static int CountMeshParts(GameObject root)
        {
            var meshes = new HashSet<Mesh>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh != null) meshes.Add(mf.sharedMesh);
            }
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh != null) meshes.Add(smr.sharedMesh);
            }
            return meshes.Count;
        }

        // ------------------------------------------------------------ decimation

        private static long TriCount(Mesh m)
        {
            long t = 0;
            for (int s = 0; s < m.subMeshCount; s++) t += (long)m.GetIndexCount(s) / 3;
            return t;
        }

        private static string Sanitize(string name)
        {
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }
            return sb.ToString();
        }

        private static Mesh Decimate(Mesh src, int targetVerts)
        {
            Vector3[] verts = src.vertices;
            Vector3[] normals = src.normals;
            Vector2[] uvs = src.uv;
            Color[] colors = src.colors;
            BoneWeight[] boneWeights = src.boneWeights;
            int[] tris = src.triangles;
            int n = verts.Length;
            bool skinned = boneWeights != null && boneWeights.Length == n;
            if (n == 0 || tris.Length < 3) return null;

            Bounds bounds = src.bounds;
            Vector3 size = bounds.size;
            size.x = Mathf.Max(size.x, 1e-3f);
            size.y = Mathf.Max(size.y, 1e-3f);
            size.z = Mathf.Max(size.z, 1e-3f);
            float volume = size.x * size.y * size.z;

            float cell = Mathf.Pow(volume / Mathf.Max(1f, targetVerts), 1f / 3f);
            Vector3 origin = bounds.min;

            // Binary search the cell size that lands closest to the vertex budget. Bigger cell = fewer
            // vertices, so we look for the smallest cell whose occupied count still fits the budget.
            float lo = cell * 0.05f;
            float hi = cell * 20f;
            for (int pass = 0; pass < 14; pass++)
            {
                float mid = (lo + hi) * 0.5f;
                int cells = CountCells(verts, origin, mid);
                if (cells > targetVerts) lo = mid;
                else hi = mid;
            }
            cell = hi;

            var cellIndex = new Dictionary<long, int>(targetVerts * 2);
            var posSum = new List<Vector3>(targetVerts * 2);
            var count = new List<int>(targetVerts * 2);

            bool hasNormals = normals != null && normals.Length == n;
            bool hasUv = uvs != null && uvs.Length == n;
            bool hasColors = colors != null && colors.Length == n;
            float inv = 1f / cell;

            // Pass 1: group the vertices into grid cells and find each cell's centroid.
            for (int i = 0; i < n; i++)
            {
                Vector3 v = verts[i];
                long key = CellKey(v, origin, inv);
                if (!cellIndex.TryGetValue(key, out int idx))
                {
                    idx = posSum.Count;
                    cellIndex[key] = idx;
                    posSum.Add(Vector3.zero);
                    count.Add(0);
                }
                posSum[idx] += v;
                count[idx]++;
            }

            int outCount = posSum.Count;
            if (outCount < 16) return null;

            var centroids = new Vector3[outCount];
            for (int i = 0; i < outCount; i++) centroids[i] = posSum[i] / Mathf.Max(1, count[i]);

            // Pass 2: keep the vertex closest to its cell centroid as the representative. Copying a real
            // vertex (instead of averaging position, normal, UV and weights) keeps textures crisp and
            // prevents the melted look that averaging gives on the Tripo models.
            var bestVertex = new int[outCount];
            var bestDist = new float[outCount];
            for (int i = 0; i < outCount; i++) { bestVertex[i] = -1; bestDist[i] = float.MaxValue; }

            for (int i = 0; i < n; i++)
            {
                int idx = cellIndex[CellKey(verts[i], origin, inv)];
                float d = (verts[i] - centroids[idx]).sqrMagnitude;
                if (d < bestDist[idx]) { bestDist[idx] = d; bestVertex[idx] = i; }
            }

            var outVerts = new Vector3[outCount];
            var outNormals = new Vector3[outCount];
            var outUvs = new Vector2[outCount];
            var outColors = hasColors ? new Color[outCount] : null;

            for (int c = 0; c < outCount; c++)
            {
                int rep = bestVertex[c];
                if (rep < 0) rep = 0;
                outVerts[c] = verts[rep];
                outNormals[c] = hasNormals ? normals[rep] : Vector3.up;
                if (hasUv) outUvs[c] = uvs[rep];
                if (outColors != null) outColors[c] = colors[rep];
            }

            // Decimate every submesh on its own so multi-material characters keep their material split.
            int submeshCount = Mathf.Max(1, src.subMeshCount);
            var outTrisBySubmesh = new List<int>[submeshCount];
            int totalTris = 0;
            for (int s = 0; s < submeshCount; s++)
            {
                int[] subTris = src.GetTriangles(s);
                var outTris = new List<int>(subTris.Length / 2);
                for (int t = 0; t + 2 < subTris.Length; t += 3)
                {
                    int a = Remap(cellIndex, verts[subTris[t]], origin, inv);
                    int b = Remap(cellIndex, verts[subTris[t + 1]], origin, inv);
                    int d = Remap(cellIndex, verts[subTris[t + 2]], origin, inv);
                    if (a == b || b == d || a == d) continue;
                    outTris.Add(a);
                    outTris.Add(b);
                    outTris.Add(d);
                }
                outTrisBySubmesh[s] = outTris;
                totalTris += outTris.Count;
            }

            if (totalTris < 3) return null;

            var mesh = new Mesh();
            mesh.indexFormat = outCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(outVerts);
            mesh.SetNormals(outNormals);
            if (hasUv) mesh.SetUVs(0, outUvs);
            if (outColors != null) mesh.SetColors(outColors);

            if (skinned)
            {
                var outWeights = new BoneWeight[outCount];
                for (int c = 0; c < outCount; c++)
                {
                    int rep = bestVertex[c];
                    outWeights[c] = rep >= 0 ? boneWeights[rep] : default;
                }
                mesh.boneWeights = outWeights;
                mesh.bindposes = src.bindposes;
            }

            mesh.subMeshCount = outTrisBySubmesh.Length;
            for (int s = 0; s < outTrisBySubmesh.Length; s++)
            {
                mesh.SetTriangles(outTrisBySubmesh[s], s, true);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static long CellKey(Vector3 v, Vector3 origin, float inv)
        {
            long cx = (long)Mathf.Floor((v.x - origin.x) * inv);
            long cy = (long)Mathf.Floor((v.y - origin.y) * inv);
            long cz = (long)Mathf.Floor((v.z - origin.z) * inv);
            return cx * 73856093L ^ cy * 19349663L ^ cz * 83492791L;
        }

        private static int Remap(Dictionary<long, int> map, Vector3 v, Vector3 origin, float inv)
        {
            return map.TryGetValue(CellKey(v, origin, inv), out int idx) ? idx : 0;
        }

        private static int CountCells(Vector3[] verts, Vector3 origin, float cell)
        {
            var seen = new HashSet<long>(verts.Length);
            float inv = 1f / cell;
            for (int i = 0; i < verts.Length; i++) seen.Add(CellKey(verts[i], origin, inv));
            return seen.Count;
        }
    }
}
