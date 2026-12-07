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

        private static readonly Dictionary<string, int> Budgets = new Dictionary<string, int>
        {
            { "CartoonGrass_Tripo", 4_000 },
            { "CartoonTree_Tripo", 9_000 },
            { "CartoonHouse_Tripo", 9_000 },
            { "Player_Sword", 25_000 },
            { "CharInicial", 25_000 },
            { "Npc_CapitaoRowan", 18_000 },
            { "Npc_MercadoraElara", 18_000 },
            { "Npc_FerreiroBorin", 8_000 },
            { "MapaBosque", 10_000 },
            { "VillageLake_Tripo", 8_000 },
            { "PedraRocha", 4_000 },
            { "HeroSword_Tripo", 4_000 },
            { "HeroShield_Tripo", 4_000 },
            { "AsasInicial", 4_000 },
            { "PlazaFloor_Tripo", 5_000 },
            { "StreetLamp_Tripo", 4_000 },
            { "PlazaCrate_Tripo", 3_000 },
            { "PlazaBench_Tripo", 4_000 },
            { "PlazaStairs_Tripo", 4_000 },
            { "MuroBaixo", 5_000 },
            { "Ponte", 6_000 },
            { "PortaoEntrada", 6_000 },
        };

        private static int Budget(string name)
        {
            if (Budgets.TryGetValue(name, out int b)) return b;
            foreach (var kv in Budgets)
            {
                if (name.Contains(kv.Key)) return kv.Value;
            }
            return 12_000;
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

        private static void Run()
        {
            if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
            if (!Directory.Exists(OptimizedModels)) Directory.CreateDirectory(OptimizedModels);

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
                    bakedByKey[path + "|" + src.name] = dec;
                }
            }
        }

        private static bool NeedsDecimation(Mesh src)
        {
            if (src.subMeshCount != 1) return false;
            if (src.blendShapeCount > 0) return false;
            if (!src.isReadable) return false;
            // Skinned meshes are decimated too, but only when the weights can be carried over.
            if (src.bindposeCount > 0 && src.boneWeights.Length != src.vertexCount) return false;
            long tris = TriCount(src);
            if (tris < MinTrisToConsider) return false;
            string baseName = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(src));
            int budget = Budget(string.IsNullOrEmpty(baseName) ? src.name : baseName);
            return budget * 3 < src.vertexCount;
        }

        private static Mesh Bake(Mesh src, string sourcePath, System.Text.StringBuilder report)
        {
            string baseName = Path.GetFileNameWithoutExtension(sourcePath);
            string meshName = string.IsNullOrEmpty(src.name) ? "mesh" : src.name;
            string outPath = OutDir + "/" + Sanitize(baseName + "_" + meshName) + "_dec.asset";

            var sw = System.Diagnostics.Stopwatch.StartNew();
            Mesh dec = Decimate(src, Budget(baseName));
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
                    if (baked.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
                    {
                        mf.sharedMesh = dec;
                        hits++;
                    }
                }

                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var m = smr.sharedMesh;
                    if (m == null) continue;
                    if (baked.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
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
                if (baked.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
                {
                    mf.sharedMesh = dec;
                    dirty = true;
                }
            }
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var m = smr.sharedMesh;
                if (m == null) continue;
                if (baked.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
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

                    int swapped = 0;
                    foreach (var mf in instance.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (ReplaceMesh(mf.sharedMesh, glbPath, cache, out Mesh dec))
                        {
                            mf.sharedMesh = dec;
                            swapped++;
                        }
                    }
                    foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (ReplaceMesh(smr.sharedMesh, glbPath, cache, out Mesh dec))
                        {
                            smr.sharedMesh = dec;
                            swapped++;
                        }
                    }

                    int colliders = 0;
                    foreach (var col in instance.GetComponentsInChildren<MeshCollider>(true))
                    {
                        if (col.sharedMesh != null && ReplaceMesh(col.sharedMesh, glbPath, cache, out Mesh dec))
                        {
                            col.sharedMesh = dec;
                            colliders++;
                        }
                    }

                    if (swapped == 0 && colliders == 0)
                    {
                        Object.DestroyImmediate(instance);
                        report.AppendLine("sem alteracao (mantido original): " + name);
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

        private static bool ReplaceMesh(Mesh src, string sourcePath, Dictionary<string, Mesh> cache, out Mesh dec)
        {
            dec = null;
            if (src == null) return false;

            string key = sourcePath + "|" + src.name;
            if (cache.TryGetValue(key, out dec) && dec != null) return true;

            if (!NeedsDecimation(src)) return false;

            var report = new System.Text.StringBuilder();
            dec = Bake(src, sourcePath, report);
            if (dec == null) return false;

            cache[key] = dec;
            return true;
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
            var nrmSum = new List<Vector3>(targetVerts * 2);
            var uvSum = new List<Vector2>(targetVerts * 2);
            var colSum = new List<Vector4>(targetVerts * 2);
            var count = new List<int>(targetVerts * 2);
            List<Dictionary<int, float>> boneAccum = skinned ? new List<Dictionary<int, float>>(targetVerts * 2) : null;

            bool hasNormals = normals != null && normals.Length == n;
            bool hasUv = uvs != null && uvs.Length == n;
            bool hasColors = colors != null && colors.Length == n;
            float inv = 1f / cell;

            for (int i = 0; i < n; i++)
            {
                Vector3 v = verts[i];
                long key = CellKey(v, origin, inv);
                if (!cellIndex.TryGetValue(key, out int idx))
                {
                    idx = posSum.Count;
                    cellIndex[key] = idx;
                    posSum.Add(Vector3.zero);
                    nrmSum.Add(Vector3.zero);
                    uvSum.Add(Vector2.zero);
                    colSum.Add(Vector4.zero);
                    count.Add(0);
                    boneAccum?.Add(new Dictionary<int, float>(4));
                }

                posSum[idx] += v;
                if (hasNormals) nrmSum[idx] += normals[i];
                if (hasUv) uvSum[idx] += uvs[i];
                if (hasColors)
                {
                    Vector4 cv = colSum[idx];
                    cv.x += colors[i].r; cv.y += colors[i].g; cv.z += colors[i].b; cv.w += colors[i].a;
                    colSum[idx] = cv;
                }
                if (skinned)
                {
                    AddBone(boneAccum[idx], boneWeights[i].boneIndex0, boneWeights[i].weight0);
                    AddBone(boneAccum[idx], boneWeights[i].boneIndex1, boneWeights[i].weight1);
                    AddBone(boneAccum[idx], boneWeights[i].boneIndex2, boneWeights[i].weight2);
                    AddBone(boneAccum[idx], boneWeights[i].boneIndex3, boneWeights[i].weight3);
                }
                count[idx]++;
            }

            int outCount = posSum.Count;
            if (outCount < 16) return null;

            var outVerts = new Vector3[outCount];
            var outNormals = new Vector3[outCount];
            var outUvs = new Vector2[outCount];
            var outColors = hasColors ? new Color[outCount] : null;

            for (int i = 0; i < outCount; i++)
            {
                float c = Mathf.Max(1, count[i]);
                outVerts[i] = posSum[i] / c;
                Vector3 nn = nrmSum[i];
                outNormals[i] = nn.sqrMagnitude > 1e-8f ? nn.normalized : Vector3.up;
                outUvs[i] = uvSum[i] / c;
                if (outColors != null)
                {
                    Vector4 cc = colSum[i] / c;
                    outColors[i] = new Color(cc.x, cc.y, cc.z, cc.w);
                }
            }

            var outTris = new List<int>(tris.Length / 2);
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int a = Remap(cellIndex, verts[tris[t]], origin, inv);
                int b = Remap(cellIndex, verts[tris[t + 1]], origin, inv);
                int d = Remap(cellIndex, verts[tris[t + 2]], origin, inv);
                if (a == b || b == d || a == d) continue;
                outTris.Add(a);
                outTris.Add(b);
                outTris.Add(d);
            }

            if (outTris.Count < 3) return null;

            var mesh = new Mesh();
            mesh.indexFormat = outCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(outVerts);
            mesh.SetNormals(outNormals);
            if (hasUv) mesh.SetUVs(0, outUvs);
            if (outColors != null) mesh.SetColors(outColors);

            if (skinned)
            {
                var outWeights = new BoneWeight[outCount];
                var pairs = new List<KeyValuePair<int, float>>(8);
                for (int i = 0; i < outCount; i++)
                {
                    pairs.Clear();
                    foreach (var kv in boneAccum[i]) pairs.Add(kv);
                    pairs.Sort((a, b) => b.Value.CompareTo(a.Value));

                    var bw = new BoneWeight();
                    float total = 0f;
                    for (int p = 0; p < pairs.Count && p < 4; p++) total += pairs[p].Value;
                    if (total <= 0f) total = 1f;

                    if (pairs.Count > 0) { bw.boneIndex0 = pairs[0].Key; bw.weight0 = pairs[0].Value / total; }
                    if (pairs.Count > 1) { bw.boneIndex1 = pairs[1].Key; bw.weight1 = pairs[1].Value / total; }
                    if (pairs.Count > 2) { bw.boneIndex2 = pairs[2].Key; bw.weight2 = pairs[2].Value / total; }
                    if (pairs.Count > 3) { bw.boneIndex3 = pairs[3].Key; bw.weight3 = pairs[3].Value / total; }
                    outWeights[i] = bw;
                }
                mesh.boneWeights = outWeights;
                mesh.bindposes = src.bindposes;
            }

            mesh.SetTriangles(outTris, 0, true);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static void AddBone(Dictionary<int, float> map, int bone, float weight)
        {
            if (weight <= 0f || bone < 0) return;
            map.TryGetValue(bone, out float cur);
            map[bone] = cur + weight;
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
