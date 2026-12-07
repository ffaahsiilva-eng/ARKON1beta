using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARKON.Tools
{
    // Temporary driver: when ARKON_PERF.txt exists at the project root it runs play mode twice
    // (first pass warms the shader cache, second pass is the measured one), then quits the editor.
    [InitializeOnLoad]
    public static class ArkonPerfRunner
    {
        private const string MarkerName = "ARKON_PERF.txt";
        private const string ScenePath = "Assets/_Game/Scenes/HadesStyle.unity";
        private const string KeyStage = "ArkonPerf_Stage";
        private const string KeyClock = "ArkonPerf_Clock";

        private const double WarmPassSeconds = 22.0;
        private const double MeasurePassSeconds = 120.0;

        private static string Root => Path.GetDirectoryName(Application.dataPath);

        static ArkonPerfRunner()
        {
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            string marker = Path.Combine(Root, MarkerName);
            if (!File.Exists(marker)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            int stage = SessionState.GetInt(KeyStage, -1);
            double now = EditorApplication.timeSinceStartup;
            double clock = SessionState.GetFloat(KeyClock, 0f);

            switch (stage)
            {
                case -1:
                    Log("drive: opening scene + warm pass");
                    SessionState.SetInt(KeyStage, 0);
                    SessionState.SetFloat(KeyClock, (float)now);
                    try { File.Delete(Path.Combine(Root, "ARKON_PERF_RESULT.txt")); } catch { }
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    EditorApplication.EnterPlaymode();
                    break;

                // ---- warm pass: compiles shader variants, fills caches ----
                case 0:
                    if (EditorApplication.isPlaying)
                    {
                        SessionState.SetInt(KeyStage, 1);
                        SessionState.SetFloat(KeyClock, (float)now);
                        Log("drive: warm pass playing");
                    }
                    else if (now - clock > 240.0)
                    {
                        Log("drive: warm pass never started, abort");
                        Quit(3);
                    }
                    break;

                case 1:
                    if (now - clock > WarmPassSeconds)
                    {
                        Log("drive: leaving warm pass");
                        SessionState.SetInt(KeyStage, 2);
                        SessionState.SetFloat(KeyClock, (float)now);
                        EditorApplication.ExitPlaymode();
                    }
                    break;

                case 2:
                    if (!EditorApplication.isPlaying && now - clock > 2.0)
                    {
                        Log("drive: starting measured pass");
                        SessionState.SetInt(KeyStage, 3);
                        SessionState.SetFloat(KeyClock, (float)now);
                        try { File.WriteAllText(Path.Combine(Root, "ARKON_PERF_MEASURE.txt"), "measure"); } catch { }
                        try { File.WriteAllText(Path.Combine(Root, "ARKON_PERF_PROGRESS.txt"), "measured pass starting"); } catch { }
                        EditorApplication.EnterPlaymode();
                    }
                    break;

                // ---- measured pass ----
                case 3:
                    if (EditorApplication.isPlaying)
                    {
                        SessionState.SetInt(KeyStage, 4);
                        SessionState.SetFloat(KeyClock, (float)now);
                        Log("drive: measured pass playing");
                    }
                    else if (now - clock > 240.0)
                    {
                        Log("drive: measured pass never started, abort");
                        Quit(3);
                    }
                    break;

                case 4:
                    if (File.Exists(Path.Combine(Root, "ARKON_PERF_RESULT.txt")) || now - clock > MeasurePassSeconds)
                    {
                        Log("drive: leaving measured pass");
                        SessionState.SetInt(KeyStage, 5);
                        SessionState.SetFloat(KeyClock, (float)now);
                        EditorApplication.ExitPlaymode();
                    }
                    break;

                case 5:
                    if (!EditorApplication.isPlaying && now - clock > 3.0)
                    {
                        Log("drive: done");
                        Quit(0);
                    }
                    break;
            }
        }

        private static void Log(string text)
        {
            Debug.Log("[ArkonPerfRunner] " + text);
            try
            {
                File.AppendAllText(Path.Combine(Root, "ARKON_PERF_DRIVE.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + text + Environment.NewLine);
            }
            catch { }
        }

        private static void Quit(int code)
        {
            SessionState.SetInt(KeyStage, -1);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(code);
        }
    }
}
