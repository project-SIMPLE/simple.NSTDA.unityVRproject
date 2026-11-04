using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu entry for the VU2 seedling placement smoke test. Opens
/// VU2ForestProtectionOffline, enters play mode and lets SeedlingSpawnSmokeDriver run
/// its rounds; play mode stops by itself and the scenes you had open come back.
/// The report lands in Logs/SeedlingSpawnSmokeTest.txt.
/// </summary>
[InitializeOnLoad]
public static class SeedlingSpawnSmokeTest
{
    private const string ScenePath = "Assets/Scenes/VU2ForestProtectionOffline.unity";
    private const string RunningKey = "SeedlingSpawnSmokeTest.Running";
    private const string RestoreKey = "SeedlingSpawnSmokeTest.Restore";

    /// <summary>Read by SeedlingSpawnSmokeDriver and copied into the report.</summary>
    public const string PrefabStatesKey = "SeedlingSpawnSmokeTest.PrefabStates";

    private static readonly string[] ThreatPrefabFields =
        { "AlienPrefab", "AlienPrefab2", "FlamePrefab", "FlamePrefab2", "FlamePrefab2sub2" };

    // Play mode reloads the domain, so the hook is re-registered on every load and
    // the run state is kept in SessionState rather than in a static field.
    static SeedlingSpawnSmokeTest()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    [MenuItem("Tools/SIMPLE/Run Seedling Spawn Smoke Test")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[SeedlingSpawnSmokeTest] Leave play mode first.");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        List<string> lines = new List<string>();
        foreach (SceneSetup s in EditorSceneManager.GetSceneManagerSetup())
        {
            if (string.IsNullOrEmpty(s.path)) continue;
            lines.Add(s.path + "|" + s.isLoaded + "|" + s.isActive);
        }
        SessionState.SetString(RestoreKey, string.Join("\n", lines));

        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SessionState.SetString(PrefabStatesKey, DescribeThreatPrefabs());
        SessionState.SetBool(RunningKey, true);
        EditorApplication.EnterPlaymode();
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(RunningKey, false)) return;

        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            new GameObject("[SeedlingSpawnSmokeTest]").AddComponent<SeedlingSpawnSmokeDriver>();
        }
        else if (state == PlayModeStateChange.EnteredEditMode)
        {
            SessionState.EraseBool(RunningKey);
            RestoreScenes();
        }
    }

    /// <summary>
    /// For each threat prefab the pool spawns: its active state as the editor holds
    /// it in memory, and as saved in the .prefab file. The two differ when an earlier
    /// play session switched the asset off without saving it.
    /// </summary>
    private static string DescribeThreatPrefabs()
    {
        VU2OfflineVersionLogic logic = Object.FindObjectOfType<VU2OfflineVersionLogic>(true);
        if (logic == null) return "VU2OfflineVersionLogic not found in the scene";

        List<string> lines = new List<string>();
        SerializedObject so = new SerializedObject(logic);
        foreach (string field in ThreatPrefabFields)
        {
            SerializedProperty prop = so.FindProperty(field);
            GameObject prefab = prop != null ? prop.objectReferenceValue as GameObject : null;
            if (prefab == null)
            {
                lines.Add(field + ": not assigned");
                continue;
            }

            // Some fields point at an object placed in the scene rather than at a
            // prefab asset; those have no asset path and nothing on disk to compare.
            string path = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(path))
            {
                lines.Add(field + ": scene object '" + prefab.name + "' (not a prefab asset), activeSelf=" + prefab.activeSelf);
                continue;
            }

            try
            {
                GameObject onDisk = PrefabUtility.LoadPrefabContents(path);
                bool diskActive = onDisk.activeSelf;
                PrefabUtility.UnloadPrefabContents(onDisk);

                lines.Add(field + ": " + path + "  in memory activeSelf=" + prefab.activeSelf +
                          ", saved in file activeSelf=" + diskActive);
            }
            catch (System.Exception e)
            {
                lines.Add(field + ": " + path + "  in memory activeSelf=" + prefab.activeSelf +
                          ", could not read the file: " + e.Message);
            }
        }
        return string.Join("\n", lines);
    }

    private static void RestoreScenes()
    {
        string saved = SessionState.GetString(RestoreKey, "");
        SessionState.EraseString(RestoreKey);
        if (saved.Length == 0) return;

        List<SceneSetup> setup = new List<SceneSetup>();
        bool anyActive = false;
        foreach (string line in saved.Split('\n'))
        {
            string[] parts = line.Split('|');
            if (parts.Length != 3) continue;
            SceneSetup s = new SceneSetup();
            s.path = parts[0];
            s.isLoaded = parts[1] == "True";
            s.isActive = parts[2] == "True";
            anyActive |= s.isActive;
            setup.Add(s);
        }
        if (setup.Count == 0 || !anyActive) return;

        EditorSceneManager.RestoreSceneManagerSetup(setup.ToArray());
    }
}
