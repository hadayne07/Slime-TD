using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Append-only JSON Lines logger for gameplay events.
/// It bootstraps before the first scene, so it does not need manual scene wiring.
/// </summary>
public sealed class TelemetryEventLogger : MonoBehaviour
{
    private const string SchemaVersion = "telemetry-v1";
    private const string DefaultObjectiveId = "defend_core";
    // Đổi mã này khi phát hành một bộ thông số cân bằng mới.
    private const string DefaultPatchId = "slime-td-balance-01";
    private const string LocalParticipantKey = "telemetry.localParticipantId";
    private const double IdleWindowSeconds = 5d;
    // Thao tác tức thời mở một khoảng hoạt động 1 giây. Giữ nút kéo dài khoảng đó.
    private const double InputActivitySeconds = 1d;

    public static TelemetryEventLogger Instance { get; private set; }
    public static string SessionId { get; private set; }
    public static event Action<bool> UserActionRecorded;

    internal static DateTime StartedAtUtc => Instance.startedAtUtc;
    internal static double StartedAtReal => Instance.startedAtReal;
    internal static string PlayerIdHash => Instance.playerIdHash;
    internal static string PatchId => Instance.patchId;
    internal static string PolicyMode => Instance.policyMode;
    internal static int? CurrentDifficulty => Instance.currentDifficulty;
    internal static string ActiveSegmentId => Instance.segmentOpen ? Instance.activeSegmentId : null;
    internal static int CompletedWaves => Instance.completedWaves;
    internal static string Phase => Instance.sessionEnding || Instance.sessionEnded ? "ended"
        : Instance.clockPaused ? "paused" : Instance.segmentOpen ? "combat" : "preparation";
    internal static float GameSpeed => Instance.gameSpeed;
    internal static bool CanRecordInput => Instance != null && SessionId != null &&
        !Instance.sessionEnding && !Instance.sessionEnded && Instance.IsInputAvailable;
    internal static float CombatRealSecondsAt(double now)
    {
        Instance.AdvanceClock(now);
        return (float)Instance.combatRealSeconds;
    }

    internal static void GetIdleRatio(double now, out float ratio, out bool hasValue)
    {
        TelemetryEventLogger logger = Instance;
        logger.AdvanceClock(now);
        double cutoff = now - IdleWindowSeconds;
        double eligibleSeconds = 0d;
        double activeSeconds = 0d;
        foreach (InputSlice slice in logger.inputSlices)
        {
            double seconds = Math.Max(0d, Math.Min(slice.End, now) - Math.Max(slice.Start, cutoff));
            eligibleSeconds += seconds;
            if (slice.Active)
                activeSeconds += seconds;
        }

        hasValue = eligibleSeconds > 0d;
        ratio = hasValue ? Mathf.Clamp01((float)(1d - activeSeconds / eligibleSeconds)) : 0f;
    }

    private static string nextPlayerIdHash;
    private static string nextPatchId;
    private static string nextPolicyMode;
    private static int? nextInitialDifficulty;

    // Gọi trước khi tải map để gán mã đã băm của người tham gia.
    // initialDifficulty chỉ có giá trị khi game đã áp dụng một profile tương ứng.
    public static void ConfigureNextSession(
        string playerIdHash, string patchId, string policyMode = null, int? initialDifficulty = null)
    {
        nextPlayerIdHash = playerIdHash;
        nextPatchId = patchId;
        nextPolicyMode = policyMode;
        nextInitialDifficulty = initialDifficulty;
    }

    internal static DateTime UtcAt(double realtime)
    {
        return StartedAtUtc.AddSeconds(Math.Max(0d, realtime - StartedAtReal));
    }

    [Serializable]
    private sealed class EventRecord
    {
        public string schemaVersion;
        public string eventId;
        public string eventType;
        public string sessionId;
        public string playerIdHash;
        public string runId;
        public string matchId;
        public string mapId;
        public string patchId;
        public string clientBuild;
        public string deviceClass;
        public string recordedAtUtc;
        public float elapsedRealSeconds;
        public string phase;
        public float gameSpeed;
        public float combatRealSeconds;
        public float reactionLatency;
        public bool hasReactionLatency;
        public float decisionTime;
        public bool hasDecisionTime;
        public string segmentId;
        public string objectiveId;

        public string reason;
        public string source;
        public string outcomeRaw;
        public string enemyType;
        public string attackerType;
        public string actionType;
        public string objectType;
        public string policyMode;
        public string controllerVersion;
        public string modelVersion;
        public string decisionId;
        public string difficultyVectorJson;
        public string difficultyMaskJson;
        public string positionBucket;
        public string candidateSetJson;

        public int wave;
        public bool hasWave;
        public int count;
        public bool hasCount;
        public int hp;
        public bool hasHp;
        public int hpMax;
        public bool hasHpMax;
        public float damage;
        public bool hasDamage;
        public int hpLost;
        public bool hasHpLost;
        public int enemiesLeaked;
        public int enemiesLeakedGreen;
        public int enemiesLeakedBlue;
        public int enemiesLeakedRed;
        public int enemiesLeakedBoss;
        public bool hasLeakTotals;
        public int gold;
        public bool hasGold;
        public int goldDelta;
        public bool hasGoldDelta;
        public int cost;
        public bool hasCost;
        public int towerLevel;
        public bool hasTowerLevel;
        public int currentDifficulty;
        public bool hasCurrentDifficulty;
        public int candidateDifficulty;
        public bool hasCandidateDifficulty;
        public int appliedDifficulty;
        public bool hasAppliedDifficulty;
        public int randomSeed;
        public bool hasRandomSeed;
        public float propensity;
        public bool hasPropensity;
        public bool safeCheckpoint;
        public bool hasSafeCheckpoint;
        public bool terminal;
        public bool hasTerminal;
    }

    private struct LeakTotals
    {
        public int hpLost;
        public int total;
        public int green;
        public int blue;
        public int red;
        public int boss;

        public void Add(EnemyType type, int lost)
        {
            hpLost += lost;
            total++;

            switch (type)
            {
                case EnemyType.Green: green++; break;
                case EnemyType.Blue: blue++; break;
                case EnemyType.Red: red++; break;
                case EnemyType.Boss: boss++; break;
            }
        }

        public void WriteTo(EventRecord record)
        {
            record.hpLost = hpLost;
            record.hasHpLost = true;
            record.enemiesLeaked = total;
            record.enemiesLeakedGreen = green;
            record.enemiesLeakedBlue = blue;
            record.enemiesLeakedRed = red;
            record.enemiesLeakedBoss = boss;
            record.hasLeakTotals = true;
        }
    }

    private struct InputSlice
    {
        public double Start;
        public double End;
        public bool Active;
    }

    private readonly List<InputSlice> inputSlices = new List<InputSlice>(16);
    private double clockAtReal;
    private double combatRealSeconds;
    private double unpausedSeconds;
    private double activeInputUntil;
    private double? waveButtonAvailableAt;
    private float gameSpeed;
    private bool clockPaused;
    private bool applicationPaused;
    private bool upgradeInputAvailable;
    private bool sessionEnding;
    private LeakTotals segmentLeaks;
    private LeakTotals sessionLeaks;

    private string filePath;
    private StreamWriter eventWriter;
    private double nextFlushAt;
    private bool eventBufferDirty;
    private double startedAtReal;
    private DateTime startedAtUtc;
    private int gameplaySceneHandle;
    private string playerIdHash;
    private string patchId;
    private string policyMode;
    private int? currentDifficulty;
    private int completedWaves;
    private int activeWave;
    private int lastDifficultyWave;
    private string lastDecisionId;
    private string activeSegmentId;
    private string currentMapId;
    private bool segmentOpen;
    private bool sessionEnded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        SessionId = null;
        UserActionRecorded = null;
        ConfigureNextSession(null, null);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null)
            return;

        GameObject loggerObject = new GameObject("TelemetryEventLogger");
        loggerObject.AddComponent<TelemetryEventLogger>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += HandleSceneLoaded;
        SceneManager.sceneUnloaded += HandleSceneUnloaded;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (EnsureSession(scene))
            EnsureMatchRecorder(scene);
    }

    private void HandleSceneUnloaded(Scene scene)
    {
        if (gameplaySceneHandle == scene.handle)
            EndSession("left", "left");
    }

    internal static bool EnsureSession(Scene scene)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null)
            return false;

        if (SessionId != null && logger.gameplaySceneHandle == scene.handle)
            return !logger.sessionEnded;
        if (!IsGameplayScene(scene))
            return false;

        EndSession("left", "left");
        logger.BeginSession(scene);
        return true;
    }

    private static bool IsGameplayScene(Scene scene)
    {
        if (!scene.IsValid() || !scene.isLoaded ||
            string.IsNullOrEmpty(scene.name) ||
            !scene.name.StartsWith("Map", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool hasGameManager = false;
        bool hasEnemySpawn = false;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.GetComponentInChildren<GameManager>(true) != null)
                hasGameManager = true;
            if (root.GetComponentInChildren<EnemySpawn>(true) != null)
                hasEnemySpawn = true;
        }

        return hasGameManager && hasEnemySpawn;
    }

    private static void EnsureMatchRecorder(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.GetComponentInChildren<MatchRecorder>(true) != null)
                return;
        }

        GameObject recorderObject = new GameObject("MatchRecorder (Auto)");
        if (recorderObject.scene != scene)
            SceneManager.MoveGameObjectToScene(recorderObject, scene);
        recorderObject.AddComponent<MatchRecorder>();
    }

    private void BeginSession(Scene scene)
    {
        sessionEnded = false;
        sessionEnding = false;
        segmentLeaks = default;
        sessionLeaks = default;
        segmentOpen = false;
        activeSegmentId = null;
        activeWave = 0;
        completedWaves = 0;
        lastDifficultyWave = 0;
        lastDecisionId = null;
        gameplaySceneHandle = scene.handle;
        currentMapId = scene.name;
        playerIdHash = string.IsNullOrWhiteSpace(nextPlayerIdHash) ? GetLocalPlayerIdHash() : nextPlayerIdHash;
        patchId = string.IsNullOrWhiteSpace(nextPatchId) ? DefaultPatchId : nextPatchId;
        policyMode = nextPolicyMode;
        currentDifficulty = nextInitialDifficulty;
        nextInitialDifficulty = null;
        SessionId = Guid.NewGuid().ToString("N");
        startedAtReal = Time.realtimeSinceStartupAsDouble;
        startedAtUtc = DateTime.UtcNow;
        clockAtReal = startedAtReal;
        combatRealSeconds = 0d;
        unpausedSeconds = 0d;
        activeInputUntil = startedAtReal;
        waveButtonAvailableAt = null;
        gameSpeed = GameManager.Instance != null ? GameManager.Instance.GameSpeed : Time.timeScale;
        clockPaused = applicationPaused || Time.timeScale <= 0f;
        upgradeInputAvailable = false;
        inputSlices.Clear();
        nextFlushAt = startedAtReal + 1d;
        eventBufferDirty = false;

        string directory = System.IO.Path.Combine(Application.persistentDataPath, "Telemetry");
        string fileName = string.Format("events_{0:yyyyMMdd_HHmmss}_{1}.jsonl", startedAtUtc, SessionId);
        filePath = System.IO.Path.Combine(directory, fileName);

        try
        {
            Directory.CreateDirectory(directory);
            eventWriter = new StreamWriter(filePath, false, new System.Text.UTF8Encoding(false), 16384);
            Record("session_start");
            FlushEvents();
            Debug.Log("Telemetry event log: " + filePath, this);
        }
        catch (Exception exception)
        {
            Debug.LogError("Không khởi tạo được telemetry event log: " + exception.Message, this);
        }
    }

    private static string GetLocalPlayerIdHash()
    {
        string participantId = PlayerPrefs.GetString(LocalParticipantKey, string.Empty);
        if (string.IsNullOrEmpty(participantId))
        {
            participantId = Guid.NewGuid().ToString("N");
            PlayerPrefs.SetString(LocalParticipantKey, participantId);
            PlayerPrefs.Save();
        }

        using (SHA256 sha256 = SHA256.Create())
        {
            byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(participantId));
            return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
        }
    }

    private void AdvanceClock(double now)
    {
        if (now <= clockAtReal)
            return;

        if (!sessionEnding && !sessionEnded)
        {
            if (!clockPaused)
            {
                double seconds = now - clockAtReal;
                unpausedSeconds += seconds;
                if (segmentOpen)
                    combatRealSeconds += seconds;
            }

            if (IsInputAvailable)
            {
                double activityEnd = Math.Max(clockAtReal, Math.Min(now, activeInputUntil));
                AppendInputSlice(clockAtReal, activityEnd, true);
                AppendInputSlice(activityEnd, now, false);
            }
        }
        clockAtReal = now;

        double cutoff = now - IdleWindowSeconds;
        int expired = 0;
        while (expired < inputSlices.Count && inputSlices[expired].End <= cutoff)
            expired++;
        if (expired > 0)
            inputSlices.RemoveRange(0, expired);
    }

    private void AppendInputSlice(double start, double end, bool active)
    {
        if (end <= start)
            return;

        int last = inputSlices.Count - 1;
        if (last >= 0 && inputSlices[last].Active == active && inputSlices[last].End == start)
        {
            InputSlice slice = inputSlices[last];
            slice.End = end;
            inputSlices[last] = slice;
            return;
        }

        inputSlices.Add(new InputSlice { Start = start, End = end, Active = active });
    }

    private bool IsInputAvailable => !applicationPaused && (!clockPaused || upgradeInputAvailable);

    internal static void OnGameTimeScaleChanged(Scene scene, float configuredSpeed, bool upgradeInputAvailable)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || SessionId == null || logger.sessionEnded ||
            scene.handle != logger.gameplaySceneHandle)
            return;

        logger.AdvanceClock(Time.realtimeSinceStartupAsDouble);
        logger.gameSpeed = configuredSpeed;
        logger.clockPaused = logger.applicationPaused || Time.timeScale <= 0f;
        logger.upgradeInputAvailable = upgradeInputAvailable;
    }

    internal static void SetApplicationPaused(bool paused)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || logger.applicationPaused == paused)
            return;

        if (SessionId != null && !logger.sessionEnded)
            logger.AdvanceClock(Time.realtimeSinceStartupAsDouble);

        logger.applicationPaused = paused;
        logger.clockPaused = paused || Time.timeScale <= 0f;
    }

    private void OnApplicationPause(bool paused)
    {
        SetApplicationPaused(paused);
    }

    internal static void RecordInputActivity()
    {
        if (!CanRecordInput)
            return;

        TelemetryEventLogger logger = Instance;
        double now = Time.realtimeSinceStartupAsDouble;
        logger.AdvanceClock(now);
        logger.activeInputUntil = now + InputActivitySeconds;
    }

    internal static void SetWaveStartAvailable(bool available)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || logger.sessionEnded || SessionId == null)
            return;

        if (available == logger.waveButtonAvailableAt.HasValue || logger.clockPaused)
            return;

        logger.AdvanceClock(Time.realtimeSinceStartupAsDouble);
        logger.waveButtonAvailableAt = available ? logger.unpausedSeconds : (double?)null;
    }

    private void LateUpdate()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (!eventBufferDirty || now < nextFlushAt)
            return;

        nextFlushAt = now + 1d;
        FlushEvents();
    }

    internal static void FlushPendingEvents()
    {
        Instance?.FlushEvents();
    }

    private void FlushEvents()
    {
        if (!eventBufferDirty || eventWriter == null)
            return;

        try
        {
            eventWriter.Flush();
            eventBufferDirty = false;
        }
        catch (IOException exception)
        {
            Debug.LogError("Không flush được telemetry event: " + exception.Message, this);
        }
    }

    private void CloseEventWriter()
    {
        try
        {
            eventWriter?.Dispose();
        }
        catch (IOException exception)
        {
            Debug.LogError("Không đóng được telemetry event log: " + exception.Message, this);
        }
        finally
        {
            eventWriter = null;
            eventBufferDirty = false;
        }
    }

    private void OnDestroy()
    {
        if (Instance != this)
            return;

        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneUnloaded -= HandleSceneUnloaded;
        EndSession("left", "left");
        Instance = null;
    }

    private void OnApplicationQuit()
    {
        EndSession("quit", "quit");
    }

    public static void RecordSegmentStart(int wave)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || logger.sessionEnded || SessionId == null || wave <= 0)
            return;

        if (logger.activeWave >= wave)
            return;
        if (logger.segmentOpen)
            logger.CloseSegment("unknown", false, "next_wave_before_close");

        logger.AdvanceClock(Time.realtimeSinceStartupAsDouble);
        logger.activeWave = wave;
        logger.segmentLeaks = default;
        logger.activeSegmentId = SegmentIdForWave(wave);
        logger.segmentOpen = true;
        logger.Record("segment_start", record =>
        {
            record.wave = wave;
            record.hasWave = true;
            record.appliedDifficulty = record.currentDifficulty;
            record.hasAppliedDifficulty = record.hasCurrentDifficulty;
        });
    }

    // Gọi tại callback nút sau khi yêu cầu bắt đầu wave được chấp nhận.
    public static void RecordWaveStartRequested()
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        TelemetryEventLogger logger = Instance;
        RecordInputActivity();
        logger.AdvanceClock(Time.realtimeSinceStartupAsDouble);
        double? availableAt = logger.waveButtonAvailableAt;
        logger.waveButtonAvailableAt = null;
        logger.Record("wave_start_requested", record =>
        {
            record.actionType = "wave_start";
            record.hasReactionLatency = availableAt.HasValue;
            if (availableAt.HasValue)
                record.reactionLatency = (float)Math.Max(0d, logger.unpausedSeconds - availableAt.Value);
        });
        UserActionRecorded?.Invoke(false);
    }

    public static void RecordEnemySpawn(EnemyType enemyType, int wave, Vector3 position)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("enemy_spawn", record =>
        {
            record.enemyType = enemyType.ToString();
            record.count = 1;
            record.hasCount = true;
            record.wave = wave;
            record.hasWave = true;
            record.positionBucket = MakePositionBucket(position);
        });
    }

    public static void RecordEnemyKill(EnemyType enemyType)
    {
        RecordEnemyKill(enemyType, null);
    }

    public static void RecordEnemyKill(EnemyType enemyType, string attackerType)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("enemy_kill", record =>
        {
            record.enemyType = enemyType.ToString();
            record.attackerType = attackerType;
        });
    }

    public static void RecordPlayerHit(int damage, int hpAfter)
    {
        WritePlayerHit(damage, hpAfter, null, null);
    }

    public static void RecordEnemyLeak(EnemyType enemyType, int damage, int hpLost, int hpAfter)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.sessionLeaks.Add(enemyType, hpLost);
        if (Instance.segmentOpen)
            Instance.segmentLeaks.Add(enemyType, hpLost);

        WritePlayerHit(damage, hpAfter, enemyType, hpLost);
    }

    private static void WritePlayerHit(int damage, int hpAfter, EnemyType? enemyType, int? hpLost)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("player_hit", record =>
        {
            record.segmentId = Instance.segmentOpen ? Instance.activeSegmentId : null;
            record.enemyType = enemyType?.ToString();
            record.damage = damage;
            record.hasDamage = true;
            record.hpLost = hpLost.GetValueOrDefault();
            record.hasHpLost = hpLost.HasValue;
            record.hp = hpAfter;
            record.hasHp = true;
            record.source = "enemy_leak";
        });
    }

    public static void RecordDeath()
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("death", record =>
        {
            record.reason = "core_hp_zero";
            record.hp = GameManager.Instance != null ? GameManager.Instance.Hp : 0;
            record.hasHp = true;
        });
        EndSession("lost", "lost");
    }

    public static void RecordTowerBuilt(TowerData towerData, Vector3 position)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("tower_build", record =>
        {
            record.objectType = towerData != null ? towerData.name : null;
            record.cost = towerData != null ? towerData.Cost : 0;
            record.hasCost = towerData != null;
            record.positionBucket = MakePositionBucket(position);
        });
        RecordInputActivity();
        UserActionRecorded?.Invoke(false);
    }

    public static void RecordTowerUpgrade(TowerData towerData, int level)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("tower_upgrade", record =>
        {
            record.objectType = towerData != null ? towerData.name : null;
            record.towerLevel = level;
            record.hasTowerLevel = true;
            record.cost = towerData != null ? towerData.UpgradeCost : 0;
            record.hasCost = towerData != null;
        });
        RecordInputActivity();
        UserActionRecorded?.Invoke(false);
    }

    public static void RecordInvalidAction(string actionType, string reason, TowerData towerData = null)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        Instance.Record("invalid_action", record =>
        {
            record.actionType = actionType;
            record.reason = reason;
            record.objectType = towerData != null ? towerData.name : null;
            record.cost = towerData == null
                ? 0
                : (actionType == "tower_upgrade" ? towerData.UpgradeCost : towerData.Cost);
            record.hasCost = towerData != null;
        });
        RecordInputActivity();
        UserActionRecorded?.Invoke(true);
    }

    /// <summary>
    /// Optional hook for a future randomized/adaptive difficulty controller.
    /// The current prototype does not apply difficulty profiles.
    /// </summary>
    public static void RecordDifficultyApplied(
        int currentDifficulty,
        int candidateDifficulty,
        int appliedDifficulty,
        string policyMode,
        float propensity,
        int randomSeed,
        string candidateSetJson,
        bool safeCheckpoint,
        string controllerVersion,
        string difficultyVectorJson,
        string difficultyMaskJson,
        string modelVersion = null)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || !logger.segmentOpen)
            return;

        RecordDifficultyAppliedForWave(logger.activeWave, currentDifficulty, candidateDifficulty,
            appliedDifficulty, policyMode, propensity, randomSeed, candidateSetJson, safeCheckpoint,
            controllerVersion, difficultyVectorJson, difficultyMaskJson, modelVersion);
    }

    // Gọi sau khi Difficulty Manager áp dụng profile và trước khi spawn quái.
    public static void RecordDifficultyAppliedForWave(
        int wave,
        int? currentDifficulty,
        int? candidateDifficulty,
        int appliedDifficulty,
        string policyMode,
        float? propensity,
        int? randomSeed,
        string candidateSetJson,
        bool safeCheckpoint,
        string controllerVersion,
        string difficultyVectorJson,
        string difficultyMaskJson,
        string modelVersion = null)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || logger.sessionEnded || SessionId == null || wave <= 0)
            return;

        if ((logger.segmentOpen && logger.activeWave != wave) ||
            (logger.lastDifficultyWave != 0 && wave <= logger.lastDifficultyWave) ||
            (!logger.segmentOpen && wave <= logger.activeWave))
        {
            Debug.LogWarning("Difficulty decision không khớp ranh giới wave: " + wave, logger);
            return;
        }

        if (propensity.HasValue && !(propensity.Value > 0f && propensity.Value <= 1f))
        {
            Debug.LogWarning("Propensity phải nằm trong khoảng (0, 1].", logger);
            propensity = null;
        }

        logger.currentDifficulty = appliedDifficulty;
        if (!string.IsNullOrEmpty(policyMode))
            logger.policyMode = policyMode;
        logger.lastDifficultyWave = wave;
        logger.lastDecisionId = Guid.NewGuid().ToString("N");
        logger.Record("difficulty_applied", record =>
        {
            record.segmentId = SegmentIdForWave(wave);
            record.wave = wave;
            record.hasWave = true;
            record.decisionTime = record.elapsedRealSeconds;
            record.hasDecisionTime = true;
            record.currentDifficulty = currentDifficulty.GetValueOrDefault();
            record.hasCurrentDifficulty = currentDifficulty.HasValue;
            record.candidateDifficulty = candidateDifficulty.GetValueOrDefault();
            record.hasCandidateDifficulty = candidateDifficulty.HasValue;
            record.appliedDifficulty = appliedDifficulty;
            record.hasAppliedDifficulty = true;
            record.propensity = propensity.GetValueOrDefault();
            record.hasPropensity = propensity.HasValue;
            record.randomSeed = randomSeed.GetValueOrDefault();
            record.hasRandomSeed = randomSeed.HasValue;
            record.candidateSetJson = candidateSetJson;
            record.safeCheckpoint = safeCheckpoint;
            record.hasSafeCheckpoint = true;
            record.controllerVersion = controllerVersion;
            record.modelVersion = modelVersion;
            record.decisionId = logger.lastDecisionId;
            record.difficultyVectorJson = difficultyVectorJson;
            record.difficultyMaskJson = difficultyMaskJson;
        });
    }

    public static void RecordWaveCompleted(int wave)
    {
        if (Instance == null || Instance.sessionEnded || SessionId == null)
            return;

        if (!Instance.segmentOpen || Instance.activeWave != wave)
        {
            Debug.LogWarning("Bỏ qua wave completion vì thiếu segment_start khớp: " + wave, Instance);
            return;
        }

        Instance.completedWaves++;
        Instance.CloseSegment("won", false, "wave_completed");
    }

    public static void EndSession(string reason, string outcomeRaw = null)
    {
        TelemetryEventLogger logger = Instance;
        if (logger == null || logger.sessionEnded || SessionId == null)
            return;

        string outcome = outcomeRaw ?? reason;
        if (logger.segmentOpen)
        {
            if (outcome == "won")
                logger.completedWaves++;
            logger.CloseSegment(outcome, true, reason);
        }

        logger.AdvanceClock(Time.realtimeSinceStartupAsDouble);
        logger.sessionEnding = true;
        logger.waveButtonAvailableAt = null;
        if (outcome == "quit" || outcome == "crash" || outcome == "disconnect")
        {
            logger.Record(outcome, record =>
            {
                record.reason = reason;
                record.outcomeRaw = outcome;
            });
        }

        logger.Record("session_end", record =>
        {
            record.reason = reason;
            record.outcomeRaw = outcome;
            logger.sessionLeaks.WriteTo(record);
        });
        logger.sessionEnded = true;
        logger.FlushEvents();
        logger.CloseEventWriter();
    }

    private void CloseSegment(string outcomeRaw, bool terminal, string reason)
    {
        if (!segmentOpen || sessionEnded)
            return;

        AdvanceClock(Time.realtimeSinceStartupAsDouble);
        if (outcomeRaw == "won" || outcomeRaw == "lost")
        {
            Record(outcomeRaw == "won" ? "objective_success" : "objective_failure", record =>
            {
                record.outcomeRaw = outcomeRaw;
                record.terminal = terminal;
                record.hasTerminal = true;
            });
        }

        Record("segment_end", record =>
        {
            record.outcomeRaw = outcomeRaw;
            record.terminal = terminal;
            record.hasTerminal = true;
            record.reason = reason;
            segmentLeaks.WriteTo(record);
            record.appliedDifficulty = record.currentDifficulty;
            record.hasAppliedDifficulty = record.hasCurrentDifficulty;
        });
        segmentOpen = false;
        activeSegmentId = null;
    }

    private static string SegmentIdForWave(int wave)
    {
        return string.Format("wave-{0:00}", wave);
    }

    private static string MakePositionBucket(Vector3 position)
    {
        // Coarse spatial bucket only; do not log precise world coordinates.
        int x = Mathf.FloorToInt(position.x / 2f);
        int y = Mathf.FloorToInt(position.y / 2f);
        return string.Format("x{0}_y{1}", x, y);
    }

    private void Record(string eventType, Action<EventRecord> populate = null)
    {
        if (eventWriter == null || sessionEnded)
            return;

        double now = Time.realtimeSinceStartupAsDouble;
        AdvanceClock(now);
        EventRecord record = new EventRecord
        {
            schemaVersion = SchemaVersion,
            eventId = Guid.NewGuid().ToString("N"),
            eventType = eventType,
            sessionId = SessionId,
            playerIdHash = playerIdHash,
            runId = SessionId,
            matchId = SessionId,
            mapId = currentMapId,
            patchId = patchId,
            clientBuild = Application.version,
            deviceClass = SystemInfo.deviceType.ToString().ToLowerInvariant(),
            recordedAtUtc = UtcAt(now).ToString("O"),
            elapsedRealSeconds = (float)(now - startedAtReal),
            phase = Phase,
            gameSpeed = gameSpeed,
            combatRealSeconds = (float)combatRealSeconds,
            segmentId = activeSegmentId,
            objectiveId = DefaultObjectiveId,
            policyMode = policyMode,
            currentDifficulty = currentDifficulty.GetValueOrDefault(),
            hasCurrentDifficulty = currentDifficulty.HasValue,
            decisionId = segmentOpen && lastDifficultyWave == activeWave ? lastDecisionId : null
        };

        populate?.Invoke(record);

        try
        {
            string line = SerializeEventRecordWithNulls(record);
            eventWriter.WriteLine(line);
            eventBufferDirty = true;
        }
        catch (Exception exception)
        {
            Debug.LogError("Không ghi được telemetry event: " + exception.Message, this);
        }
    }

    private static string SerializeEventRecordWithNulls(EventRecord record)
    {
        string json = JsonUtility.ToJson(record, false);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.playerIdHash), string.IsNullOrEmpty(record.playerIdHash));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.patchId), string.IsNullOrEmpty(record.patchId));

        json = SetJsonNullWhenMissing(json, nameof(EventRecord.segmentId), string.IsNullOrEmpty(record.segmentId));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.reason), string.IsNullOrEmpty(record.reason));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.source), string.IsNullOrEmpty(record.source));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.outcomeRaw), string.IsNullOrEmpty(record.outcomeRaw));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.enemyType), string.IsNullOrEmpty(record.enemyType));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.attackerType), string.IsNullOrEmpty(record.attackerType));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.actionType), string.IsNullOrEmpty(record.actionType));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.objectType), string.IsNullOrEmpty(record.objectType));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.policyMode), string.IsNullOrEmpty(record.policyMode));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.controllerVersion), string.IsNullOrEmpty(record.controllerVersion));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.modelVersion), string.IsNullOrEmpty(record.modelVersion));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.decisionId), string.IsNullOrEmpty(record.decisionId));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.difficultyVectorJson), string.IsNullOrEmpty(record.difficultyVectorJson));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.difficultyMaskJson), string.IsNullOrEmpty(record.difficultyMaskJson));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.positionBucket), string.IsNullOrEmpty(record.positionBucket));
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.candidateSetJson), string.IsNullOrEmpty(record.candidateSetJson));

        json = SetJsonNullWhenMissing(json, nameof(EventRecord.decisionTime), !record.hasDecisionTime);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.wave), !record.hasWave);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.count), !record.hasCount);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.hp), !record.hasHp);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.hpMax), !record.hasHpMax);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.damage), !record.hasDamage);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.reactionLatency), !record.hasReactionLatency);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.hpLost), !record.hasHpLost);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.enemiesLeaked), !record.hasLeakTotals);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.enemiesLeakedGreen), !record.hasLeakTotals);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.enemiesLeakedBlue), !record.hasLeakTotals);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.enemiesLeakedRed), !record.hasLeakTotals);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.enemiesLeakedBoss), !record.hasLeakTotals);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.gold), !record.hasGold);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.goldDelta), !record.hasGoldDelta);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.cost), !record.hasCost);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.towerLevel), !record.hasTowerLevel);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.currentDifficulty), !record.hasCurrentDifficulty);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.candidateDifficulty), !record.hasCandidateDifficulty);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.appliedDifficulty), !record.hasAppliedDifficulty);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.randomSeed), !record.hasRandomSeed);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.propensity), !record.hasPropensity);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.safeCheckpoint), !record.hasSafeCheckpoint);
        json = SetJsonNullWhenMissing(json, nameof(EventRecord.terminal), !record.hasTerminal);
        return json;
    }

    private static string SetJsonNullWhenMissing(string json, string fieldName, bool missing)
    {
        if (!missing)
            return json;

        string key = "\"" + fieldName + "\"";
        int keyIndex = json.IndexOf(key, StringComparison.Ordinal);
        while (keyIndex >= 0)
        {
            int previous = keyIndex - 1;
            while (previous >= 0 && char.IsWhiteSpace(json[previous]))
                previous--;
            if (previous >= 0 && (json[previous] == '{' || json[previous] == ','))
                break;
            keyIndex = json.IndexOf(key, keyIndex + key.Length, StringComparison.Ordinal);
        }
        if (keyIndex < 0)
        {
            int objectEnd = json.LastIndexOf('}');
            if (objectEnd < 0)
                return json;
            int previous = objectEnd - 1;
            while (previous >= 0 && char.IsWhiteSpace(json[previous]))
                previous--;
            string separator = previous >= 0 && json[previous] == '{' ? string.Empty : ",";
            return json.Insert(objectEnd, separator + key + ":null");
        }

        int valueStart = json.IndexOf(':', keyIndex + key.Length);
        if (valueStart < 0)
            return json;

        valueStart++;
        while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
            valueStart++;

        int valueEnd = valueStart;
        if (valueStart < json.Length && json[valueStart] == '"')
        {
            valueEnd++;
            bool escaped = false;
            while (valueEnd < json.Length)
            {
                char c = json[valueEnd++];
                if (escaped)
                    escaped = false;
                else if (c == '\\')
                    escaped = true;
                else if (c == '"')
                    break;
            }
        }
        else
        {
            while (valueEnd < json.Length && json[valueEnd] != ',' && json[valueEnd] != '}' && json[valueEnd] != ']')
                valueEnd++;
            while (valueEnd > valueStart && char.IsWhiteSpace(json[valueEnd - 1]))
                valueEnd--;
        }

        return json.Substring(0, valueStart) + "null" + json.Substring(valueEnd);
    }
}
