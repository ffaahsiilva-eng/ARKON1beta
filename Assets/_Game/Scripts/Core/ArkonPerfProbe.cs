using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Survival2D.Core
{
    // Temporary runtime probe: frame timing + player-loop breakdown + triangle hotspots.
    public static class ArkonPerfProbe
    {
        private static string Root => Path.GetDirectoryName(Application.dataPath);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!File.Exists(Path.Combine(Root, "ARKON_PERF_MEASURE.txt"))) return;
            var go = new GameObject("~ArkonPerfProbe");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Probe>();
        }

        private class Probe : MonoBehaviour
        {
            private const double MinSampleSeconds = 12.0;
            private const double MaxWaitSeconds = 40.0;
            private const int SettleFrames = 20;
            private const float SettleMs = 100f;

            private readonly List<float> frameMs = new List<float>(4096);
            private readonly List<long> gcBytes = new List<long>(4096);

            private ProfilerRecorder drawCalls, batches, setPass, triangles, gcAlloc;
            private readonly List<(string name, ProfilerRecorder rec)> benches = new List<(string, ProfilerRecorder)>();

            private double startTime;
            private double sampleStart;
            private bool done;
            private bool settled;
            private int settleCount;
            private float worstWarmupMs;

            private void Awake()
            {
                drawCalls = Start(ProfilerCategory.Render, "Draw Calls Count");
                batches = Start(ProfilerCategory.Render, "Batches Count");
                setPass = Start(ProfilerCategory.Render, "SetPass Calls Count");
                triangles = Start(ProfilerCategory.Render, "Triangles Count");
                gcAlloc = Start(ProfilerCategory.Memory, "GC Allocated In Frame");

                Bench("PlayerLoop", ProfilerCategory.Internal, "PlayerLoop");
                Bench("  Update.ScriptRunBehaviourUpdate", ProfilerCategory.Internal, "Update.ScriptRunBehaviourUpdate");
                Bench("  Update.DirectorUpdate", ProfilerCategory.Internal, "Update.DirectorUpdate");
                Bench("  PreLateUpdate.ScriptRunBehaviourLateUpdate", ProfilerCategory.Internal, "PreLateUpdate.ScriptRunBehaviourLateUpdate");
                Bench("  PostLateUpdate.PlayerUpdateCanvases", ProfilerCategory.Internal, "PostLateUpdate.PlayerUpdateCanvases");
                Bench("  PostLateUpdate.FinishFrameRendering", ProfilerCategory.Internal, "PostLateUpdate.FinishFrameRendering");
                Bench("  FixedUpdate.PhysicsFixedUpdate", ProfilerCategory.Internal, "FixedUpdate.PhysicsFixedUpdate");
                Bench("  Physics.Processing", ProfilerCategory.Physics, "Physics.Processing");
                Bench("  Animation.Update", ProfilerCategory.Animation, "Animation.Update");
                Bench("  Render.MainThread", ProfilerCategory.Render, "Render.MainThread");

                startTime = Time.realtimeSinceStartupAsDouble;
            }

            private void Bench(string label, ProfilerCategory cat, string marker)
            {
                try { benches.Add((label, ProfilerRecorder.StartNew(cat, marker, 1))); }
                catch { }
            }

            private static ProfilerRecorder Start(ProfilerCategory cat, string name)
            {
                try { return ProfilerRecorder.StartNew(cat, name, 1); }
                catch { return default; }
            }

            private void Update()
            {
                if (done) return;
                float ms = Time.unscaledDeltaTime * 1000f;
                double elapsed = Time.realtimeSinceStartupAsDouble - startTime;

                if (!settled)
                {
                    if (ms > worstWarmupMs) worstWarmupMs = ms;
                    settleCount = ms < SettleMs ? settleCount + 1 : 0;
                    if (elapsed > MaxWaitSeconds || settleCount >= SettleFrames)
                    {
                        settled = true;
                        sampleStart = Time.realtimeSinceStartupAsDouble;
                        Progress("settled after " + elapsed.ToString("0.0") + "s");
                    }
                    return;
                }

                frameMs.Add(ms);
                gcBytes.Add(gcAlloc.Valid ? gcAlloc.LastValue : 0);

                double sampled = Time.realtimeSinceStartupAsDouble - sampleStart;
                if (sampled >= MinSampleSeconds && (ms < SettleMs || sampled > MaxWaitSeconds))
                {
                    done = true;
                    try { Report(sampled); }
                    catch (Exception e) { Progress("report failed: " + e.Message); }
                    Destroy(gameObject);
                }
            }

            private void Progress(string text)
            {
                try { File.WriteAllText(Path.Combine(Root, "ARKON_PERF_PROGRESS.txt"), text); } catch { }
            }

            private sealed class RootStat
            {
                public string Name;
                public int Meshes;
                public long Tris;
                public int ShadowCasters;
            }

            private void Report(double elapsed)
            {
                frameMs.Sort();
                int n = frameMs.Count;
                if (n == 0) { Progress("no frames"); return; }

                double sum = 0;
                for (int i = 0; i < n; i++) sum += frameMs[i];
                double avg = sum / n;
                double p50 = frameMs[n / 2];
                double p95 = frameMs[Mathf.Clamp((int)(n * 0.95f), 0, n - 1)];
                double worst = frameMs[n - 1];
                int over16 = 0;
                for (int i = 0; i < n; i++) if (frameMs[i] > 16.67f) over16++;

                long gcTotal = 0;
                for (int i = 0; i < gcBytes.Count; i++) gcTotal += gcBytes[i];

                var sb = new StringBuilder();
                sb.AppendLine("=== ARKON DIAG REPORT ===");
                sb.AppendLine("frames sampled: " + n + " over " + elapsed.ToString("0.0") + "s");
                sb.AppendLine("avg: " + avg.ToString("0.00") + " ms (" + (1000.0 / avg).ToString("0.0") + " fps)  median: " + p50.ToString("0.00") +
                              "  p95: " + p95.ToString("0.00") + "  worst: " + worst.ToString("0.00"));
                sb.AppendLine("frames >16.7ms: " + over16 + "/" + n);
                sb.AppendLine("GC/frame: " + ((double)gcTotal / n / 1024.0).ToString("0.00") + " KB");
                sb.AppendLine("draw calls: " + Last(drawCalls) + "  setpass: " + Last(setPass) + "  triangles: " + Last(triangles));
                sb.AppendLine();
                sb.AppendLine("--- PLAYER LOOP (last sample, ms) ---");
                foreach (var b in benches)
                {
                    if (!b.rec.Valid) { sb.AppendLine(b.name + ": n/a"); continue; }
                    double msv = b.rec.LastValue / 1_000_000.0;
                    sb.AppendLine(b.name + ": " + msv.ToString("0.000"));
                }

                // ---- triangle hotspots grouped by scene root ----
                var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
                var byRoot = new Dictionary<string, RootStat>(256);
                long totalTris = 0;
                int totalShadow = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    Mesh m = null;
                    if (r is MeshRenderer mr)
                    {
                        var mf = mr.GetComponent<MeshFilter>();
                        if (mf != null) m = mf.sharedMesh;
                    }
                    else if (r is SkinnedMeshRenderer smr)
                    {
                        m = smr.sharedMesh;
                    }
                    long tris = 0;
                    if (m != null)
                    {
                        for (int s = 0; s < m.subMeshCount; s++) tris += (long)m.GetIndexCount(s) / 3;
                    }
                    bool casts = r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;
                    totalTris += tris;
                    if (casts) totalShadow += 1;

                    string key = RootNameOf(r.transform);
                    if (!byRoot.TryGetValue(key, out var stat))
                    {
                        stat = new RootStat { Name = key };
                        byRoot[key] = stat;
                    }
                    stat.Meshes++;
                    stat.Tris += tris;
                    if (casts) stat.ShadowCasters++;
                }

                var list = new List<RootStat>(byRoot.Values);
                list.Sort((a, b) => b.Tris.CompareTo(a.Tris));

                sb.AppendLine();
                sb.AppendLine("--- TRIANGLES BY SCENE ROOT (top 18) ---");
                sb.AppendLine("unique mesh tris total: " + totalTris.ToString("N0") + "   shadow casters: " + totalShadow + " / " + renderers.Length);
                for (int i = 0; i < list.Count && i < 18; i++)
                {
                    var s = list[i];
                    sb.AppendLine(s.Tris.ToString("N0").PadLeft(12) + " tris  " + s.Meshes.ToString().PadLeft(4) + " mesh  " +
                                  s.ShadowCasters.ToString().PadLeft(4) + " shadow  " + s.Name);
                }

                var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
                var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude);
                sb.AppendLine();
                sb.AppendLine("lights: " + lights.Length + "  canvases: " + canvases.Length +
                              "  renderers: " + renderers.Length + "  roots: " + SceneManager.GetActiveScene().rootCount);
                sb.AppendLine("=== END ===");

                File.WriteAllText(Path.Combine(Root, "ARKON_PERF_RESULT.txt"), sb.ToString());
                Progress("done");
            }

            private static string RootNameOf(Transform t)
            {
                // Roll up to the top-level child of the scene, but keep big containers distinct.
                Transform cur = t;
                Transform top = t;
                while (cur.parent != null)
                {
                    top = cur.parent;
                    cur = cur.parent;
                }
                return top.name;
            }

            private static long Last(ProfilerRecorder r) => r.Valid ? r.LastValue : -1;

            private void OnDestroy()
            {
                drawCalls.Dispose();
                batches.Dispose();
                setPass.Dispose();
                triangles.Dispose();
                gcAlloc.Dispose();
                foreach (var b in benches) b.rec.Dispose();
            }
        }
    }
}
