using System;
using System.Collections.Generic;
using UnityEngine;

public enum WaveType
{
    SubWave,
    MainWave
}

public enum MixPattern
{
    Single,
    Interleave,
    SpeedLead,
    TankEscort,
    BurstMix
}

[Serializable]
public class WaveMixEntry
{
    public EnemyType enemyType = EnemyType.Green;
    public int count = 1;
    public int burstSize = 2;
}

[Serializable]
public class WaveScheduleItem
{
    public int waveNumber = 1;
    public WaveType waveType = WaveType.SubWave;
    public MixPattern pattern = MixPattern.Single;
    public float spawnInterval = 1.2f;
    public float startDelay = 0f;
    public List<WaveMixEntry> entries = new List<WaveMixEntry>();

    public Queue<EnemyType> BuildSpawnQueue()
    {
        Queue<EnemyType> queue = new Queue<EnemyType>();
        if (entries == null || entries.Count == 0)
            return queue;

        if (waveType == WaveType.SubWave || pattern == MixPattern.Single)
        {
            WaveMixEntry only = entries[0];
            int total = Mathf.Max(0, only.count);
            for (int i = 0; i < total; i++)
            {
                queue.Enqueue(only.enemyType);
            }
            return queue;
        }

        List<WaveMixEntry> ordered = GetOrderedEntries();
        Dictionary<EnemyType, int> remaining = new Dictionary<EnemyType, int>();
        int totalRemaining = 0;

        foreach (WaveMixEntry entry in ordered)
        {
            int c = Mathf.Max(0, entry.count);
            remaining[entry.enemyType] = c;
            totalRemaining += c;
        }

        while (totalRemaining > 0)
        {
            bool spawnedAny = false;

            foreach (WaveMixEntry entry in ordered)
            {
                int left = remaining[entry.enemyType];
                if (left <= 0)
                    continue;

                int take = pattern == MixPattern.BurstMix
                    ? Mathf.Min(left, Mathf.Max(1, entry.burstSize))
                    : 1;

                for (int k = 0; k < take; k++)
                {
                    queue.Enqueue(entry.enemyType);
                    remaining[entry.enemyType]--;
                    totalRemaining--;
                    spawnedAny = true;
                }
            }

            if (!spawnedAny)
                break;
        }

        return queue;
    }

    private List<WaveMixEntry> GetOrderedEntries()
    {
        List<WaveMixEntry> copy = new List<WaveMixEntry>(entries);
        switch (pattern)
        {
            case MixPattern.SpeedLead:
                copy.Sort((a, b) => Priority(b.enemyType, EnemyType.Blue).CompareTo(Priority(a.enemyType, EnemyType.Blue)));
                break;

            case MixPattern.TankEscort:
                copy.Sort((a, b) => Priority(b.enemyType, EnemyType.Red).CompareTo(Priority(a.enemyType, EnemyType.Red)));
                break;
        }
        return copy;
    }

    private int Priority(EnemyType type, EnemyType preferred)
    {
        if (type == preferred) return 2;
        if (type == EnemyType.Green) return 1;
        return 0;
    }
}

public class EnemySpawn : MonoBehaviour
{
    public static Action OnAllWavesCompleted;
    public static Action<int> OnWaveChanged;

    [Header("Wave (30 Wave)")]
    [SerializeField] private bool useCustomWaves = false;
    [SerializeField] private bool autoStartFirstWaveForTest = true; // test
    [SerializeField] private bool autoNextWaveForTest = true; // test
    [SerializeField] private float autoNextWaveDelayForTest = 2f; // test
    [SerializeField] private List<WaveScheduleItem> waves = new List<WaveScheduleItem>();
    [SerializeField] private int currentWaveIndex;

    public int CurrentWaveIndex => currentWaveIndex;
    public int TotalWaves => waves != null ? waves.Count : 0;

    [Header("Pool")]
    [SerializeField] private ObjectPooler Greenpool;
    [SerializeField] private ObjectPooler Bluepool;
    [SerializeField] private ObjectPooler Redpool;
    [SerializeField] private ObjectPooler Bosspool;

    [Header("Theo dõi")]
    [SerializeField] private int enemiesRemoved;
    [SerializeField] private int spawncouter;
    [SerializeField] private int groupsStillSpawning;

    public int EnemisRemoved => enemiesRemoved;

    public bool hasStarted { get; private set; }

    private bool initialized;
    private bool waveRunning;
    private bool allWavesCompleted;
    private bool hasSpawnError;
    private float nextWaveTestTimer; // test
    private bool waitingNextWaveForTest; // test

    private Dictionary<EnemyType, ObjectPooler> poolDictionary;
    private readonly Queue<EnemyType> currentWaveQueue = new Queue<EnemyType>();
    private float currentSpawnInterval = 1f;
    private float timeUntilNextSpawn = 0f;

    public bool IsWaveRunning => waveRunning;
    public bool CanStartNextWave => initialized &&
        isActiveAndEnabled &&
        !waveRunning &&
        !allWavesCompleted &&
        !hasSpawnError &&
        GameManager.Instance != null &&
        GameManager.Instance.Hp > 0 &&
        Time.timeScale > 0f &&
        (UIController.Instance == null ||
         !UIController.Instance.IsGameplayBlocked);

    private void Awake()
    {
        poolDictionary = new Dictionary<EnemyType, ObjectPooler>
        {
            { EnemyType.Green, Greenpool },
            { EnemyType.Blue, Bluepool },
            { EnemyType.Red, Redpool },
            { EnemyType.Boss, Bosspool }
        };

        EnemyMove.OnEnemyReachEnd += HandleEnemyReachEnd;
        EnemyStatus.enemyDie += HandleEnemyDie;
    }

    private void OnDestroy()
    {
        EnemyMove.OnEnemyReachEnd -= HandleEnemyReachEnd;
        EnemyStatus.enemyDie -= HandleEnemyDie;
    }

    private void Start()
    {
        if (!useCustomWaves || waves == null || waves.Count == 0)
        {
            waves = BuildDefault30Waves();
        }

        if (waves == null ||
            waves.Count == 0 ||
            currentWaveIndex < 0 ||
            currentWaveIndex >= waves.Count)
        {
            SetSpawnError("Danh sách Wave hoặc chỉ số Wave không hợp lệ.");
            return;
        }

        initialized = true;

        OnWaveChanged?.Invoke(currentWaveIndex);

        if (autoStartFirstWaveForTest) // test
        {
            TriggerStartWave(); // test
        }
    }

    public void TriggerStartWave()
    {
        if (!CanStartNextWave)
            return;

        int nextIndex = hasStarted
            ? currentWaveIndex + 1
            : currentWaveIndex;

        if (nextIndex >= waves.Count)
            return;

        if (!ValidateWave(waves[nextIndex]))
            return;

        waitingNextWaveForTest = false; // test
        nextWaveTestTimer = 0f; // test
        currentWaveIndex = nextIndex;
        BeginCurrentWave();
    }

    private bool ValidateWave(WaveScheduleItem wave)
    {
        if (wave == null ||
            wave.entries == null ||
            wave.entries.Count == 0)
        {
            SetSpawnError("Wave chưa có cấu hình quái.");
            return false;
        }

        if (wave.waveType == WaveType.SubWave && wave.entries.Count > 1)
        {
            SetSpawnError($"Wave phụ {wave.waveNumber} chỉ được có 1 loại quái.");
            return false;
        }

        int totalCount = 0;
        foreach (WaveMixEntry entry in wave.entries)
        {
            if (entry == null || entry.count <= 0)
            {
                SetSpawnError($"Wave {wave.waveNumber} có nhóm quái không hợp lệ.");
                return false;
            }

            if (!poolDictionary.TryGetValue(entry.enemyType, out ObjectPooler pool) || pool == null)
            {
                SetSpawnError($"Chưa gán pool {entry.enemyType}.");
                return false;
            }

            totalCount += entry.count;
        }

        if (totalCount <= 0)
        {
            SetSpawnError($"Wave {wave.waveNumber} không có quái để spawn.");
            return false;
        }

        return true;
    }

    private void BeginCurrentWave()
    {
        hasStarted = true;
        waveRunning = true;

        spawncouter = 0;
        enemiesRemoved = 0;

        WaveScheduleItem wave = waves[currentWaveIndex];
        currentWaveQueue.Clear();

        Queue<EnemyType> built = wave.BuildSpawnQueue();
        while (built.Count > 0)
        {
            currentWaveQueue.Enqueue(built.Dequeue());
        }

        currentSpawnInterval = Mathf.Max(0.05f, wave.spawnInterval);
        timeUntilNextSpawn = Mathf.Max(0f, wave.startDelay);
        groupsStillSpawning = currentWaveQueue.Count > 0 ? 1 : 0;

        OnWaveChanged?.Invoke(currentWaveIndex);
    }

    private void Update()
    {
        if (!initialized ||
            allWavesCompleted ||
            hasSpawnError)
        {
            return;
        }

        if (Time.deltaTime <= 0f)
            return;

        if (GameManager.Instance == null ||
            GameManager.Instance.Hp <= 0)
        {
            return;
        }

        if (UIController.Instance != null &&
            UIController.Instance.IsGameplayBlocked)
        {
            return;
        }

        if (waitingNextWaveForTest && autoNextWaveForTest && !waveRunning) // test
        {
            nextWaveTestTimer -= Time.deltaTime; // test
            if (nextWaveTestTimer <= 0f) // test
            {
                waitingNextWaveForTest = false; // test
                TriggerStartWave(); // test
            }
            return; // test
        }

        if (!waveRunning)
            return;

        if (currentWaveQueue.Count > 0)
        {
            timeUntilNextSpawn -= Time.deltaTime;

            while (currentWaveQueue.Count > 0 && timeUntilNextSpawn <= 0f)
            {
                EnemyType nextType = currentWaveQueue.Dequeue();
                if (!SpawnOneEnemy(nextType))
                {
                    SetSpawnError("Spawn thất bại. Kiểm tra prefab, EnemyData và pool.");
                    return;
                }

                if (currentWaveQueue.Count == 0)
                {
                    groupsStillSpawning = 0;
                }
                else
                {
                    timeUntilNextSpawn += currentSpawnInterval;
                }
            }
        }

        CheckWaveFinished();
    }

    private void CheckWaveFinished()
    {
        if (groupsStillSpawning > 0 ||
            enemiesRemoved < spawncouter)
        {
            return;
        }

        waveRunning = false;
        currentWaveQueue.Clear();

        if (currentWaveIndex >= waves.Count - 1)
        {
            allWavesCompleted = true;
            OnAllWavesCompleted?.Invoke();
            return;
        }

        if (autoNextWaveForTest) // test
        {
            waitingNextWaveForTest = true; // test
            nextWaveTestTimer = Mathf.Max(0f, autoNextWaveDelayForTest); // test
        }
    }

    private void HandleEnemyReachEnd(EnemyData data)
    {
        if (waveRunning && !allWavesCompleted)
        {
            enemiesRemoved++;
        }
    }

    private void HandleEnemyDie(EnemyStatus enemy)
    {
        if (waveRunning && !allWavesCompleted)
        {
            enemiesRemoved++;
        }
    }

    private bool SpawnOneEnemy(EnemyType enemyType)
    {
        if (!poolDictionary.TryGetValue(enemyType, out ObjectPooler pool) || pool == null)
        {
            return false;
        }

        GameObject enemy = pool.GetPoolObj();
        if (enemy == null)
            return false;

        EnemyStatus status = enemy.GetComponent<EnemyStatus>();
        if (status == null)
        {
            Debug.LogError("Prefab thiếu EnemyStatus.", enemy);
            return false;
        }

        status.PrepareForWave(currentWaveIndex + 1);
        enemy.transform.position = transform.position;

        spawncouter++;
        enemy.SetActive(true);

        if (!enemy.activeInHierarchy)
        {
            spawncouter--;
            return false;
        }

        return true;
    }

    private void SetSpawnError(string message)
    {
        hasSpawnError = true;
        Debug.LogError(message, this);
    }

    private List<WaveScheduleItem> BuildDefault30Waves()
    {
        List<WaveScheduleItem> list = new List<WaveScheduleItem>();

        WaveScheduleItem Main(int waveNum, MixPattern pattern, float interval, int g, int b, int r, int burst = 2)
        {
            return new WaveScheduleItem
            {
                waveNumber = waveNum,
                waveType = WaveType.MainWave,
                pattern = pattern,
                spawnInterval = interval,
                startDelay = 0f,
                entries = new List<WaveMixEntry>
                {
                    new WaveMixEntry { enemyType = EnemyType.Green, count = g, burstSize = burst },
                    new WaveMixEntry { enemyType = EnemyType.Blue, count = b, burstSize = burst },
                    new WaveMixEntry { enemyType = EnemyType.Red, count = r, burstSize = burst }
                }
            };
        }

        WaveScheduleItem Sub(int waveNum, EnemyType type, float interval, int count)
        {
            return new WaveScheduleItem
            {
                waveNumber = waveNum,
                waveType = WaveType.SubWave,
                pattern = MixPattern.Single,
                spawnInterval = interval,
                startDelay = 0f,
                entries = new List<WaveMixEntry>
                {
                    new WaveMixEntry { enemyType = type, count = count, burstSize = 1 }
                }
            };
        }

        // Block 1
        list.Add(Main(1, MixPattern.Interleave, 1.60f, 3, 2, 1));
        list.Add(Sub(2, EnemyType.Green, 1.50f, 8));
        list.Add(Main(3, MixPattern.SpeedLead, 1.25f, 3, 5, 2));
        list.Add(Sub(4, EnemyType.Blue, 1.35f, 9));
        list.Add(Main(5, MixPattern.Interleave, 1.15f, 4, 4, 4));
        list.Add(Main(6, MixPattern.TankEscort, 1.10f, 4, 4, 6));

        // Block 2
        list.Add(Sub(7, EnemyType.Green, 1.30f, 12));
        list.Add(Main(8, MixPattern.BurstMix, 1.05f, 5, 5, 5, 2));
        list.Add(Sub(9, EnemyType.Red, 1.35f, 12));
        list.Add(Main(10, MixPattern.SpeedLead, 0.95f, 4, 8, 4));
        list.Add(Sub(11, EnemyType.Blue, 1.20f, 14));
        list.Add(Main(12, MixPattern.Interleave, 0.95f, 6, 6, 6));

        // Block 3
        list.Add(Sub(13, EnemyType.Green, 1.20f, 15));
        list.Add(Main(14, MixPattern.TankEscort, 1.00f, 5, 4, 9));
        list.Add(Sub(15, EnemyType.Red, 1.25f, 15));
        list.Add(Main(16, MixPattern.BurstMix, 0.90f, 6, 7, 7, 2));
        list.Add(Sub(17, EnemyType.Blue, 1.10f, 16));
        list.Add(Main(18, MixPattern.Interleave, 0.85f, 7, 7, 7));

        // Block 4
        list.Add(Sub(19, EnemyType.Green, 1.10f, 18));
        list.Add(Main(20, MixPattern.SpeedLead, 0.80f, 5, 11, 6));
        list.Add(Sub(21, EnemyType.Red, 1.15f, 18));
        list.Add(Main(22, MixPattern.TankEscort, 0.85f, 6, 5, 12));
        list.Add(Sub(23, EnemyType.Blue, 1.00f, 20));
        list.Add(Main(24, MixPattern.BurstMix, 0.78f, 8, 8, 8, 3));

        // Block 5
        list.Add(Sub(25, EnemyType.Green, 1.00f, 22));
        list.Add(Main(26, MixPattern.SpeedLead, 0.72f, 6, 12, 8));
        list.Add(Sub(27, EnemyType.Red, 1.05f, 22));
        list.Add(Main(28, MixPattern.TankEscort, 0.75f, 7, 7, 14));
        list.Add(Sub(29, EnemyType.Blue, 0.90f, 24));
        list.Add(Main(30, MixPattern.BurstMix, 0.68f, 10, 10, 12, 3));

        return list;
    }
}