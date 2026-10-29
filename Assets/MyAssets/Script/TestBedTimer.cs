using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class TestBedTimer : MonoBehaviour
{
    [SerializeField]
    protected float SetTimer;
    [SerializeField]
    protected bool TimerOn = false;
    [SerializeField]
    protected float timer;

    [SerializeField]
    private TextMeshProUGUI timerText;
    // Start is called before the first frame update
    void Start()
    {
        SeedCollectionOfflineEventManager.instance.OnGameStart += StartTimer;
    }

    // Update is called once per frame
    void Update()
    {
        /*if (TimerOn)
        {
            if (timer > 0)
            {
                timer -= Time.deltaTime;
            }
            else
            {
                timer = 0;
                StopTimer();
            }
        }*/
    }
    private float countEverySec;
    private void FixedUpdate()
    {
        if (TimerOn)
        {
            /*if (timer > 0)
            {
                timer -= Time.deltaTime;
            }
            else
            {
                timer = 0;
                StopTimer();
            }*/
            if(countEverySec >= 1f)
            {
                timer -= 1;
                timerText.text = timer.ToString();
                countEverySec = 0f;
                
                if(timer <= 0f)
                {
                    timer = 0;
                    StopTimer();
                }
            }
            else
            {
                countEverySec += Time.deltaTime;
            }

        }
    }
    void OnDisable()
    {
        SeedCollectionOfflineEventManager.instance.OnGameStart -= StartTimer;
    }

    public void EditSetTimer(int i)
    {
        SetTimer = i;
    }
    public void StartTimer(int season)
    {
        TimerOn = true;
        timer = SetTimer;
        timerText.text = timer.ToString();
        countEverySec = 0f;
    }
    public void StopTimer()
    {
        TimerOn = false;
        countEverySec = 0f;
        timerText.text = "0";
        SeedCollectionOfflineEventManager.instance.TimerFinish();

    }
    public void ResetTimer()
    {
        TimerOn = false;
        timer = SetTimer;
    }
}
