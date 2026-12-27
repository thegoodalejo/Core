using UnityEngine;
using UnityEngine.UI;

public class LoginUIManager : MonoBehaviour
{
    public static LoginUIManager instance;

    public GameObject startMenu;
    public InputField usernameField;
    public InputField passwordField;
    public GameObject logIn;
    public GameObject dialogueBox;
    public Text text;

    private static string userName;


    private void Awake()
    {
        DontDestroyOnLoad(GameObject.Find("LoginManager"));
        if (instance == null)
        {
            instance = this;
        }
        else if (instance != this)
        {
            Debug.Log("Instance AUTH already exists, destroying object!");
            Destroy(this);
        }
    }

    public void ConnectToGame()
    {
        //startMenu.SetActive(false);
        usernameField.interactable = false;
        passwordField.interactable = false;
        LoginUIManager.instance.logIn.SetActive(false);
        SetUserName(usernameField.text);
        dialogueBox.SetActive(true);
        text.text = "Connecting to game ...";
        LoginClient.instance.ConnectToServer();
    }

    /// <summary>Vuelve a permitir el inicio de sesión y muestra el motivo.</summary>
    public void ShowLogin(string _message)
    {
        if (usernameField.interactable)
        {
            return; // Ya se mostró un motivo más concreto
        }
        text.text = _message;
        usernameField.interactable = true;
        passwordField.interactable = true;
        logIn.SetActive(true);
    }

    public void SendMeTrash()
    {
        LoginClientSend.TrashRequest();
    }

    public static void FindGame()
    {
        Debug.Log("QueueForRandomMatch");
        LoginClientSend.QueueForRandomMatch();
    }

    private static void SetUserName(string _userName)
    {
        userName = _userName;
    }

    public static string GetUserName()
    {
        return userName;
    }
}
