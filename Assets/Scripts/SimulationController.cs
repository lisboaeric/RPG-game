using System.IO;
using System.Collections;
using UnityEngine;

public class SimulationController : MonoBehaviour
{
    // ─────────────────────────────────────────────
    //  Configuração (Inspector)
    // ─────────────────────────────────────────────
    [Header("Caminhos dos arquivos de comunicação")]
    [Tooltip("Pasta onde os JSONs serão lidos/escritos. Deixe vazio para usar Application.persistentDataPath")]
    [SerializeField] private string customFolder = "";

    [Header("Configuração do episódio")]
    [SerializeField] private int heroHP    = 100;
    [SerializeField] private int heroAtk   = 30;
    [SerializeField] private int heroDef   = 15;
    [SerializeField] private int heroSpd   = 10;
    [SerializeField] private int enemyHP   = 80;
    [SerializeField] private int enemyAtk  = 15;
    [SerializeField] private int enemyDef  = 5;
    [SerializeField] private int enemySpd  = 10;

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
    //  Unity
    // ─────────────────────────────────────────────
    private void WriteState(SimStepResult result, int turn = 0)
    {
        try
        {
            StepPayload payload = new StepPayload
            {
                hero_hp           = result.state.hero.currentHP,
                hero_hp_norm      = result.state.hero.hpNormalized,
                hero_atb_norm     = result.state.hero.atbNormalized,
                // CORREÇÃO 1: Convertendo bool para int (para bater com a struct abaixo)
                hero_is_defending = result.state.hero.isDefending ? 1 : 0,

                enemy_hp          = result.state.enemy.currentHP,
                enemy_hp_norm     = result.state.enemy.hpNormalized,
                enemy_atb_norm    = result.state.enemy.atbNormalized,

                // CORREÇÃO 2: Adicionando os campos de turno que faltavam na struct
                turn_count        = turn,
                turn_norm         = Mathf.Clamp01((float)turn / MAX_TURNS),

                damage_done       = result.damageDone,
                damage_taken      = result.damageTaken,
                hero_acted        = result.heroActed,

                battle_over       = result.battleOver,
                player_won        = result.playerWon
            };

            string json = JsonUtility.ToJson(payload, prettyPrint: true);
            File.WriteAllText(stateFilePath, json);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[SimulationController] Erro ao escrever state.json: {e.Message}");
        }
    }

    // ... (mantenha o CleanFiles e OnApplicationQuit) ...
}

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
    // CORREÇÃO: Usar int para evitar erro de conversão implícita do JSON
    public int   hero_is_defending; 

    public int   enemy_hp;
    public float enemy_hp_norm;
    public float enemy_atb_norm;

    // CORREÇÃO: Adicionando campos que o compilador reclamou
    public int   turn_count;
    public float turn_norm;

    public int   damage_done;
    public int   damage_taken;
    public bool  hero_acted;

    public bool  battle_over;
    public bool  player_won;
}