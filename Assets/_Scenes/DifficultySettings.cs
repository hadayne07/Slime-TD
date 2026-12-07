using UnityEngine;

public enum DifficultyLevel
{
    Easy = 1,
    Normal = 2,
    Hard = 3
}

public static class DifficultySettings
{
    private const string SelectedDifficultyKey = "settings.selectedDifficulty";

    public static DifficultyLevel SelectedLevel
    {
        get => (DifficultyLevel)Mathf.Clamp(
            PlayerPrefs.GetInt(SelectedDifficultyKey, (int)DifficultyLevel.Normal),
            (int)DifficultyLevel.Easy, (int)DifficultyLevel.Hard);
        set
        {
            if (value < DifficultyLevel.Easy || value > DifficultyLevel.Hard || value == SelectedLevel)
                return;

            PlayerPrefs.SetInt(SelectedDifficultyKey, (int)value);
            PlayerPrefs.Save();
        }
    }
}
