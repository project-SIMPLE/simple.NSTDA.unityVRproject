using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

/// <summary>
/// On-device performance probe. Samples memory and render counters on an interval,
/// records one-shot timings (scene load, environment swap) and flags frame spikes.
/// Results go to the Unity console and to a CSV in Application.persistentDataPath.
///
/// Creates itself automatically in development builds and in the editor, so no scene
/// needs to be modified. Call PerfProbe.Mark(...) from anywhere to time a one-shot event.
/// </summary>
public class PerfProbe : MonoBehaviour
{
    public static PerfProbe Instance { get; private set; }

    private const float SampleInterval = 1f;
    private const float SpikeThresholdMs = 20f;
    private const int FrameWindow = 120;

    private ProfilerRecorder totalReserved;
    private ProfilerRecorder totalUsed;
    private ProfilerRecorder gcUsed;
    private ProfilerRecorder textureMemory;
    private ProfilerRecorder meshMemory;
    private ProfilerRecorder drawCalls;
    private ProfilerRecorder setPassCalls;
    private ProfilerRecorder batches;
    private ProfilerRecorder triangles;

    private readonly List<float> frameTimes = new List<float>(FrameWindow);
    private readonly FrameTiming[] gpuTimings = new FrameTiming[1];
    private StreamWriter writer;
    private float nextSampleTime;
    private string lastMarkLabel = "-";

#if DEVELOPMENT_BUILD || UNITY_EDITOR
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        GameObject go = new GameObject("[PerfProbe]");
        go.AddComponent<PerfProbe>();
    }
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        totalReserved = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Reserved Memory");
        totalUsed = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory");
        gcUsed = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Used Memory");
        textureMemory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Texture Memory");
        meshMemory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Mesh Memory");
        drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        setPassCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");

        OpenCsv();
        SceneManager.sceneLoaded += OnSceneLoaded;
        Debug.Log("[PerfProbe] writing to " + CsvPath());
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        totalReserved.Dispose();
        totalUsed.Dispose();
        gcUsed.Dispose();
        textureMemory.Dispose();
        meshMemory.Dispose();
        drawCalls.Dispose();
        setPassCalls.Dispose();
        batches.Dispose();
        triangles.Dispose();
        if (writer != null)
        {
            writer.Flush();
            writer.Dispose();
            writer = null;
        }
    }

    private void Update()
    {
        float ms = Time.unscaledDeltaTime * 1000f;
        if (frameTimes.Count == FrameWindow) frameTimes.RemoveAt(0);
        frameTimes.Add(ms);

        if (ms > SpikeThresholdMs)
        {
            WriteRow("spike", lastMarkLabel, ms);
        }

        if (Time.unscaledTime >= nextSampleTime)
        {
            nextSampleTime = Time.unscaledTime + SampleInterval;
            WriteRow("sample", "-", 0f);
        }
    }

    /// <summary>Record a one-shot timing, e.g. a scene load or an environment swap.</summary>
    public static void Mark(string label, double milliseconds)
    {
        if (Instance == null)
        {
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[PerfProbe] {0} = {1:F2} ms", label, milliseconds));
            return;
        }
        Instance.lastMarkLabel = label;
        Instance.WriteRow("mark", label, (float)milliseconds);
    }

    /// <summary>Time an action and record it under the given label.</summary>
    public static void Measure(string label, System.Action action)
    {
        Stopwatch sw = Stopwatch.StartNew();
        action();
        sw.Stop();
        Mark(label, sw.Elapsed.TotalMilliseconds);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        frameTimes.Clear();
        WriteRow("scene", scene.name, 0f);
    }

    private void FrameStats(out float avg, out float p95, out float max)
    {
        avg = 0f;
        max = 0f;
        p95 = 0f;
        if (frameTimes.Count == 0) return;

        List<float> sorted = new List<float>(frameTimes);
        sorted.Sort();
        for (int i = 0; i < sorted.Count; i++)
        {
            avg += sorted[i];
        }
        avg /= sorted.Count;
        max = sorted[sorted.Count - 1];
        p95 = sorted[Mathf.Clamp(Mathf.FloorToInt(sorted.Count * 0.95f), 0, sorted.Count - 1)];
    }

    /// <summary>
    /// Real CPU and GPU frame cost from the driver. Needs "Frame Timing Stats"
    /// enabled in Player Settings; returns -1 when the platform reports nothing.
    /// </summary>
    private void GpuStats(out double cpuMs, out double gpuMs)
    {
        cpuMs = -1d;
        gpuMs = -1d;
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, gpuTimings) == 0) return;
        cpuMs = gpuTimings[0].cpuFrameTime;
        gpuMs = gpuTimings[0].gpuFrameTime;
    }

    private static float ToMb(ProfilerRecorder r)
    {
        return r.Valid ? r.LastValue / (1024f * 1024f) : -1f;
    }

    private static long Count(ProfilerRecorder r)
    {
        return r.Valid ? r.LastValue : -1;
    }

    private string CsvPath()
    {
        return Path.Combine(Application.persistentDataPath, "perf.csv");
    }

    private void OpenCsv()
    {
        bool isNew = !File.Exists(CsvPath());
        writer = new StreamWriter(CsvPath(), true, Encoding.UTF8);
        if (isNew)
        {
            writer.WriteLine("time,scene,type,label,ms,frameAvgMs,frameP95Ms,frameMaxMs,cpuMs,gpuMs," +
                             "reservedMB,usedMB,gcMB,textureMB,meshMB,drawCalls,setPass,batches,triangles");
        }
        writer.Flush();
    }

    private void WriteRow(string type, string label, float ms)
    {
        float avg, p95, max;
        FrameStats(out avg, out p95, out max);
        double cpuMs, gpuMs;
        GpuStats(out cpuMs, out gpuMs);

        string row = string.Format(CultureInfo.InvariantCulture,
            "{0:F2},{1},{2},{3},{4:F2},{5:F2},{6:F2},{7:F2},{8:F2},{9:F2}," +
            "{10:F1},{11:F1},{12:F1},{13:F1},{14:F1},{15},{16},{17},{18}",
            Time.unscaledTime,
            SceneManager.GetActiveScene().name,
            type,
            label,
            ms,
            avg, p95, max,
            cpuMs, gpuMs,
            ToMb(totalReserved), ToMb(totalUsed), ToMb(gcUsed), ToMb(textureMemory), ToMb(meshMemory),
            Count(drawCalls), Count(setPassCalls), Count(batches), Count(triangles));

        if (writer != null)
        {
            writer.WriteLine(row);
            writer.Flush();
        }

        if (type != "sample")
        {
            Debug.Log("[PerfProbe] " + row);
        }
    }
}
