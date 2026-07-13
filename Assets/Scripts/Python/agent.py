using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement; // ADICIONADO para checar a cena atual

public enum GameState { FreeRoam, Dialog, Battle };
public class GameController : MonoBehaviour
{
    [SerializeField] List<GameObject> dialogBoxPrefabs; 
    public static GameController Instance { get; private set; }
    [SerializeField] PlayerController playerController;
    private GameObject currentDialogBox;

    public GameObject mainMenu;
    public GameObject battleUI;

    GameState state;

    // Guardamos se estamos na simulação para ignorar a lógica padrão do GameController
    private bool isSimulationScene = false;

    private void Awake()
    {
        if (SceneManager.GetActiveScene().name == "SimulationScene")
        {
            isSimulationScene = true;
            Debug.Log("[GameController] Modo Simulação Ativo. Ignorando fluxo de Menu/Persistência.");
        }

        // Se for simulação, NÃO queremos que o GameController persista para não atrapalhar
        if (isSimulationScene)
        {
            Instance = this;
            return; 
        }

        // Configura o singleton normal para o jogo real
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject); 
    }

    private void Start()
    {
        // Se for simulação, cancela a inicialização do menu e dos eventos de diálogo
        if (isSimulationScene)
        {
            state = GameState.Battle; // Força o estado para Battle
            if (mainMenu != null) mainMenu.SetActive(false);
            return;
        }

        mainMenu.SetActive(true);

        DialogManager.Instance.OnShowDialog += () =>
        {
            state = GameState.Dialog;
        };

        DialogManager.Instance.OnHideDialog += () =>
        {
            if (state == GameState.Dialog)
                state = GameState.FreeRoam;
        };
    }

    private void Update()
    {
        // Se for simulação, o Update do GameController não deve fazer absolutamente nada
        if (isSimulationScene) return;

        if (state == GameState.FreeRoam)
        {
            playerController.HandleUpdate();
        }
        else if (state == GameState.Dialog)
        {
            DialogManager.Instance.HandleUpdate();
        }
        else if (state == GameState.Battle)
        {
            // BattleSystem.Instance.HandleUpdate();
        }
    }

    // ... (o restante dos métodos abaixo permanece exatamente igual) ...
    public void StartBattle()
    {
        state = GameState.Battle;
        BattleSystem.Instance.StartBattle();
    }

    public void EndBattle()
    {
        state = GameState.FreeRoam;
    }

    public void LoadDialogBox(int dialogIndex)
    {
        if (currentDialogBox != null)
        {
            Destroy(currentDialogBox); 
        }

        currentDialogBox = DialogManager.Instance.CreateDialogBox(dialogBoxPrefabs[dialogIndex]);
        DialogManager.Instance.SetDialogBox(currentDialogBox);
    }

    public void ChangeState(GameState newState)
    {
        state = newState;
    }

    public void SetPlayerCanMove(bool canMove)
    {
        if (playerController != null) // Prevenção de NullReference na simulação
            playerController.SetCanMove(canMove);
    }

    public void StartCutscene()
    {
        SetPlayerCanMove(false); 
        ChangeState(GameState.Dialog); 
    }

    public void EndCutscene()
    {
        SetPlayerCanMove(true); 
        ChangeState(GameState.FreeRoam); 
    }
}