using System;
using System.Collections.Generic;
using System.Linq;
using StarFormation.Config;

namespace StarFormation.Battle
{
    public sealed class VanguardCounterInsight
    {
        public string VanguardId { get; }
        public ElementType VanguardElement { get; }
        public ElementType CounterElement { get; }
        public int CounterUnitCount { get; }
        public int TeamSize { get; }
        public string FormationLabel => $"本队克制敌方先锋：{CounterUnitCount} / {TeamSize}";
        public string TutorialPrompt => $"敌方先锋是【{VanguardId}】，{ElementName(VanguardElement)}怕{ElementName(CounterElement)}。你带了几只{ElementName(CounterElement)}？";

        public VanguardCounterInsight(string vanguardId, ElementType vanguardElement, ElementType counterElement,
            int counterUnitCount, int teamSize)
        { VanguardId = vanguardId; VanguardElement = vanguardElement; CounterElement = counterElement;
          CounterUnitCount = counterUnitCount; TeamSize = teamSize; }

        private static string ElementName(ElementType value) => value switch
        { ElementType.Solar => "日", ElementType.Lunar => "月", ElementType.Astral => "星", _ => value.ToString() };
    }

    public sealed class SettlementInsight
    {
        public int RoundsSavedByChains { get; }
        public double LinkContributionPercent { get; }
        public string ChainEfficiencyLabel => $"本场星链节省约 {RoundsSavedByChains} 回合";
        public SettlementInsight(int roundsSavedByChains, double linkContributionPercent)
        { RoundsSavedByChains = Math.Max(0, roundsSavedByChains); LinkContributionPercent = linkContributionPercent; }
    }

    public static class BattleInsightCalculator
    {
        public static VanguardCounterInsight BuildVanguardInsight(BattleTeam player, BattleTeam enemy)
        {
            if (player == null || enemy == null) throw new ArgumentNullException();
            FormationEntry vanguard = enemy.Formation.Where(e => e.Slot <= 3).OrderBy(e => e.Slot).FirstOrDefault()
                ?? enemy.Formation.OrderBy(e => e.Slot).First();
            ElementType counter = CounterTo(vanguard.Unit.Element);
            return new VanguardCounterInsight(vanguard.Unit.Id, vanguard.Unit.Element, counter,
                player.Formation.Count(e => e.Unit.Element == counter), player.Formation.Count);
        }

        public static SettlementInsight BuildSettlementInsight(BattleRequest request, BattleResult actual)
        {
            if (request == null || actual == null) throw new ArgumentNullException();
            var noChainRequest = new BattleRequest(new BattleTeam(request.Player.Formation, false),
                new BattleTeam(request.Enemy.Formation, false), request.Rules, request.Seed);
            BattleResult noChain = new BattleSimulator().Simulate(noChainRequest);
            return new SettlementInsight(noChain.Turns - actual.Turns, actual.Summary.PlayerLinkContributionPercent);
        }

        public static ElementType CounterTo(ElementType target) => target switch
        { ElementType.Solar => ElementType.Astral, ElementType.Lunar => ElementType.Solar, ElementType.Astral => ElementType.Lunar, _ => throw new ArgumentOutOfRangeException(nameof(target)) };
    }
}
