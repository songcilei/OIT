using System.IO;
using UnityEngine;
using UnityEditor;

namespace PdgWorld.Editor
{
    static class WorldBenchmarkMenu
    {
        [MenuItem("Tools/PDG/Diagnostics/Run active world benchmark")]
        static void Run()
        {
            if (!Application.isPlaying)
            {
                EditorUtility.DisplayDialog("PDG diagnostics", "Enter Play mode, select your PDG World host, then run again.", "OK");
                return;
            }

            WorldHost host = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<WorldHost>() : null;
            if (!host)
            {
                var hosts = Object.FindObjectsOfType<WorldHost>();
                if (hosts.Length == 1)
                    host = hosts[0];
            }

            if (!host)
            {
                EditorUtility.DisplayDialog("PDG diagnostics", "Select one procedural WorldHost.", "OK");
                return;
            }

            try
            {
                WorldBenchmark.Begin(host, DirectoryPath);
            }
            catch (System.Exception e)
            {
                Debug.LogError("PDG benchmark: " + e.Message);
            }
        }

        [MenuItem("Tools/PDG/Diagnostics/Run 30-minute pack drive")]
        static void Drive()
        {
            try
            {
                var h = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<WorldHost>() : null;
                PackDrive.Begin(h ?? Object.FindObjectOfType<WorldHost>(), DirectoryPath);
            }
            catch (System.Exception e)
            {
                Debug.LogError(e.Message);
            }
        }

        [MenuItem("Tools/PDG/Diagnostics/Drive existing pack (30 minutes)")]
        static void Existing()
        {
            try
            {
                var h = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<WorldHost>() : null;
                h = h ? h : Object.FindObjectOfType<WorldHost>();
                var f = EditorUtility.OpenFilePanel("Choose published world pack", Application.streamingAssetsPath, "pdgw");
                if (f.Length != 0)
                    PackDrive.BeginPack(h, f, DirectoryPath);
            }
            catch (System.Exception e)
            {
                Debug.LogError(e.Message);
            }
        }

        [MenuItem("Tools/PDG/Diagnostics/Measure pack read and decode")]
        static async void Probe()
        {
            string f = EditorUtility.OpenFilePanel("Choose world pack", Application.streamingAssetsPath, "pdgw");
            if (f.Length == 0)
                return;
            try
            {
                var m = await System.Threading.Tasks.Task.Run(() => PackReadProbe.Run(f));
                m.unity = Application.unityVersion;
                Directory.CreateDirectory(DirectoryPath);
                var dest = Path.Combine(DirectoryPath, "read-" + System.Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(dest, JsonUtility.ToJson(m, true));
                Debug.Log($"PDG: {m.pages} pages, {m.MiBPerSecond:F1} MiB/s, P95 {m.p95Ms:F3} ms. {dest}");
            }
            catch (System.Exception e)
            {
                Debug.LogError(e.Message);
            }
        }

        [MenuItem("Tools/PDG/Diagnostics/Stop pack drive")]
        static void EndDrive()
        {
            if (PackDrive.Active)
                PackDrive.Active.End("Cancelled");
        }

        static string DirectoryPath => Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/PDG/Benchmarks"));

        [MenuItem("Tools/PDG/Diagnostics/Stop benchmark")]
        static void Stop() => WorldBenchmark.Active?.StopRun();
        [MenuItem("Tools/PDG/Diagnostics/Stop benchmark", true)]
        static bool CanStop() => WorldBenchmark.Active;
        [MenuItem("Tools/PDG/Diagnostics/Open reports folder")]
        static void Reports()
        {
            Directory.CreateDirectory(DirectoryPath);
            EditorUtility.RevealInFinder(DirectoryPath);
        }
    }
}
