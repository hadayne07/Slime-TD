using System;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class CampaignProgress
{
    public const int LastMap = 3;

    private const string CompletedMapsKey = "campaign.completedMaps";

    public static int CompletedMaps =>
        Mathf.Clamp(PlayerPrefs.GetInt(CompletedMapsKey, 0), 0, LastMap);

    public static bool IsUnlocked(int mapNumber) =>
        mapNumber >= 1 && mapNumber <= LastMap && mapNumber <= CompletedMaps + 1;

    public static int GetMapNumber(string sceneName)
    {
        for (int map = 1; map <= LastMap; map++)
        {
            if (string.Equals(sceneName, GetSceneName(map), StringComparison.Ordinal))
                return map;
        }

        return 0;
    }

    public static void RecordWin(int mapNumber)
    {
        if (!IsUnlocked(mapNumber) || mapNumber <= CompletedMaps)
            return;

        PlayerPrefs.SetInt(CompletedMapsKey, mapNumber);
        PlayerPrefs.Save();
    }

    public static bool TryLoadMap(int mapNumber)
    {
        if (!IsUnlocked(mapNumber))
            return false;

        string sceneName = GetSceneName(mapNumber);
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"{sceneName} is missing from the build scene list.");
            return false;
        }

        Time.timeScale = 1f;
        SceneManager.LoadScene(sceneName);
        return true;
    }

    private static string GetSceneName(int mapNumber) => $"Map{mapNumber}";
}
