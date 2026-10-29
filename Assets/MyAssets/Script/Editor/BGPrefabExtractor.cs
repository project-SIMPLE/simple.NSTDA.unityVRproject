using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Extracts Environment/Background/BG1..BG3 out of VU2ForestProtection into prefab assets
/// and reconnects them as prefab instances. Runtime behaviour is unchanged — the instances
/// stay in the scene, inactive ones stay inactive — but the scene file stops carrying
/// ~37000 serialized objects, so it becomes small enough to open and merge.
///
/// Run from the menu, or in batch mode with
/// -executeMethod BGPrefabExtractor.Extract
/// </summary>
public static class BGPrefabExtractor
{
    private const string ScenePath = "Assets/Scenes/VU2ForestProtection.unity";
    private const string OutputDir = "Assets/MyAssets/Prefab/VU2/Background";
    private const string BackgroundPath = "Environment/Background";

    private static readonly string[] Stages = { "BG1", "BG2", "BG3" };

    [MenuItem("Tools/SIMPLE/Extract VU2 Background Prefabs")]
    public static void Extract()
    {
        if (!Directory.Exists(OutputDir))
        {
            Directory.CreateDirectory(OutputDir);
            AssetDatabase.Refresh();
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!scene.IsValid())
        {
            Debug.LogError("[BGPrefabExtractor] could not open " + ScenePath);
            EditorApplication.Exit(1);
            return;
        }

        int extracted = 0;
        foreach (string stage in Stages)
        {
            GameObject go = FindByPath(scene, BackgroundPath + "/" + stage);
            if (go == null)
            {
                Debug.LogError("[BGPrefabExtractor] not found: " + BackgroundPath + "/" + stage);
                continue;
            }

            if (PrefabUtility.IsPartOfPrefabInstance(go))
            {
                Debug.Log("[BGPrefabExtractor] " + stage + " is already a prefab instance, skipping");
                continue;
            }

            bool wasActive = go.activeSelf;
            int childCount = CountTransforms(go.transform);
            string assetPath = OutputDir + "/" + stage + ".prefab";

            bool success;
            PrefabUtility.SaveAsPrefabAssetAndConnect(go, assetPath, InteractionMode.AutomatedAction, out success);

            if (!success)
            {
                Debug.LogError("[BGPrefabExtractor] failed to save " + assetPath);
                continue;
            }

            // SaveAsPrefabAssetAndConnect can leave the instance active; the scene's
            // original state is what the game logic expects.
            go.SetActive(wasActive);

            extracted++;
            Debug.Log("[BGPrefabExtractor] saved " + assetPath + " (" + childCount +
                      " transforms, activeSelf=" + wasActive + ")");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[BGPrefabExtractor] done, " + extracted + " of " + Stages.Length + " extracted");
    }

    private static GameObject FindByPath(Scene scene, string path)
    {
        string[] parts = path.Split('/');
        List<GameObject> roots = new List<GameObject>(scene.GetRootGameObjects());

        Transform current = null;
        foreach (GameObject root in roots)
        {
            if (root.name == parts[0])
            {
                current = root.transform;
                break;
            }
        }
        if (current == null) return null;

        for (int i = 1; i < parts.Length; i++)
        {
            Transform next = null;
            // Transform.Find skips nothing for inactive children, but be explicit about it.
            for (int c = 0; c < current.childCount; c++)
            {
                if (current.GetChild(c).name == parts[i])
                {
                    next = current.GetChild(c);
                    break;
                }
            }
            if (next == null) return null;
            current = next;
        }
        return current.gameObject;
    }

    private static int CountTransforms(Transform t)
    {
        int n = 1;
        for (int i = 0; i < t.childCount; i++)
        {
            n += CountTransforms(t.GetChild(i));
        }
        return n;
    }
}
