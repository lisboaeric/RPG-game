using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Character
{
    public string Name       { get; private set; }
    public int    MaxHP      { get; private set; }
    public int    AttackPower{ get; private set; }
    public int    Defense    { get; private set; }
    public int    Speed      { get; private set; }

    public float ATBCharge   { get; set; }
    public int   CurrentHP   { get; set; }

    // true enquanto o personagem estiver se defendendo neste turno
    public bool  IsDefending { get; set; }

    public bool IsDefeated => CurrentHP <= 0;

    // Fração da barra ATB (0.0 – 1.0) — útil para o agente ler o estado
    public float ATBNormalized => Mathf.Clamp01(ATBCharge / 100f);

    // Fração do HP (0.0 – 1.0) — útil para o agente ler o estado
    public float HPNormalized => (float)CurrentHP / MaxHP;

    public Character(string name, int maxHP, int attackPower, int defense, int speed)
    {
        Name        = name;
        MaxHP       = maxHP;
        CurrentHP   = maxHP;
        AttackPower = attackPower;
        Defense     = defense;
        Speed       = speed;
        ATBCharge   = 0f;   // começa zerado — quem age primeiro depende da Speed
        IsDefending = false;
    }

    // Aplica dano levando Defense e IsDefending em conta
    // Retorna o dano efetivo aplicado (útil para calcular recompensa no agente)
    public int TakeDamage(int rawDamage)
    {
        float multiplier = IsDefending ? 0.5f : 1.0f;
        int effective = Mathf.Max(1, Mathf.RoundToInt((rawDamage - Defense) * multiplier));
        CurrentHP = Mathf.Max(0, CurrentHP - effective);
        return effective;
    }

    // Reseta o flag de defesa — deve ser chamado no início de cada novo turno
    public void ResetDefense()
    {
        IsDefending = false;
    }

    // Snapshot leve do estado — usado pelo SimulationController para serializar JSON
    public CharacterState GetState()
    {
        return new CharacterState
        {
            name          = Name,
            currentHP     = CurrentHP,
            maxHP         = MaxHP,
            hpNormalized  = HPNormalized,
            atbNormalized = ATBNormalized,
            attackPower   = AttackPower,
            defense       = Defense,
            speed         = Speed,
            isDefending   = IsDefending,
            isDefeated    = IsDefeated
        };
    }
}

// Estrutura serializável pelo JsonUtility do Unity
[System.Serializable]
public class CharacterState
{
    public string name;
    public int    currentHP;
    public int    maxHP;
    public float  hpNormalized;
    public float  atbNormalized;
    public int    attackPower;
    public int    defense;
    public int    speed;
    public bool   isDefending;
    public bool   isDefeated;
}
