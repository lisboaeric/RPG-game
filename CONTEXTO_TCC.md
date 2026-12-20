# Contexto do TCC — Agente Adaptativo Q-Learning em RPG ATB (Unity + Python)

> Este arquivo registra todo o contexto técnico, decisões de arquitetura, histórico de testes e próximos passos do projeto para permitir retomar o desenvolvimento (ou iniciar uma nova sessão de IA) em qualquer outra máquina.

---

## 1. Visão Geral do Projeto

- **Tema do TCC:** Desenvolvimento de um agente adaptativo (Inimigo) usando **Q-Learning tabular puro em Python** para um RPG de turnos com sistema **ATB (Active Time Battle)** inspirado em *Chrono Trigger*, desenvolvido na **Unity 2019.4.21f1 (C#)**.
- **Repositório:** `https://github.com/lisboaeric/RPG-game.git`
- **Branch ativa:** `feature/treinamento-ia`
- **Pasta de comunicação I/O:** `TCC_Sim/` na raiz do repositório (caminho relativo configurável no Inspector do `SimulationController`).

---

## 2. Arquitetura de Comunicação (Unity ↔ Python)

A comunicação ocorre de forma assíncrona via arquivos locais em `TCC_Sim/` (sem travar as threads do Unity Editor nem do Python):

1. `SimulationController.cs` inicializa o episódio (`StartNewEpisode()`), escreve `state.json` e cria `ready.flag`.
2. `Assets/Scripts/Python/agent.py` detecta `ready.flag`, lê `state.json`, escolhe a ação via política $\varepsilon$-greedy na Q-Table, escreve `action.json` atomicamente (`.tmp` + `os.replace`) e apaga `ready.flag`.
3. `SimulationController.cs` detecta que `ready.flag` sumiu e `action.json` existe, lê a ação, apaga `action.json`, chama `BattleSystem.Instance.Step(action)` e escreve o novo `state.json`.
4. Ao fim da batalha (`battleOver = true` ou `turnCount >= MAX_TURNS = 100`), a Unity cria `reset.flag` e `ready.flag`. O Python registra o episódio, limpa `reset.flag` e `ready.flag`, e a Unity inicia o próximo episódio em loop automático.

---

## 3. Modelagem do MDP (Estados, Ações e Recompensa)

### 3.1 Vetor de Estado (Feature Vector — `agent.py`)
5 variáveis normalizadas e discretizadas em **5 bins (`0..4`)** para HP/ATB e binário (`0/1`) para defesa do herói:
`(hero_hp_bin, hero_atb_bin, hero_is_defending, enemy_hp_bin, enemy_atb_bin)`
- Espaço teórico: $5 \times 5 \times 2 \times 5 \times 5 = \mathbf{1.250\ estados}$.
- Em `Character.cs`, `ATBNormalized` usa `Mathf.Clamp01(ATBCharge / 100f)` para manter o valor entre `0.0` e `1.0` mesmo durante recargas negativas do Ataque Pesado.

### 3.2 Ações do Agente (Inimigo) com Custo de ATB (`BattleSystem.cs`)
Cada decisão do agente consome um tempo diferente na barra ATB (`ATBCharge` volta para um ponto diferente após agir):

| ID | Ação | Multiplicador de Dano | Reset da barra `ATBCharge` | Custo real até o próximo turno |
| :---: | :--- | :---: | :---: | :---: |
| `0` | **Ataque Leve** (`ACTION_LIGHT_ATTACK`) | `0.6x` | `55f` | **45 ATB** (rápido) |
| `1` | **Ataque Pesado** (`ACTION_HEAVY_ATTACK`) | `1.6x` | `-50f` | **150 ATB** (lento / alta exposição) |
| `2` | **Defender** (`ACTION_DEFEND`) | `0` (`IsDefending = true`, `-50%` dano) | `50f` | **50 ATB** (rápido) |

- **Fórmula de dano (`Character.TakeDamage`):**
  `effective = Mathf.Max(1, Mathf.RoundToInt((rawDamage - Defense) * (IsDefending ? 0.5f : 1.0f)))`
- **Semântica do `Step(action)`:** `InitSimulation()` e `Step()` avançam o ATB com `SIM_TICK = 0.016f` (`AdvanceUntilEnemyReady`) até o próximo turno de decisão do inimigo, acumulando todo o `damageTaken` sofrido durante o tempo de recarga da ação escolhida. Assim, cada chamada `Step()` representa uma transição exata $(s_t, a_t, R_{t+1}, s_{t+1})$.

### 3.3 Função de Recompensa (`agent.py`)
```python
r  = data.get("damage_done",  0) * 1.0
r -= data.get("damage_taken", 0) * 0.8
r -= 1.0  # penalidade por turno (incentiva encerrar rápido)
# Terminal: +50.0 se inimigo venceu (player_won == False) | -50.0 se herói venceu
```

### 3.4 Hiperparâmetros Padrão do Q-Learning (`agent.py`)
- `alpha = 0.1` (taxa de aprendizado)
- `gamma = 0.95` (fator de desconto)
- `epsilon = 1.0 -> 0.05` com `epsilon_decay = 0.997` por episódio
- Q-Table salva atomicamente em `<folder>/q_table.pkl` a cada 50 episódios e ao encerrar (`Ctrl+C`).

---

## 4. Perfis de Herói na Simulação (`HeroProfile`)

Implementado em `BattleSystem.cs` (`enum HeroProfile`) e exposto no Inspector do `SimulationController.cs` (padrão `Mixed`):

- `Aggressive` (`0`): sempre usa ataque normal (`1.0x` dano, ATB volta para `0f`). Serve como baseline.
- `HeavyAttacker` (`1`): usa ataque pesado (`1.5x` dano, ATB volta para `-50f`) enquanto está com `HP > 35%` e inimigo tem `HP > 20`; caso contrário usa ataque leve (`0.6x` dano, ATB volta para `55f`).
- `DefensiveTactical` (`2`): defende (`ATB = 50f`, `-50%` dano) quando o inimigo está quase pronto (`ATBCharge >= 70f`) e o herói não defendeu no turno anterior; caso contrário ataca normalmente.
- `Mixed` (`3`): sorteia um dos 3 perfis acima a cada episódio.

O campo `hero_profile` é enviado no `state.json` apenas para métricas no terminal do `agent.py` (não entra no vetor de estado, forçando o agente a se adaptar apenas observando HP, ATB e postura de defesa).

---

## 5. Stats Padrão da Simulação (`SimulationScene.unity` & `SimulationController.cs`)

- **Herói:** `HP = 100`, `Atk = 25`, `Def = 7`, `Spd = 10`
- **Inimigo:** `HP = 100`, `Atk = 25`, `Def = 5`, `Spd = 10`
- **Poll Interval:** `0` (velocidade máxima)
- **Hero Profile (Inspector):** verificar/definir como `Mixed` no `SimulationController` da `SimulationScene.unity` ao testar a Etapa 2.

---

## 6. Histórico do Que Já Foi Feito e Validado

1. **Correções de cena e estabilidade (`GameController.cs` / `SimulationController.cs`):**
   - `GameController` detecta `SimulationScene` e ignora fluxo de menu/persistência.
   - `SimulationController` silencia `MusicManager`, desacopla `Main Camera` do `Player` e desativa exploração.
2. **Baseline de 2 ações (`TCC_Sim/q_table_2actions_backup.pkl`):**
   - Rodou ~196 mil episódios com `Win% geral = 95.7%` (86 estados descobertos).
3. **Etapa 1 — 3 ações com custo de ATB (`TCC_Sim/q_table_etapa1_backup.pkl`) — CONCLUÍDA E VALIDADA:**
   - Contra Herói `Aggressive`, o agente convergiu em ~20.800 episódios para **97–99% de vitória** (`40` estados).
   - Descobriu sozinho a sequência ótima `2 Leves + 3 Pesados` (`2×8 + 3×33 = 115` de dano).
4. **Etapa 2 — Perfis de Herói (`Aggressive`, `HeavyAttacker`, `DefensiveTactical`, `Mixed`) — IMPLEMENTADA, PRONTA PARA TREINO:**
   - Código C# e Python implementados e validados (`py_compile` sem erros).
   - Falta apenas rodar o treinamento na Unity + Python para validar a adaptação aos perfis.

---

## 7. Como Continuar em Outra Máquina

### Passo 1 — Clonar e abrir a branch correta
```cmd
git clone https://github.com/lisboaeric/RPG-game.git
cd RPG-game
git checkout feature/treinamento-ia
```

### Passo 2 — Abrir na Unity (2019.4.21f1)
1. Abrir o projeto no Unity Hub.
2. Abrir a cena `Assets/Scenes/SimulationScene.unity`.
3. Selecionar `SimulationController` na Hierarchy e conferir no Inspector:
   - `Custom Folder`: `TCC_Sim` (caminho relativo à raiz do projeto — funciona em qualquer máquina).
   - `Hero Profile`: `Mixed` (para treinar contra todos os perfis) ou escolher um perfil específico.
   - Stats: Herói `100 / 25 / 7 / 10` e Inimigo `100 / 25 / 5 / 10`.
4. Pressionar **▶ Play**.

### Passo 3 — Rodar o agente Python
Da raiz do repositório (ou passando `--folder` explicitamente):
```cmd
python Assets\Scripts\Python\agent.py
```
*(Sem `--folder`, o script já usa automaticamente `<raiz_do_repo>/TCC_Sim`.)*

---

## 8. Próximos Passos Planejados

1. **Testar e validar a Etapa 2:** Rodar `1.500–3.000` episódios em `Mixed` (até `ε` chegar em `0.050`) e verificar no terminal as taxas de vitória por perfil (`Aggr / Heavy / Defen`) e se o agente passou a usar `Defesa` e variar `L/P/D`.
2. **Etapa 3A — Métricas e Gráficos para a Monografia:** Adicionar log em CSV por episódio no `agent.py` e script com `matplotlib` para gerar curvas de aprendizado (recompensa média, taxa de vitória por perfil, decaimento de `ε` e distribuição de ações).
3. **Etapa 3B — Integração no Jogo Real:** Exportar a política aprendida (`q_table.pkl` → JSON) e carregá-la em `BattleSystem.cs` (`EnemyATBLoop`) para o jogador enfrentar o inimigo treinado na batalha real do RPG.
