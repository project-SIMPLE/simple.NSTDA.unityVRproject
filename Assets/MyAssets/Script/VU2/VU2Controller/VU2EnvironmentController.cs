using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class VU2EnvironmentController : MonoBehaviour
{
    [SerializeField]
    private GameObject[] backgrounds;

    [SerializeField]
    private Material[] skybox;
    // Start is called before the first frame update
    
    private void Start()
    {
        VU2ForestProtectionEventManager.Instance.OnUpdateRainEffect += OnRaining;
    }
    private void OnDisable()
    {
        VU2ForestProtectionEventManager.Instance.OnUpdateRainEffect -= OnRaining;
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void ShowEnvironment(int i)
    {
        var swapWatch = System.Diagnostics.Stopwatch.StartNew();

        var hideWatch = System.Diagnostics.Stopwatch.StartNew();
        HideAllEnv();
        hideWatch.Stop();
        PerfProbe.Mark("BG.HideAll", hideWatch.Elapsed.TotalMilliseconds);

        var showWatch = System.Diagnostics.Stopwatch.StartNew();
        backgrounds[i-1].SetActive(true);
        showWatch.Stop();
        PerfProbe.Mark("BG.SetActive.Stage" + i, showWatch.Elapsed.TotalMilliseconds);

        swapWatch.Stop();
        PerfProbe.Mark("BG.ShowEnvironment.Stage" + i, swapWatch.Elapsed.TotalMilliseconds);
    }
    private void HideAllEnv()
    {
        foreach (GameObject env in backgrounds)
        {
            env.SetActive(false);
        }
    }
    private void OnRaining(bool isRain)
    {
        if(isRain)
        {
            ChangeSkyBox(1);
        }
        else
        {
            ChangeSkyBox(0);
        }
    }

    private void ChangeSkyBox(int id)
    {
        RenderSettings.skybox = skybox[id];
        DynamicGI.UpdateEnvironment();
    }
}
