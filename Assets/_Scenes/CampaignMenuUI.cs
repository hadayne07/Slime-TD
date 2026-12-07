using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

internal static class CampaignMenuUI
{
    private static readonly Color Surface = new Color32(23, 34, 49, 255);
    private static readonly Color Card = new Color32(48, 67, 84, 255);
    private static readonly Color Accent = new Color32(37, 110, 91, 255);
    private static readonly Color Muted = new Color32(191, 211, 221, 255);

    public static RectTransform CreateMapMenu(RectTransform parent, Action<int> play, UnityAction close)
    {
        RectTransform overlay = CreatePanel(parent, "MapSelection", new Rect(0, 0, 1, 1),
            new Color32(11, 16, 27, 240));
        RectTransform window = CreatePanel(overlay, "MapSelectionWindow", new Rect(0.12f, 0.12f, 0.76f, 0.76f), Surface);
        AddText(window, "Title", "Select a map", new Rect(0.08f, 0.78f, 0.84f, 0.17f), 44, Color.white);

        for (int map = 1; map <= CampaignProgress.LastMap; map++)
        {
            int mapNumber = map;
            bool unlocked = CampaignProgress.IsUnlocked(map);
            string state = map <= CampaignProgress.CompletedMaps ? "Completed" : unlocked ? "Play" : "Locked";
            var button = AddButton(window, $"Map{map}", $"Map {map}\n{state}",
                new Rect(0.08f + (map - 1) * 0.29f, 0.49f, 0.26f, 0.25f),
                unlocked ? Accent : Card, () => play(mapNumber));
            button.interactable = unlocked;
        }

        AddDifficultyControls(window, new Rect(0.08f, 0.20f, 0.84f, 0.25f));
        AddButton(window, "Back", "Back", new Rect(0.35f, 0.05f, 0.30f, 0.11f), Card, close);
        return overlay;
    }

    public static GameObject CreatePauseDifficulty(RectTransform canvas)
    {
        RectTransform section = CreatePanel(canvas, "PauseDifficulty", new Rect(0.21f, 0.04f, 0.58f, 0.20f), Surface);
        AddDifficultyControls(section, new Rect(0.06f, 0.10f, 0.88f, 0.82f));
        section.gameObject.SetActive(false);
        return section.gameObject;
    }

    public static void ShowMapResult(RectTransform overlay, int map, UnityAction menu, UnityAction replay)
    {
        foreach (Transform child in overlay)
            child.gameObject.SetActive(false);

        SetBounds(overlay, new Rect(0, 0, 1, 1));
        overlay.SetAsLastSibling();

        bool finalMap = map == CampaignProgress.LastMap && CampaignProgress.CompletedMaps == CampaignProgress.LastMap;
        bool hasNextMap = map < CampaignProgress.LastMap && CampaignProgress.IsUnlocked(map + 1);
        RectTransform window = CreatePanel(overlay, "MapResult", new Rect(0.20f, 0.23f, 0.60f, 0.54f), Surface);
        AddText(window, "Title", finalMap ? "YOU WIN!" : $"Map {map} cleared",
            new Rect(0.08f, 0.68f, 0.84f, 0.23f), 52, Color.white);
        if (finalMap || hasNextMap)
        {
            AddText(window, "Status", finalMap ? "All maps cleared" : $"Map {map + 1} is available",
                new Rect(0.08f, 0.53f, 0.84f, 0.12f), 28, Muted);
        }

        if (hasNextMap)
        {
            AddButton(window, "NextMap", $"Play Map {map + 1}", new Rect(0.14f, 0.32f, 0.72f, 0.16f), Accent,
                () => CampaignProgress.TryLoadMap(map + 1));
        }

        AddButton(window, "Replay", "Replay", new Rect(0.14f, 0.10f, 0.34f, 0.16f), Card, replay);
        AddButton(window, "MainMenu", "Main menu", new Rect(0.52f, 0.10f, 0.34f, 0.16f), Card, menu);
    }

    private static void AddDifficultyControls(RectTransform parent, Rect bounds)
    {
        RectTransform section = CreateArea(parent, "Difficulty", bounds);
        AddText(section, "Heading", "Difficulty", new Rect(0, 0.54f, 1, 0.40f), 28, Muted);
        var levels = new[] { DifficultyLevel.Easy, DifficultyLevel.Normal, DifficultyLevel.Hard };
        var buttons = new UnityEngine.UI.Button[levels.Length];

        for (int index = 0; index < levels.Length; index++)
        {
            DifficultyLevel level = levels[index];
            buttons[index] = AddButton(section, level.ToString(), level.ToString(),
                new Rect(index * 0.34f, 0.04f, 0.32f, 0.43f), Card, () =>
                {
                    DifficultySettings.SelectedLevel = level;
                    RefreshSelection();
                });
        }

        RefreshSelection();

        void RefreshSelection()
        {
            DifficultyLevel selected = DifficultySettings.SelectedLevel;
            for (int index = 0; index < buttons.Length; index++)
            {
                bool isSelected = levels[index] == selected;
                buttons[index].image.color = isSelected ? Accent : Card;
                buttons[index].GetComponentInChildren<TextMeshProUGUI>(true).fontStyle =
                    isSelected ? FontStyles.Bold : FontStyles.Normal;
            }
        }
    }

    private static UnityEngine.UI.Button AddButton(
        RectTransform parent, string name, string caption, Rect bounds, Color color, UnityAction onClick)
    {
        RectTransform area = CreatePanel(parent, name, bounds, color);
        var button = area.gameObject.AddComponent<UnityEngine.UI.Button>();
        button.targetGraphic = area.GetComponent<UnityEngine.UI.Image>();
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color32(222, 242, 231, 255);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color32(173, 203, 194, 255);
        colors.disabledColor = new Color32(157, 173, 182, 255);
        button.colors = colors;
        button.onClick.AddListener(onClick);
        AddText(area, "Label", caption, new Rect(0.06f, 0.10f, 0.88f, 0.80f), 28, Color.white);
        return button;
    }

    private static void AddText(RectTransform parent, string name, string value, Rect bounds, float size, Color color)
    {
        var text = CreateArea(parent, name, bounds).gameObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.enableAutoSizing = true;
        text.fontSizeMin = 12;
        text.fontSizeMax = size;
        text.raycastTarget = false;
    }

    private static RectTransform CreatePanel(RectTransform parent, string name, Rect bounds, Color color)
    {
        RectTransform rect = CreateArea(parent, name, bounds);
        rect.gameObject.AddComponent<UnityEngine.UI.Image>().color = color;
        return rect;
    }

    private static RectTransform CreateArea(RectTransform parent, string name, Rect bounds)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.gameObject.layer = parent.gameObject.layer;
        rect.SetParent(parent, false);
        SetBounds(rect, bounds);
        return rect;
    }

    private static void SetBounds(RectTransform rect, Rect bounds)
    {
        rect.anchorMin = bounds.min;
        rect.anchorMax = bounds.max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
