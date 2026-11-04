#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Editor-only play-mode check for the VU2 seedling placement. Started from
/// Tools/SIMPLE/Run Seedling Spawn Smoke Test (SeedlingSpawnSmokeTest.cs), which opens
/// VU2ForestProtectionOffline and adds this component once play mode starts.
///
/// Runs four rounds and writes Logs/SeedlingSpawnSmokeTest.txt:
///   A. default settings: 10 big trees + 100 seedlings, spread over frames, no
///      duplicates, Seedling10 reachable, threat pool leaves its source prefabs'
///      active state as it found it, everything cleared on stop
///   B. stop while placement is still running: nothing keeps spawning afterwards
///   C. minDistance 3.25: area too small for 110, expect seedlings only
///   D. minDistance 3.6: area too small for 100, expect fewer seedlings, no hang
/// Frame times are editor-on-PC numbers, useful for before/after shape only.
/// </summary>
public class SeedlingSpawnSmokeDriver : MonoBehaviour
{
    public const string ReportPath = "Logs/SeedlingSpawnSmokeTest.txt";

    private const int TimeoutFrames = 1200;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly string[] ThreatPrefabFields =
        { "AlienPrefab", "AlienPrefab2", "FlamePrefab", "FlamePrefab2", "FlamePrefab2sub2" };

    private readonly StringBuilder report = new StringBuilder();
    private readonly List<string> errors = new List<string>();
    private readonly List<string> placementWarnings = new List<string>();
    private int failures;

    private VU2OfflineGameManager game;
    private VU2SeedlingsManager seedlings;
    private double baselineMs;

    private void OnEnable()
    {
        Application.logMessageReceived += OnLog;
    }

    private void OnDisable()
    {
        Application.logMessageReceived -= OnLog;
    }

    private void OnLog(string message, string stackTrace, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
        {
            errors.Add(message + "\n" + stackTrace);
        }
        else if (type == LogType.Warning && message.StartsWith("[VU2SeedlingsManager]"))
        {
            placementWarnings.Add(message);
        }
    }

    private IEnumerator Start()
    {
        Line("Seedling spawn smoke test, " + System.DateTime.Now);
        Line("Scene: " + SceneManager.GetActiveScene().path);
        Line("Threat prefabs before play mode:");
        // Key written by SeedlingSpawnSmokeTest.PrefabStatesKey; that class lives in the
        // editor assembly, which this runtime script cannot reference.
        foreach (string s in UnityEditor.SessionState.GetString("SeedlingSpawnSmokeTest.PrefabStates", "not recorded").Split('\n'))
        {
            Line("  " + s);
        }

        game = FindObjectOfType<VU2OfflineGameManager>(true);
        seedlings = FindObjectOfType<VU2SeedlingsManager>(true);
        if (game == null || seedlings == null)
        {
            Fail("VU2OfflineGameManager or VU2SeedlingsManager not found in the open scene");
            Finish();
            yield break;
        }

        // Let every Start() run first, including the placer setup in VU2SeedlingsManager.
        for (int i = 0; i < 10; i++) yield return null;

        float last = Time.realtimeSinceStartup;
        double sum = 0;
        for (int i = 0; i < 30; i++)
        {
            yield return null;
            float now = Time.realtimeSinceStartup;
            sum += (now - last) * 1000.0;
            last = now;
        }
        baselineMs = sum / 30.0;
        Line("Idle frame before placement: " + baselineMs.ToString("F2") + " ms");

        yield return Placement("A. Default settings", null, true);
        yield return StopMidway();
        yield return Placement("C. minDistance 3.25 (expect seedlings only, no big trees)", 3.25f, false);
        yield return Placement("D. minDistance 3.6 (expect fewer than 100 seedlings)", 3.6f, false);

        Finish();
    }

    private IEnumerator Placement(string label, float? spacing, bool checkThreatPool)
    {
        Line("");
        Line(label);

        RandomPointPlacer placer = Field<RandomPointPlacer>(seedlings, "randomPointPlacer");
        float oldSpacing = placer.minDistance;
        if (spacing.HasValue) placer.minDistance = spacing.Value;

        int seedlingTarget = Field<int>(seedlings, "seedlingCount");
        int treeTarget = Field<int>(seedlings, "bigTreeCount");
        int warningsBefore = placementWarnings.Count;
        int errorsBefore = errors.Count;
        int swgBefore = FindObjectsOfType<SeedingWithGrass>().Length;
        int treesBefore = CountTreeRoots();

        // The pool may only restore what it found. A prefab that was already off
        // before the round has to stay off, one that was on has to stay on.
        VU2OfflineVersionLogic logic = checkThreatPool ? FindObjectOfType<VU2OfflineVersionLogic>(true) : null;
        Dictionary<string, bool> activeBefore = new Dictionary<string, bool>();
        if (logic != null)
        {
            foreach (string name in ThreatPrefabFields)
            {
                GameObject prefab = Field<GameObject>(logic, name);
                if (prefab != null) activeBefore[name] = prefab.activeSelf;
            }
        }

        int frames = 0;
        double maxMs = 0;
        double totalMs = 0;
        float last = Time.realtimeSinceStartup;

        System.Diagnostics.Stopwatch startWatch = System.Diagnostics.Stopwatch.StartNew();
        StartRound();
        startWatch.Stop();
        Line("  start call (StartStopGame, BG switch, placement up to its first yield): " +
             startWatch.Elapsed.TotalMilliseconds.ToString("F1") + " ms");

        while (seedlings.IsPreparing && frames < TimeoutFrames)
        {
            yield return null;
            float now = Time.realtimeSinceStartup;
            double ms = (now - last) * 1000.0;
            last = now;
            frames++;
            totalMs += ms;
            if (ms > maxMs) maxMs = ms;
        }

        if (seedlings.IsPreparing)
        {
            Fail("placement still running after " + TimeoutFrames + " frames");
        }

        IList seedList = Field<IList>(seedlings, "seedingList");
        IList treeList = Field<IList>(seedlings, "bigTreeList");
        Dictionary<GameObject, OfflineSeedlingTracker> trackers =
            Field<Dictionary<GameObject, OfflineSeedlingTracker>>(seedlings, "seedlingDict");

        int seeds = seedList.Count;
        int trees = treeList.Count;
        string warning = placementWarnings.Count > warningsBefore ? placementWarnings[placementWarnings.Count - 1] : null;

        Line("  spread over " + frames + " frames, worst frame " + maxMs.ToString("F1") + " ms, average " +
             (frames > 0 ? (totalMs / frames).ToString("F1") : "-") + " ms, all placement frames together " +
             totalMs.ToString("F0") + " ms");
        Line("  big trees " + trees + ", seedlings " + seeds);
        Line("  placement warning: " + (warning ?? "none"));

        // Which path the manager took decides what the counts must be.
        if (warning == null)
        {
            Expect(trees == treeTarget, "big trees " + trees + ", expected " + treeTarget);
            Expect(seeds == seedlingTarget, "seedlings " + seeds + ", expected " + seedlingTarget);
        }
        else if (warning.Contains("Skipped the"))
        {
            Expect(trees == 0, "seedlings-only path placed " + trees + " big trees");
            Expect(seeds == seedlingTarget, "seedlings-only path placed " + seeds + " seedlings, expected " + seedlingTarget);
        }
        else
        {
            Match m = Regex.Match(warning, @"Placed (\d+) of");
            int reported = m.Success ? int.Parse(m.Groups[1].Value) : -1;
            Expect(trees == 0, "short path placed " + trees + " big trees");
            Expect(seeds == reported, "short path placed " + seeds + " seedlings, warning says " + reported);
            Expect(seeds < seedlingTarget, "short path but seedlings " + seeds + " is not below " + seedlingTarget);
        }

        int distinctTrees = treeList.Cast<GameObject>().Select(t => Key(t.transform.position)).Distinct().Count();
        Expect(distinctTrees == trees, "big trees share positions: " + distinctTrees + " distinct of " + trees);

        int distinctSeeds = seedList.Cast<GameObject>().Select(s => Key(s.transform.position)).Distinct().Count();
        Expect(distinctSeeds == seeds, "seedlings share positions: " + distinctSeeds + " distinct of " + seeds);

        Dictionary<string, int> perInfo = trackers.Values
            .GroupBy(t => t.GetSeedlingInfoScript().name)
            .ToDictionary(g => g.Key, g => g.Count());
        Line("  seedling types: " + string.Join(", ", perInfo.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
        if (seeds >= 100)
        {
            Expect(perInfo.ContainsKey("Seedling10"), "Seedling10 never picked in " + seeds + " seedlings");
        }

        int swgDuring = FindObjectsOfType<SeedingWithGrass>().Length - swgBefore;
        Line("  SeedingWithGrass components added: " + swgDuring);

        if (checkThreatPool)
        {
            // GameStart schedules an alien wave at t = 0, picked up on the first
            // one-second tick. Wait for it so the pool creates its first objects.
            float until = Time.realtimeSinceStartup + 2.5f;
            while (Time.realtimeSinceStartup < until) yield return null;

            if (logic == null)
            {
                Line("  threat pool: VU2OfflineVersionLogic not found, skipped");
            }
            else
            {
                foreach (KeyValuePair<string, bool> before in activeBefore)
                {
                    bool after = Field<GameObject>(logic, before.Key).activeSelf;
                    Line("  threat prefab " + before.Key + " activeSelf before " + before.Value + ", after " + after);
                    Expect(after == before.Value, "pool changed source prefab " + before.Key + " from " + before.Value + " to " + after);
                }
                GameObject holder = GameObject.Find("Threat Pools");
                Line("  pooled threat objects: " + (holder != null ? holder.transform.childCount.ToString() : "holder not found"));
            }
        }

        List<GameObject> spawned = seedList.Cast<GameObject>().Concat(treeList.Cast<GameObject>()).ToList();

        game.GameStop();
        yield return null;
        yield return null;
        yield return null;

        Expect(!seedlings.IsPreparing, "still preparing after GameStop");
        Expect(seedList.Count == 0 && treeList.Count == 0, "lists not cleared after GameStop");
        int alive = spawned.Count(o => o != null);
        Expect(alive == 0, alive + " spawned objects still alive after GameStop");
        Expect(FindObjectsOfType<SeedingWithGrass>().Length == swgBefore, "SeedingWithGrass objects left after GameStop");
        Expect(CountTreeRoots() == treesBefore, "big trees left after GameStop");

        placer.minDistance = oldSpacing;
        ReportErrors(errorsBefore);
    }

    private IEnumerator StopMidway()
    {
        Line("");
        Line("B. GameStop three frames into placement");

        int errorsBefore = errors.Count;
        int swgBefore = FindObjectsOfType<SeedingWithGrass>().Length;
        int treesBefore = CountTreeRoots();

        StartRound();
        yield return null;
        yield return null;
        yield return null;

        bool wasPreparing = seedlings.IsPreparing;
        int seedsAtStop = Field<IList>(seedlings, "seedingList").Count;
        int treesAtStop = Field<IList>(seedlings, "bigTreeList").Count;
        Line("  at stop: preparing " + wasPreparing + ", big trees " + treesAtStop + ", seedlings " + seedsAtStop);
        Expect(wasPreparing, "placement had already finished, so this round did not test stopping mid-way");

        game.GameStop();
        for (int i = 0; i < 60; i++) yield return null;

        int seedsAfter = Field<IList>(seedlings, "seedingList").Count;
        int treesAfter = Field<IList>(seedlings, "bigTreeList").Count;
        int swgAfter = FindObjectsOfType<SeedingWithGrass>().Length - swgBefore;
        int treeRootsAfter = CountTreeRoots() - treesBefore;
        Line("  60 frames later: preparing " + seedlings.IsPreparing + ", big trees " + treesAfter +
             ", seedlings " + seedsAfter + ", stray seedlings in scene " + swgAfter + ", stray big trees " + treeRootsAfter);

        Expect(!seedlings.IsPreparing, "coroutine still running after GameStop");
        Expect(seedsAfter == 0 && treesAfter == 0, "kept spawning into the lists after GameStop");
        Expect(swgAfter == 0, swgAfter + " seedlings left in the scene after GameStop");
        Expect(treeRootsAfter == 0, treeRootsAfter + " big trees left in the scene after GameStop");

        ReportErrors(errorsBefore);
    }

    private void StartRound()
    {
        // The real start path; fall back to the game manager directly if the
        // surrounding systems are not ready in an editor session without a headset.
        try
        {
            VU2ForestProtectionEventManager.Instance.StartStopGame(true);
        }
        catch (System.Exception e)
        {
            Line("  StartStopGame(true) threw " + e.GetType().Name + ", calling VU2OfflineGameManager.GameStart directly");
            if (!seedlings.IsPreparing) game.GameStart();
        }
    }

    private int CountTreeRoots()
    {
        GameObject treePrefab = Field<GameObject>(seedlings, "TreePrefab");
        if (treePrefab == null) return 0;
        string cloneName = treePrefab.name + "(Clone)";
        return SceneManager.GetActiveScene().GetRootGameObjects().Count(g => g.name == cloneName);
    }

    private void ReportErrors(int errorsBefore)
    {
        List<string> fresh = errors.Skip(errorsBefore).ToList();
        if (fresh.Count == 0)
        {
            Line("  console errors: none");
            return;
        }

        List<string> ours = fresh.Where(IsFromChangedCode).ToList();
        Line("  console errors: " + fresh.Count + " (" + ours.Count + " from the changed scripts)");
        foreach (string e in ours.Take(5))
        {
            Fail("error from changed code: " + FirstLines(e, 4));
        }
        foreach (string e in fresh.Except(ours).Distinct().Take(3))
        {
            Line("    other: " + FirstLines(e, 2));
        }
    }

    private static bool IsFromChangedCode(string text)
    {
        return text.Contains("VU2SeedlingsManager") || text.Contains("RandomPointPlacer") ||
               text.Contains("VU2ObjectPoolManager");
    }

    private void Finish()
    {
        Line("");
        Line(failures == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + failures + " checks)");

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report.ToString());
        Debug.Log("[SeedlingSpawnSmokeTest] " + (failures == 0 ? "PASS" : "FAIL") + ", report at " +
                  Path.GetFullPath(ReportPath) + "\n" + report);

        UnityEditor.EditorApplication.isPlaying = false;
    }

    private void Expect(bool condition, string failureMessage)
    {
        if (!condition) Fail(failureMessage);
    }

    private void Fail(string message)
    {
        failures++;
        Line("  FAIL: " + message);
    }

    private void Line(string text)
    {
        report.AppendLine(text);
    }

    private static string Key(Vector3 p)
    {
        return Mathf.RoundToInt(p.x * 1000f) + "," + Mathf.RoundToInt(p.z * 1000f);
    }

    private static string FirstLines(string text, int count)
    {
        return string.Join(" | ", text.Split('\n').Where(l => l.Trim().Length > 0).Take(count));
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo f = target.GetType().GetField(name, Private | BindingFlags.Public);
        return f == null ? default(T) : (T)f.GetValue(target);
    }
}
#endif
