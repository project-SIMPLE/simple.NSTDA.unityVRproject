using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.VisualScripting;
using UnityEngine;

public class VU2SeedlingsManager : MonoBehaviour
{
    [SerializeField]
    private SeedlingInfoScriptableObj[] seedlingInfo;
    [SerializeField]
    private GameObject TreePrefab;

    [SerializeField]
    private GameObject playFieldbuttomLeft;
    [SerializeField]
    private GameObject playFieldTopRight;

    [Header("Placement")]
    [Tooltip("Seedlings placed each round; each one can earn score")]
    [SerializeField, Min(0)]
    private int seedlingCount = 100;
    [Tooltip("Big decorative trees placed each round; dropped first when the area cannot fit everything")]
    [SerializeField, Min(0)]
    private int bigTreeCount = 10;
    [SerializeField]
    private RandomPointPlacer randomPointPlacer = new RandomPointPlacer();
    // Start is called before the first frame update


    private Dictionary<GameObject, OfflineSeedlingTracker> seedlingDict;
    private Dictionary<string, GameObject> nameToObjDict;

    private List<GameObject> seedingList = new List<GameObject>();

    private List<Vector3> seedlingPositions;

    // Placing the whole area in one frame instantiates ~3950 GameObjects at once
    // (10 big trees at ~115 objects each, 100 seedlings at ~28), which stalls the
    // main thread long enough to drop frames in the headset. The work is spread
    // over frames instead. A big tree is the heaviest single prefab, so it gets a
    // frame to itself.
    private const int TreesPerFrame = 1;
    private const int SeedlingsPerFrame = 2;

    private Coroutine placeRoutine;

    /// <summary>True while the seedling area is still being filled in across frames.</summary>
    public bool IsPreparing { get { return placeRoutine != null; } }

    void Start()
    {
        VU2ForestProtectionEventManager.Instance.OnTreeChangeState += UpdateSeedlingState;


        seedlingDict = new Dictionary<GameObject, OfflineSeedlingTracker>();
        nameToObjDict = new Dictionary<string, GameObject>();


        randomPointPlacer.SetUpWorldPoint(playFieldbuttomLeft.transform.position,
            Mathf.Abs(playFieldbuttomLeft.transform.position.x - playFieldTopRight.transform.position.x),
            Mathf.Abs(playFieldbuttomLeft.transform.position.z - playFieldTopRight.transform.position.z)
            );

        //PrepareSeedlingArea();
    }

    private void OnDisable()
    {
        VU2ForestProtectionEventManager.Instance.OnTreeChangeState -= UpdateSeedlingState;

        // Unity already stops the coroutine when this component is disabled.
        placeRoutine = null;
    }
    public void PrepareSeedlingArea()
    {
        if (placeRoutine != null) StopCoroutine(placeRoutine);
        placeRoutine = StartCoroutine(PlaceSeedlingRoutine());
    }
    public void ClearSeedlingArea()
    {
        // Stop first, or a half-finished placement keeps spawning into the
        // collections this method is about to empty.
        if (placeRoutine != null)
        {
            StopCoroutine(placeRoutine);
            placeRoutine = null;
        }

        seedlingDict.Clear();
        nameToObjDict.Clear();
        foreach (GameObject obj in seedingList)
        {
            Destroy(obj);
        }
        foreach(GameObject tOBJ in bigTreeList)
        {
            Destroy(tOBJ);
        }
        seedingList.Clear();
        bigTreeList.Clear();
    }

    private IEnumerator PlaceSeedlingRoutine()
    {
        int wanted = seedlingCount + bigTreeCount;
        List<Vector3> tmpPositions = randomPointPlacer.CalculatePlacePoint(wanted);

        List<Vector3> treePositions;
        if (tmpPositions.Count >= wanted)
        {
            seedlingPositions = SplitOutTreePositions(tmpPositions, bigTreeCount, out treePositions);
        }
        else
        {
            // The area cannot fit everything at this spacing. The big trees are
            // scenery only, so drop them first and keep as many seedlings as fit,
            // since every seedling can earn score. GetRange copies: the placer
            // reuses its list, and threat spawning refills it while this routine
            // is still yielding.
            treePositions = new List<Vector3>();
            int fit = Mathf.Min(seedlingCount, tmpPositions.Count);
            seedlingPositions = tmpPositions.GetRange(0, fit);

            if (fit < seedlingCount)
            {
                Debug.LogWarning("[VU2SeedlingsManager] Play area fits only " + tmpPositions.Count + " of " + wanted +
                                 " points at " + randomPointPlacer.minDistance + " m spacing. Placed " + fit + " of " +
                                 seedlingCount + " seedlings and no big trees. Lower minDistance or enlarge the play area.");
            }
            else
            {
                Debug.LogWarning("[VU2SeedlingsManager] Play area fits only " + tmpPositions.Count + " of " + wanted +
                                 " points at " + randomPointPlacer.minDistance + " m spacing. Skipped the " +
                                 bigTreeCount + " big trees this round.");
            }
        }

        seedingList.Clear();

        if (seedlingPositions == null)
        {
            placeRoutine = null;
            yield break;
        }

        yield return SpawnBigTrees(treePositions);
        yield return SpawnSeedlings();

        placeRoutine = null;
    }

    private IEnumerator SpawnSeedlings()
    {
        int TreeNum = 0;

        foreach (var position in seedlingPositions)
        {
            // Random.Range's int overload is exclusive on max, so Length is the
            // right bound here; Length - 1 left the last entry unreachable.
            int num = Random.Range(0, seedlingInfo.Length);
            Quaternion tmpQ = Quaternion.identity;
            tmpQ.eulerAngles = new Vector3(0,Random.Range(0,359),0);
            GameObject obj = Instantiate(seedlingInfo[num].seedlingPrefab, position, tmpQ);

            obj.name = seedlingInfo[num].name + TreeNum;
            OfflineSeedlingTracker tracker = new OfflineSeedlingTracker(seedlingInfo[num]);
            seedingList.Add(obj);
            seedlingDict.Add(obj, tracker);
            nameToObjDict.Add(obj.name, obj);


            TreeNum++;
            //Instantiate(seedlingPrefab, position, Quaternion.identity);
            if (TreeNum % SeedlingsPerFrame == 0) yield return null;
        }
    }

    public List<Vector3> GetRandomPointInSeedlingZone(int dis,int num)
    {
        return randomPointPlacer.CalculateCustomPlacePoint(dis ,num);
    }

    public void AddGrowValueToSeedling()
    {
        foreach (var obj in seedingList)
        {
            if (seedlingDict.TryGetValue(obj, out var tracker))
            {
                if (tracker.IsGrowing())
                {
                    tracker.SeedlingGrow(1f);
                    if (tracker.isChangingState())
                    {
                        //Debug.Log("Seedling name: " + obj.name + " Grown");
                        VU2ForestProtectionEventManager.Instance.UpdatePlayerTreeFromGAMA(obj.name, tracker.GetState());
                        VU2ForestProtectionEventManager.Instance.ScoreChange(1);
                    }
                }
            }
        }
    }

    private void UpdateSeedlingState(string treeName,string state)
    {
        int seedlingState = int.Parse(state);

        // The area now fills in over several frames, so a state message can arrive
        // before its seedling has been instantiated.
        GameObject seedling;
        if (!nameToObjDict.TryGetValue(treeName, out seedling)) return;

        //seedlingDict[seedling].
        switch (seedlingState)
        {
            case 0:
                VU2ForestProtectionEventManager.Instance.ScoreChange(seedlingDict[seedling].GetState()*(-1));
                seedlingDict[seedling].SetAliveState(false);
                break;
            case -1:
                seedlingDict[seedling].SetGrowingState(false);
                break;
            case 1:
                seedlingDict[seedling].SetGrowingState(true);
                break;
        }

    }

    public void AddGrassesOnSeedling(int num)
    {
        List<GameObject> randomSeedling = RandomPickSeedling(seedingList, num);

        foreach (var obj in randomSeedling)
        {
            VU2ForestProtectionEventManager.Instance.UpdatePlayerGrassOnTreeFromGAMA(obj.name);
        }
    }

    private List<GameObject> bigTreeList = new List<GameObject>();
    /// <summary>
    /// Picks the big-tree positions out of <paramref name="input"/> and returns the
    /// rest for the seedlings. Pure bookkeeping, no instantiation.
    /// </summary>
    private List<Vector3> SplitOutTreePositions(List<Vector3> input, int treeNum, out List<Vector3> treePositions)
    {
        treePositions = null;
        if (input == null || treeNum > input.Count) return null;

        List<Vector3> copyI = new List<Vector3>(input);
        treePositions = RandomPickPoints(copyI, treeNum);

        List<Vector3> result = copyI.Except(treePositions).ToList();

        return result;
    }

    private IEnumerator SpawnBigTrees(List<Vector3> treePositions)
    {
        int spawned = 0;
        foreach (Vector3 tree in treePositions) {
            Quaternion tmpQ = Quaternion.identity;
            tmpQ.eulerAngles = new Vector3(0, Random.Range(0, 359), 0);
            GameObject tmpOBJ = Instantiate(TreePrefab, tree, tmpQ);
            bigTreeList.Add(tmpOBJ);

            spawned++;
            if (spawned % TreesPerFrame == 0) yield return null;
        }
    }

    private List<Vector3> RandomPickPoints(List<Vector3> input, int number)
    {
        if (input == null || number > input.Count) return null;

        List<Vector3> copyI = new List<Vector3>(input);
        List<Vector3> result = new List<Vector3>(number);

        for (int i = 0; i < number; i++)
        {
            // Fisher-Yates: draw from the untouched tail [i, Count). Drawing from 0
            // could re-pick an entry already moved into result, so the caller got
            // duplicates.
            int randomIndex = Random.Range(i, copyI.Count);
            (copyI[i], copyI[randomIndex]) = (copyI[randomIndex], copyI[i]);
            result.Add(copyI[i]);
        }

        return result;
    }
    
    private List<GameObject> RandomPickSeedling(List<GameObject> input, int number)
    {
        if (input == null || number > input.Count) return null;

        List<GameObject> copyI = new List<GameObject>(input);
        List<GameObject> result = new List<GameObject>(number);

        for (int i = 0; i < number; i++)
        {
            // Fisher-Yates: draw from the untouched tail [i, Count). Drawing from 0
            // could re-pick an entry already moved into result, so the caller got
            // duplicates.
            int randomIndex = Random.Range(i, copyI.Count);
            (copyI[i], copyI[randomIndex]) = (copyI[randomIndex], copyI[i]);
            result.Add(copyI[i]);
        }

        return result;
    }
}
