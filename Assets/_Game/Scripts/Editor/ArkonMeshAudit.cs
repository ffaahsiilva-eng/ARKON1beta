using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARKON.Tools
{
    // One-shot audit: lists the heaviest meshes in the scene with asset path, size and readability.
    public static class ArkonMeshAudit
    {
        private const string ScenePath = "Assets/_Game/Scenes/HadesStyle.unity";

        private sealed class Entry
        {
            public string MeshName;
            public string AssetPath;
            public long Tris;
            public int Verts;
            public bool Readable;
            public int SubMeshes;
            public string Root;
            public int Instances;
            public bool AnyShadow;
            public bool Skinned;
        }

        public static void RunBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var byMesh = new Dictionary<Mesh, Entry>();
            var filters = Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (var mf in filters)
            {
                var m = mf.sharedMesh;
                if (m == null) continue;
                Key(byMesh, m, RootOf(mf.transform), shadow: ShadowOf(mf.GetComponent<Renderer>()), skinned: false);
            }

            var skins = Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var smr in skins)
            {
                var m = smr.sharedMesh;
                if (m == null) continue;
                Key(byMesh, m, RootOf(smr.transform), shadow: ShadowOf(smr), skinned: true);
            }

            var list = new List<Entry>(byMesh.Values);
            list.Sort((a, b) => b.Tris.CompareTo(a.Tris));

            long total = 0;
            long totalShadow = 0;
            foreach (var e in list)
            {
                total += e.Tris * e.Instances;
                if (e.AnyShadow) totalShadow += e.Tris * e.Instances;
            }

            var sb = new StringBuilder();
            sb.AppendLine("=== MESH AUDIT ===");
            sb.AppendLine("unique meshes: " + list.Count);
            sb.AppendLine("total tris (instances counted): " + total.ToString("N0"));
            sb.AppendLine("of which shadow-casting: " + totalShadow.ToString("N0"));
            sb.AppendLine();
            sb.AppendLine("tris*materialized | verts | readable | submeshes | instances | shadow | skinned | root | mesh (asset)");
            int shown = 0;
            foreach (var e in list)
            {
                long t = e.Tris * e.Instances;
                if (t < 20000 && shown > 40) break;
                sb.AppendLine(
                    t.ToString("N0").PadLeft(13) + " | " + e.Verts.ToString().PadLeft(8) +
                    " | " + (e.Readable ? "yes" : "no ").PadLeft(8) +
                    " | " + e.SubMeshes.ToString().PadLeft(9) +
                    " | " + e.Instances.ToString().PadLeft(9) +
                    " | " + (e.AnyShadow ? "YES" : "no ").PadLeft(6) +
                    " | " + (e.Skinned ? "yes" : "no ").PadLeft(7) +
                    " | " + e.Root + " | " + e.MeshName + "  [" +
                    (string.IsNullOrEmpty(e.AssetPath) ? "no-asset" : e.AssetPath) + "]");
                shown++;
                if (shown >= 60) break;
            }

            sb.AppendLine();
            sb.AppendLine("=== ROOT TOTALS ===");
            var byRoot = new Dictionary<string, long>();
            foreach (var e in list)
            {
                byRoot.TryGetValue(e.Root, out long cur);
                byRoot[e.Root] = cur + e.Tris * e.Instances;
            }
            var roots = new List<KeyValuePair<string, long>>(byRoot);
            roots.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (var kv in roots)
            {
                sb.AppendLine(kv.Value.ToString("N0").PadLeft(13) + " | " + kv.Key);
            }

            File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "ARKON_MESH_AUDIT.txt"), sb.ToString());
            EditorApplication.Exit(0);
        }

        private static void Key(Dictionary<Mesh, Entry> byMesh, Mesh m, string root, bool shadow, bool skinned)
        {
            if (!byMesh.TryGetValue(m, out var e))
            {
                e = new Entry
                {
                    MeshName = m.name,
                    AssetPath = AssetDatabase.GetAssetPath(m),
                    Tris = TriCount(m),
                    Verts = m.vertexCount,
                    Readable = m.isReadable,
                    SubMeshes = m.subMeshCount,
                    Root = root,
                    Skinned = skinned
                };
                byMesh[m] = e;
            }
            e.Instances++;
            if (shadow) e.AnyShadow = true;
        }

        private static long TriCount(Mesh m)
        {
            long t = 0;
            for (int s = 0; s < m.subMeshCount; s++) t += (long)m.GetIndexCount(s) / 3;
            return t;
        }

        private static bool ShadowOf(Renderer r)
        {
            return r != null && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static string RootOf(Transform t)
        {
            while (t.parent != null) t = t.parent;
            return t.name;
        }
    }
}
