using System.Collections;
using System.Collections.Generic;
using UnityEngine;


/// Gerencia toda a lógica de batalha ATB estilo Chrono Trigger.
///
/// MODO NORMAL:
///   - Herói e inimigo têm corrotinas ATB independentes rodando em paralelo.
///   - Inimigo age assim que ATB enche, sem esperar o jogador.
///   - Jogador tem que pensar rápido — inimigo pode atacar várias vezes.
///
/// MODO SIMULAÇÃO (para treino do agente Q-Learning):
///   - Sem corrotinas, sem tempo real.
///   - SimulationController chama Step() diretamente.
///   - Cada Step() avança o ATB com tick fixo até o agente ou o inimigo agir.

public class BattleSystem : MonoBehaviour
{
    // ─────────────────────────────────────────────
    //  Referências (Inspector)
    // ─────────────────────────────────────────────
    [SerializeField] private GameObject battleUI;

    // ─────────────────────────────────────────────
    //  Configuração de simulação
    // ─────────────────────────────────────────────
    private const float SIM_TICK = 0.016f;
    public bool SimulationMode { get; private set; } = false;

    // ─────────────────────────────────────────────
    //  Estado da batalha
    // ─────────────────────────────────────────────
    private List<Character> partyMembers;
    private Character activeCharacter;
    private Character enemyCharacter;

    private bool isBattleRunning  = false;

    // ─────────────────────────────────────────────
    //  Input do jogador (modo normal)
    // ─────────────────────────────────────────────
    private bool inputAttack     = false;
    private bool inputDefend     = false;
    private bool isWaitingInput  = false; // true enquanto espera o jogador escolher

    // ─────────────────────────────────────────────
    //  Singleton
    // ─────────────────────────────────────────────
    public static BattleSystem Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        if (battleUI != null) battleUI.SetActive(false);
    }

    // ─────────────────────────────────────────────
    //  Unity – loop normal
    // ─────────────────────────────────────────────
    private void Update()
    {
        if (!isBattleRunning || SimulationMode) return;

        // ATB avança o tempo todo — inclusive enquanto jogador está pensando
        TickATB(Time.deltaTime);

        // Input só é capturado quando o herói tem ATB cheio e está aguardando
        if (isWaitingInput)
        {
            if (Input.GetKeyDown(KeyCode.UpArrow))   inputAttack = true;
            if (Input.GetKeyDown(KeyCode.DownArrow)) inputDefend = true;
        }

        // Troca de personagem ativo (qualquer momento)
        TrySelectCharacter();
    }

    // ─────────────────────────────────────────────
    //  Início / fim de batalha
    // ─────────────────────────────────────────────
    public void StartBattle()
    {
        partyMembers    = PartyManager.Instance.GetPartyMembers();
        activeCharacter = PartyManager.Instance.GetActiveCharacter();
        enemyCharacter  = new Character("Enemy", 80, 15, 5, 10);

        ResetBattle();

        if (battleUI != null) battleUI.SetActive(true);
        Canvas.ForceUpdateCanvases();
        RefreshUI();
        UIMessage("The battle begins!");

        isBattleRunning = true;

        // Duas corrotinas paralelas — é intencional no ATB estilo CT
        StartCoroutine(HeroATBLoop());
        StartCoroutine(EnemyATBLoop());
    }

    public void EndBattle()
    {
        isBattleRunning = false;
        StopAllCoroutines();
        if (battleUI != null) battleUI.SetActive(false);
        GameController.Instance?.EndBattle();
    }

    // ─────────────────────────────────────────────
    //  Loop ATB do herói (modo normal)
    // ─────────────────────────────────────────────

    /// Espera o ATB do herói encher, pausa aguardando input,
    /// executa a ação e recomeça. O ATB do inimigo nunca para.

    private IEnumerator HeroATBLoop()
    {
        while (isBattleRunning && !IsBattleOver())
        {
            // Espera ATB do herói ativo encher
            yield return new WaitUntil(() =>
                activeCharacter.ATBCharge >= 100f || IsBattleOver());

            if (IsBattleOver()) yield break;

            // Avisa o jogador e aguarda input
            // Nesse intervalo o inimigo PODE atacar se o ATB dele encher
            isWaitingInput = true;
            inputAttack    = false;
            inputDefend    = false;
            UIMessage($"{activeCharacter.Name}'s turn! ↑ Attack  ↓ Defend");
            RefreshUI();

            yield return new WaitUntil(() =>
                inputAttack || inputDefend || IsBattleOver());

            isWaitingInput = false;
            if (IsBattleOver()) yield break;

            // Executa a ação escolhida
            Character actor = activeCharacter;
            actor.ResetDefense();

            if (inputAttack)
            {
                inputAttack = false;
                int dmg = enemyCharacter.TakeDamage(actor.AttackPower);
                UIMessage($"{actor.Name} attacked! Enemy took {dmg} damage.");
            }
            else if (inputDefend)
            {
                inputDefend = false;
                actor.IsDefending = true;
                UIMessage($"{actor.Name} is defending!");
            }

            actor.ATBCharge = 0f;
            RefreshUI();

            if (IsBattleOver()) { EndBattle(); yield break; }
        }
    }

    // ─────────────────────────────────────────────
    //  Loop ATB do inimigo (modo normal)
    // ─────────────────────────────────────────────
    /// <summary>
    /// Totalmente independente do herói — age assim que ATB enche,
    /// mesmo que o jogador ainda esteja escolhendo uma ação.

    private IEnumerator EnemyATBLoop()
    {
        while (isBattleRunning && !IsBattleOver())
        {
            yield return new WaitUntil(() =>
                enemyCharacter.ATBCharge >= 100f || IsBattleOver());

            if (IsBattleOver()) yield break;

            // Ataca imediatamente — sem esperar o jogador
            List<Character> alive = partyMembers.FindAll(c => !c.IsDefeated);
            if (alive.Count > 0)
            {
                Character target = alive[Random.Range(0, alive.Count)];
                int dmg = target.TakeDamage(enemyCharacter.AttackPower);
                UIMessage($"Enemy attacked {target.Name}! Took {dmg} damage.");

                // Se o personagem ativo morreu, troca para o próximo vivo
                if (activeCharacter.IsDefeated)
                {
                    Character next = partyMembers.Find(c => !c.IsDefeated);
                    if (next != null) activeCharacter = next;
                }
            }

            enemyCharacter.ATBCharge = 0f;
            RefreshUI();
            yield return new WaitForSeconds(0.4f); // pausa visual mínima

            if (IsBattleOver()) { EndBattle(); yield break; }
        }
    }

    // ─────────────────────────────────────────────
    //  ATB
    // ─────────────────────────────────────────────
    private void TickATB(float delta)
    {
        foreach (Character c in partyMembers)
        {
            if (c.IsDefeated) continue;
            c.ATBCharge = Mathf.Min(100f, c.ATBCharge + c.Speed * delta);
        }
        enemyCharacter.ATBCharge = Mathf.Min(100f,
            enemyCharacter.ATBCharge + enemyCharacter.Speed * delta);

        if (!SimulationMode) UpdateATBUI();
    }

    // ─────────────────────────────────────────────
    //  Condição de fim de batalha
    // ─────────────────────────────────────────────
    private bool IsBattleOver()
    {
        if (enemyCharacter != null && enemyCharacter.IsDefeated) return true;

        if (partyMembers == null) return false;
        foreach (Character c in partyMembers)
            if (!c.IsDefeated) return false;

        return true;
    }

    public bool PlayerWon()  => enemyCharacter != null && enemyCharacter.IsDefeated;
    public bool PlayerLost() => !PlayerWon() && IsBattleOver();

    // ─────────────────────────────────────────────
    //  Helpers modo normal
    // ─────────────────────────────────────────────
    private bool IsPartyMember(Character c) => partyMembers.Contains(c);

    private void ResetBattle()
    {
        inputAttack = inputDefend = isWaitingInput = false;
        foreach (Character c in partyMembers) { c.ATBCharge = 0f; c.ResetDefense(); }
        enemyCharacter.ATBCharge = 0f;
    }

    private void TrySelectCharacter()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) TrySet(0);
        if (Input.GetKeyDown(KeyCode.Alpha2)) TrySet(1);
        if (Input.GetKeyDown(KeyCode.Alpha3)) TrySet(2);
        if (Input.GetKeyDown(KeyCode.Alpha4)) TrySet(3);
    }

    private void TrySet(int index)
    {
        Character c = PartyManager.Instance.GetCharacter(index);
        if (c != null && !c.IsDefeated) activeCharacter = c;
    }

    // ─────────────────────────────────────────────
    //  UI
    // ─────────────────────────────────────────────
    private void RefreshUI()
    {
        if (SimulationMode || BattleUIManager.Instance == null) return;
        BattleUIManager.Instance.SetPlayerUI(
            activeCharacter.Name, activeCharacter.CurrentHP, activeCharacter.MaxHP);
        BattleUIManager.Instance.SetEnemyUI(
            enemyCharacter.Name, enemyCharacter.CurrentHP, enemyCharacter.MaxHP);
        UpdateATBUI();
    }

    private void UpdateATBUI()
    {
        if (SimulationMode || BattleUIManager.Instance == null) return;
        BattleUIManager.Instance.UpdateATBUI(
            activeCharacter, activeCharacter.ATBCharge, enemyCharacter.ATBCharge);
    }

    private void UIMessage(string msg)
    {
        if (SimulationMode || BattleUIManager.Instance == null) return;
        BattleUIManager.Instance.UpdateMessage(msg);
    }

    // ─────────────────────────────────────────────
    //  API de Simulação
    // ─────────────────────────────────────────────


    /// Inicializa uma batalha em modo simulação.
    /// O herói tem IA fixa (ataca sempre) — o agente controla o inimigo.

    public void InitSimulation(
        string heroName,  int heroHP,  int heroAtk,  int heroDef,  int heroSpd,
        string enemyName, int enemyHP, int enemyAtk, int enemyDef, int enemySpd)
    {
        SimulationMode  = true;
        isBattleRunning = true;

        partyMembers = new List<Character>
        {
            new Character(heroName, heroHP, heroAtk, heroDef, heroSpd)
        };
        activeCharacter = partyMembers[0];
        enemyCharacter  = new Character(enemyName, enemyHP, enemyAtk, enemyDef, enemySpd);
    }


    /// Executa um passo da simulação. O agente controla o INIMIGO.
    ///
    /// Fluxo do step:
    ///   1. Avança ATB com tick fixo.
    ///   2. Se o herói ficou pronto primeiro → herói age com IA fixa (ataca sempre).
    ///   3. Se o inimigo ficou pronto primeiro → aplica a ação do agente.
    ///   4. Retorna o resultado para o agente calcular a recompensa.
    ///
    /// Nota: se ambos ficaram prontos no mesmo tick, o herói age primeiro
    /// (vantagem do jogador — mais justo e mais desafiador para o agente aprender).

    /// <param name="action">0 = attack, 1 = defend</param>
    public SimStepResult Step(int action)
    {
        int   damageDone  = 0;
        int   damageTaken = 0;
        bool  agentActed  = false;

        // Avança ATB até alguém ficar pronto
        int safety = 100000;
        while (!activeCharacter.ATBCharge.Equals(100f) &&
               !enemyCharacter.ATBCharge.Equals(100f)  &&
               safety-- > 0)
        {
            TickATB(SIM_TICK);
            // Para assim que qualquer um atingir 100
            if (activeCharacter.ATBCharge >= 100f || enemyCharacter.ATBCharge >= 100f)
                break;
        }

        // Herói pronto → age com IA fixa (sempre ataca)
        if (activeCharacter.ATBCharge >= 100f && !activeCharacter.IsDefeated)
        {
            activeCharacter.ResetDefense();
            damageTaken = enemyCharacter.TakeDamage(activeCharacter.AttackPower);
            activeCharacter.ATBCharge = 0f;
        }

        // Inimigo pronto → aplica ação do agente
        if (enemyCharacter.ATBCharge >= 100f && !IsBattleOver())
        {
            enemyCharacter.ResetDefense();

            if (action == 0) // attack
            {
                Character target = partyMembers.Find(p => !p.IsDefeated);
                if (target != null)
                    damageDone = target.TakeDamage(enemyCharacter.AttackPower);
            }
            else // defend
            {
                enemyCharacter.IsDefending = true;
            }

            enemyCharacter.ATBCharge = 0f;
            agentActed = true;
        }

        return new SimStepResult
        {
            state       = GetBattleState(),
            damageDone  = damageDone,
            damageTaken = damageTaken,
            heroActed   = !agentActed,
            battleOver  = IsBattleOver(),
            playerWon   = PlayerWon()
        };
    }

    public BattleState GetBattleState()
    {
        return new BattleState
        {
            hero  = activeCharacter.GetState(),
            enemy = enemyCharacter.GetState()
        };
    }
}

// ─────────────────────────────────────────────
//  Estruturas de dados
// ─────────────────────────────────────────────

[System.Serializable]
public class BattleState
{
    public CharacterState hero;
    public CharacterState enemy;
}

[System.Serializable]
public class SimStepResult
{
    public BattleState state;
    public int  damageDone;
    public int  damageTaken;
    public bool heroActed;
    public bool battleOver;
    public bool playerWon;
}
