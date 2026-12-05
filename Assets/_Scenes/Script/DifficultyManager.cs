using UnityEngine;

public class DifficultyManager : MonoBehaviour
{
    public static DifficultyManager Instance { get; private set; }

    [SerializeField] private GameDifficulty currentDifficulty = GameDifficulty.Easy;

    public GameDifficulty CurrentDifficulty => currentDifficulty;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    public void SetDifficulty(GameDifficulty difficulty)
    {
        currentDifficulty = difficulty;
    }

    
    public float GetHpMultiplier()
    {
        switch (currentDifficulty)
        {
            case GameDifficulty.Easy:
                return 0.7f;
            case GameDifficulty.Medium:
                return 1.0f;
            case GameDifficulty.Hard:
                return 1.5f;
            default:
                return 1.0f;
        }
    }

    
    public float GetSpeedMultiplier()
    {
        switch (currentDifficulty)
        {
            case GameDifficulty.Easy:
                return 0.85f;
            case GameDifficulty.Medium:
                return 1.0f;
            case GameDifficulty.Hard:
                return 1.3f;
            default:
                return 1.0f;
        }
    }

    
    public float GetEffectMultiplier()
    {
        switch (currentDifficulty)
        {
            case GameDifficulty.Easy:
                return 0.7f;
            case GameDifficulty.Medium:
            case GameDifficulty.Hard:
            default:
                return 1.0f;
        }
    }

    public bool IsComboEnabled()
    {
        return currentDifficulty == GameDifficulty.Medium || currentDifficulty == GameDifficulty.Hard;
    }

    public bool IsHardComboEnabled()
    {
        return currentDifficulty == GameDifficulty.Hard;
    }
}