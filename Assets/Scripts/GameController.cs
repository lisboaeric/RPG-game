using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum GameState { FreeRoam, Dialog, Battle };
public class GameController : MonoBehaviour
{
    [SerializeField] List<GameObject> dialogBoxPrefabs; // Lista de Prefabs de DialogBoxes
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

        if (isSimulationScene)
        {
            Instance = this;
            return;
        }

        // Configura o singleton
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject); // O objeto persiste entre cenas
    }

    private void Start()
    {
        if (isSimulationScene)
        {
            state = GameState.Battle;
            if (mainMenu != null) mainMenu.SetActive(false);
            return;
        }

        if (mainMenu != null) mainMenu.SetActive(true);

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
            Destroy(currentDialogBox); // Remove o DialogBox anterior
        }

        // Instancia o DialogBox com base no índice
        currentDialogBox = DialogManager.Instance.CreateDialogBox(dialogBoxPrefabs[dialogIndex]);
        
        // Passa a referência para o DialogManager
        DialogManager.Instance.SetDialogBox(currentDialogBox);
    }

    public void ChangeState(GameState newState)
    {
        state = newState;
    }

    public void SetPlayerCanMove(bool canMove)
    {
        if (playerController != null)
            playerController.SetCanMove(canMove);
    }

    public void StartCutscene()
    {
        SetPlayerCanMove(false); // Desativa a movimentação do jogador
        ChangeState(GameState.Dialog); // Altera o estado para cutscene/dialog
    }

    public void EndCutscene()
    {
        SetPlayerCanMove(true); // Reativa a movimentação do jogador
        ChangeState(GameState.FreeRoam); // Altera o estado para exploração livre
    }
}
