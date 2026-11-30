using UnityEngine;
using UnityEngine.SceneManagement;

public class MainMenuController : MonoBehaviour
{
    public void OpenMapSelection()
    {
        SceneManager.LoadScene("MapSelectionUI");
    }

    public void QuitGame()
    {
        Application.Quit();
    }
}
