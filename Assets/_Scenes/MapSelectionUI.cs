using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public static class MapProgressManager
{
    private const string CompletedPrefix = "MAP_COMPLETED_";
    private static readonly string[] MapOrder = { "Map1", "Map2", "Map3" };

    // Đánh dấu 1 map đã hoàn thành (gọi khi thắng màn)
    public static void MarkMapCompleted(string mapName)
    {
        if (string.IsNullOrEmpty(mapName))
            return;

        PlayerPrefs.SetInt(CompletedPrefix + mapName, 1);
        PlayerPrefs.Save();
    }

    public static bool IsMapCompleted(string mapName)
    {
        if (string.IsNullOrEmpty(mapName))
            return false;

        return PlayerPrefs.GetInt(CompletedPrefix + mapName, 0) == 1;
    }

    // Map đầu tiên luôn mở; các map sau mở khi map đứng trước đã hoàn thành
    public static bool IsMapUnlocked(string mapName)
    {
        int index = System.Array.IndexOf(MapOrder, mapName);
        if (index <= 0)
            return true;

        string previousMap = MapOrder[index - 1];
        return IsMapCompleted(previousMap);
    }

    // Lấy tên map tiếp theo sau map hiện tại (trả về null nếu đã hết Map3)
    public static string GetNextMapName(string currentMapName)
    {
        int index = System.Array.IndexOf(MapOrder, currentMapName);
        if (index < 0 || index + 1 >= MapOrder.Length)
            return null;

        return MapOrder[index + 1];
    }

    // Gọi khi muốn xóa dữ liệu để test lại từ đầu
    public static void ResetAllProgress()
    {
        foreach (string map in MapOrder)
        {
            PlayerPrefs.DeleteKey(CompletedPrefix + map);
        }
        PlayerPrefs.Save();
    }
}

public class MapSelectionUI : MonoBehaviour
{
    [Header("Nút chọn 3 Map")]
    [SerializeField] private Button map1Button;
    [SerializeField] private Button map2Button;
    [SerializeField] private Button map3Button;

    [Header("Text trạng thái của từng Map")]
    [SerializeField] private TMP_Text map1StatusText;
    [SerializeField] private TMP_Text map2StatusText;
    [SerializeField] private TMP_Text map3StatusText;

    [Header("Icon dấu tích đã qua màn (tùy chọn)")]
    [SerializeField] private GameObject map1ClearedBadge;
    [SerializeField] private GameObject map2ClearedBadge;
    [SerializeField] private GameObject map3ClearedBadge;

    [Header("Tên Scene chọn độ khó")]
    [SerializeField] private string difficultySceneName = "Difficult mode";

    private void Awake()
    {
        if (map1Button != null)
            map1Button.onClick.AddListener(() => OnSelectMap("Map1"));

        if (map2Button != null)
            map2Button.onClick.AddListener(() => OnSelectMap("Map2"));

        if (map3Button != null)
            map3Button.onClick.AddListener(() => OnSelectMap("Map3"));
    }

    private void OnEnable()
    {
        RefreshMapButtons();
    }

    public void RefreshMapButtons()
    {
        SetupSingleMapButton("Map1", map1Button, map1StatusText, map1ClearedBadge);
        SetupSingleMapButton("Map2", map2Button, map2StatusText, map2ClearedBadge);
        SetupSingleMapButton("Map3", map3Button, map3StatusText, map3ClearedBadge);
    }

    private void SetupSingleMapButton(string mapName, Button btn, TMP_Text statusText, GameObject clearedBadge)
    {
        bool unlocked = MapProgressManager.IsMapUnlocked(mapName);
        bool completed = MapProgressManager.IsMapCompleted(mapName);

        if (btn != null)
            btn.interactable = unlocked;

        if (clearedBadge != null)
            clearedBadge.SetActive(completed);

        if (statusText != null)
        {
            if (completed)
                statusText.text = "Đã hoàn thành";
            else if (unlocked)
                statusText.text = "Sẵn sàng";
            else
                statusText.text = "Đã khóa";
        }
    }

    public void OnSelectMap(string mapSceneName)
    {
        if (!MapProgressManager.IsMapUnlocked(mapSceneName))
            return;

        mode.SelectedMapName = mapSceneName;
        SceneManager.LoadScene(difficultySceneName);
    }

    public void BackToMainMenu()
    {
        SceneManager.LoadScene("Main Menu");
    }
}
