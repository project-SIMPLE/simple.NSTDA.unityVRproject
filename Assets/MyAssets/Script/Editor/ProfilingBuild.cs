using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Builds the Android APK used for the on-device baseline pass: Development Build with
/// Autoconnect Profiler, which is what PerfProbe needs to report render counters.
/// Deep profiling stays off on purpose — it distorts every timing we care about.
///
/// Run from the menu, or in batch mode with
/// -executeMethod ProfilingBuild.BuildAndroid
/// </summary>
public static class ProfilingBuild
{
    private const string OutputPath = "Builds/Android/BioDiVRestorerV2-profiling.apk";

    [MenuItem("Tools/SIMPLE/Build profiling APK (Android)")]
    public static void BuildAndroid()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            // Switching platforms here would reimport every texture in the project,
            // which takes far longer than the build itself. Make that the user's call.
            Debug.LogError("[ProfilingBuild] active build target is " +
                           EditorUserBuildSettings.activeBuildTarget +
                           ", not Android. Switch platform in Build Settings first.");
            EditorApplication.Exit(2);
            return;
        }

        List<string> scenes = new List<string>();
        foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
        {
            if (scene.enabled) scenes.Add(scene.path);
        }

        if (scenes.Count == 0)
        {
            Debug.LogError("[ProfilingBuild] no enabled scenes in Build Settings");
            EditorApplication.Exit(3);
            return;
        }

        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = scenes.ToArray(),
            locationPathName = OutputPath,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.Development | BuildOptions.ConnectWithProfiler
        };

        Debug.Log("[ProfilingBuild] building " + scenes.Count + " scenes to " + OutputPath);
        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        Debug.Log("[ProfilingBuild] result=" + summary.result +
                  " errors=" + summary.totalErrors +
                  " warnings=" + summary.totalWarnings +
                  " sizeBytes=" + summary.totalSize +
                  " time=" + summary.totalTime);

        if (summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }
}
