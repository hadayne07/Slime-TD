using UnityEngine;

public class MainMenu : MonoBehaviour
{
    private RectTransform mapMenu;

    public void StartNewGame()
    {
        if (mapMenu == null)
        {
            mapMenu = CampaignMenuUI.CreateMapMenu((RectTransform)transform,
                map => CampaignProgress.TryLoadMap(map),
                () => mapMenu.gameObject.SetActive(false));
        }

        mapMenu.gameObject.SetActive(true);
    }

    public void QuitTheGame()
    {
        Application.Quit();
    }
}
