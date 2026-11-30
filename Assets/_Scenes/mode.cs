using UnityEngine;
using UnityEngine.SceneManagement;

public enum DifficultyMode
{
    Easy = 0,
    Medium = 1,
    Hard = 2
}

public struct DifficultyMultipliers
{
    public float hpMultiplier;
    public float speedMultiplier;
    public float spawnIntervalMultiplier;
    public float goldMultiplier;
}

public static class DifficultyConfig
{
    public static DifficultyMode CurrentMode { get; private set; } = DifficultyMode.Easy;

    public static void SetDifficulty(DifficultyMode mode)
    {
        CurrentMode = mode;
    }

    public static DifficultyMultipliers GetMultipliers(DifficultyMode mode)
    {
        switch (mode)
        {
            case DifficultyMode.Medium:
                return new DifficultyMultipliers
                {
                    hpMultiplier = 1.4f,
                    speedMultiplier = 1.12f,
                    spawnIntervalMultiplier = 0.82f,
                    goldMultiplier = 1.1f
                };

            case DifficultyMode.Hard:
                return new DifficultyMultipliers
                {
                    hpMultiplier = 2.1f,
                    speedMultiplier = 1.25f,
                    spawnIntervalMultiplier = 0.65f,
                    goldMultiplier = 1.25f
                };

            case DifficultyMode.Easy:
            default:
                return new DifficultyMultipliers
                {
                    hpMultiplier = 1.0f,
                    speedMultiplier = 1.0f,
                    spawnIntervalMultiplier = 1.0f,
                    goldMultiplier = 1.0f
                };
        }
    }

    public static DifficultyMultipliers CurrentMultipliers => GetMultipliers(CurrentMode);
}

public class mode : MonoBehaviour
{
    public static string SelectedMapName = "Map1";

    public static void OpenDifficultyForMap(string mapSceneName)
    {
        SelectedMapName = mapSceneName;
        SceneManager.LoadScene("Difficult mode");
    }

    public void ChooseEasy()
    {
        DifficultyConfig.SetDifficulty(DifficultyMode.Easy);
        LoadSelectedMap();
    }

    public void ChooseMedium()
    {
        DifficultyConfig.SetDifficulty(DifficultyMode.Medium);
        LoadSelectedMap();
    }

    public void ChooseHard()
    {
        DifficultyConfig.SetDifficulty(DifficultyMode.Hard);
        LoadSelectedMap();
    }

    private void LoadSelectedMap()
    {
        string targetScene = string.IsNullOrEmpty(SelectedMapName) ? "Map1" : SelectedMapName;
        SceneManager.LoadScene(targetScene);
    }

    public void SelectMap1() { SelectedMapName = "Map1"; }
    public void SelectMap2() { SelectedMapName = "Map2"; }
    public void SelectMap3() { SelectedMapName = "Map3"; }

    public void BackToMainMenu()
    {
        SceneManager.LoadScene("Main Menu");
    }
}