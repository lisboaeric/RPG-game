using System.IO;
using System.Collections;
using UnityEngine;

public class SimulationController : MonoBehaviour
{
    // ─────────────────────────────────────────────
    //  Configuração (Inspector)
    // ─────────────────────────────────────────────
    [Header("Caminhos dos arquivos de comunicação")]
    [Tooltip("Pasta onde os JSONs serão lidos/escritos. Aceita caminho relativo à raiz do projeto (ex: TCC_Sim) ou absoluto. Vazio usa Application.persistentDataPath")]
    [SerializeField] private string customFolder = "TCC_Sim";

    [Header("Configuração do episódio")]
    // Herói: dano real ao inimigo = 25 - 5 = 20 por golpe → precisa de 5 golpes para matar inimigo (100 HP)
    [SerializeField] private int heroHP    = 100;
    [SerializeField] private int heroAtk   = 25;
    [SerializeField] private int heroDef   = 7;
    [SerializeField] private int heroSpd   = 10;

    // Inimigo: Leve = 8 dmg (45 ATB) | Pesado = 33 dmg (150 ATB) | Defesa = 50 ATB
    // Velocidades iguais (10 vs 10): o uso estratégico do ATB decide a batalha
    [SerializeField] private int enemyHP   = 100;
    [SerializeField] private int enemyAtk  = 25;
    [SerializeField] private int enemyDef  = 5;
    [SerializeField] private int enemySpd  = 10;

    [Header("Comportamento do Herói (Simulação)")]
    [Tooltip("Aggressive = ataque normal | HeavyAttacker = golpes pesados/leves | DefensiveTactical = defende quando inimigo quase pronto | Mixed = varia por episódio")]
    [SerializeField] private HeroProfile heroProfile = HeroProfile.Mixed;

    [Header("Velocidade da simulação")]
    [Tooltip("Intervalo em segundos entre cada verificação de action.json. 0 = máxima velocidade.")]
    [SerializeField] private float pollInterval = 0f;

    // ─────────────────────────────────────────────
    //  Caminhos dos arquivos
    // ─────────────────────────────────────────────
    private string folderPath;
    private string actionFilePath;
    private string stateFilePath;
    private string readyFlagPath;
    private string resetFlagPath;

    // ─────────────────────────────────────────────
    //  Estado interno
    // ─────────────────────────────────────────────
    private bool isRunning  = false;
    private int  turnCount  = 0;
    private const int MAX_TURNS = 100; // limite de segurança por episódio

    // ─────────────────────────────────────────────
    //  Unity Lifecycle
    // ─────────────────────────────────────────────
    private void Awake()
    {
        if (string.IsNullOrWhiteSpace(customFolder))
        {
            folderPath = Application.persistentDataPath;
        }
        else if (Path.IsPathRooted(customFolder))
        {
            folderPath = customFolder;
        }
        else
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            folderPath = Path.Combine(projectRoot, customFolder);
        }

        Directory.CreateDirectory(folderPath);

        actionFilePath = Path.Combine(folderPath, "action.json");
        stateFilePath  = Path.Combine(folderPath, "state.json");
        readyFlagPath  = Path.Combine(folderPath, "ready.flag");
        resetFlagPath  = Path.Combine(folderPath, "reset.flag");

        CleanFiles();
    }

    private void Start()
    {
        if (BattleSystem.Instance == null)
        {
            Debug.LogError("[SimulationController] BattleSystem.Instance não encontrado!");
            return;
        }

        // Desativa todos os sistemas de exploração que não fazem parte da simulação
        DisableExplorationSystems();

        isRunning = true;
        StartCoroutine(SimulationLoop());
    }

    /// <summary>
    /// Desliga música, player e outros objetos de exploração que não devem
    /// existir na SimulationScene. Chamado uma única vez no Start().
    /// </summary>
    private void DisableExplorationSystems()
    {
        // 1. Para a música do MusicManager (persiste entre cenas via DontDestroyOnLoad)
        if (MusicManager.Instance != null)
        {
            MusicManager.Instance.StopMusic();
            Debug.Log("[SimulationController] MusicManager silenciado.");
        }

        // 2. Desativa o PlayerController:
        //    - Primeiro desacopla a câmera para ela não sumir junto com o Player
        //    - Depois desabilita só o componente (mantém o GameObject ativo para a câmera)
        PlayerController[] players = FindObjectsOfType<PlayerController>();
        foreach (PlayerController pc in players)
        {
            // Desacopla a Main Camera do Player para ela não ser desativada junto
            Camera cam = pc.GetComponentInChildren<Camera>();
            if (cam != null)
            {
                cam.transform.SetParent(null); // Câmera vira objeto raiz, independente do Player
                Debug.Log($"[SimulationController] Main Camera desacoplada do Player.");
            }

            // Desabilita apenas os componentes de movimentação, não o GameObject
            pc.enabled = false;

            Rigidbody2D rb = pc.GetComponent<Rigidbody2D>();
            if (rb != null) rb.simulated = false;

            Animator anim = pc.GetComponent<Animator>();
            if (anim != null) anim.enabled = false;

            // Esconde o sprite do player sem desativar o objeto
            SpriteRenderer sr = pc.GetComponent<SpriteRenderer>();
            if (sr != null) sr.enabled = false;

            Debug.Log($"[SimulationController] PlayerController '{pc.gameObject.name}' desativado (câmera preservada).");
        }

        // 3. Desativa objetos de exploração pelo nome (ajuste os nomes se necessário)
        string[] explorationObjectNames = { "LevelMove", "MainDoor", "SceneTransition", "NPCController", "PartyFollower" };
        foreach (string objName in explorationObjectNames)
        {
            GameObject obj = GameObject.Find(objName);
            if (obj != null)
            {
                obj.SetActive(false);
                Debug.Log($"[SimulationController] '{objName}' desativado.");
            }
        }
    }


    private void OnDisable()
    {
        isRunning = false;
        CleanFiles();
    }

    private void OnApplicationQuit()
    {
        isRunning = false;
        CleanFiles();
    }

    // ─────────────────────────────────────────────
    //  Loop Principal da Simulação
    // ─────────────────────────────────────────────
    private IEnumerator SimulationLoop()
    {
        Debug.Log($"[SimulationController] Simulação iniciada em: {folderPath}");

        // 1. Inicializa o primeiro episódio
        StartNewEpisode();

        while (isRunning)
        {
            // 2. Aguarda até que o agent Python tenha processado o ready.flag e gerado o action.json
            while (isRunning && (File.Exists(readyFlagPath) || !File.Exists(actionFilePath)))
            {
                if (pollInterval > 0f)
                    yield return new WaitForSeconds(pollInterval);
                else
                    yield return null;
            }

            if (!isRunning) yield break;

            // 3. Lê a ação decidida pelo agente Python
            int action = ReadAction();

            // Deleta o action.json consumido
            SafeDeleteFile(actionFilePath);

            // 4. Executa o passo da simulação no BattleSystem
            SimStepResult result = BattleSystem.Instance.Step(action);
            turnCount++;

            // Checa limite de segurança de turnos (timeout = derrota do agente)
            if (turnCount >= MAX_TURNS && !result.battleOver)
            {
                result.battleOver = true;
                result.playerWon  = true;
            }

            // 5. Escreve o novo estado
            WriteState(result, turnCount);

            // 6. Se o combate terminou, prepara o reset
            if (result.battleOver)
            {
                // Cria reset.flag para sinalizar ao Python que o episódio acabou
                SafeCreateFlag(resetFlagPath);
                SafeCreateFlag(readyFlagPath); // Notifica Python do estado final

                // Aguarda o Python consumir o estado final / reset
                while (isRunning && (File.Exists(readyFlagPath) || File.Exists(resetFlagPath)))
                {
                    if (pollInterval > 0f)
                        yield return new WaitForSeconds(pollInterval);
                    else
                        yield return null;
                }

                // Inicia um novo episódio no Unity
                turnCount = 0;
                StartNewEpisode();
            }
            else
            {
                // Notifica o agente Python que o estado atual está pronto
                SafeCreateFlag(readyFlagPath);
            }
        }
    }

    private void StartNewEpisode()
    {
        turnCount = 0;
        BattleSystem.Instance.InitSimulation(
            "Hero", heroHP, heroAtk, heroDef, heroSpd,
            "Enemy", enemyHP, enemyAtk, enemyDef, enemySpd,
            heroProfile
        );

        // Estado inicial (turno 0)
        SimStepResult initialResult = new SimStepResult
        {
            state       = BattleSystem.Instance.GetBattleState(),
            damageDone  = 0,
            damageTaken = 0,
            heroActed   = false,
            battleOver  = BattleSystem.Instance.IsSimulationBattleOver(),
            playerWon   = BattleSystem.Instance.PlayerWon()
        };

        WriteState(initialResult, turnCount);
        SafeCreateFlag(readyFlagPath);
    }

    // ─────────────────────────────────────────────
    //  I/O de Arquivos Auxiliares
    // ─────────────────────────────────────────────
    private int ReadAction()
    {
        try
        {
            if (File.Exists(actionFilePath))
            {
                string json = File.ReadAllText(actionFilePath);
                ActionPayload payload = JsonUtility.FromJson<ActionPayload>(json);
                return payload != null ? payload.action : 0;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[SimulationController] Erro ao ler action.json, usando ação padrão 0: {e.Message}");
        }
        return 0; // Ação padrão: Atacar
    }

    private void WriteState(SimStepResult result, int turn = 0)
    {
        try
        {
            StepPayload payload = new StepPayload
            {
                hero_hp           = result.state.hero.currentHP,
                hero_hp_norm      = result.state.hero.hpNormalized,
                hero_atb_norm     = result.state.hero.atbNormalized,
                hero_is_defending = result.state.hero.isDefending ? 1 : 0,

                enemy_hp          = result.state.enemy.currentHP,
                enemy_hp_norm     = result.state.enemy.hpNormalized,
                enemy_atb_norm    = result.state.enemy.atbNormalized,

                turn_count        = turn,
                turn_norm         = Mathf.Clamp01((float)turn / MAX_TURNS),

                damage_done       = result.damageDone,
                damage_taken      = result.damageTaken,
                hero_acted        = result.heroActed,

                battle_over       = result.battleOver,
                player_won        = result.playerWon,
                hero_profile      = BattleSystem.Instance.ActiveHeroProfile.ToString()
            };

            string json = JsonUtility.ToJson(payload, prettyPrint: true);
            File.WriteAllText(stateFilePath, json);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[SimulationController] Erro ao escrever state.json: {e.Message}");
        }
    }

    private void SafeCreateFlag(string path)
    {
        try
        {
            File.WriteAllText(path, "");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[SimulationController] Erro ao criar flag {path}: {e.Message}");
        }
    }

    private void SafeDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[SimulationController] Erro ao deletar arquivo {path}: {e.Message}");
        }
    }

    private void CleanFiles()
    {
        SafeDeleteFile(actionFilePath);
        SafeDeleteFile(stateFilePath);
        SafeDeleteFile(readyFlagPath);
        SafeDeleteFile(resetFlagPath);
    }
}

// ─────────────────────────────────────────────
//  Estruturas de dados JSON
// ─────────────────────────────────────────────

[System.Serializable]
public class ActionPayload
{
    public int action; 
}

[System.Serializable]
public class StepPayload
{
    public int   hero_hp;
    public float hero_hp_norm;
    public float hero_atb_norm;
    public int   hero_is_defending; 

    public int   enemy_hp;
    public float enemy_hp_norm;
    public float enemy_atb_norm;

    public int   turn_count;
    public float turn_norm;

    public int   damage_done;
    public int   damage_taken;
    public bool  hero_acted;

    public bool   battle_over;
    public bool   player_won;
    public string hero_profile;
}