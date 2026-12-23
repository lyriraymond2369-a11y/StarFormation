using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Grid;
using StarGrid.Core.Stage;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T06 整局闭环纯 C# 回放与冒烟测试（T06.5 更新）：
    /// SpriteDraftService（选 5 只不重复精灵）→ GridFormation（3×3 布阵）→ StageManager（三关流转）
    /// → BattlePipeline（直接使用默认 DefaultDamageCalculator，已允许 0 伤害；MaxRounds=50 安全兜底）→ BuffSystem（3 选 1 永久叠加）
    /// → Stage3 挂载 BossPhaseController（P1/P2/P3 阶段切换、P2 相位偏移闪避、P3 拆分后的 AdvanceOverloadStack() + ComputeOverloadTickDamage(target) 按各自 MaxHp 独立结算）。
    /// 全程仅使用公开 API 串联，不修改任何核心层业务实现。
    /// </summary>
    [TestFixture]
    public class FullLoopSimulationTests
    {
        private const int MaxRoundsLimit = 50;
        private const int SelectedUnitCount = 5;
        private const int BossInitialMaxHp = 680;
        private const int BossInitialAttack = 32;
        private const int BossInitialDefense = 6;
        private const int BossInitialSpeed = 14;

        // ==================================================================
        // 数据：精灵池 / Buff 池 / 关卡敌人
        // ==================================================================

        private static GameConfig CreateConfig()
        {
            return new GameConfig(
                rows: 3,
                cols: 3,
                maxDeployedUnits: SelectedUnitCount,
                totalStages: 3,
                maxRounds: MaxRoundsLimit);
        }

        private static List<UnitTemplate> CreateUnitPool()
        {
            return new List<UnitTemplate>
            {
                new UnitTemplate("rust-golem", RoleType.Tank, 180, 18, 16, 8),
                new UnitTemplate("flame-fox", RoleType.DPS, 110, 32, 6, 12),
                new UnitTemplate("frost-whale", RoleType.Balanced, 140, 24, 11, 11),
                new UnitTemplate("gale-hare", RoleType.Speedster, 95, 22, 6, 20),
                new UnitTemplate("ember-lizard", RoleType.DPS, 105, 30, 5, 13),
                new UnitTemplate("iron-tortoise", RoleType.Tank, 190, 16, 18, 7),
                new UnitTemplate("storm-finch", RoleType.Speedster, 90, 24, 5, 22),
                new UnitTemplate("moss-deer", RoleType.Balanced, 145, 23, 12, 10)
            };
        }

        private static List<BuffDefinition> CreateBuffPool()
        {
            return new List<BuffDefinition>
            {
                new BuffDefinition("buff-spd-15", "全体 SPD+15%", BuffEffectType.GlobalSpeedPercent, 0.15, "全体速度 +15%"),
                new BuffDefinition("buff-atk-3", "全体 ATK+3", BuffEffectType.GlobalAttackFlat, 3, "全体攻击 +3"),
                new BuffDefinition("buff-def-2", "全体 DEF+2", BuffEffectType.GlobalDefenseFlat, 2, "全体防御 +2"),
                new BuffDefinition("buff-hp-10", "全体 MaxHP+10%", BuffEffectType.GlobalMaxHpPercent, 0.10, "全体最大生命 +10%"),
                new BuffDefinition("buff-adj-def-2", "相邻单位 DEF+2", BuffEffectType.AdjacentDefenseFlat, 2, "九宫格相邻友军防御 +2"),
                new BuffDefinition("buff-atk-2", "全体 ATK+2", BuffEffectType.GlobalAttackFlat, 2, "全体攻击 +2")
            };
        }

        private static List<SimUnit> CreateStageEnemies(int stageNumber)
        {
            switch (stageNumber)
            {
                case 1:
                    return new List<SimUnit>
                    {
                        new SimUnit("enemy-rust-puppet-1", RoleType.Balanced, TeamSide.Enemy, 1, 55, 12, 3, 8),
                        new SimUnit("enemy-rust-puppet-2", RoleType.Balanced, TeamSide.Enemy, 2, 55, 12, 3, 8),
                        new SimUnit("enemy-earth-beetle", RoleType.Tank, TeamSide.Enemy, 3, 85, 15, 7, 6)
                    };
                case 2:
                    return new List<SimUnit>
                    {
                        new SimUnit("enemy-lava-hound", RoleType.Tank, TeamSide.Enemy, 1, 160, 24, 10, 10),
                        new SimUnit("enemy-poison-guard-1", RoleType.Balanced, TeamSide.Enemy, 2, 75, 15, 5, 9),
                        new SimUnit("enemy-poison-guard-2", RoleType.Balanced, TeamSide.Enemy, 3, 75, 15, 5, 9)
                    };
                default:
                    throw new ArgumentOutOfRangeException(nameof(stageNumber), stageNumber, "Only stages 1 and 2 contain normal enemies.");
            }
        }

        private static SimUnit CreateBoss()
        {
            return new SimUnit(
                "boss-gear-overmind",
                RoleType.Tank,
                TeamSide.Enemy,
                1,
                BossInitialMaxHp,
                BossInitialAttack,
                BossInitialDefense,
                BossInitialSpeed);
        }

        // ==================================================================
        // 测试替身：可持久化属性的纯 C# 单位
        // ==================================================================

        private sealed class SimUnit : ICharacterBase
        {
            private bool _deathRaised;

            public SimUnit(
                string instanceId,
                RoleType roleType,
                TeamSide teamSide,
                int slotIndex,
                int maxHp,
                int attack,
                int defense,
                int speed)
            {
                InstanceId = instanceId;
                RoleType = roleType;
                TeamSide = teamSide;
                SlotIndex = slotIndex;
                MaxHp = maxHp;
                CurrentHp = maxHp;
                Attack = attack;
                Defense = defense;
                Speed = speed;
            }

            public string InstanceId { get; }
            public RoleType RoleType { get; }
            public TeamSide TeamSide { get; }
            public int SlotIndex { get; private set; }
            public int Row => (SlotIndex - 1) / 3;
            public int Col => (SlotIndex - 1) % 3;
            public bool IsSlotLocked { get; private set; }
            public int MaxHp { get; private set; }
            public int CurrentHp { get; private set; }
            public int Attack { get; private set; }
            public int Defense { get; private set; }
            public int Speed { get; private set; }
            public bool IsAlive => CurrentHp > 0;

            public event Action<ICharacterBase, int, int> HpChanged;
            public event Action<ICharacterBase> Died;
            public event Action<ICharacterBase, int> Revived;
            public event Action<ICharacterBase> TurnStarted;
            public event Action<ICharacterBase> TurnEnded;
            public event Action<ICharacterBase, int, int> SlotChanged;

            /// <summary>测试层：按永久 Buff 结果刷新属性；MaxHp 提升时同步补足新增上限部分（已阵亡单位不复活）。</summary>
            public void ApplyPersistentStats(int maxHp, int attack, int defense, int speed)
            {
                int previousMaxHp = MaxHp;
                MaxHp = maxHp;
                Attack = attack;
                Defense = defense;
                Speed = speed;

                if (CurrentHp > 0 && maxHp > previousMaxHp)
                {
                    CurrentHp = Math.Min(maxHp, CurrentHp + (maxHp - previousMaxHp));
                }

                ClampHp();
            }

            public int TakeDamage(int amount)
            {
                if (amount < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(amount));
                }

                if (!IsAlive || amount == 0)
                {
                    return 0;
                }

                int previousHp = CurrentHp;
                CurrentHp = Math.Max(0, CurrentHp - amount);
                int applied = previousHp - CurrentHp;
                if (applied > 0)
                {
                    HpChanged?.Invoke(this, previousHp, CurrentHp);
                    if (CurrentHp == 0 && !_deathRaised)
                    {
                        _deathRaised = true;
                        Died?.Invoke(this);
                    }
                }

                return applied;
            }

            public int Heal(int amount)
            {
                if (amount < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(amount));
                }

                if (!IsAlive || amount == 0)
                {
                    return 0;
                }

                int previousHp = CurrentHp;
                CurrentHp = Math.Min(MaxHp, CurrentHp + amount);
                int healed = CurrentHp - previousHp;
                if (healed > 0)
                {
                    HpChanged?.Invoke(this, previousHp, CurrentHp);
                }

                return healed;
            }

            public int Revive(int hp)
            {
                if (IsAlive)
                {
                    return 0;
                }

                int previousHp = CurrentHp;
                CurrentHp = Math.Max(1, Math.Min(MaxHp, hp));
                _deathRaised = false;
                HpChanged?.Invoke(this, previousHp, CurrentHp);
                Revived?.Invoke(this, CurrentHp);
                return CurrentHp;
            }

            public void ClampHp()
            {
                if (CurrentHp < 0)
                {
                    CurrentHp = 0;
                }
                else if (CurrentHp > MaxHp)
                {
                    CurrentHp = MaxHp;
                }

                if (CurrentHp == 0 && !_deathRaised)
                {
                    _deathRaised = true;
                    Died?.Invoke(this);
                }
            }

            public void SetSlotIndex(int slotIndex)
            {
                if (IsSlotLocked)
                {
                    throw new InvalidOperationException("Slot is locked.");
                }

                int previous = SlotIndex;
                SlotIndex = slotIndex;
                SlotChanged?.Invoke(this, previous, SlotIndex);
            }

            public void LockSlot()
            {
                IsSlotLocked = true;
            }

            public void OnTurnStart()
            {
                if (IsAlive)
                {
                    TurnStarted?.Invoke(this);
                }
            }

            public void OnTurnEnd()
            {
                if (IsAlive)
                {
                    TurnEnded?.Invoke(this);
                }
            }

            public void Cleanup()
            {
                HpChanged = null;
                Died = null;
                TurnStarted = null;
                TurnEnded = null;
                SlotChanged = null;
            }
        }

        // ==================================================================
        // 测试层伤害计算器：直接委托默认 DefaultDamageCalculator（允许 0 伤害）+ Boss Phase2 相位偏移闪避
        // ==================================================================

        private sealed class BossDodgeDefaultDamageCalculator : IDamageCalculator
        {
            private readonly DefaultDamageCalculator _defaultCalculator = new DefaultDamageCalculator();
            private readonly BossRuntime _bossRuntime;

            public BossDodgeDefaultDamageCalculator(BossRuntime bossRuntime)
            {
                _bossRuntime = bossRuntime;
            }

            public int CalculateDamage(ICharacterBase attacker, ICharacterBase defender)
            {
                if (attacker == null)
                {
                    throw new ArgumentNullException(nameof(attacker));
                }

                if (defender == null)
                {
                    throw new ArgumentNullException(nameof(defender));
                }

                if (_bossRuntime != null && _bossRuntime.TryConsumeDodge(attacker, defender))
                {
                    return 0;
                }

                return _defaultCalculator.CalculateDamage(attacker, defender);
            }
        }

        // ==================================================================
        // Boss 运行期钩子记录
        // ==================================================================

        private sealed class BossRuntime
        {
            public BossRuntime(SimUnit boss)
            {
                Boss = boss;
                Controller = new BossPhaseController(boss);
                Controller.PhaseChanged += OnPhaseChanged;
                TransitionDescriptions = new List<string>();
                DodgeRounds = new List<int>();
                OverloadRounds = new List<int>();
                OverloadStacksPerTick = new List<int>();
                OverloadDamageSummaries = new List<string>();
            }

            public SimUnit Boss { get; }
            public BossPhaseController Controller { get; }
            public int CurrentRound { get; set; }
            public int DodgeTriggers { get; private set; }
            public List<int> DodgeRounds { get; }
            public List<string> TransitionDescriptions { get; }
            public List<int> OverloadRounds { get; }
            public List<int> OverloadStacksPerTick { get; }
            public List<string> OverloadDamageSummaries { get; }

            public bool TryConsumeDodge(ICharacterBase attacker, ICharacterBase defender)
            {
                if (!ReferenceEquals(defender, Boss))
                {
                    return false;
                }

                if (attacker.TeamSide != TeamSide.Player)
                {
                    return false;
                }

                if (Controller.CurrentPhase != BossPhase.Phase2)
                {
                    return false;
                }

                if (!Controller.IsPhaseShiftDodgeActive(CurrentRound))
                {
                    return false;
                }

                DodgeTriggers++;
                if (!DodgeRounds.Contains(CurrentRound))
                {
                    DodgeRounds.Add(CurrentRound);
                }

                return true;
            }

            private void OnPhaseChanged(BossPhaseTransition transition)
            {
                TransitionDescriptions.Add(
                    "第" + CurrentRound + "回合 " + FormatPhase(transition.From)
                    + "→" + FormatPhase(transition.To)
                    + "（HP " + transition.HpPercent + "%）");
            }

            private static string FormatPhase(BossPhase phase)
            {
                switch (phase)
                {
                    case BossPhase.Phase1:
                        return "P1";
                    case BossPhase.Phase2:
                        return "P2";
                    case BossPhase.Phase3:
                        return "P3";
                    default:
                        return phase.ToString();
                }
            }
        }

        // ==================================================================
        // 回放结果模型
        // ==================================================================

        private sealed class StageSimResult
        {
            public int StageNumber { get; set; }
            public StageState State { get; set; }
            public StageState StateAfterBattle { get; set; }
            public BattleOutcome Outcome { get; set; }
            public TeamSide FirstMover { get; set; }
            public int TotalRounds { get; set; }
            public int PlayerTurns { get; set; }
            public int EnemyTurns { get; set; }
            public BossRuntime Boss { get; set; }
            public List<BuffDefinition> BuffChoices { get; set; }
            public BuffDefinition PickedBuff { get; set; }
            public List<string> ActiveBuffNamesAfter { get; set; }
        }

        private sealed class RunResult
        {
            public int Seed { get; set; }
            public List<string> StateTransitions { get; set; } = new List<string>();
            public List<UnitTemplate> SelectedTemplates { get; set; }
            public List<string> OpeningUnitLines { get; set; }
            public List<StageSimResult> Stages { get; set; } = new List<StageSimResult>();
            public StageState FinalState { get; set; }
            public int FinalStageIndex { get; set; }
            public bool IsWin { get; set; }
            public int TotalRounds { get; set; }
            public List<string> AliveUnitLabels { get; set; }
            public List<string> DeadUnitLabels { get; set; }
            public string Report { get; set; }
        }

        // ==================================================================
        // 整局闭环模拟核心
        // ==================================================================

        private static RunResult SimulateRun(int seed, bool buildReport)
        {
            GameConfig config = CreateConfig();
            StageManager manager = new StageManager(config);
            RunResult result = new RunResult { Seed = seed };

            manager.StateChanged += (from, to) => result.StateTransitions.Add(FormatState(from) + " → " + FormatState(to));

            // 1) 随机选精灵（限 5 只、不重复 ID）
            SpriteDraftService draftService = new SpriteDraftService(
                CreateUnitPool(),
                new SeededRandomSource(seed),
                config);
            IReadOnlyList<UnitTemplate> rolledCandidates = draftService.RollUniqueCandidates(draftService.MaxSelectionCount);
            foreach (UnitTemplate candidate in rolledCandidates)
            {
                if (!draftService.TryPick(candidate.UnitId))
                {
                    throw new InvalidOperationException("Failed to pick drafted unit: " + candidate.UnitId);
                }
            }

            List<UnitTemplate> selected = new List<UnitTemplate>(draftService.SelectedUnits);
            if (selected.Count != config.MaxDeployedUnits)
            {
                throw new InvalidOperationException(
                    "Expected " + config.MaxDeployedUnits + " selected units, got " + selected.Count + ".");
            }

            result.SelectedTemplates = selected;

            // 2) 九宫格布阵（槽位 1–5 固定布阵）
            GridFormation formation = new GridFormation(config);
            List<SimUnit> players = new List<SimUnit>(selected.Count);
            result.OpeningUnitLines = new List<string>(selected.Count);
            for (int i = 0; i < selected.Count; i++)
            {
                UnitTemplate template = selected[i];
                int slot = i + 1;
                if (!formation.TryDeploy(template.UnitId, slot))
                {
                    throw new InvalidOperationException("Failed to deploy unit at slot " + slot + ": " + template.UnitId);
                }

                SimUnit unit = new SimUnit(
                    template.UnitId,
                    template.RoleType,
                    TeamSide.Player,
                    slot,
                    template.MaxHp,
                    template.Attack,
                    template.Defense,
                    template.Speed);
                players.Add(unit);
                result.OpeningUnitLines.Add(
                    "  槽位" + slot + " " + template.UnitId + " [" + template.RoleType + "]"
                    + " HP=" + template.MaxHp
                    + " ATK=" + template.Attack
                    + " DEF=" + template.Defense
                    + " SPD=" + template.Speed);
            }

            // 3) 永久 Buff 池（独立固定种子随机源）
            BuffSystem buffSystem = new BuffSystem(
                CreateBuffPool(),
                new SeededRandomSource(unchecked(seed * 7919 + 17)));

            // 4) 三关状态机流转
            manager.StartRun();
            int stageNumber = 1;
            while (IsStageState(manager.CurrentState))
            {
                if ((int)manager.CurrentState != stageNumber)
                {
                    throw new InvalidOperationException(
                        "StageManager state " + manager.CurrentState + " does not match stage number " + stageNumber + ".");
                }

                StageSimResult stageResult = stageNumber == 3
                    ? RunBossStage(players, config)
                    : RunNormalStage(stageNumber, players, config);
                result.Stages.Add(stageResult);
                result.TotalRounds += stageResult.TotalRounds;

                StageState nextState = manager.AdvanceAfterBattle(stageResult.Outcome);
                stageResult.StateAfterBattle = nextState;

                if (stageResult.Outcome == BattleOutcome.PlayerWin)
                {
                    // 5) 战后 3 选 1 永久 Buff
                    IReadOnlyList<BuffDefinition> choices = buffSystem.RollChoices(3);
                    if (choices.Count == 0)
                    {
                        throw new InvalidOperationException("Buff choices should not be empty.");
                    }

                    int rawIndex = unchecked(seed + stageNumber * 31);
                    int pickIndex = ((rawIndex % choices.Count) + choices.Count) % choices.Count;
                    BuffDefinition picked = choices[pickIndex];
                    if (!buffSystem.ApplyChoice(picked.BuffId))
                    {
                        throw new InvalidOperationException("Failed to apply buff choice: " + picked.BuffId);
                    }

                    stageResult.BuffChoices = new List<BuffDefinition>(choices);
                    stageResult.PickedBuff = picked;
                    stageResult.ActiveBuffNamesAfter = buffSystem.ActiveBuffs.Select(b => b.DisplayName).ToList();

                    RecalculatePlayerStats(players, selected, formation, buffSystem, config);

                    if (nextState == StageState.Win)
                    {
                        break;
                    }

                    stageNumber++;
                    if (nextState != (StageState)stageNumber)
                    {
                        throw new InvalidOperationException(
                            "Unexpected stage transition: " + nextState + " after stage " + (stageNumber - 1) + ".");
                    }
                }
                else
                {
                    if (nextState != StageState.GameOver)
                    {
                        throw new InvalidOperationException(
                            "Non-win battle outcome " + stageResult.Outcome + " should enter GameOver, got " + nextState + ".");
                    }

                    break;
                }
            }

            result.FinalState = manager.CurrentState;
            result.FinalStageIndex = manager.CurrentStageIndex;
            result.IsWin = result.FinalState == StageState.Win;

            result.AliveUnitLabels = players
                .Where(p => p.IsAlive)
                .Select(p => "槽位" + p.SlotIndex + " " + p.InstanceId + "（HP " + p.CurrentHp + "/" + p.MaxHp + "）")
                .ToList();
            result.DeadUnitLabels = players
                .Where(p => !p.IsAlive)
                .Select(p => "槽位" + p.SlotIndex + " " + p.InstanceId + "（HP 0/" + p.MaxHp + "，隐身待机）")
                .ToList();

            if (buildReport)
            {
                result.Report = BuildReport(result);
            }

            return result;
        }

        private static StageSimResult RunNormalStage(int stageNumber, List<SimUnit> players, GameConfig config)
        {
            List<SimUnit> enemies = CreateStageEnemies(stageNumber);
            List<ICharacterBase> playerUnits = players.Cast<ICharacterBase>().ToList();
            List<ICharacterBase> enemyUnits = enemies.Cast<ICharacterBase>().ToList();

            BattlePipeline pipeline = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new BossDodgeDefaultDamageCalculator(null));
            pipeline.Initialize(playerUnits, enemyUnits);

            BattleResult battleResult = pipeline.RunToEnd();

            return new StageSimResult
            {
                StageNumber = stageNumber,
                State = (StageState)stageNumber,
                Outcome = battleResult.Outcome,
                FirstMover = battleResult.FirstMover,
                TotalRounds = battleResult.TotalRounds,
                PlayerTurns = battleResult.PlayerTurns,
                EnemyTurns = battleResult.EnemyTurns
            };
        }

        private static StageSimResult RunBossStage(List<SimUnit> players, GameConfig config)
        {
            SimUnit boss = CreateBoss();
            BossRuntime bossRuntime = new BossRuntime(boss);

            List<ICharacterBase> playerUnits = players.Cast<ICharacterBase>().ToList();
            List<ICharacterBase> enemyUnits = new List<ICharacterBase> { boss };

            BattlePipeline pipeline = new BattlePipeline(
                config,
                new RowPriorityTargetSelector(config),
                new BossDodgeDefaultDamageCalculator(bossRuntime));

            pipeline.ActionExecuted += record =>
            {
                if (StringComparer.Ordinal.Equals(record.TargetId, boss.InstanceId))
                {
                    bossRuntime.Controller.EvaluatePhase();
                }
            };

            pipeline.Initialize(playerUnits, enemyUnits);

            while (pipeline.Outcome == BattleOutcome.Ongoing)
            {
                int upcomingRound = pipeline.CurrentRound + 1;
                bossRuntime.CurrentRound = upcomingRound;

                // P3 自毁倒计时：每回合仅调用 1 次 AdvanceOverloadStack() 叠 1 层，
                // 再用纯查询 ComputeOverloadTickDamage(target) 对每名存活我方按自身 MaxHp 独立结算跳伤。
                if (bossRuntime.Controller.CurrentPhase == BossPhase.Phase3)
                {
                    if (players.Any(p => p.IsAlive))
                    {
                        int stacks = bossRuntime.Controller.AdvanceOverloadStack();
                        bossRuntime.OverloadRounds.Add(upcomingRound);
                        bossRuntime.OverloadStacksPerTick.Add(stacks);

                        List<string> perTarget = new List<string>();
                        for (int i = 0; i < players.Count; i++)
                        {
                            SimUnit player = players[i];
                            if (!player.IsAlive)
                            {
                                continue;
                            }

                            int tickDamage = bossRuntime.Controller.ComputeOverloadTickDamage(player);
                            player.TakeDamage(tickDamage);
                            perTarget.Add(
                                "槽位" + player.SlotIndex + "(MaxHp " + player.MaxHp + ")=" + tickDamage);
                        }

                        bossRuntime.OverloadDamageSummaries.Add(string.Join("、", perTarget));
                    }
                }

                bool stepped = pipeline.StepRound();
                if (!stepped)
                {
                    break;
                }

                bossRuntime.Controller.EvaluatePhase();
            }

            return new StageSimResult
            {
                StageNumber = 3,
                State = StageState.Stage3,
                Outcome = pipeline.Outcome,
                FirstMover = pipeline.FirstMover,
                TotalRounds = pipeline.CurrentRound,
                PlayerTurns = pipeline.PlayerTurnCount,
                EnemyTurns = pipeline.EnemyTurnCount,
                Boss = bossRuntime
            };
        }

        private static void RecalculatePlayerStats(
            List<SimUnit> players,
            List<UnitTemplate> templates,
            GridFormation formation,
            BuffSystem buffSystem,
            IGameConfig config)
        {
            IReadOnlyDictionary<int, string> snapshot = formation.GetDeployedSnapshot();

            for (int i = 0; i < players.Count; i++)
            {
                SimUnit player = players[i];
                UnitTemplate template = templates[i];
                StatBonus bonus = buffSystem.ComputeUnitBonus(player.SlotIndex, snapshot, config.Cols);

                int maxHp = template.MaxHp
                    + (int)Math.Round(template.MaxHp * bonus.MaxHpPercent, MidpointRounding.AwayFromZero);
                int attack = template.Attack + bonus.AttackFlat;
                int defense = template.Defense + bonus.DefenseFlat;
                int speed = (int)Math.Round(
                    template.Speed * (1.0 + bonus.SpeedPercent),
                    MidpointRounding.AwayFromZero);

                player.ApplyPersistentStats(
                    Math.Max(0, maxHp),
                    Math.Max(0, attack),
                    Math.Max(0, defense),
                    Math.Max(0, speed));
            }
        }

        // ==================================================================
        // 报告构建
        // ==================================================================

        private static string BuildReport(RunResult result)
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("=============== 整局闭环战报 | Seed=" + result.Seed + " ===============");
            builder.AppendLine("【开局精灵】共 " + result.OpeningUnitLines.Count + " 只（3×3 九宫格布阵，槽位 1–5 固定属性快照）");
            foreach (string line in result.OpeningUnitLines)
            {
                builder.AppendLine(line);
            }

            builder.AppendLine("【状态机流转】" + string.Join("，", result.StateTransitions));

            for (int i = 0; i < result.Stages.Count; i++)
            {
                StageSimResult stage = result.Stages[i];
                builder.AppendLine(
                    "【Stage " + stage.StageNumber + "】"
                    + " 先手: " + SideName(stage.FirstMover)
                    + " | 大回合数: " + stage.TotalRounds
                    + " | 我方小回合: " + stage.PlayerTurns
                    + " | 敌方小回合: " + stage.EnemyTurns);
                builder.AppendLine(
                    "  胜负: " + OutcomeName(stage.Outcome)
                    + "（" + OutcomeReason(stage.Outcome) + "）→ 状态推进至 " + FormatState(stage.StateAfterBattle));

                if (stage.Boss != null)
                {
                    BossRuntime bossRuntime = stage.Boss;
                    builder.AppendLine(
                        "  Boss【九重齿轮主脑】"
                        + " 初值 HP=" + BossInitialMaxHp
                        + " ATK=" + BossInitialAttack
                        + " DEF=" + BossInitialDefense
                        + " SPD=" + BossInitialSpeed
                        + " | 终局 HP=" + bossRuntime.Boss.CurrentHp + "/" + bossRuntime.Boss.MaxHp
                        + "（" + (bossRuntime.Boss.IsAlive ? "存活" : "已击破") + "）");
                    builder.AppendLine(
                        "  Boss 阶段切换: "
                        + (bossRuntime.TransitionDescriptions.Count == 0
                            ? "无（未跨过 66% / 33% 阈值）"
                            : string.Join("；", bossRuntime.TransitionDescriptions)));
                    builder.AppendLine(
                        "  相位偏移闪避: 触发 " + bossRuntime.DodgeTriggers + " 次"
                        + (bossRuntime.DodgeRounds.Count == 0
                            ? string.Empty
                            : "（第 " + string.Join("、", bossRuntime.DodgeRounds) + " 回合）"));
                    builder.AppendLine(
                        "  过载: 共结算 " + bossRuntime.OverloadStacksPerTick.Count + " 次，最终层数 "
                        + bossRuntime.Controller.OverloadStacks
                        + (bossRuntime.OverloadStacksPerTick.Count == 0
                            ? string.Empty
                            : "（" + string.Join("；", BuildOverloadDetails(bossRuntime)) + "）"));
                }

                if (stage.PickedBuff != null)
                {
                    builder.AppendLine(
                        "  战后 3 选 1 Buff 候选: "
                        + string.Join(" / ", stage.BuffChoices.Select(FormatBuff)));
                    builder.AppendLine("  实际选中: " + FormatBuff(stage.PickedBuff));
                    builder.AppendLine(
                        "  当前永久 Buff（" + stage.ActiveBuffNamesAfter.Count + "）: "
                        + string.Join("、", stage.ActiveBuffNamesAfter));
                }
                else
                {
                    builder.AppendLine("  未通关，本轮无 Buff 选择");
                }
            }

            builder.AppendLine("【终局】");
            builder.AppendLine(
                "  结果: " + (result.IsWin ? "Win（三关全通）" : "GameOver（止步 " + FormatState((StageState)result.FinalStageIndex) + "）")
                + " | 最终关卡号: " + result.FinalStageIndex
                + " | 累计大回合数: " + result.TotalRounds);
            builder.AppendLine(
                "  存活单位（" + result.AliveUnitLabels.Count + "）: "
                + (result.AliveUnitLabels.Count == 0 ? "无" : string.Join("，", result.AliveUnitLabels)));
            builder.AppendLine(
                "  阵亡待机单位（" + result.DeadUnitLabels.Count + "）: "
                + (result.DeadUnitLabels.Count == 0 ? "无" : string.Join("，", result.DeadUnitLabels)));

            return builder.ToString();
        }

        private static IEnumerable<string> BuildOverloadDetails(BossRuntime runtime)
        {
            for (int i = 0; i < runtime.OverloadStacksPerTick.Count; i++)
            {
                yield return "第" + runtime.OverloadRounds[i] + "回合 " + runtime.OverloadStacksPerTick[i]
                    + " 层 / 跳伤 " + runtime.OverloadDamageSummaries[i];
            }
        }

        private static string FormatBuff(BuffDefinition buff)
        {
            return buff.DisplayName + "(" + buff.BuffId + ")";
        }

        private static string SideName(TeamSide side)
        {
            return side == TeamSide.Player ? "我方(Player)" : "敌方(Enemy)";
        }

        private static string OutcomeName(BattleOutcome outcome)
        {
            return outcome.ToString();
        }

        private static string OutcomeReason(BattleOutcome outcome)
        {
            switch (outcome)
            {
                case BattleOutcome.PlayerWin:
                    return "敌方全灭";
                case BattleOutcome.EnemyWin:
                    return "我方全灭";
                case BattleOutcome.MaxRoundsReached:
                    return "达到 MaxRounds=" + MaxRoundsLimit + " 兜底上限";
                default:
                    return "战斗进行中";
            }
        }

        private static string FormatState(StageState state)
        {
            return state.ToString();
        }

        private static bool IsStageState(StageState state)
        {
            return state == StageState.Stage1
                || state == StageState.Stage2
                || state == StageState.Stage3;
        }

        // ==================================================================
        // 验收测试：固定种子整局文字回放
        // ==================================================================

        [Test]
        public void FullLoop_FixedSeed_IsDeterministicAndProducesReadableReport()
        {
            RunResult first = SimulateRun(20261223, buildReport: true);
            RunResult second = SimulateRun(20261223, buildReport: true);

            Assert.AreEqual(first.Report, second.Report, "相同固定种子整局闭环文字回放必须完全一致。");
            Assert.AreEqual(SelectedUnitCount, first.SelectedTemplates.Count);
            Assert.AreEqual(
                SelectedUnitCount,
                first.SelectedTemplates.Select(t => t.UnitId).Distinct(StringComparer.Ordinal).Count(),
                "开局 5 只精灵 ID 不得重复。");
            Assert.GreaterOrEqual(first.Stages.Count, 1);
            Assert.LessOrEqual(first.Stages.Count, 3);
            Assert.IsTrue(
                first.FinalState == StageState.Win || first.FinalState == StageState.GameOver,
                "整局终局必须为 Win 或 GameOver，实际: " + first.FinalState);
            Assert.AreEqual(first.Stages.Count, first.FinalStageIndex, "终局应保留最后到达的关号。");

            foreach (StageSimResult stage in first.Stages)
            {
                Assert.AreNotEqual(BattleOutcome.Ongoing, stage.Outcome, "每场战斗必须终止。");
                Assert.GreaterOrEqual(stage.TotalRounds, 1);
                Assert.LessOrEqual(stage.TotalRounds, MaxRoundsLimit, "战斗不得突破 MaxRounds 兜底。");
            }

            if (first.Stages[0].Outcome == BattleOutcome.PlayerWin)
            {
                Assert.IsNotNull(first.Stages[0].PickedBuff, "通关后必须完成一次 3 选 1 Buff 选择。");
                Assert.AreEqual(3, first.Stages[0].BuffChoices.Count);
            }

            StringAssert.Contains("【开局精灵】", first.Report);
            StringAssert.Contains("【状态机流转】", first.Report);
            StringAssert.Contains("【Stage 1】", first.Report);
            StringAssert.Contains("【终局】", first.Report);
            StringAssert.Contains("阵亡待机单位", first.Report);

            TestContext.WriteLine(first.Report);
        }

        [Test]
        public void FullLoop_BossStage_WiresPhaseDodgeAndOverloadHooks()
        {
            // 遍历固定种子，找到至少一场真正进入 Stage3 且完成 Boss 阶段切换的整局，验证 Boss 链路确实挂载生效。
            bool foundBossBattle = false;
            bool foundPhaseShift = false;

            for (int seed = 1; seed <= 400 && (!foundBossBattle || !foundPhaseShift); seed++)
            {
                RunResult run = SimulateRun(seed, buildReport: false);
                for (int i = 0; i < run.Stages.Count; i++)
                {
                    StageSimResult stage = run.Stages[i];
                    if (stage.StageNumber != 3 || stage.Boss == null)
                    {
                        continue;
                    }

                    foundBossBattle = true;
                    BossRuntime boss = stage.Boss;

                    Assert.AreEqual(
                        boss.OverloadStacksPerTick.Count,
                        boss.Controller.OverloadStacks,
                        "过载每回合叠 1 层，结算次数应与最终层数一致。");

                    if (boss.Controller.CurrentPhase == BossPhase.Phase2 || boss.Controller.CurrentPhase == BossPhase.Phase3)
                    {
                        Assert.GreaterOrEqual(boss.TransitionDescriptions.Count, 1, "进入 P2/P3 必须有阶段切换记录。");
                    }

                    if (boss.DodgeRounds.Count > 0)
                    {
                        foreach (int round in boss.DodgeRounds)
                        {
                            Assert.AreEqual(0, round % 2, "P2 相位偏移只应在偶数回合触发。");
                            Assert.Greater(round, 0);
                        }

                        Assert.Greater(boss.DodgeTriggers, 0);
                        foundPhaseShift = true;
                    }

                    if (boss.OverloadStacksPerTick.Count > 0)
                    {
                        Assert.Greater(boss.Controller.OverloadStacks, 0);
                    }
                }
            }

            Assert.IsTrue(foundBossBattle, "固定种子扫描范围内应至少出现 1 场 Stage3 Boss 战。");
            Assert.IsTrue(foundPhaseShift, "固定种子扫描范围内应至少触发 1 次 Phase2 相位偏移闪避。");
        }

        // ==================================================================
        // 验收测试：3 组固定种子 × 20 局冒烟统计
        // ==================================================================

        [Test]
        public void FullLoop_Smoke_ThreeSeedGroupsOfTwentyRuns_TerminateWithoutExceptionOrDeadLoop()
        {
            int[] groupSeeds = { 101, 202, 303 };
            const int runsPerGroup = 20;

            int totalRuns = 0;
            int totalWins = 0;
            int totalGameOver = 0;
            int totalBattles = 0;
            int totalMaxRoundsBattles = 0;
            long totalRounds = 0;
            var outcomeCounts = new Dictionary<BattleOutcome, int>();

            TestContext.WriteLine("================ T06.5 整局闭环冒烟统计（3 组固定种子 × 20 局） ================");

            foreach (int groupSeed in groupSeeds)
            {
                int groupWins = 0;
                int groupGameOver = 0;
                int groupBattles = 0;
                int groupMaxRoundsBattles = 0;
                long groupRounds = 0;

                for (int runIndex = 0; runIndex < runsPerGroup; runIndex++)
                {
                    int seed = groupSeed * 1000 + runIndex;
                    RunResult run = SimulateRun(seed, buildReport: false);

                    Assert.AreEqual(SelectedUnitCount, run.SelectedTemplates.Count);
                    Assert.AreEqual(
                        SelectedUnitCount,
                        run.SelectedTemplates.Select(t => t.UnitId).Distinct(StringComparer.Ordinal).Count());
                    Assert.IsTrue(
                        run.FinalState == StageState.Win || run.FinalState == StageState.GameOver,
                        "Seed " + seed + " 未正确终止，终局状态: " + run.FinalState);
                    Assert.GreaterOrEqual(run.Stages.Count, 1);
                    Assert.LessOrEqual(run.Stages.Count, 3);
                    Assert.AreEqual(run.Stages.Count, run.FinalStageIndex);

                    int expectedBuffs = 0;
                    for (int i = 0; i < run.Stages.Count; i++)
                    {
                        StageSimResult stage = run.Stages[i];
                        Assert.AreEqual(i + 1, stage.StageNumber, "关卡编号应按 1→2→3 顺序推进。");
                        Assert.AreEqual((StageState)(i + 1), stage.State);
                        Assert.AreNotEqual(BattleOutcome.Ongoing, stage.Outcome, "Seed " + seed + " 存在未终止战斗。");
                        Assert.GreaterOrEqual(stage.TotalRounds, 1);
                        Assert.LessOrEqual(stage.TotalRounds, MaxRoundsLimit, "Seed " + seed + " 突破 MaxRounds 上限。");

                        groupRounds += stage.TotalRounds;
                        groupBattles++;
                        if (stage.Outcome == BattleOutcome.MaxRoundsReached)
                        {
                            groupMaxRoundsBattles++;
                        }

                        if (!outcomeCounts.ContainsKey(stage.Outcome))
                        {
                            outcomeCounts[stage.Outcome] = 0;
                        }

                        outcomeCounts[stage.Outcome]++;

                        if (stage.Outcome == BattleOutcome.PlayerWin)
                        {
                            expectedBuffs++;
                            Assert.IsNotNull(stage.PickedBuff, "PlayerWin 后必须有已选 Buff。");
                            Assert.AreEqual(3, stage.BuffChoices.Count, "每次通关后应提供 3 个 Buff 候选。");
                            Assert.AreEqual(
                                expectedBuffs,
                                stage.ActiveBuffNamesAfter.Count,
                                "永久 Buff 应逐关累加且不可撤销。");
                        }
                        else
                        {
                            Assert.IsNull(stage.PickedBuff, "未通关不应选择 Buff。");
                        }
                    }

                    if (run.IsWin)
                    {
                        groupWins++;
                    }
                    else
                    {
                        groupGameOver++;
                    }

                    totalRuns++;
                }

                totalWins += groupWins;
                totalGameOver += groupGameOver;
                totalBattles += groupBattles;
                totalMaxRoundsBattles += groupMaxRoundsBattles;
                totalRounds += groupRounds;

                TestContext.WriteLine(
                    "[种子组 " + groupSeed + "] " + runsPerGroup + " 局：通关 " + groupWins
                    + "（胜率 " + (groupWins * 100.0 / runsPerGroup).ToString("F1") + "%），"
                    + "GameOver " + groupGameOver + "，"
                    + "平均每局总回合 " + (groupRounds / (double)runsPerGroup).ToString("F2") + "，"
                    + "平均每场战斗回合 " + (groupRounds / (double)groupBattles).ToString("F2") + "，"
                    + "MaxRounds 兜底场次 " + groupMaxRoundsBattles + "。");
            }

            TestContext.WriteLine(
                "[60 局汇总] 通关 " + totalWins + "/" + totalRuns
                + "（总胜率 " + (totalWins * 100.0 / totalRuns).ToString("F1") + "%），"
                + "GameOver " + totalGameOver + "，"
                + "总战斗场次 " + totalBattles + "，"
                + "平均每局总回合 " + (totalRounds / (double)totalRuns).ToString("F2") + "，"
                + "平均每场战斗回合 " + (totalRounds / (double)totalBattles).ToString("F2") + "，"
                + "MaxRounds 兜底场次 " + totalMaxRoundsBattles + "。");
            TestContext.WriteLine(
                "战斗结果分布："
                + string.Join("，", outcomeCounts.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value)));

            Assert.AreEqual(60, totalRuns, "冒烟应完整执行 3×20=60 局。");
            Assert.AreEqual(60, totalWins + totalGameOver);
            Assert.Greater(totalBattles, 0);
            Assert.Greater(totalRounds, 0);
        }
    }
}
