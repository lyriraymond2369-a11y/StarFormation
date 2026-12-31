using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Stage;
using StarGrid.Core.Draft;
using StarGrid.Core.Grid;
using StarGrid.Core.Keywords;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.UI;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T18 EditMode 验收测试：
    /// 1) RarityTier 契约与默认值/不可变性（CharacterProfile / UnitTemplate / BuffDefinition / BuffCatalog）；
    /// 2) 开局随机化（同 seed 确定性、多 seed 多样性、前排保底 + 前排槽位属于 1/2/3）；
    /// 3) 援军防重随机（排除已持有 UnitId、同 seed 确定、按节点档位星级保底）；
    /// 4) RewardPoolResolver 三档权重与保底（Battle / Elite / Boss）、RelicCatalog 与 RelicInventory 防重；
    /// 5) CharacterTemplateCatalog 单点创建完整性校验 + KeywordTextParser 令牌解析；
    /// 6) UI 星级展示与禁用符号检查、StarGrid.Core noEngineReferences 纯净度。
    /// </summary>
    [TestFixture]
    public class T18RarityDraftRewardsAndRelicsTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        // ==================================================================
        // 通用辅助
        // ==================================================================

        private static KeywordTextParser CreateParser()
        {
            return new KeywordTextParser(KeywordCatalog.CreateDefault());
        }

        private static string[] ExtractBracketTokens(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Array.Empty<string>();
            }

            var tokens = new List<string>();
            int index = 0;
            while (index < text.Length)
            {
                int open = text.IndexOf(KeywordTextParser.TokenOpenBracket, index);
                if (open < 0)
                {
                    break;
                }

                int close = text.IndexOf(KeywordTextParser.TokenCloseBracket, open + 1);
                if (close < 0)
                {
                    break;
                }

                tokens.Add(text.Substring(open, close - open + 1));
                index = close + 1;
            }

            return tokens.ToArray();
        }

        private static void AssertAllBracketTokensParse(KeywordTextParser parser, string text, string context, ICollection<string> customKeywordNames = null, bool requireAtLeastOneToken = true)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(text), "Token text should not be empty: " + context);
            string[] tokens = ExtractBracketTokens(text);
            if (requireAtLeastOneToken)
            {
                Assert.Greater(tokens.Length, 0, "Expected at least one 【】 token in: " + context + " -> " + text);
            }

            KeywordParseResult parsed = parser.Parse(text);
            Assert.AreEqual(text, parsed.OriginalText, "Parser must preserve original text: " + context);
            Assert.AreEqual(text, string.Concat(parsed.Tokens.Select(t => t.Text)), "Token text must reconstruct source: " + context);
            if (requireAtLeastOneToken && customKeywordNames == null)
            {
                Assert.Greater(parsed.Keywords.Count, 0, "Expected parsed keywords: " + context + " -> " + text);
            }

            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i];
                string inner = token.Length >= 2 ? token.Substring(1, token.Length - 2) : token;
                if (customKeywordNames != null && customKeywordNames.Contains(inner))
                {
                    continue;
                }

                Assert.IsTrue(
                    parser.TryParseSingleToken(token, out KeywordTextToken tokenResult),
                    $"Token '{token}' failed to parse in {context}: {text}");
                Assert.IsTrue(tokenResult.IsKeyword, $"Token '{token}' must resolve to registered keyword in {context}: {text}");
                Assert.AreEqual(token, tokenResult.Text, "Canonical token text mismatch: " + context);
            }
        }

        private static IReadOnlyDictionary<RarityTier, int> Weights(int one, int two, int three)
        {
            return new Dictionary<RarityTier, int>
            {
                [RarityTier.OneStar] = one,
                [RarityTier.TwoStar] = two,
                [RarityTier.ThreeStar] = three
            };
        }

        private static bool IsFrontline(RoleType role)
        {
            return role == RoleType.Tank || role == RoleType.Balanced;
        }

        private static UnitTemplate FindTemplate(IReadOnlyList<UnitTemplate> templates, string unitId)
        {
            for (int i = 0; i < templates.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(templates[i].UnitId, unitId))
                {
                    return templates[i];
                }
            }

            return null;
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, "Missing private field: " + fieldName);
            field.SetValue(target, value);
        }

        private static object InvokePrivate(object target, string methodName, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethod(methodName, PrivateInstance);
            Assert.IsNotNull(method, "Missing private method: " + methodName);
            return method.Invoke(target, args);
        }

        private static GameSessionPresenter CreatePresenter(out GameObject host)
        {
            host = new GameObject("T18_GameSessionPresenter_TestHost");
            var mainView = host.AddComponent<MainBattleView>();
            var presenter = host.AddComponent<GameSessionPresenter>();
            SetPrivateField(presenter, "mainBattleView", mainView);
            return presenter;
        }

        private static MapConfig CreateLinearCombatConfig(int seed)
        {
            return new MapConfig(
                layerCount: 3,
                minNodesPerLayer: 1,
                maxNodesPerLayer: 1,
                seed: seed,
                battleWeight: 0,
                eliteWeight: 100,
                eventWeight: 0,
                restWeight: 0,
                shopWeight: 0,
                forceFirstLayerBattle: true,
                guaranteeRestBeforeBoss: false,
                forbidConsecutiveElite: true,
                forbidConsecutiveShop: true,
                rewardWeight: 0,
                guaranteeEventAndRewardOnEveryPath: false);
        }

        private static BattleResult CreateWinResult()
        {
            return new BattleResult(
                BattleOutcome.PlayerWin,
                TeamSide.Player,
                totalRounds: 1,
                playerTurns: 1,
                enemyTurns: 0,
                actionLog: new List<BattleActionRecord>());
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        // ==================================================================
        // Part 1: RarityTier 契约与默认值 / 不可变性
        // ==================================================================

        [Test]
        public void RarityTier_ValuesAndUtility_Contracts()
        {
            Assert.AreEqual(1, (int)RarityTier.OneStar);
            Assert.AreEqual(2, (int)RarityTier.TwoStar);
            Assert.AreEqual(3, (int)RarityTier.ThreeStar);

            Assert.IsTrue(RarityTierUtility.IsDefined(RarityTier.OneStar));
            Assert.IsTrue(RarityTierUtility.IsDefined(RarityTier.TwoStar));
            Assert.IsTrue(RarityTierUtility.IsDefined(RarityTier.ThreeStar));
            Assert.IsFalse(RarityTierUtility.IsDefined((RarityTier)0));
            Assert.IsFalse(RarityTierUtility.IsDefined((RarityTier)4));
            Assert.IsFalse(RarityTierUtility.IsDefined((RarityTier)(-1)));

            Assert.AreEqual("1星", RarityTierUtility.FormatLabel(RarityTier.OneStar));
            Assert.AreEqual("2星", RarityTierUtility.FormatLabel(RarityTier.TwoStar));
            Assert.AreEqual("3星", RarityTierUtility.FormatLabel(RarityTier.ThreeStar));
            Assert.AreEqual("[1星]", RarityTierUtility.FormatBracketTag(RarityTier.OneStar));
            Assert.AreEqual("[2星]", RarityTierUtility.FormatBracketTag(RarityTier.TwoStar));
            Assert.AreEqual("[3星]", RarityTierUtility.FormatBracketTag(RarityTier.ThreeStar));
            Assert.AreEqual("1星", BuffCatalog.FormatRarityName(RarityTier.OneStar));
            Assert.AreEqual("3星", BuffCatalog.FormatRarityName(RarityTier.ThreeStar));

            StringAssert.Contains("3星", RarityTierUtility.FormatRichTextLabel(RarityTier.ThreeStar));
            StringAssert.Contains("<color=", RarityTierUtility.FormatRichTextLabel(RarityTier.TwoStar));
            Assert.IsFalse(RarityTierUtility.FormatRichTextLabel(RarityTier.ThreeStar).Contains("\u25B6"));

            Assert.Throws<ArgumentOutOfRangeException>(() => RarityTierUtility.Validate((RarityTier)0, "rarity"));
            Assert.Throws<ArgumentOutOfRangeException>(() => RarityTierUtility.Validate((RarityTier)4, "rarity"));
            Assert.DoesNotThrow(() => RarityTierUtility.Validate(RarityTier.TwoStar, "rarity"));
        }

        [Test]
        public void CharacterProfile_DefaultRarityIsOneStar_ExplicitRarityIsImmutable()
        {
            CharacterProfile defaultProfile = new CharacterProfile(
                displayName: "测试角色",
                title: "测试称号",
                basicAttackName: "测试普攻",
                basicAttackDescription: "造成【伤害提升-10】。",
                ultimateName: "测试大招",
                ultimateDescription: "获得【护盾-100】（大招·待实装）。");

            Assert.AreEqual(RarityTier.OneStar, defaultProfile.Rarity);

            CharacterProfile explicitProfile = new CharacterProfile(
                displayName: "三星角色",
                title: "测试称号",
                basicAttackName: "测试普攻",
                basicAttackDescription: "造成【伤害提升-10】。",
                ultimateName: "测试大招",
                ultimateDescription: "获得【护盾-100】（大招·待实装）。",
                rarity: RarityTier.ThreeStar);

            Assert.AreEqual(RarityTier.ThreeStar, explicitProfile.Rarity);
            Assert.AreEqual(RarityTier.OneStar, defaultProfile.Rarity, "Explicit profile must not mutate default profile.");

            Assert.IsFalse(
                typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.Rarity)).SetMethod != null
                && typeof(CharacterProfile).GetProperty(nameof(CharacterProfile.Rarity)).SetMethod.IsPublic,
                "Rarity must be read-only.");

            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterProfile(
                displayName: "非法星级",
                title: "测试称号",
                basicAttackName: "测试普攻",
                basicAttackDescription: "造成【伤害提升-10】。",
                ultimateName: "测试大招",
                ultimateDescription: "获得【护盾-100】。",
                rarity: (RarityTier)4));
        }

        [Test]
        public void UnitTemplate_DefaultRarityIsOneStar_ExplicitRarityIsImmutable()
        {
            UnitTemplate oldCtor = new UnitTemplate("unit_star_default", RoleType.Tank, 100, 20, 10, 9);
            Assert.AreEqual(RarityTier.OneStar, oldCtor.Rarity);

            UnitTemplate explicitTwo = new UnitTemplate("unit_star_two", RoleType.DPS, 120, 34, 7, 13, RarityTier.TwoStar);
            Assert.AreEqual(RarityTier.TwoStar, explicitTwo.Rarity);
            Assert.AreEqual(RarityTier.OneStar, oldCtor.Rarity);

            Assert.IsNull(typeof(UnitTemplate).GetProperty(nameof(UnitTemplate.Rarity)).SetMethod);
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new UnitTemplate("unit_star_bad", RoleType.Tank, 100, 20, 10, 9, (RarityTier)0));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new UnitTemplate("unit_star_neg", RoleType.Tank, -1, 20, 10, 9));
            Assert.Throws<ArgumentException>(
                () => new UnitTemplate(" ", RoleType.Tank, 100, 20, 10, 9));
        }

        [Test]
        public void BuffDefinition_DefaultRarityIsOneStar_AndCatalogCoversAllTiers()
        {
            BuffDefinition legacy = new BuffDefinition("buff_legacy", "旧构造", BuffEffectType.GlobalAttackFlat, 5.0);
            Assert.AreEqual(RarityTier.OneStar, legacy.Rarity);

            BuffDefinition fullDefault = new BuffDefinition(
                "buff_full_default",
                "完整构造默认",
                BuffEffectType.GlobalDefenseFlat,
                4.0,
                "提供【防御提升-4】",
                BuffCategory.BaseStat,
                "全队",
                3);
            Assert.AreEqual(RarityTier.OneStar, fullDefault.Rarity);

            BuffDefinition explicitThree = new BuffDefinition(
                "buff_full_three",
                "三星战意",
                BuffEffectType.BattleFervorPerHit,
                1.0,
                "触发【伤害提升-10】",
                BuffCategory.ArmorBreakFervor,
                "全队",
                2,
                "战意叠层",
                4,
                RarityTier.ThreeStar);
            Assert.AreEqual(RarityTier.ThreeStar, explicitThree.Rarity);
            Assert.AreEqual(RarityTier.OneStar, fullDefault.Rarity);

            Assert.IsNull(typeof(BuffDefinition).GetProperty(nameof(BuffDefinition.Rarity)).SetMethod);
            Assert.Throws<ArgumentOutOfRangeException>(() => new BuffDefinition(
                "buff_bad_rarity",
                "非法星级",
                BuffEffectType.GlobalAttackFlat,
                1.0,
                string.Empty,
                BuffCategory.BaseStat,
                "全队",
                1,
                string.Empty,
                0,
                (RarityTier)9));

            IReadOnlyList<BuffDefinition> pool = BuffCatalog.CreateDefaultPool();
            Assert.GreaterOrEqual(pool.Count, 18, "Default buff pool should contain at least 18 entries.");

            var seenByRarity = new Dictionary<RarityTier, int>
            {
                [RarityTier.OneStar] = 0,
                [RarityTier.TwoStar] = 0,
                [RarityTier.ThreeStar] = 0
            };
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition buff = pool[i];
                Assert.IsNotNull(buff);
                Assert.IsTrue(seenIds.Add(buff.BuffId), "Duplicate buff id: " + buff.BuffId);
                Assert.IsTrue(RarityTierUtility.IsDefined(buff.Rarity), "Buff rarity must be valid: " + buff.BuffId);
                seenByRarity[buff.Rarity]++;
            }

            Assert.Greater(seenByRarity[RarityTier.OneStar], 0, "Catalog should contain 1-star buffs.");
            Assert.Greater(seenByRarity[RarityTier.TwoStar], 0, "Catalog should contain 2-star buffs.");
            Assert.Greater(seenByRarity[RarityTier.ThreeStar], 0, "Catalog should contain 3-star buffs.");
        }

        [Test]
        public void BuffSystem_RollChoicesByWeights_RespectsRarityWeightsAndFallbacks()
        {
            var pool = new List<BuffDefinition>
            {
                new BuffDefinition("w_one", "一星", BuffEffectType.GlobalAttackFlat, 1.0, "一星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.OneStar),
                new BuffDefinition("w_two", "二星", BuffEffectType.GlobalAttackFlat, 2.0, "二星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.TwoStar),
                new BuffDefinition("w_three", "三星", BuffEffectType.GlobalAttackFlat, 3.0, "三星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.ThreeStar)
            };

            for (int seed = 1; seed <= 10; seed++)
            {
                var system = new BuffSystem(pool, new SeededRandomSource(seed));
                IReadOnlyList<BuffDefinition> one = system.RollChoicesByWeights(1, Weights(100, 0, 0), null, new SeededRandomSource(seed + 100));
                Assert.AreEqual(1, one.Count);
                Assert.AreEqual(RarityTier.OneStar, one[0].Rarity);

                IReadOnlyList<BuffDefinition> two = system.RollChoicesByWeights(1, Weights(0, 100, 0), null, new SeededRandomSource(seed + 200));
                Assert.AreEqual(RarityTier.TwoStar, two[0].Rarity);

                IReadOnlyList<BuffDefinition> three = system.RollChoicesByWeights(1, Weights(0, 0, 100), null, new SeededRandomSource(seed + 300));
                Assert.AreEqual(RarityTier.ThreeStar, three[0].Rarity);
                CollectionAssert.AreEqual(new[] { three[0].BuffId }, system.CurrentChoices.Select(b => b.BuffId).ToArray());
            }

            var fallbackSystem = new BuffSystem(pool, new SeededRandomSource(7));
            IReadOnlyList<BuffDefinition> zeroWeight = fallbackSystem.RollChoicesByWeights(1, Weights(0, 0, 0), null, new SeededRandomSource(7));
            Assert.AreEqual(1, zeroWeight.Count);
            Assert.IsTrue(pool.Contains(zeroWeight[0]), "Zero total weight must safely fall back to a pool item.");

            IReadOnlyList<BuffDefinition> allThree = fallbackSystem.RollChoicesByWeights(3, Weights(0, 0, 0), null, new SeededRandomSource(8));
            Assert.AreEqual(3, allThree.Count);
            Assert.AreEqual(3, allThree.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count());
            Assert.AreEqual(0, fallbackSystem.RollChoicesByWeights(0, Weights(100, 0, 0)).Count);

            BuffSystem systemForInvalid = new BuffSystem(pool, new SeededRandomSource(9));
            Assert.Throws<ArgumentOutOfRangeException>(() => systemForInvalid.RollChoicesByWeights(-1, Weights(1, 1, 1)));
            Assert.Throws<ArgumentNullException>(() => systemForInvalid.RollChoicesByWeights(1, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => systemForInvalid.RollChoicesByWeights(1, Weights(-1, 1, 1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => systemForInvalid.RollChoicesByWeights(
                1,
                new Dictionary<RarityTier, int> { [(RarityTier)5] = 10 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => systemForInvalid.RollChoicesByWeights(
                1,
                Weights(1, 1, 1),
                (RarityTier)0));
        }

        [Test]
        public void BuffSystem_RollChoicesByWeights_GuaranteedMinRarityPicksHighTierEvenIfWeightZero()
        {
            var pool = new List<BuffDefinition>
            {
                new BuffDefinition("g_one_a", "一星A", BuffEffectType.GlobalAttackFlat, 1.0, "一星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.OneStar),
                new BuffDefinition("g_one_b", "一星B", BuffEffectType.GlobalDefenseFlat, 1.0, "一星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.OneStar),
                new BuffDefinition("g_one_c", "一星C", BuffEffectType.GlobalMaxHpPercent, 1.0, "一星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.OneStar),
                new BuffDefinition("g_two", "二星", BuffEffectType.GlobalAttackFlat, 2.0, "二星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.TwoStar),
                new BuffDefinition("g_three", "三星", BuffEffectType.GlobalAttackFlat, 3.0, "三星", BuffCategory.BaseStat, "全队", 3, string.Empty, 0, RarityTier.ThreeStar)
            };

            for (int seed = 1; seed <= 10; seed++)
            {
                var system = new BuffSystem(pool, new SeededRandomSource(seed));
                // 权重完全倾向 1星 且 2/3星 权重为 0：保底仍必须命中最低星级。
                IReadOnlyList<BuffDefinition> eliteChoices = system.RollChoicesByWeights(
                    2,
                    Weights(100, 0, 0),
                    RarityTier.TwoStar,
                    new SeededRandomSource(seed * 37));
                Assert.AreEqual(2, eliteChoices.Count);
                Assert.IsTrue(
                    eliteChoices.Any(b => b.Rarity >= RarityTier.TwoStar),
                    "TwoStar guarantee must pick a 2-star+ buff even when weights favor 1-star.");

                IReadOnlyList<BuffDefinition> bossChoices = system.RollChoicesByWeights(
                    2,
                    Weights(0, 100, 0),
                    RarityTier.ThreeStar,
                    new SeededRandomSource(seed * 41));
                Assert.AreEqual(2, bossChoices.Count);
                Assert.IsTrue(
                    bossChoices.Any(b => b.Rarity == RarityTier.ThreeStar),
                    "ThreeStar guarantee must pick a 3-star buff even when 3-star weight is zero.");
            }
        }

        // ==================================================================
        // Part 2: 开局随机化（确定性 / 多样性 / 前排保底）
        // ==================================================================

        [Test]
        public void StarterRoster_SameSeed_IsDeterministic()
        {
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();

            IReadOnlyList<UnitTemplate> first = GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                templates,
                new SeededRandomSource(424242),
                GameConfig.Default,
                4);
            IReadOnlyList<UnitTemplate> second = GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                templates,
                new SeededRandomSource(424242),
                GameConfig.Default,
                4);

            Assert.AreEqual(4, first.Count);
            CollectionAssert.AreEqual(
                first.Select(t => t.UnitId).ToArray(),
                second.Select(t => t.UnitId).ToArray(),
                "Same session seed must reproduce identical starter roster order.");
            CollectionAssert.AreEqual(
                first.Select(t => t.Rarity).ToArray(),
                second.Select(t => t.Rarity).ToArray());
        }

        [Test]
        public void StarterRoster_DifferentSeeds_ProduceDiverseLineupsWithoutDuplicates()
        {
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();
            var signatures = new HashSet<string>(StringComparer.Ordinal);

            for (int seed = 1; seed <= 20; seed++)
            {
                IReadOnlyList<UnitTemplate> lineup = GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                    templates,
                    new SeededRandomSource(seed * 7919),
                    GameConfig.Default,
                    4);

                Assert.AreEqual(4, lineup.Count);
                Assert.AreEqual(4, lineup.Select(t => t.UnitId).Distinct(StringComparer.Ordinal).Count(), "Starter lineup must not contain duplicate units.");
                Assert.IsTrue(lineup.Any(t => IsFrontline(t.RoleType)), "Starter lineup must contain at least one Tank/Balanced.");
                signatures.Add(string.Join(",", lineup.Select(t => t.UnitId).ToArray()));
            }

            Assert.GreaterOrEqual(signatures.Count, 2, "20 different seeds must produce at least 2 distinct starter lineups.");
        }

        [Test]
        public void StarterRoster_FrontlineGuarantee_AlwaysIncludesFrontlineRole()
        {
            var pool = new List<UnitTemplate>
            {
                new UnitTemplate("front_guard", RoleType.Tank, 190, 20, 17, 9, RarityTier.TwoStar),
                new UnitTemplate("back_dps_a", RoleType.DPS, 118, 34, 7, 13, RarityTier.TwoStar),
                new UnitTemplate("back_dps_b", RoleType.DPS, 112, 32, 7, 14, RarityTier.OneStar),
                new UnitTemplate("back_spd_a", RoleType.Speedster, 102, 24, 7, 21, RarityTier.OneStar),
                new UnitTemplate("back_spd_b", RoleType.Speedster, 105, 27, 8, 22, RarityTier.ThreeStar)
            };

            // 仅有 1 名前排的极端池：若不做保底，大量 seed 会抽出全后排阵容。
            for (int seed = 1; seed <= 80; seed++)
            {
                IReadOnlyList<UnitTemplate> lineup = GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                    pool,
                    new SeededRandomSource(seed * 104729),
                    GameConfig.Default,
                    4);

                Assert.AreEqual(4, lineup.Count);
                Assert.AreEqual(4, lineup.Select(t => t.UnitId).Distinct(StringComparer.Ordinal).Count());
                Assert.IsTrue(
                    lineup.Any(t => IsFrontline(t.RoleType)),
                    $"Seed {seed} lineup must include a Tank/Balanced unit: {string.Join(",", lineup.Select(t => t.UnitId).ToArray())}");
            }

            // 参数边界：空池 / 0 人 / null 参数。
            Assert.AreEqual(0, GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                Array.Empty<UnitTemplate>(),
                new SeededRandomSource(1),
                GameConfig.Default,
                4).Count);
            Assert.AreEqual(0, GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                pool,
                new SeededRandomSource(1),
                GameConfig.Default,
                0).Count);
            Assert.Throws<ArgumentNullException>(() => GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(null, new SeededRandomSource(1)));
            Assert.Throws<ArgumentNullException>(() => GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(pool, null));
        }

        [Test]
        public void Presenter_StartNewRun_EmptyFormation_RandomPoolWithFrontline_AndStageCarryOver()
        {
            GameObject host = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host);
                MainBattleView mainView = host.GetComponent<MainBattleView>();
                Button deployButton = new GameObject("DeployButton").AddComponent<Button>();
                Button startButton = new GameObject("StartBattleButton").AddComponent<Button>();
                SetPrivateField(mainView, "deployButton", deployButton);
                SetPrivateField(mainView, "startBattleButton", startButton);

                // T18.1：第 1 关开局阵型为空，备战池随机化且含前排候选，同 seed 复现。
                presenter.StartNewRun(98765);
                Assert.AreEqual(0, presenter.PlayerDeployedSnapshot.Count, "Stage 1 starts with an empty formation.");
                Assert.IsTrue(deployButton.interactable, "Deploy button must stay enabled on empty formation.");
                Assert.IsFalse(startButton.interactable, "Start battle must be disabled while formation is empty.");

                // 未上阵时不可开战（点击开始战斗不会进入战斗播放态）。
                InvokePrivate(presenter, "HandleStartBattleRequested");
                Assert.IsFalse((bool)typeof(GameSessionPresenter)
                    .GetField("_isBattlePlaying", PrivateInstance)
                    .GetValue(presenter), "Battle must not start with zero deployed units.");

                string[] rosterFirst = presenter.PlayerRoster.Select(t => t.UnitId).ToArray();
                Assert.AreEqual(GameSessionPresenter.StarterTeamSize, rosterFirst.Length);
                Assert.AreEqual(rosterFirst.Length, rosterFirst.Distinct(StringComparer.Ordinal).Count(),
                    "Starter pool must not contain duplicate UnitIds.");
                Assert.IsTrue(presenter.PlayerRoster.Any(t => IsFrontline(t.RoleType)),
                    "Starter pool must include at least one Tank/Balanced frontline candidate.");

                presenter.StartNewRun(98765);
                CollectionAssert.AreEqual(rosterFirst, presenter.PlayerRoster.Select(t => t.UnitId).ToArray());
                Assert.AreEqual(0, presenter.PlayerDeployedSnapshot.Count);

                // 多 seed 走完整 Presenter 初始化仍能产出不同开局备战池，且每次都含前排候选。
                var poolSignatures = new HashSet<string>(StringComparer.Ordinal);
                for (int seed = 5000; seed < 5020; seed++)
                {
                    presenter.StartNewRun(seed);
                    IReadOnlyList<UnitTemplate> roster = presenter.PlayerRoster;
                    Assert.AreEqual(GameSessionPresenter.StarterTeamSize, roster.Count);
                    Assert.AreEqual(0, presenter.PlayerDeployedSnapshot.Count);
                    Assert.IsTrue(roster.Any(t => IsFrontline(t.RoleType)),
                        "Every seed's starter pool must include a frontline candidate.");
                    poolSignatures.Add(string.Join(",", roster.Select(t => t.UnitId).ToArray()));
                }

                Assert.GreaterOrEqual(poolSignatures.Count, 2, "Different session seeds must vary starter pools.");

                // 手动上阵 1 名角色后解锁开战；第 2 / 3 关沿用同一阵型。
                presenter.StartNewRun(98765);
                string chosenUnitId = presenter.PlayerRoster[0].UnitId;
                IGridFormation formation = (IGridFormation)typeof(GameSessionPresenter)
                    .GetField("_playerFormation", PrivateInstance)
                    .GetValue(presenter);
                Assert.IsTrue(formation.TryDeploy(chosenUnitId, 1));
                InvokePrivate(presenter, "PrepareStage", 1);
                Assert.IsTrue(startButton.interactable, "Start battle unlocks once at least one unit is deployed.");

                StageManager stageManager = (StageManager)typeof(GameSessionPresenter)
                    .GetField("_stageManager", PrivateInstance)
                    .GetValue(presenter);

                stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
                Assert.AreEqual(2, stageManager.CurrentStageIndex);
                CollectionAssert.AreEquivalent(new[] { 1 }, presenter.PlayerDeployedSnapshot.Keys.ToArray());
                Assert.AreEqual(chosenUnitId, presenter.PlayerDeployedSnapshot[1]);
                Assert.IsTrue(startButton.interactable, "Stage 2 must carry over the formation and keep battle available.");

                stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
                Assert.AreEqual(3, stageManager.CurrentStageIndex);
                CollectionAssert.AreEquivalent(new[] { 1 }, presenter.PlayerDeployedSnapshot.Keys.ToArray());
                Assert.AreEqual(chosenUnitId, presenter.PlayerDeployedSnapshot[1]);
                Assert.IsTrue(startButton.interactable, "Stage 3 must carry over the formation and keep battle available.");
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // Part 3: 援军防重随机
        // ==================================================================

        [Test]
        public void RecruitCandidate_ExcludesOwnedUnitIds_AndIsDeterministicBySeed()
        {
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();
            var resolver = new RewardPoolResolver();
            string[] owned = { "星灵_磐岩黄金", " 星灵_炽焰龙炎 ", "星灵_疾风落叶" };
            var ownedSet = new HashSet<string>(StringComparer.Ordinal) { "星灵_磐岩黄金", "星灵_炽焰龙炎", "星灵_疾风落叶" };

            for (int seed = 1; seed <= 40; seed++)
            {
                UnitTemplate first = resolver.RollRecruitCandidate(
                    MapNodeType.Battle,
                    templates,
                    owned,
                    new SeededRandomSource(seed * 31));
                UnitTemplate second = resolver.RollRecruitCandidate(
                    MapNodeType.Battle,
                    templates,
                    owned,
                    new SeededRandomSource(seed * 31));

                Assert.IsNotNull(first);
                Assert.IsNotNull(second);
                Assert.AreEqual(first.UnitId, second.UnitId, "Same seed must pick identical recruit.");
                Assert.IsFalse(ownedSet.Contains(first.UnitId), "Recruit must not duplicate an owned UnitId: " + first.UnitId);
                Assert.IsNotNull(FindTemplate(templates, first.UnitId), "Recruit must come from the full player pool.");
            }

            // 全部已持有 => 无可用援军，返回 null。
            IReadOnlyList<string> allIds = templates.Select(t => t.UnitId).ToArray();
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Battle, templates, allIds, new SeededRandomSource(5)));
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Elite, templates, allIds, new SeededRandomSource(5)));
            Assert.IsNull(resolver.RollRecruitCandidate(MapNodeType.Boss, templates, allIds, new SeededRandomSource(5)));
        }

        [Test]
        public void RecruitCandidate_AppliesTierMinimumRarityGuarantee_WithSafeFallback()
        {
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();
            var resolver = new RewardPoolResolver();

            // Elite 保底 2星+：当高星候选存在时只从 2★+ 中抽。
            for (int seed = 1; seed <= 30; seed++)
            {
                UnitTemplate elite = resolver.RollRecruitCandidate(
                    MapNodeType.Elite,
                    templates,
                    Array.Empty<string>(),
                    new SeededRandomSource(seed * 17));
                Assert.IsNotNull(elite);
                Assert.GreaterOrEqual((int)elite.Rarity, (int)RarityTier.TwoStar, "Elite recruit must be 2-star or above.");

                UnitTemplate boss = resolver.RollRecruitCandidate(
                    MapNodeType.Boss,
                    templates,
                    Array.Empty<string>(),
                    new SeededRandomSource(seed * 23));
                Assert.IsNotNull(boss);
                Assert.AreEqual(RarityTier.ThreeStar, boss.Rarity, "Boss recruit must be 3-star when 3-star units are unowned.");
            }

            // Battle 无保底：使用含 1/2/3星 的独立合成池验证多个 seed 下可出现 1星 援军与无高星候选时的安全回退。
            var syntheticTierPool = new List<UnitTemplate>
            {
                new UnitTemplate("synth_one_a", RoleType.Tank, 150, 18, 14, 9, RarityTier.OneStar),
                new UnitTemplate("synth_one_b", RoleType.Balanced, 130, 22, 10, 12, RarityTier.OneStar),
                new UnitTemplate("synth_two", RoleType.DPS, 118, 30, 8, 14, RarityTier.TwoStar),
                new UnitTemplate("synth_three", RoleType.Speedster, 110, 34, 7, 20, RarityTier.ThreeStar)
            };

            bool battleSawOneStar = false;
            for (int seed = 1; seed <= 40; seed++)
            {
                UnitTemplate battle = resolver.RollRecruitCandidate(
                    MapNodeType.Battle,
                    syntheticTierPool,
                    Array.Empty<string>(),
                    new SeededRandomSource(seed * 13));
                if (battle != null && battle.Rarity == RarityTier.OneStar)
                {
                    battleSawOneStar = true;
                    break;
                }
            }

            Assert.IsTrue(battleSawOneStar, "Battle tier has no minimum rarity and should be able to roll a 1-star recruit.");

            // 无高星候选时安全回退到剩余低星候选（不返回 null 也不越界）。
            IReadOnlyList<string> ownedExceptOneStar = syntheticTierPool
                .Where(t => t.Rarity != RarityTier.OneStar)
                .Select(t => t.UnitId)
                .ToArray();
            UnitTemplate fallback = resolver.RollRecruitCandidate(
                MapNodeType.Elite,
                syntheticTierPool,
                ownedExceptOneStar,
                new SeededRandomSource(99));
            Assert.IsNotNull(fallback);
            Assert.AreEqual(RarityTier.OneStar, fallback.Rarity);
        }

        // ==================================================================
        // Part 4: RewardPoolResolver 三档权重与保底
        // ==================================================================

        [Test]
        public void RewardPoolResolver_DefaultProfiles_MatchRequiredWeightsAndGuarantees()
        {
            IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> profiles = RewardPoolResolver.CreateDefaultProfiles();
            Assert.IsNotNull(profiles);
            Assert.AreEqual(3, profiles.Count);

            NodeRewardTierProfile battle = profiles[MapNodeType.Battle];
            Assert.AreEqual(MapNodeType.Battle, battle.NodeType);
            Assert.AreEqual(3, battle.BuffChoiceCount);
            Assert.AreEqual(65, battle.BuffRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(30, battle.BuffRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(5, battle.BuffRarityWeights[RarityTier.ThreeStar]);
            Assert.IsNull(battle.GuaranteedMinBuffRarity);
            Assert.AreEqual(0, battle.RelicChoiceCount);
            Assert.IsFalse(battle.GuaranteesRelic);
            Assert.AreEqual(80, battle.RelicRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(20, battle.RelicRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(0, battle.RelicRarityWeights[RarityTier.ThreeStar]);
            Assert.IsNull(battle.GuaranteedMinRecruitRarity);

            NodeRewardTierProfile elite = profiles[MapNodeType.Elite];
            Assert.AreEqual(MapNodeType.Elite, elite.NodeType);
            Assert.AreEqual(3, elite.BuffChoiceCount);
            Assert.AreEqual(20, elite.BuffRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(55, elite.BuffRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(25, elite.BuffRarityWeights[RarityTier.ThreeStar]);
            Assert.AreEqual(RarityTier.TwoStar, elite.GuaranteedMinBuffRarity);
            Assert.AreEqual(1, elite.RelicChoiceCount);
            Assert.IsFalse(elite.GuaranteesRelic);
            Assert.AreEqual(45, elite.RelicRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(55, elite.RelicRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(0, elite.RelicRarityWeights[RarityTier.ThreeStar]);
            Assert.AreEqual(RarityTier.TwoStar, elite.GuaranteedMinRecruitRarity);

            NodeRewardTierProfile boss = profiles[MapNodeType.Boss];
            Assert.AreEqual(MapNodeType.Boss, boss.NodeType);
            Assert.AreEqual(3, boss.BuffChoiceCount);
            Assert.AreEqual(0, boss.BuffRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(40, boss.BuffRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(60, boss.BuffRarityWeights[RarityTier.ThreeStar]);
            Assert.AreEqual(RarityTier.ThreeStar, boss.GuaranteedMinBuffRarity);
            Assert.AreEqual(1, boss.RelicChoiceCount);
            Assert.IsTrue(boss.GuaranteesRelic);
            Assert.AreEqual(0, boss.RelicRarityWeights[RarityTier.OneStar]);
            Assert.AreEqual(35, boss.RelicRarityWeights[RarityTier.TwoStar]);
            Assert.AreEqual(65, boss.RelicRarityWeights[RarityTier.ThreeStar]);
            Assert.AreEqual(RarityTier.ThreeStar, boss.GuaranteedMinRecruitRarity);

            var resolver = new RewardPoolResolver();
            Assert.IsNotNull(resolver.RelicCatalog);
            Assert.AreSame(resolver.GetTierProfile(MapNodeType.Battle), resolver.GetTierProfile(MapNodeType.Event), "Non-combat nodes fall back to Battle tier.");
            Assert.AreSame(resolver.GetTierProfile(MapNodeType.Battle), resolver.GetTierProfile(MapNodeType.Rest));
            Assert.AreSame(resolver.GetTierProfile(MapNodeType.Battle), resolver.GetTierProfile(MapNodeType.Shop));
        }

        [Test]
        public void RewardTierProfile_RejectsInvalidConfiguration()
        {
            IReadOnlyDictionary<RarityTier, int> validWeights = Weights(1, 1, 1);

            Assert.Throws<ArgumentOutOfRangeException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, -1, validWeights, null, 0, false, validWeights, validWeights));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, validWeights, null, -1, false, validWeights, validWeights));
            Assert.Throws<ArgumentException>(() => new NodeRewardTierProfile(
                MapNodeType.Boss, 3, validWeights, null, 0, true, validWeights, validWeights));
            Assert.Throws<ArgumentNullException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, null, null, 0, false, validWeights, validWeights));
            Assert.Throws<ArgumentNullException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, validWeights, null, 0, false, null, validWeights));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, Weights(-1, 1, 1), null, 0, false, validWeights, validWeights));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, new Dictionary<RarityTier, int> { [(RarityTier)8] = 1 }, null, 0, false, validWeights, validWeights));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, validWeights, (RarityTier)0, 0, false, validWeights, validWeights));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NodeRewardTierProfile(
                MapNodeType.Battle, 3, validWeights, null, 0, false, validWeights, validWeights, (RarityTier)7));

            Assert.Throws<ArgumentException>(() => new RewardPoolResolver(
                null,
                new Dictionary<MapNodeType, NodeRewardTierProfile> { [MapNodeType.Battle] = null }));
            Assert.Throws<ArgumentNullException>(() => new RewardPoolResolver().ResolveRewards(MapNodeType.Battle, null, new SeededRandomSource(1)));
            Assert.Throws<ArgumentNullException>(() => new RewardPoolResolver().ResolveRewards(MapNodeType.Battle, new BuffSystem(BuffCatalog.CreateDefaultPool()), null));
        }

        [Test]
        public void RewardPoolResolver_Battle_ResolvesThreeDistinctBuffsWithoutRelic()
        {
            var resolver = new RewardPoolResolver();
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(1));
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();

            var seenTiers = new HashSet<RarityTier>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int seed = 1; seed <= 60; seed++)
            {
                NodeRewardBundle bundle = resolver.ResolveRewards(
                    MapNodeType.Battle,
                    buffSystem,
                    new SeededRandomSource(seed * 101),
                    Array.Empty<string>(),
                    templates,
                    Array.Empty<string>());

                Assert.AreEqual(MapNodeType.Battle, bundle.NodeType);
                Assert.AreEqual(3, bundle.BuffChoices.Count);
                Assert.AreEqual(3, bundle.BuffChoices.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count(), "Buff choices must be unique.");
                Assert.AreEqual(0, bundle.RelicChoices.Count);
                Assert.IsNull(bundle.GuaranteedRelic);
                Assert.IsFalse(bundle.HasRelicReward, "Battle tier must not grant relic rewards.");
                Assert.AreEqual(3, buffSystem.CurrentChoices.Count);

                for (int i = 0; i < bundle.BuffChoices.Count; i++)
                {
                    seenTiers.Add(bundle.BuffChoices[i].Rarity);
                    seenIds.Add(bundle.BuffChoices[i].BuffId);
                }
            }

            Assert.IsTrue(seenTiers.Contains(RarityTier.OneStar), "Battle 65/30/5 weights should still roll 1-star buffs.");
            Assert.IsTrue(seenTiers.Contains(RarityTier.TwoStar), "Battle 65/30/5 weights should roll 2-star buffs.");
            Assert.IsTrue(seenTiers.Contains(RarityTier.ThreeStar), "Battle 65/30/5 weights should roll 3-star buffs.");
            Assert.GreaterOrEqual(seenIds.Count, 10, "Battle rewards should span a broad buff pool over 60 samples.");
        }

        [Test]
        public void RewardPoolResolver_Elite_AlwaysGuaranteesAtLeastOneTwoStarPlusBuff()
        {
            var resolver = new RewardPoolResolver();
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(2));
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();

            for (int seed = 1; seed <= 60; seed++)
            {
                NodeRewardBundle bundle = resolver.ResolveRewards(
                    MapNodeType.Elite,
                    buffSystem,
                    new SeededRandomSource(seed * 211),
                    Array.Empty<string>(),
                    templates,
                    Array.Empty<string>());

                Assert.AreEqual(MapNodeType.Elite, bundle.NodeType);
                Assert.AreEqual(3, bundle.BuffChoices.Count);
                Assert.AreEqual(3, bundle.BuffChoices.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count());
                Assert.IsTrue(
                    bundle.BuffChoices.Any(b => b.Rarity >= RarityTier.TwoStar),
                    $"Elite reward seed {seed} must contain at least one 2-star+ buff.");
                Assert.AreEqual(1, bundle.RelicChoices.Count, "Elite profile should offer one relic candidate.");
                Assert.IsNull(bundle.GuaranteedRelic);
                Assert.IsTrue(bundle.HasRelicReward);
                Assert.IsNotNull(bundle.RecruitCandidate);
                Assert.GreaterOrEqual(bundle.RecruitCandidate.Rarity, RarityTier.TwoStar);
            }
        }

        [Test]
        public void RewardPoolResolver_Boss_AlwaysGuaranteesThreeStarBuffAndRelic()
        {
            var resolver = new RewardPoolResolver();
            var buffSystem = new BuffSystem(BuffCatalog.CreateDefaultPool(), new SeededRandomSource(3));
            IReadOnlyList<UnitTemplate> templates = CharacterTemplateCatalog.Default.CreateUnitTemplates();

            for (int seed = 1; seed <= 60; seed++)
            {
                NodeRewardBundle bundle = resolver.ResolveRewards(
                    MapNodeType.Boss,
                    buffSystem,
                    new SeededRandomSource(seed * 307),
                    Array.Empty<string>(),
                    templates,
                    Array.Empty<string>());

                Assert.AreEqual(MapNodeType.Boss, bundle.NodeType);
                Assert.AreEqual(3, bundle.BuffChoices.Count);
                Assert.AreEqual(3, bundle.BuffChoices.Select(b => b.BuffId).Distinct(StringComparer.Ordinal).Count());
                Assert.IsTrue(
                    bundle.BuffChoices.Any(b => b.Rarity == RarityTier.ThreeStar),
                    $"Boss reward seed {seed} must contain at least one 3-star buff.");
                Assert.IsTrue(
                    bundle.BuffChoices.All(b => b.Rarity >= RarityTier.TwoStar),
                    "Boss 0/40/60 weights must not roll 1-star buffs.");
                Assert.AreEqual(1, bundle.RelicChoices.Count);
                Assert.IsNotNull(bundle.GuaranteedRelic, "Boss tier must guarantee a relic reward.");
                Assert.AreEqual(bundle.RelicChoices[0].RelicId, bundle.GuaranteedRelic.RelicId);
                Assert.IsTrue(bundle.HasRelicReward);
                Assert.IsNotNull(bundle.RecruitCandidate);
                Assert.AreEqual(RarityTier.ThreeStar, bundle.RecruitCandidate.Rarity);
            }

            // 已持有遗物排除 + 全部持有时的安全回退。
            IReadOnlyList<RelicDefinition> allRelics = RelicCatalog.Default.All;
            var eligibleRelics = allRelics
                .Where(r => !r.EventOnly && !r.EasterEggOnly)
                .ToList();
            var owned = new List<string>();
            for (int i = 0; i < eligibleRelics.Count - 1; i++)
            {
                owned.Add(eligibleRelics[i].RelicId);
            }

            NodeRewardBundle lastOne = resolver.ResolveRewards(
                MapNodeType.Boss,
                buffSystem,
                new SeededRandomSource(77),
                owned,
                templates,
                templates.Select(t => t.UnitId).ToArray());
            Assert.IsNotNull(lastOne.GuaranteedRelic);
            Assert.AreEqual(eligibleRelics[eligibleRelics.Count - 1].RelicId, lastOne.GuaranteedRelic.RelicId, "Guaranteed relic must not duplicate owned relic.");
            Assert.IsNull(lastOne.RecruitCandidate, "All units owned should yield no recruit candidate.");

            NodeRewardBundle allOwned = resolver.ResolveRewards(
                MapNodeType.Boss,
                buffSystem,
                new SeededRandomSource(78),
                allRelics.Select(r => r.RelicId).ToArray(),
                templates,
                templates.Select(t => t.UnitId).ToArray());
            Assert.AreEqual(0, allOwned.RelicChoices.Count);
            Assert.IsNull(allOwned.GuaranteedRelic, "No unowned relic remains, so guaranteed relic is null.");
            Assert.IsFalse(allOwned.HasRelicReward);
            Assert.IsTrue(allOwned.BuffChoices.Any(b => b.Rarity == RarityTier.ThreeStar), "Buff guarantee must remain intact when relics are exhausted.");
        }

        // ==================================================================
        // Part 5: RelicCatalog 与 RelicInventory
        // ==================================================================

        [Test]
        public void RelicCatalog_Default_HasUniqueIdsAndNonEmptyParsableMetadata()
        {
            RelicCatalog catalog = RelicCatalog.Default;
            KeywordTextParser parser = CreateParser();

            Assert.AreEqual(32, catalog.Count, "Default relic catalog should contain 32 relics (14 one-star, 11 two-star, 7 three-star).");
            Assert.AreEqual(catalog.Count, catalog.All.Count);

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            int oneStar = 0;
            int twoStar = 0;
            int threeStar = 0;
            for (int i = 0; i < catalog.All.Count; i++)
            {
                RelicDefinition relic = catalog.All[i];
                Assert.IsNotNull(relic);
                Assert.IsTrue(seenIds.Add(relic.RelicId), "Duplicate relic id: " + relic.RelicId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(relic.RelicId));
                Assert.IsFalse(string.IsNullOrWhiteSpace(relic.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(relic.Description));
                Assert.IsFalse(string.IsNullOrWhiteSpace(relic.EffectTag));
                Assert.IsTrue(RarityTierUtility.IsDefined(relic.Rarity));
                Assert.AreEqual((int)relic.Rarity, relic.Star, "Star must mirror Rarity: " + relic.RelicId);
                if (relic.Rarity == RarityTier.OneStar)
                {
                    oneStar++;
                }
                else if (relic.Rarity == RarityTier.TwoStar)
                {
                    twoStar++;
                }
                else
                {
                    threeStar++;
                }

                Assert.IsTrue(catalog.TryGetById(relic.RelicId, out RelicDefinition exact));
                Assert.AreSame(relic, exact);
                Assert.IsTrue(catalog.TryGetById("  " + relic.RelicId + "  ", out RelicDefinition trimmed));
                Assert.AreSame(relic, trimmed);

                HashSet<string> mechanismNames = null;
                if (!string.IsNullOrWhiteSpace(relic.SpecialMechanismTag))
                {
                    string rawTag = relic.SpecialMechanismTag.Trim();
                    string innerTag = rawTag.Length >= 2 && rawTag[0] == '【' && rawTag[rawTag.Length - 1] == '】'
                        ? rawTag.Substring(1, rawTag.Length - 2)
                        : rawTag;
                    mechanismNames = new HashSet<string>(StringComparer.Ordinal) { innerTag };
                }

                AssertAllBracketTokensParse(parser, relic.EffectTag, "relic.EffectTag:" + relic.RelicId, mechanismNames, requireAtLeastOneToken: false);
                AssertAllBracketTokensParse(parser, relic.Description, "relic.Description:" + relic.RelicId, mechanismNames, requireAtLeastOneToken: false);
            }

            Assert.AreEqual(14, oneStar, "Catalog should contain 14 one-star relics.");
            Assert.AreEqual(11, twoStar, "Catalog should contain 11 two-star relics.");
            Assert.AreEqual(7, threeStar, "Catalog should contain 7 three-star relics.");
            Assert.AreEqual(oneStar, catalog.GetByRarity(RarityTier.OneStar).Count);
            Assert.AreEqual(twoStar, catalog.GetByRarity(RarityTier.TwoStar).Count);
            Assert.AreEqual(threeStar, catalog.GetByRarity(RarityTier.ThreeStar).Count);

            Assert.IsFalse(catalog.TryGetById(null, out _));
            Assert.IsFalse(catalog.TryGetById("   ", out _));
            Assert.IsFalse(catalog.TryGetById("missing_relic", out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => catalog.GetByRarity((RarityTier)0));
        }

        [Test]
        public void RelicCatalog_AndRelicDefinition_RejectInvalidInputAndDuplicates()
        {
            RelicDefinition relicA = new RelicDefinition("relic_dup", "重复遗物", "提供【攻击提升-4】。", "【攻击提升-4】");
            RelicDefinition relicSameId = new RelicDefinition(" relic_dup ", "另一名称", "提供【防御提升-4】。", "【防御提升-4】");
            Assert.AreEqual(RarityTier.TwoStar, relicA.Rarity, "RelicDefinition default rarity is TwoStar.");

            Assert.Throws<ArgumentNullException>(() => new RelicCatalog(null));
            Assert.Throws<ArgumentException>(() => new RelicCatalog(new RelicDefinition[] { null }));
            Assert.Throws<ArgumentException>(() => new RelicCatalog(new[] { relicA, relicA }));
            Assert.Throws<ArgumentException>(() => new RelicCatalog(new[] { relicA, relicSameId }));

            Assert.Throws<ArgumentNullException>(() => new RelicDefinition(null, "名", "描述", "【攻击提升-4】"));
            Assert.Throws<ArgumentException>(() => new RelicDefinition(" ", "名", "描述", "【攻击提升-4】"));
            Assert.Throws<ArgumentNullException>(() => new RelicDefinition("id", null, "描述", "【攻击提升-4】"));
            Assert.Throws<ArgumentException>(() => new RelicDefinition("id", " ", "描述", "【攻击提升-4】"));
            Assert.Throws<ArgumentNullException>(() => new RelicDefinition("id", "名", null, "【攻击提升-4】"));
            Assert.Throws<ArgumentException>(() => new RelicDefinition("id", "名", " ", "【攻击提升-4】"));
            Assert.Throws<ArgumentNullException>(() => new RelicDefinition("id", "名", "描述", null));
            Assert.Throws<ArgumentException>(() => new RelicDefinition("id", "名", "描述", " "));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RelicDefinition("id", "名", "描述", "【攻击提升-4】", (RarityTier)0));

            Assert.IsNull(typeof(RelicDefinition).GetProperty(nameof(RelicDefinition.RelicId)).SetMethod);
            Assert.IsNull(typeof(RelicDefinition).GetProperty(nameof(RelicDefinition.Rarity)).SetMethod);
            Assert.IsNull(typeof(RelicDefinition).GetProperty(nameof(RelicDefinition.Description)).SetMethod);
        }

        [Test]
        public void RelicInventory_PreventsDuplicateAcquisition_AndAggregatesStatBonus()
        {
            RelicCatalog catalog = RelicCatalog.Default;
            RelicDefinition first = catalog.All[0];
            RelicDefinition sameIdCopy = new RelicDefinition(
                first.RelicId,
                first.DisplayName,
                first.Description,
                first.EffectTag,
                first.Rarity,
                first.PassiveStatBonus);
            RelicDefinition second = catalog.All[1];

            var inventory = new RelicInventory();
            Assert.AreEqual(0, inventory.Count);
            Assert.AreEqual(0, inventory.OwnedRelics.Count);
            Assert.AreEqual(0, inventory.OwnedRelicIds.Count);
            Assert.IsFalse(inventory.Contains(first.RelicId));

            Assert.IsTrue(inventory.TryAdd(first));
            Assert.IsFalse(inventory.TryAdd(first), "Adding the same relic instance twice must be rejected.");
            Assert.IsFalse(inventory.TryAdd(sameIdCopy), "Adding another relic with same RelicId must be rejected.");
            Assert.AreEqual(1, inventory.Count);
            Assert.AreEqual(1, inventory.OwnedRelics.Count);
            Assert.IsTrue(inventory.Contains(" " + first.RelicId + " "));
            CollectionAssert.AreEqual(new[] { first.RelicId }, inventory.OwnedRelicIds.ToArray());

            Assert.IsTrue(inventory.TryAdd(second));
            Assert.AreEqual(2, inventory.Count);
            CollectionAssert.AreEqual(new[] { first.RelicId, second.RelicId }, inventory.OwnedRelicIds.ToArray());
            Assert.Throws<ArgumentNullException>(() => inventory.TryAdd(null));

            StatBonus expected = AddBonus(first.PassiveStatBonus, second.PassiveStatBonus);
            StatBonus actual = inventory.ComputeTotalStatBonus();
            Assert.AreEqual(expected.AttackFlat, actual.AttackFlat);
            Assert.AreEqual(expected.DefenseFlat, actual.DefenseFlat);
            Assert.AreEqual(expected.SpeedPercent, actual.SpeedPercent, 1e-9);
            Assert.AreEqual(expected.MaxHpPercent, actual.MaxHpPercent, 1e-9);
            Assert.AreEqual(expected.AttackPercent, actual.AttackPercent, 1e-9);
            Assert.AreEqual(expected.MaxHpFlat, actual.MaxHpFlat);
            Assert.AreEqual(expected.SpeedFlat, actual.SpeedFlat);
            Assert.AreEqual(expected.DamageReductionFlat, actual.DamageReductionFlat);
            Assert.AreEqual(expected.ArmorPierceFlat, actual.ArmorPierceFlat);

            // 目录过滤：暴露 owned 过滤且不修改原目录顺序。
            IReadOnlyList<RelicDefinition> unowned = catalog.GetUnowned(new[] { first.RelicId });
            Assert.AreEqual(catalog.Count - 1, unowned.Count);
            Assert.IsFalse(unowned.Any(r => r.RelicId == first.RelicId));
            Assert.AreEqual(catalog.Count, catalog.GetUnowned(null).Count);
            Assert.AreEqual(catalog.Count, catalog.GetUnowned(Array.Empty<string>()).Count);

            inventory.Clear();
            Assert.AreEqual(0, inventory.Count);
            Assert.IsFalse(inventory.Contains(first.RelicId));
            Assert.AreEqual(default(StatBonus), inventory.ComputeTotalStatBonus());
        }

        private static StatBonus AddBonus(StatBonus a, StatBonus b)
        {
            return new StatBonus(
                a.AttackFlat + b.AttackFlat,
                a.DefenseFlat + b.DefenseFlat,
                a.SpeedPercent + b.SpeedPercent,
                a.MaxHpPercent + b.MaxHpPercent,
                a.AttackPercent + b.AttackPercent,
                a.MaxHpFlat + b.MaxHpFlat,
                a.SpeedFlat + b.SpeedFlat,
                a.DamageReductionFlat + b.DamageReductionFlat,
                a.ArmorPierceFlat + b.ArmorPierceFlat);
        }

        // ==================================================================
        // Part 6: 角色单点创建校验与 KeywordTextParser 令牌解析
        // ==================================================================

        [Test]
        public void CharacterTemplateCatalog_Default_IsSingleSourceWithValidDefinitions()
        {
            CharacterTemplateCatalog catalog = CharacterTemplateCatalog.Default;
            CharacterProfileCatalog profileCatalog = CharacterProfileCatalog.Default;

            int expectedTemplateCount = CharacterDatabase.Default.GetTemplates().Count;
            Assert.Greater(expectedTemplateCount, 0);
            Assert.AreEqual(expectedTemplateCount, catalog.Count);
            Assert.AreEqual(expectedTemplateCount, catalog.All.Count);
            Assert.AreEqual(expectedTemplateCount, catalog.GetUnitIds().Count);

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            var seenByRarity = new Dictionary<RarityTier, int>
            {
                [RarityTier.OneStar] = 0,
                [RarityTier.TwoStar] = 0,
                [RarityTier.ThreeStar] = 0
            };

            for (int i = 0; i < catalog.All.Count; i++)
            {
                CharacterDefinition def = catalog.All[i];
                Assert.IsNotNull(def);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.UnitId));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.DisplayName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.Title));
                Assert.IsTrue(Enum.IsDefined(typeof(RoleType), def.RoleType));
                Assert.IsTrue(RarityTierUtility.IsDefined(def.Rarity), "Invalid rarity: " + def.UnitId);
                Assert.That((int)def.Rarity, Is.InRange(1, 3), "Rarity raw value must be 1..3: " + def.UnitId);
                Assert.GreaterOrEqual(def.MaxHp, 0, "MaxHp cannot be negative: " + def.UnitId);
                Assert.GreaterOrEqual(def.Attack, 0, "Attack cannot be negative: " + def.UnitId);
                Assert.GreaterOrEqual(def.Defense, 0, "Defense cannot be negative: " + def.UnitId);
                Assert.GreaterOrEqual(def.Speed, 0, "Speed cannot be negative: " + def.UnitId);
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.BasicAttackName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.BasicAttackDescription));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.UltimateName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.UltimateDescription));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.PassiveName));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.PassiveRoleLayer));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.PassivePersistentLayer));
                Assert.IsFalse(string.IsNullOrWhiteSpace(def.PassiveTriggerLayer));

                Assert.IsTrue(seenIds.Add(def.UnitId), "Duplicate UnitId: " + def.UnitId);
                Assert.IsTrue(seenNames.Add(def.DisplayName), "Duplicate DisplayName: " + def.DisplayName);
                seenByRarity[def.Rarity]++;

                Assert.IsTrue(
                    def.UnitId.StartsWith("星灵_", StringComparison.Ordinal)
                    || def.UnitId.StartsWith("寂灭_", StringComparison.Ordinal),
                    "Player UnitId must use an allowed prefix: " + def.UnitId);
                StringAssert.Contains(CharacterProfileCatalog.GetRolePassiveName(def.RoleType), def.PassiveRoleLayer);
                Assert.IsTrue(catalog.TryGetDefinition(def.UnitId, out CharacterDefinition lookedUp));
                Assert.AreSame(def, lookedUp);
                Assert.IsTrue(catalog.TryGetDefinition("  " + def.UnitId + "  ", out CharacterDefinition trimmed));
                Assert.AreSame(def, trimmed);

                // 单点定义与模板/档案投影必须一致。
                UnitTemplate template = def.ToUnitTemplate();
                Assert.AreEqual(def.UnitId, template.UnitId);
                Assert.AreEqual(def.RoleType, template.RoleType);
                Assert.AreEqual(def.MaxHp, template.MaxHp);
                Assert.AreEqual(def.Attack, template.Attack);
                Assert.AreEqual(def.Defense, template.Defense);
                Assert.AreEqual(def.Speed, template.Speed);
                Assert.AreEqual(def.Rarity, template.Rarity);

                CharacterProfile profile = def.ToCharacterProfile();
                Assert.AreEqual(def.DisplayName, profile.DisplayName);
                Assert.AreEqual(def.Title, profile.Title);
                Assert.AreEqual(def.Rarity, profile.Rarity);
                Assert.AreEqual(def.BasicAttackDescription, profile.BasicAttackDescription);
                Assert.AreEqual(def.UltimateDescription, profile.UltimateDescription);
                Assert.IsTrue(profile.HasStructuredPassive);

                // CharacterProfileCatalog 必须复用同一份定义（名称/星级一致）。
                Assert.IsTrue(profileCatalog.TryGetProfile(def.UnitId, out CharacterProfile catalogProfile));
                Assert.AreEqual(def.DisplayName, catalogProfile.DisplayName);
                Assert.AreEqual(def.Title, catalogProfile.Title);
                Assert.AreEqual(def.Rarity, catalogProfile.Rarity);
                Assert.AreEqual(def.BasicAttackDescription, catalogProfile.BasicAttackDescription);
                Assert.AreEqual(def.UltimateDescription, catalogProfile.UltimateDescription);
            }

            Assert.AreEqual(9, catalog.Count, "Default formal player catalog should contain 9 units.");
            Assert.Greater(seenByRarity[RarityTier.TwoStar], 0, "Formal player pool must contain at least one 2-star unit.");
            Assert.Greater(seenByRarity[RarityTier.ThreeStar], 0, "Formal player pool must contain at least one 3-star unit.");

            int rarityTotal = 0;
            foreach (RarityTier tier in Enum.GetValues(typeof(RarityTier)).Cast<RarityTier>())
            {
                rarityTotal += seenByRarity.ContainsKey(tier) ? seenByRarity[tier] : 0;
            }

            Assert.AreEqual(catalog.Count, rarityTotal, "Sum of per-rarity counts must equal catalog.Count.");

            Assert.AreEqual(catalog.Count, catalog.CreateUnitTemplates().Count);
            for (int i = 0; i < catalog.All.Count; i++)
            {
                RarityTier tier = catalog.All[i].Rarity;
                IReadOnlyList<UnitTemplate> filtered = catalog.GetTemplatesByRarity(tier);
                Assert.AreEqual(seenByRarity[tier], filtered.Count);
                Assert.IsTrue(filtered.All(t => t.Rarity == tier));
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => catalog.GetTemplatesByRarity((RarityTier)0));
            Assert.IsFalse(catalog.TryGetDefinition(null, out _));
            Assert.IsFalse(catalog.TryGetDefinition(" ", out _));
            Assert.IsFalse(catalog.TryGetDefinition("missing_unit", out _));
        }

        [Test]
        public void CharacterTemplates_AllSkillAndPassiveTokens_ParseWithKeywordTextParser()
        {
            KeywordTextParser parser = CreateParser();

            IReadOnlyList<CharacterDefinition> definitions = CharacterTemplateCatalog.Default.All;
            for (int i = 0; i < definitions.Count; i++)
            {
                CharacterDefinition def = definitions[i];
                HashSet<string> customNames = def.CustomKeywords.Count > 0
                    ? new HashSet<string>(def.CustomKeywords.Select(k => k.Name), StringComparer.Ordinal)
                    : null;
                AssertAllBracketTokensParse(parser, def.BasicAttackDescription, def.UnitId + ".BasicAttackDescription", customNames, requireAtLeastOneToken: false);
                AssertAllBracketTokensParse(parser, def.UltimateDescription, def.UnitId + ".UltimateDescription", customNames);
                AssertAllBracketTokensParse(parser, def.PassiveRoleLayer, def.UnitId + ".PassiveRoleLayer", customNames);
                AssertAllBracketTokensParse(parser, def.PassivePersistentLayer, def.UnitId + ".PassivePersistentLayer", customNames);
                AssertAllBracketTokensParse(parser, def.PassiveTriggerLayer, def.UnitId + ".PassiveTriggerLayer", customNames);

                CharacterProfile profile = def.ToCharacterProfile();
                AssertAllBracketTokensParse(parser, profile.PassiveDescription, def.UnitId + ".PassiveDescription", customNames);
            }

            // 全部登记档案（我方 + 敌方 + Boss）同样必须满足星级合法与令牌可解析。
            IReadOnlyDictionary<string, CharacterProfile> profiles = CharacterProfileCatalog.Default.ProfilesByUnitId;
            Assert.AreEqual(CharacterDatabase.Default.Count, profiles.Count);
            foreach (KeyValuePair<string, CharacterProfile> entry in profiles)
            {
                CharacterProfile profile = entry.Value;
                HashSet<string> customNames = profile.CustomKeywords.Count > 0
                    ? new HashSet<string>(profile.CustomKeywords.Select(k => k.Name), StringComparer.Ordinal)
                    : null;
                Assert.IsTrue(RarityTierUtility.IsDefined(profile.Rarity), "Profile rarity invalid: " + entry.Key);
                AssertAllBracketTokensParse(parser, profile.BasicAttackDescription, entry.Key + ".BasicAttackDescription", customNames, requireAtLeastOneToken: false);
                AssertAllBracketTokensParse(parser, profile.UltimateDescription, entry.Key + ".UltimateDescription", customNames);
                AssertAllBracketTokensParse(parser, profile.PassiveRoleLayer, entry.Key + ".PassiveRoleLayer", customNames);
                AssertAllBracketTokensParse(parser, profile.PassivePersistentLayer, entry.Key + ".PassivePersistentLayer", customNames);
                AssertAllBracketTokensParse(parser, profile.PassiveTriggerLayer, entry.Key + ".PassiveTriggerLayer", customNames);
            }

            Assert.AreEqual(RarityTier.ThreeStar, profiles["BOSS_九重齿轮主脑"].Rarity);
            Assert.AreEqual(RarityTier.TwoStar, profiles["星灵_炽焰龙炎"].Rarity);
            Assert.AreEqual(RarityTier.ThreeStar, profiles["寂灭_时空"].Rarity);
            Assert.AreEqual(RarityTier.ThreeStar, profiles["星灵_磐岩黄金"].Rarity);
        }

        [Test]
        public void CharacterDefinition_FactoriesProjections_WithMethodsAndValidation()
        {
            CharacterDefinition tank = CharacterDefinition.CreateTank(
                unitId: "测试_坦克",
                displayName: "测试坦克",
                title: "测试前排",
                rarity: RarityTier.TwoStar,
                maxHp: 180,
                attack: 20,
                defense: 15,
                speed: 9,
                basicAttackName: "测试撞击",
                basicAttackDescription: "造成【伤害提升-10】。",
                ultimateName: "测试壁垒",
                ultimateDescription: "获得【护盾-200】（大招·待实装）。",
                passivePersistentLayer: "拥有【受伤降低-20】;",
                passiveTriggerLayer: "回合开始时获得【格挡强化-10】;");

            Assert.AreEqual(RoleType.Tank, tank.RoleType);
            Assert.AreEqual("坦克被动", tank.PassiveName);
            StringAssert.Contains("拥有【坦克被动】;", tank.PassiveRoleLayer);
            Assert.AreEqual(RarityTier.TwoStar, tank.Rarity);

            CharacterDefinition dps = CharacterDefinition.CreateDps(
                "测试_主攻", "测试主攻", "测试后排", RarityTier.ThreeStar,
                110, 35, 7, 14, "测试射击", "造成【伤害提升-15】。", "测试齐射", "获得【暴伤提升-20】（大招·待实装）。",
                "拥有【暴伤提升-30】;", "回合开始时获得【暴击蓄力-30】;");
            Assert.AreEqual(RoleType.DPS, dps.RoleType);
            Assert.AreEqual("主攻被动", dps.PassiveName);
            StringAssert.Contains("主攻被动", dps.PassiveRoleLayer);

            CharacterDefinition balanced = CharacterDefinition.CreateBalanced(
                "测试_均衡", "测试均衡", "测试中排", RarityTier.OneStar,
                140, 26, 12, 12, "测试光矢", "造成【伤害提升-10】。", "测试协奏", "获得【伤害提升-25】（大招·待实装）。",
                "拥有【伤害提升-15】;", "回合开始时获得【暴击蓄力-25】;");
            Assert.AreEqual(RoleType.Balanced, balanced.RoleType);
            Assert.AreEqual("均衡被动", balanced.PassiveName);

            CharacterDefinition speedster = CharacterDefinition.CreateSpeedster(
                "测试_速攻", "测试速攻", "测试高速", RarityTier.TwoStar,
                100, 24, 7, 21, "测试穿刺", "造成【伤害提升-10】。", "测试瞬影", "施加【伤害降低-25】（大招·待实装）。",
                "拥有【破击提升-20】;", "先手回合获得【破击蓄力-40】;");
            Assert.AreEqual(RoleType.Speedster, speedster.RoleType);
            Assert.AreEqual("速攻被动", speedster.PassiveName);
            StringAssert.Contains("速攻被动", speedster.PassiveRoleLayer);

            CharacterDefinition updatedStats = tank.WithStats(200, 25, 18, 10);
            Assert.AreNotSame(tank, updatedStats);
            Assert.AreEqual(200, updatedStats.MaxHp);
            Assert.AreEqual(25, updatedStats.Attack);
            Assert.AreEqual(18, updatedStats.Defense);
            Assert.AreEqual(10, updatedStats.Speed);
            Assert.AreEqual(180, tank.MaxHp, "WithStats must not mutate original definition.");
            Assert.AreEqual(RarityTier.TwoStar, updatedStats.Rarity);
            Assert.AreEqual("测试_坦克", updatedStats.UnitId);

            CharacterDefinition updatedRarity = tank.WithRarity(RarityTier.ThreeStar);
            Assert.AreNotSame(tank, updatedRarity);
            Assert.AreEqual(RarityTier.ThreeStar, updatedRarity.Rarity);
            Assert.AreEqual(RarityTier.TwoStar, tank.Rarity, "WithRarity must not mutate original definition.");

            Assert.Throws<ArgumentOutOfRangeException>(() => tank.WithStats(-1, 1, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => tank.WithRarity((RarityTier)0));
            Assert.Throws<ArgumentOutOfRangeException>(() => CharacterDefinition.CreateTank(
                "bad", "名", "称号", RarityTier.OneStar, 100, -1, 1, 1, "普攻", "造成【伤害提升-10】。", "大招", "获得【护盾-10】。", "拥有【受伤降低-20】;", "触发。"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterDefinition(
                "bad", "名", "称号", RoleType.Tank, (RarityTier)9, 100, 1, 1, 1, "普攻", "造成【伤害提升-10】。", "大招", "获得【护盾-10】。", "拥有【受伤降低-20】;", "触发。"));
            Assert.Throws<ArgumentNullException>(() => new CharacterDefinition(
                null, "名", "称号", RoleType.Tank, RarityTier.OneStar, 100, 1, 1, 1, "普攻", "造成【伤害提升-10】。", "大招", "获得【护盾-10】。", "拥有【受伤降低-20】;", "触发。"));
            Assert.Throws<ArgumentException>(() => new CharacterDefinition(
                "id", " ", "称号", RoleType.Tank, RarityTier.OneStar, 100, 1, 1, 1, "普攻", "造成【伤害提升-10】。", "大招", "获得【护盾-10】。", "拥有【受伤降低-20】;", "触发。"));

            CharacterTemplateCatalog catalog = CharacterTemplateCatalog.Default;
            Assert.Throws<ArgumentNullException>(() => new CharacterTemplateCatalog(null));
            Assert.Throws<ArgumentException>(() => new CharacterTemplateCatalog(new CharacterDefinition[] { null }));
            Assert.Throws<ArgumentException>(() => new CharacterTemplateCatalog(new[] { tank, tank }));
            CharacterDefinition sameId = CharacterDefinition.CreateDps(
                tank.UnitId, "另一名角色", "称号", RarityTier.OneStar,
                100, 20, 10, 10, "普攻", "造成【伤害提升-10】。", "大招", "获得【护盾-10】。", "拥有【受伤降低-20】;", "触发。");
            Assert.Throws<ArgumentException>(() => new CharacterTemplateCatalog(new[] { tank, sameId }));
            CharacterDefinition sameName = CharacterDefinition.CreateDps(
                "另一ID", tank.DisplayName, "称号", RarityTier.OneStar,
                100, 20, 10, 10, "普攻", "造成【伤害提升-10】。", "大招", "获得【护盾-10】。", "拥有【受伤降低-20】;", "触发。");
            Assert.Throws<ArgumentException>(() => new CharacterTemplateCatalog(new[] { tank, sameName }));
        }

        // ==================================================================
        // Part 7: Presenter 奖励桥接（Battle / Elite / Boss）
        // ==================================================================

        [Test]
        public void Presenter_MapRewards_BattleEliteBoss_DistinguishTierAndGrantRelics()
        {
            GameObject host = null;
            try
            {
                GameSessionPresenter presenter = CreatePresenter(out host);
                presenter.StartNodeMapRun(CreateLinearCombatConfig(1818));
                IRunMapController controller = presenter.RunMapController;
                Assert.IsNotNull(controller);
                CollectionAssert.AreEqual(new[] { "L0_N0" }, controller.GetAvailableNextNodes().Select(n => n.NodeId).ToArray());

                // 1) Battle 节点：3 选 1 Buff，无遗物奖励。
                Assert.IsTrue(presenter.TrySelectMapNode("L0_N0"));
                Assert.AreEqual(MapNodeType.Battle, presenter.ActiveMapBattleContext.NodeType);
                InvokePrivate(presenter, "HandleBattlePlaybackFinished", CreateWinResult());
                InvokePrivate(presenter, "HandleResultPrimaryActionRequested");
                NodeRewardBundle battleBundle = presenter.PendingRewardBundle;
                Assert.IsNotNull(battleBundle);
                Assert.AreEqual(MapNodeType.Battle, battleBundle.NodeType);
                Assert.AreEqual(3, battleBundle.BuffChoices.Count);
                Assert.AreEqual(0, battleBundle.RelicChoices.Count);
                Assert.IsNull(battleBundle.GuaranteedRelic);
                Assert.AreEqual(0, presenter.OwnedRelics.Count);

                int rosterBeforeBattle = presenter.PlayerRoster.Count;
                HashSet<string> ownedBeforeBattle = new HashSet<string>(presenter.PlayerRoster.Select(t => t.UnitId), StringComparer.Ordinal);
                InvokePrivate(presenter, "HandleBuffChoiceSelected", battleBundle.BuffChoices[0].BuffId);
                Assert.AreEqual(rosterBeforeBattle + 1, presenter.PlayerRoster.Count);
                Assert.AreEqual(1, presenter.PlayerRoster.Count(t => !ownedBeforeBattle.Contains(t.UnitId)), "Recruit must be a new unowned unit.");
                Assert.AreEqual(0, presenter.OwnedRelics.Count);
                Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L0_N0"));
                Assert.IsNull(presenter.PendingRewardBundle);

                // 2) Elite 节点：保底 2星+ Buff，提供遗物并加入持有。
                Assert.IsTrue(presenter.TrySelectMapNode("L1_N0"));
                Assert.AreEqual(MapNodeType.Elite, presenter.ActiveMapBattleContext.NodeType);
                InvokePrivate(presenter, "HandleBattlePlaybackFinished", CreateWinResult());
                InvokePrivate(presenter, "HandleResultPrimaryActionRequested");
                NodeRewardBundle eliteBundle = presenter.PendingRewardBundle;
                Assert.IsNotNull(eliteBundle);
                Assert.AreEqual(MapNodeType.Elite, eliteBundle.NodeType);
                Assert.AreEqual(3, eliteBundle.BuffChoices.Count);
                Assert.IsTrue(eliteBundle.BuffChoices.Any(b => b.Rarity >= RarityTier.TwoStar));
                Assert.AreEqual(1, eliteBundle.RelicChoices.Count);
                Assert.AreEqual(1, presenter.OwnedRelics.Count, "Elite relic candidate should be granted and tracked.");
                string eliteRelicId = presenter.OwnedRelics[0].RelicId;

                int rosterBeforeElite = presenter.PlayerRoster.Count;
                InvokePrivate(presenter, "HandleBuffChoiceSelected", eliteBundle.BuffChoices[0].BuffId);
                Assert.AreEqual(rosterBeforeElite + 1, presenter.PlayerRoster.Count);
                Assert.AreEqual(1, presenter.OwnedRelics.Count);
                Assert.AreEqual(MapNodeState.Cleared, controller.GetNodeState("L1_N0"));

                // 3) Boss 节点：保底 3星 Buff + 必得遗物（不重复已持有），并完成整局。
                Assert.IsTrue(presenter.TrySelectMapNode("L2_BOSS"));
                Assert.AreEqual(MapNodeType.Boss, presenter.ActiveMapBattleContext.NodeType);
                InvokePrivate(presenter, "HandleBattlePlaybackFinished", CreateWinResult());
                NodeRewardBundle bossBundle = presenter.PendingRewardBundle;
                Assert.IsNotNull(bossBundle);
                Assert.AreEqual(MapNodeType.Boss, bossBundle.NodeType);
                Assert.AreEqual(3, bossBundle.BuffChoices.Count);
                Assert.IsTrue(bossBundle.BuffChoices.Any(b => b.Rarity == RarityTier.ThreeStar));
                Assert.IsNotNull(bossBundle.GuaranteedRelic);
                Assert.AreEqual(3, presenter.OwnedRelics.Count, "Boss should grant the mainline astrolabe shard plus a second distinct boss relic.");
                Assert.AreEqual(3, presenter.OwnedRelics.Select(r => r.RelicId).Distinct(StringComparer.Ordinal).Count());
                Assert.IsTrue(
                    presenter.OwnedRelics.Any(r => r.RelicId == RunProgressionState.AstrolabeShardRelicId),
                    "Act 1 boss victory should grant the mainline astrolabe shard.");
                Assert.AreNotEqual(eliteRelicId, bossBundle.GuaranteedRelic.RelicId, "Boss guaranteed relic must not duplicate an owned relic.");
                Assert.IsTrue(controller.IsRunCompleted);
                Assert.IsNull(presenter.ActiveMapNode);
                Assert.IsNull(presenter.ActiveMapBattleContext);
            }
            finally
            {
                DestroySafe(host);
            }
        }

        // ==================================================================
        // Part 8: UI 星级展示、禁用字符与 Core 纯净度
        // ==================================================================

        [Test]
        public void UiRarityPresentation_UsesChineseLabels_AndNoForbiddenGlyph()
        {
            BuffDefinition threeStarBuff = BuffCatalog.CreateDefaultPool()
                .First(b => b.Rarity == RarityTier.ThreeStar);

            GameObject cardHost = null;
            GameObject deployHost = null;
            try
            {
                cardHost = new GameObject("T18_BuffChoiceCardView_TestHost");
                var card = cardHost.AddComponent<BuffChoiceCardView>();
                card.Bind(threeStarBuff, 0);
                Assert.AreEqual(threeStarBuff.Rarity, card.BoundRarity);
                StringAssert.Contains("3星", card.DisplayedRarityBadge);
                StringAssert.DoesNotContain("\u25B6", card.DisplayedRarityBadge);
                StringAssert.DoesNotContain("\u25B6", card.DisplayedCategoryBadge);

                deployHost = new GameObject("T18_DeployRosterCardView_TestHost");
                var deployCard = deployHost.AddComponent<DeployRosterCardView>();
                deployCard.BindRosterUnit("星灵_炽焰龙炎", "炽焰·龙炎", null, false, RarityTier.TwoStar);
                Assert.AreEqual(RarityTier.TwoStar, deployCard.Rarity);
                Assert.AreEqual("2星", deployCard.DisplayedRarityLabel);
                StringAssert.DoesNotContain("\u25B6", deployCard.DisplayedRarityLabel);

                string relicText = MainBattleView.FormatPlayerRelicText(new[]
                {
                    RelicCatalog.Default.GetByRarity(RarityTier.OneStar)[0],
                    RelicCatalog.Default.GetByRarity(RarityTier.TwoStar)[0]
                });
                StringAssert.Contains("遗物", relicText);
                StringAssert.Contains("1星", relicText);
                StringAssert.Contains("2星", relicText);
                StringAssert.DoesNotContain("\u25B6", relicText);
                StringAssert.Contains(">", relicText);
                StringAssert.DoesNotContain("\u25B6", MainBattleView.FormatPlayerRelicText(null));
            }
            finally
            {
                DestroySafe(cardHost);
                DestroySafe(deployHost);
            }
        }

        [Test]
        public void CoreAssembly_T18Additions_KeepNoEngineReferencesAndEncapsulation()
        {
            string coreAsmdefPath = Path.Combine(Application.dataPath, "Scripts", "StarGrid.Core.asmdef");
            Assert.IsTrue(File.Exists(coreAsmdefPath), "Missing StarGrid.Core.asmdef at " + coreAsmdefPath);
            StringAssert.Contains("\"noEngineReferences\": true", File.ReadAllText(coreAsmdefPath));

            string coreDir = Path.Combine(Application.dataPath, "Scripts", "Core");
            string[] checkedDirs =
            {
                Path.Combine(coreDir, "Common"),
                Path.Combine(coreDir, "Relic"),
                Path.Combine(coreDir, "Reward"),
                Path.Combine(coreDir, "Character"),
                Path.Combine(coreDir, "Buff"),
                Path.Combine(coreDir, "Draft")
            };

            int checkedFiles = 0;
            foreach (string dir in checkedDirs)
            {
                Assert.IsTrue(Directory.Exists(dir), "Missing core dir: " + dir);
                string[] files = Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly);
                checkedFiles += files.Length;
                foreach (string file in files)
                {
                    string source = File.ReadAllText(file);
                    StringAssert.DoesNotContain("using UnityEngine", source, "Core file must not import UnityEngine: " + file);
                    StringAssert.DoesNotContain("UnityEngine.", source, "Core file must not reference UnityEngine: " + file);
                    StringAssert.DoesNotContain("using UnityEditor", source, "Core file must not import UnityEditor: " + file);
                    StringAssert.DoesNotContain("UnityEditor.", source, "Core file must not reference UnityEditor: " + file);
                }
            }

            Assert.GreaterOrEqual(checkedFiles, 11, "Expected T18 core files to be present.");

            Assembly coreAssembly = typeof(CharacterDefinition).Assembly;
            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);
            foreach (AssemblyName referenced in coreAssembly.GetReferencedAssemblies())
            {
                StringAssert.DoesNotStartWith("Unity", referenced.Name, "StarGrid.Core must not reference UnityEngine/UnityEditor.");
            }

            Type[] newCoreTypes =
            {
                typeof(RarityTier),
                typeof(RarityTierUtility),
                typeof(CharacterDefinition),
                typeof(CharacterTemplateCatalog),
                typeof(RelicDefinition),
                typeof(RelicCatalog),
                typeof(RelicInventory),
                typeof(NodeRewardTierProfile),
                typeof(NodeRewardBundle),
                typeof(RewardPoolResolver)
            };

            foreach (Type type in newCoreTypes)
            {
                StringAssert.DoesNotStartWith("Unity", type.Namespace ?? string.Empty, "Core type must live in pure C# namespace: " + type.FullName);
                if (type.IsEnum)
                {
                    continue;
                }

                FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                Assert.AreEqual(0, fields.Length, "Core type must not expose public mutable fields: " + type.Name);

                PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                foreach (PropertyInfo property in properties)
                {
                    if (property.SetMethod != null)
                    {
                        Assert.IsFalse(property.SetMethod.IsPublic, $"Core property {type.Name}.{property.Name} must not expose public setter.");
                    }
                }
            }
        }
    }
}
