using System;
using StarFormation.Battle;
using UnityEngine;

namespace StarFormation.Config
{
    [CreateAssetMenu(menuName = "StarFormation/Config/Battle Global", fileName = "BattleGlobalConfig")]
    public sealed class BattleGlobalConfig : ScriptableObject
    {
        [SerializeField, Min(0f)] private float counterMultiplier = 1.5f;
        [SerializeField, Min(0f)] private float counteredMultiplier = 0.75f;
        [SerializeField, Min(1)] private int energyPerAction = 25;
        [SerializeField, Min(1)] private int energyMax = 100;
        [SerializeField, Min(1f)] private float defenseSoftCap = 200f;
        [SerializeField, Range(0f, 1f)] private float damageVariance = 0.05f;
        [SerializeField, Min(1)] private int maxTurns = 30;
        [SerializeField, Min(0f)] private float baseLinkBonus = 0.20f;
        [SerializeField, Min(0f)] private float centerSlotEnergyBonus = 0.20f;
        [SerializeField, Range(1, 6)] private int maxDeployCount = 3;

        public BattleRules ToRules()
        {
            if (counterMultiplier <= 0f || counteredMultiplier <= 0f)
                throw new InvalidOperationException("Counter multipliers must be greater than zero.");
            if (energyPerAction <= 0 || energyMax <= 0 || defenseSoftCap <= 0f || maxTurns <= 0)
                throw new InvalidOperationException("Battle global values must be greater than zero.");
            return new BattleRules(counterMultiplier, counteredMultiplier, energyPerAction, energyMax,
                defenseSoftCap, damageVariance, maxTurns, baseLinkBonus, centerSlotEnergyBonus, maxDeployCount);
        }
    }
}
