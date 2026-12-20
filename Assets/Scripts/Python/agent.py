"""
Agente Q-Learning para o jogo RPG Turn-Based ATB (Unity + Python via File I/O)
==============================================================================
Fluxo de comunicação:
  Unity escreve  state.json + ready.flag (sempre no momento de decisão do inimigo)
  Python lê      state.json, decide ação, escreve action.json, apaga ready.flag
  Unity lê       action.json, executa Step() até o próximo turno do inimigo, repete

Ações do Agente (Inimigo):
  0 = Ataque Leve   (0.6x dano, ATB volta para 55 → custo 45 ATB)
  1 = Ataque Pesado (1.6x dano, ATB volta para -50 → custo 150 ATB)
  2 = Defender      (0 dano, -50% dano recebido, ATB volta para 50 → custo 50 ATB)
"""

import os
import time
import json
import pickle
import random
import argparse
from collections import deque

ACTION_NAMES = {
    0: "Leve",
    1: "Pesado",
    2: "Defesa",
}

PROFILE_SHORT = {
    "Aggressive":        "Aggr",
    "HeavyAttacker":     "Heavy",
    "DefensiveTactical": "Defen",
}


class QLearningAgent:

    def __init__(self, folder_path,
                 alpha=0.1, gamma=0.95,
                 epsilon=1.0, epsilon_min=0.05, epsilon_decay=0.997):

        self.folder_path   = folder_path
        self.state_file    = os.path.join(folder_path, "state.json")
        self.action_file   = os.path.join(folder_path, "action.json")
        self.ready_flag    = os.path.join(folder_path, "ready.flag")
        self.reset_flag    = os.path.join(folder_path, "reset.flag")
        self.q_table_file  = os.path.join(folder_path, "q_table.pkl")

        # ── Hiperparâmetros ──────────────────────────────────────────────────
        self.alpha         = alpha          # Taxa de aprendizado
        self.gamma         = gamma          # Fator de desconto
        self.epsilon       = epsilon        # Exploração inicial
        self.epsilon_min   = epsilon_min    # Exploração mínima
        self.epsilon_decay = epsilon_decay  # Decaimento por episódio
        self.num_actions   = 3              # 0 = Leve, 1 = Pesado, 2 = Defesa

        # ── Q-Table ──────────────────────────────────────────────────────────
        self.q_table = {}
        self.load_q_table()

        # ── Métricas ─────────────────────────────────────────────────────────
        self.episode_count          = 0
        self.total_enemy_wins       = 0
        self.current_episode_reward = 0.0
        self.episode_actions        = [0] * self.num_actions
        self.recent_wins            = deque(maxlen=100)
        self.recent_rewards         = deque(maxlen=100)
        self.profile_stats          = {}  # {profile_name: [wins, total]} (apenas métrica)

        # ── Transição Pendente (s_t, a_t) ────────────────────────────────────
        self.last_enemy_state  = None
        self.last_enemy_action = None

    # ─────────────────────────────────────────────────────────────────────────
    # Discretização do Estado
    # ─────────────────────────────────────────────────────────────────────────
    def discretize(self, val, num_bins=5):
        """Converte float 0-1 em bin inteiro 0..num_bins-1."""
        val = max(0.0, min(1.0, float(val)))
        return min(int(val * num_bins), num_bins - 1)

    def extract_state(self, data):
        """
        Feature vector discretizado:
          (hero_hp_bin, hero_atb_bin, hero_defending, enemy_hp_bin, enemy_atb_bin)
        """
        return (
            self.discretize(data.get("hero_hp_norm",  1.0)),
            self.discretize(data.get("hero_atb_norm", 0.0)),
            int(data.get("hero_is_defending", 0)),
            self.discretize(data.get("enemy_hp_norm",  1.0)),
            self.discretize(data.get("enemy_atb_norm", 0.0)),
        )

    # ─────────────────────────────────────────────────────────────────────────
    # Q-Table & Política Epsilon-Greedy
    # ─────────────────────────────────────────────────────────────────────────
    def get_q(self, state):
        if state not in self.q_table:
            self.q_table[state] = [0.0] * self.num_actions
        return self.q_table[state]

    def choose_action(self, state):
        if random.random() < self.epsilon:
            return random.randint(0, self.num_actions - 1)
        q = self.get_q(state)
        max_q = max(q)
        bests = [a for a, v in enumerate(q) if v == max_q]
        return random.choice(bests)

    def update_q(self, state, action, reward, next_state, done):
        """Atualização clássica do Q-Learning."""
        q_current = self.get_q(state)[action]
        target = reward if done else reward + self.gamma * max(self.get_q(next_state))
        self.q_table[state][action] = q_current + self.alpha * (target - q_current)

    # ─────────────────────────────────────────────────────────────────────────
    # Função de Recompensa
    # ─────────────────────────────────────────────────────────────────────────
    def reward(self, data):
        """
        Recompensa da transição (do ponto de vista do inimigo/agente):
          + damage_done  : dano causado ao herói pela ação escolhida
          - damage_taken : dano sofrido durante o tempo de recarga até o próximo turno
          - 1.0          : penalidade por turno (incentiva encerrar rápido)
          ± 50           : bônus de vitória / penalidade de derrota
        """
        r  = data.get("damage_done",  0) * 1.0
        r -= data.get("damage_taken", 0) * 0.8
        r -= 1.0

        if data.get("battle_over", False):
            if not data.get("player_won", True):  # inimigo venceu
                r += 50.0
            else:                                  # herói venceu
                r -= 50.0
        return r

    # ─────────────────────────────────────────────────────────────────────────
    # Persistência
    # ─────────────────────────────────────────────────────────────────────────
    def load_q_table(self):
        if os.path.exists(self.q_table_file):
            try:
                with open(self.q_table_file, "rb") as f:
                    loaded = pickle.load(f)
                # Verifica compatibilidade com o número atual de ações
                sample = next(iter(loaded.values()), None)
                if sample is not None and len(sample) != self.num_actions:
                    print(f"[Agent] Q-Table incompatível ({len(sample)} ações vs {self.num_actions}). Iniciando do zero.")
                    self.q_table = {}
                    return
                self.q_table = loaded
                print(f"[Agent] Q-Table carregada: {len(self.q_table)} estados conhecidos.")
            except Exception as e:
                print(f"[Agent] Erro ao carregar Q-Table ({e}). Iniciando do zero.")
                self.q_table = {}

    def save_q_table(self):
        try:
            tmp = self.q_table_file + ".tmp"
            with open(tmp, "wb") as f:
                pickle.dump(self.q_table, f)
            os.replace(tmp, self.q_table_file)
        except Exception as e:
            print(f"[Agent] Erro ao salvar Q-Table: {e}")

    # ─────────────────────────────────────────────────────────────────────────
    # Loop Principal
    # ─────────────────────────────────────────────────────────────────────────
    def run(self):
        print(f"\n{'='*78}")
        print(f"  Agente Q-Learning (ATB 3 Ações) | Pasta: {self.folder_path}")
        print(f"  α={self.alpha}  γ={self.gamma}  ε={self.epsilon:.2f}→{self.epsilon_min}")
        print(f"  Ações: 0=Leve (45 ATB) | 1=Pesado (150 ATB) | 2=Defesa (50 ATB)")
        print(f"  Q-Table inicial: {len(self.q_table)} estados")
        print(f"{'='*78}\n")
        print(f"{'Episódio':>9} | {'Perfil':>6} | {'Recomp.':>8} | {'Win%(100)':>9} | {'ε':>6} | {'States':>6} | {'Ações (L/P/D)':>13} | {'Última':>6}")
        print("-" * 86)

        try:
            while True:
                if not os.path.exists(self.ready_flag):
                    time.sleep(0.002)
                    continue

                data = self.read_json(self.state_file)
                if data is None:
                    time.sleep(0.005)
                    continue

                current_state = self.extract_state(data)
                battle_over   = data.get("battle_over", False)
                player_won    = data.get("player_won", False)
                hero_acted    = data.get("hero_acted", False)
                hero_profile  = data.get("hero_profile", "Aggressive")
                is_reset      = os.path.exists(self.reset_flag)

                # Atualiza Q para a transição (last_state, last_action) -> current_state
                if not hero_acted and self.last_enemy_state is not None:
                    r = self.reward(data)
                    self.current_episode_reward += r
                    self.update_q(
                        self.last_enemy_state,
                        self.last_enemy_action,
                        r,
                        current_state,
                        battle_over
                    )

                if battle_over or is_reset:
                    self.episode_count += 1
                    enemy_won = not player_won
                    if enemy_won:
                        self.total_enemy_wins += 1
                    self.recent_wins.append(1 if enemy_won else 0)
                    self.recent_rewards.append(self.current_episode_reward)

                    stats = self.profile_stats.setdefault(hero_profile, [0, 0])
                    stats[1] += 1
                    if enemy_won:
                        stats[0] += 1

                    win_rate_100 = (sum(self.recent_wins) / len(self.recent_wins)) * 100
                    action_label = ACTION_NAMES.get(self.last_enemy_action, "  -   ")
                    profile_tag  = PROFILE_SHORT.get(hero_profile, hero_profile[:5])
                    mix = f"{self.episode_actions[0]:>2}/{self.episode_actions[1]:>2}/{self.episode_actions[2]:>2}"

                    print(
                        f"{self.episode_count:>9} | "
                        f"{profile_tag:>6} | "
                        f"{self.current_episode_reward:>8.1f} | "
                        f"{win_rate_100:>8.1f}% | "
                        f"{self.epsilon:>6.3f} | "
                        f"{len(self.q_table):>6} | "
                        f"{mix:>13} | "
                        f"{action_label:>6}"
                    )

                    self.epsilon = max(self.epsilon_min, self.epsilon * self.epsilon_decay)

                    if self.episode_count % 50 == 0:
                        self.save_q_table()
                        breakdown = " | ".join(
                            f"{PROFILE_SHORT.get(k, k)}:{(v[0]/v[1])*100:.0f}%"
                            for k, v in sorted(self.profile_stats.items()) if v[1] > 0
                        )
                        print(f"  >> Q-Table salva: {len(self.q_table)} estados | "
                              f"Win% geral: {(self.total_enemy_wins/self.episode_count)*100:.1f}% [{breakdown}]")

                    self.current_episode_reward = 0.0
                    self.last_enemy_state       = None
                    self.last_enemy_action      = None
                    self.episode_actions        = [0] * self.num_actions

                    self.remove_file(self.reset_flag)
                    self.remove_file(self.ready_flag)
                else:
                    action = self.choose_action(current_state)
                    self.last_enemy_state  = current_state
                    self.last_enemy_action = action
                    self.episode_actions[action] += 1

                    self.write_json(self.action_file, {"action": action})
                    self.remove_file(self.ready_flag)

        except KeyboardInterrupt:
            print("\n[Agent] Interrupção pelo usuário. Salvando Q-Table...")
            self.save_q_table()
            print(f"[Agent] Encerrado após {self.episode_count} episódios. "
                  f"Win% geral: {(self.total_enemy_wins/max(1,self.episode_count))*100:.1f}%")

    # ─────────────────────────────────────────────────────────────────────────
    # I/O Auxiliar (tolerante a race conditions)
    # ─────────────────────────────────────────────────────────────────────────
    def read_json(self, path, retries=5):
        for _ in range(retries):
            try:
                if os.path.exists(path):
                    with open(path, "r", encoding="utf-8") as f:
                        return json.load(f)
            except Exception:
                time.sleep(0.002)
        return None

    def write_json(self, path, data, retries=5):
        for _ in range(retries):
            try:
                tmp = path + ".tmp"
                with open(tmp, "w", encoding="utf-8") as f:
                    json.dump(data, f)
                os.replace(tmp, path)
                return
            except Exception:
                time.sleep(0.002)

    def remove_file(self, path, retries=5):
        for _ in range(retries):
            try:
                if os.path.exists(path):
                    os.remove(path)
                return
            except Exception:
                time.sleep(0.002)


# ─────────────────────────────────────────────────────────────────────────────
if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Agente Q-Learning RPG ATB (Unity ↔ Python)")
    parser.add_argument("--folder",        type=str,   default="",    help="Pasta dos arquivos de comunicação")
    parser.add_argument("--alpha",         type=float, default=0.1,   help="Taxa de aprendizado (default: 0.1)")
    parser.add_argument("--gamma",         type=float, default=0.95,  help="Fator de desconto (default: 0.95)")
    parser.add_argument("--epsilon",       type=float, default=1.0,   help="Epsilon inicial (default: 1.0)")
    parser.add_argument("--epsilon-min",   type=float, default=0.05,  help="Epsilon mínimo (default: 0.05)")
    parser.add_argument("--epsilon-decay", type=float, default=0.997, help="Decaimento de epsilon por episódio (default: 0.997)")
    args = parser.parse_args()

    folder = args.folder
    if not folder:
        repo_root = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
        repo_sim  = os.path.join(repo_root, "TCC_Sim")
        os.makedirs(repo_sim, exist_ok=True)
        folder = repo_sim

    agent = QLearningAgent(
        folder_path   = folder,
        alpha         = args.alpha,
        gamma         = args.gamma,
        epsilon       = args.epsilon,
        epsilon_min   = args.epsilon_min,
        epsilon_decay = args.epsilon_decay,
    )
    agent.run()
