using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace ARKON.Tools
{
    /// <summary>
    /// Bakes low-poly versions of the heavyweight imported meshes (the Tripo/GLB models ship with
    /// ~1M vertices each) and rewires every prefab and the main scene onto the baked meshes.
    ///
    /// Vertex-cluster decimation: the mesh is split into a 3D grid of cells and every vertex inside a
    /// cell collapses into one averaged vertex. Positions, normals, UVs and colors are averaged, so the
    /// silhouette, shading and texturing stay coherent while the triangle count drops by ~20-100x.
    ///
    /// Menu: ARKON/Otimizacao/Decimar meshes pesados
    /// Batch: -executeMethod ARKON.Tools.ArkonMeshDecimator.RunBatch
    /// </summary>
    public static class ArkonMeshDecimator
    {
        private const string OutDir = "Assets/_Game/Meshes/Decimated";
        private const string ScenePath = "Assets/_Game/Scenes/HadesStyle.unity";

        // Meshes below this triangle count are left untouched.
        private const long MinTrisToConsider = 50_000;

        // Explicit vertex budgets for the models that dominate the scene.
        private static readonly Dictionary<string, int> Budgets = new Dictionary<string, int>
        {
            { "CartoonGrass_Tripo", 6_000 },
            { "CartoonTree_Tripo", 30_000 },
            { "CartoonHouse_Tripo", 25_000 },
            { "Player_Sword", 40_000 },
            { "MapaBosque", 30_000 },
            { "VillageLake_Tripo", 20_000 },
            { "PedraRocha", 8_000 },
            { "CartoonGrass", 6_000 },
        };

        private static int Budget(Mesh m)
        {
            if (Budgets.TryGetValue(m.name, out int b)) return b;
            foreach (var kv in Budgets)
            {
                if (m.name.StartsWith(kv.Key)) return kv.Value;
            }
            return Mathf.Clamp(m.vertexCount / 24, 2_000, 30_000);
        }

        [MenuItem("ARKON/Otimizacao/Decimar meshes pesados")]
        public static void RunMenu()
        {
            Run(true);
            EditorUtility.DisplayDialog("ARKON", "Decimacao concluida. Veja o Console.", "OK");
        }

        public static void RunBatch()
        {
            Run(true);
            EditorApplication.Exit(0);
        }

        private static void Run(bool log)
        {
            if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);

            var replaced = new Dictionary<string, Mesh>(); // key = srcAssetPath|meshName
            var replacedByMesh = new Dictionary<Mesh, Mesh>();
            var report = new System.Text.StringBuilder();

            string[] guids = AssetDatabase.FindAssets("t:Mesh", new[] { "Assets" });
            int considered = 0;
            var seenPaths = new HashSet<string>();

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!seenPaths.Add(path)) continue;

                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    Mesh src = asset as Mesh;
                    if (src == null) continue;

                    long tris = TriCount(src);
                    if (tris < MinTrisToConsider) continue;
                    if (src.subMeshCount != 1) continue;
                    if (src.bindposeCount > 0 || src.blendShapeCount > 0) continue;
                    if (!src.isReadable) continue;

                    int budget = Budget(src);
                    if (budget * 3 >= src.vertexCount) continue;

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Mesh dec = Decimate(src, budget);
                    sw.Stop();
                    if (dec == null) continue;

                    string outPath = OutDir + "/" + Sanitize(src.name) + "_dec.asset";
                    if (AssetDatabase.LoadAssetAtPath<Mesh>(outPath) != null) AssetDatabase.DeleteAsset(outPath);
                    AssetDatabase.CreateAsset(dec, outPath);
                    AssetDatabase.ImportAsset(outPath);

                    replaced[path + "|" + src.name] = dec;
                    replacedByMesh[src] = dec;
                    considered++;

                    report.AppendLine(src.name + ": " + src.vertexCount.ToString("N0") + " verts / " +
                                      tris.ToString("N0") + " tris  ->  " + dec.vertexCount.ToString("N0") + " verts / " +
                                      TriCount(dec).ToString("N0") + " tris   (" + sw.ElapsedMilliseconds + " ms)");
                }
            }

            AssetDatabase.SaveAssets();

            if (replacedByMesh.Count == 0)
            {
                Debug.Log("[ArkonMeshDecimator] nenhum mesh precisou de decimacao.");
                return;
            }

            int prefabHits = RewirePrefabs(replaced, report);
            int sceneHits = RewireScene(replaced, report);

            report.AppendLine();
            report.AppendLine("prefabs atualizados: " + prefabHits + "   meshes trocados na cena: " + sceneHits);

            File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "ARKON_DECIMATE_REPORT.txt"), report.ToString());
            Debug.Log("[ArkonMeshDecimator] " + considered + " meshes decimados.\n" + report);
        }

        // ---------------------------------------------------------------- rewiring

        private static int RewirePrefabs(Dictionary<string, Mesh> replaced, System.Text.StringBuilder report)
        {
            int changedFiles = 0;
            string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });

            var sourcePaths = new HashSet<string>();
            foreach (var key in replaced.Keys)
            {
                int bar = key.LastIndexOf('|');
                sourcePaths.Add(key.Substring(0, bar));
            }

            foreach (string guid in prefabGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);

                // Cheap dependency gate: only touch prefabs that actually reference a replaced model.
                bool depends = false;
                foreach (var dep in AssetDatabase.GetDependencies(path, false))
                {
                    if (sourcePaths.Contains(dep)) { depends = true; break; }
                }
                if (!depends) continue;

                var contents = PrefabUtility.LoadPrefabContents(path);
                if (contents == null) continue;

                var filters = contents.GetComponentsInChildren<MeshFilter>(true);
                bool dirty = false;

                foreach (var mf in filters)
                {
                    var m = mf.sharedMesh;
                    if (m == null) continue;
                    if (replaced.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
                    {
                        mf.sharedMesh = dec;
                        dirty = true;
                    }
                }

                var skins = contents.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                foreach (var smr in skins)
                {
                    var m = smr.sharedMesh;
                    if (m == null) continue;
                    if (replaced.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
                    {
                        smr.sharedMesh = dec;
                        dirty = true;
                    }
                }

                if (dirty)
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    changedFiles++;
                    report.AppendLine("prefab: " + path);
                }

                PrefabUtility.UnloadPrefabContents(contents);
            }

            return changedFiles;
        }

        private static int RewireScene(Dictionary<string, Mesh> replaced, System.Text.StringBuilder report)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int hits = 0;

            var roots = scene.GetRootGameObjects();
            foreach (var root in roots)
            {
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = mf.sharedMesh;
                    if (m == null) continue;
                    if (replaced.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
                    {
                        mf.sharedMesh = dec;
                        hits++;
                    }
                }

                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var m = smr.sharedMesh;
                    if (m == null) continue;
                    if (replaced.TryGetValue(AssetDatabase.GetAssetPath(m) + "|" + m.name, out Mesh dec))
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
                report.AppendLine("cena salva: " + ScenePath + "  (" + hits + " renderers)");
            }

            return hits;
        }

        // ---------------------------------------------------------------- decimation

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
            int[] tris = src.triangles;
            int n = verts.Length;
            if (n == 0 || tris.Length < 3) return null;

            Bounds bounds = src.bounds;
            Vector3 size = bounds.size;
            size.x = Mathf.Max(size.x, 1e-3f);
            size.y = Mathf.Max(size.y, 1e-3f);
            size.z = Mathf.Max(size.z, 1e-3f);
            float volume = size.x * size.y * size.z;

            float cell = Mathf.Pow(volume / Mathf.Max(1f, targetVerts), 1f / 3f);
            Vector3 origin = bounds.min;

            // Refine the cell size until the occupied cell count is close to the budget.
            for (int pass = 0; pass < 3; pass++)
            {
                int cells = CountCells(verts, origin, cell);
                if (cells <= 0) break;
                float ratio = cells / (float)targetVerts;
                if (ratio > 1.25f || ratio < 0.65f)
                {
                    cell *= Mathf.Pow(ratio, 1f / 3f);
                }
                else break;
            }

            var cellIndex = new Dictionary<long, int>(targetVerts * 2);
            var posSum = new List<Vector3>(targetVerts * 2);
            var nrmSum = new List<Vector3>(targetVerts * 2);
            var uvSum = new List<Vector2>(targetVerts * 2);
            var colSum = new List<Color>(targetVerts * 2);
            var count = new List<int>(targetVerts * 2);
            bool hasNormals = normals != null && normals.Length == n;
            bool hasUv = uvs != null && uvs.Length == n;
            bool hasColors = colors != null && colors.Length == n;

            float inv = 1f / cell;

            for (int i = 0; i < n; i++)
            {
                Vector3 v = verts[i];
                long cx = (long)Mathf.Floor((v.x - origin.x) * inv);
                long cy = (long)Mathf.Floor((v.y - origin.y) * inv);
                long cz = (long)Mathf.Floor((v.z - origin.z) * inv);
                long key = cx * 73856093L ^ cy * 19349663L ^ cz * 83492791L;

                if (!cellIndex.TryGetValue(key, out int idx))
                {
                    idx = posSum.Count;
                    cellIndex[key] = idx;
                    posSum.Add(Vector3.zero);
                    nrmSum.Add(Vector3.zero);
                    uvSum.Add(Vector2.zero);
                    colSum.Add(Vector4.zero);
                    count.Add(0);
                }

                posSum[idx] += v;
                if (hasNormals) nrmSum[idx] += normals[i];
                if (hasUv) uvSum[idx] += uvs[i];
                if (hasColors) colSum[idx] += new Vector4(colors[i].r, colors[i].g, colors[i].b, colors[i].a);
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

            // Remap triangles, dropping degenerates created by the merge.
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
            mesh.name = src.name + "_dec";
            mesh.indexFormat = outCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(outVerts);
            mesh.SetNormals(outNormals);
            if (hasUv) mesh.SetUVs(0, outUvs);
            if (outColors != null) mesh.SetColors(outColors);
            mesh.SetTriangles(outTris, 0, true);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static int Remap(Dictionary<long, int> map, Vector3 v, Vector3 origin, float inv)
        {
            long cx = (long)Mathf.Floor((v.x - origin.x) * inv);
            long cy = (long)Mathf.Floor((v.y - origin.y) * inv);
            long cz = (long)Mathf.Floor((v.z - origin.z) * inv);
            long key = cx * 73856093L ^ cy * 19349663L ^ cz * 83492791L;
            return map.TryGetValue(key, out int idx) ? idx : 0;
        }

        private static int CountCells(Vector3[] verts, Vector3 origin, float cell)
        {
            var seen = new HashSet<long>(verts.Length);
            float inv = 1f / cell;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                long cx = (long)Mathf.Floor((v.x - origin.x) * inv);
                long cy = (long)Mathf.Floor((v.y - origin.y) * inv);
                long cz = (long)Mathf.Floor((v.z - origin.z) * inv);
                seen.Add(cx * 73856093L ^ cy * 19349663L ^ cz * 83492791L);
            }
            return seen.Count;
        }
    }
}
