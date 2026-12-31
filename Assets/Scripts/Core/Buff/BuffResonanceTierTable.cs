using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// 系列共鸣点数阈值枚举（4 / 8 / 12 点三档，纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public enum ResonanceTierThreshold
    {
        /// <summary>未激活任何共鸣档位（0..3 点）。</summary>
        None = 0,

        /// <summary>4 点共鸣阶梯。</summary>
        Tier4 = 4,

        /// <summary>8 点共鸣阶梯。</summary>
        Tier8 = 8,

        /// <summary>12 点共鸣阶梯。</summary>
        Tier12 = 12
    }

    /// <summary>
    /// 单个系列共鸣阶梯只读定义（纯 C#，零引擎依赖）。
    /// </summary>
    public sealed class BuffResonanceStageDefinition
    {
        private const char ForbiddenTriangleChar = '\u25B6';

        /// <summary>共鸣独立 Buff ID 前缀（不进入 160 份 v2 池与 136 份常规池）。</summary>
        public const string ResonanceBuffIdPrefix = "buff_resonance_";

        private BuffDefinition _cachedBuffDefinition;

        /// <summary>所属 Buff 系列（严禁为 <see cref="BuffSeries.None"/>）。</summary>
        public BuffSeries Series { get; }

        /// <summary>共鸣阈值枚举（Tier4 / Tier8 / Tier12）。</summary>
        public ResonanceTierThreshold Threshold { get; }

        /// <summary>激活所需的系列共鸣点数（4 / 8 / 12）。</summary>
        public int RequiredPoints { get; }

        /// <summary>全局唯一阶梯标识键。</summary>
        public string StageKey { get; }

        /// <summary>对应独立共鸣 Buff 的全局唯一 ID（不进入常规随机池）。</summary>
        public string BuffId => ResonanceBuffIdPrefix + StageKey;

        /// <summary>共鸣阶梯展示名称。</summary>
        public string DisplayName { get; }

        /// <summary>共鸣阶梯核心机制摘要说明。</summary>
        public string Summary { get; }

        /// <summary>系列标志性词条（如【爆裂】）。</summary>
        public string SignatureKeyword { get; }

        public BuffResonanceStageDefinition(
            BuffSeries series,
            ResonanceTierThreshold threshold,
            string stageKey,
            string displayName,
            string summary,
            string signatureKeyword)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(series),
                    series,
                    "BuffResonanceStageDefinition requires a valid non-None BuffSeries.");
            }

            if (!BuffResonanceTierTable.IsValidThreshold(threshold))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(threshold),
                    threshold,
                    "BuffResonanceStageDefinition requires Tier4 (4), Tier8 (8), or Tier12 (12).");
            }

            Series = series;
            Threshold = threshold;
            RequiredPoints = (int)threshold;
            StageKey = ValidateText(stageKey, nameof(stageKey));
            DisplayName = ValidateText(displayName, nameof(displayName));
            Summary = ValidateText(summary, nameof(summary));
            SignatureKeyword = ValidateText(signatureKeyword, nameof(signatureKeyword));
        }

        public BuffResonanceStageDefinition(
            BuffSeries series,
            int requiredPoints,
            string stageKey,
            string displayName,
            string summary,
            string signatureKeyword)
            : this(
                series,
                ParseRequiredPointsOrThrow(requiredPoints),
                stageKey,
                displayName,
                summary,
                signatureKeyword)
        {
        }

        /// <summary>
        /// 将当前共鸣阶梯转换为独立的只读 <see cref="BuffDefinition"/>（<c>AllowInStandardPool = false</c>，
        /// 仅用于同步单选项共鸣弹窗领取，不污染 160 份 v2 池与 136 份常规池）。
        /// </summary>
        public BuffDefinition ToBuffDefinition()
        {
            if (_cachedBuffDefinition == null)
            {
                _cachedBuffDefinition = BuffDefinition.CreateResonanceBuff(this);
            }

            return _cachedBuffDefinition;
        }

        public override string ToString()
        {
            return $"[{Series}:{RequiredPoints}] {DisplayName} ({StageKey})";
        }

        private static ResonanceTierThreshold ParseRequiredPointsOrThrow(int requiredPoints)
        {
            if (!BuffResonanceTierTable.TryParseThreshold(requiredPoints, out ResonanceTierThreshold threshold))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(requiredPoints),
                    requiredPoints,
                    "RequiredPoints must be 4, 8, or 12.");
            }

            return threshold;
        }

        private static string ValidateText(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"{paramName} cannot be null, empty, or whitespace.", paramName);
            }

            string trimmed = value.Trim();
            if (trimmed.IndexOf(ForbiddenTriangleChar) >= 0)
            {
                throw new ArgumentException($"{paramName} cannot contain forbidden character U+25B6.", paramName);
            }

            return trimmed;
        }
    }

    /// <summary>
    /// 单个系列的当前共鸣激活状态快照（只读）。
    /// </summary>
    public sealed class SeriesResonanceActivation
    {
        public BuffSeries Series { get; }

        /// <summary>当前该系列的规范化点数（不小于 0）。</summary>
        public int Points { get; }

        /// <summary>当前已激活的最高共鸣阈值（未激活时为 <see cref="ResonanceTierThreshold.None"/>）。</summary>
        public ResonanceTierThreshold HighestThreshold { get; }

        /// <summary>当前已激活的最高共鸣阶梯定义（未激活时为 null）。</summary>
        public BuffResonanceStageDefinition HighestStage { get; }

        /// <summary>当前已激活的全部阶梯列表（按 4 / 8 / 12 升序；未激活时为空列表）。</summary>
        public IReadOnlyList<BuffResonanceStageDefinition> ActivatedStages { get; }

        /// <summary>是否已至少激活 4 点共鸣。</summary>
        public bool IsActivated => HighestStage != null;

        /// <summary>下一个尚未激活的共鸣阶梯（已满 12 点时为 null）。</summary>
        public BuffResonanceStageDefinition NextStage { get; }

        /// <summary>距离下一共鸣阶梯还差多少点（已满 12 点时为 0）。</summary>
        public int PointsToNextStage { get; }

        internal SeriesResonanceActivation(
            BuffSeries series,
            int points,
            ResonanceTierThreshold highestThreshold,
            BuffResonanceStageDefinition highestStage,
            IReadOnlyList<BuffResonanceStageDefinition> activatedStages,
            BuffResonanceStageDefinition nextStage)
        {
            Series = series;
            Points = points;
            HighestThreshold = highestThreshold;
            HighestStage = highestStage;
            ActivatedStages = activatedStages;
            NextStage = nextStage;
            PointsToNextStage = nextStage == null ? 0 : Math.Max(0, nextStage.RequiredPoints - points);
        }
    }

    /// <summary>
    /// 全部 9 大系列的整体共鸣激活查询结果（只读，支持多系同时激活）。
    /// </summary>
    public sealed class BuffResonanceEvaluation
    {
        private readonly Dictionary<BuffSeries, SeriesResonanceActivation> _activationsBySeries;

        /// <summary>各合法系列的规范化共鸣点数（含全部 8 个有效系列）。</summary>
        public IReadOnlyDictionary<BuffSeries, int> SeriesPoints { get; }

        /// <summary>各合法系列已激活的最高阈值字典（含全部 8 个有效系列，未激活为 None）。</summary>
        public IReadOnlyDictionary<BuffSeries, ResonanceTierThreshold> HighestThresholdsBySeries { get; }

        /// <summary>仅包含已激活系列的最高阶梯字典。</summary>
        public IReadOnlyDictionary<BuffSeries, BuffResonanceStageDefinition> HighestStagesBySeries { get; }

        /// <summary>全部 8 个有效系列的共鸣激活快照（按 <see cref="BuffSeries"/> 枚举顺序）。</summary>
        public IReadOnlyList<SeriesResonanceActivation> AllSeriesActivations { get; }

        /// <summary>已激活至少 1 档共鸣的系列列表（按 <see cref="BuffSeries"/> 枚举顺序）。</summary>
        public IReadOnlyList<SeriesResonanceActivation> ActiveSeries { get; }

        /// <summary>各已激活系列的最高档位定义列表（按 <see cref="BuffSeries"/> 枚举顺序）。</summary>
        public IReadOnlyList<BuffResonanceStageDefinition> HighestActivatedStages { get; }

        /// <summary>全部已激活阶梯的扁平列表（按 <see cref="BuffSeries"/> 枚举顺序、每系内按 4 / 8 / 12 升序）。</summary>
        public IReadOnlyList<BuffResonanceStageDefinition> AllActivatedStages { get; }

        /// <summary>是否至少有一个系列激活了共鸣。</summary>
        public bool HasAnyActiveResonance => ActiveSeries.Count > 0;

        internal BuffResonanceEvaluation(
            IReadOnlyDictionary<BuffSeries, int> seriesPoints,
            IReadOnlyDictionary<BuffSeries, ResonanceTierThreshold> highestThresholdsBySeries,
            IReadOnlyDictionary<BuffSeries, BuffResonanceStageDefinition> highestStagesBySeries,
            Dictionary<BuffSeries, SeriesResonanceActivation> activationsBySeries,
            IReadOnlyList<SeriesResonanceActivation> allSeriesActivations,
            IReadOnlyList<SeriesResonanceActivation> activeSeries,
            IReadOnlyList<BuffResonanceStageDefinition> highestActivatedStages,
            IReadOnlyList<BuffResonanceStageDefinition> allActivatedStages)
        {
            SeriesPoints = seriesPoints;
            HighestThresholdsBySeries = highestThresholdsBySeries;
            HighestStagesBySeries = highestStagesBySeries;
            _activationsBySeries = activationsBySeries;
            AllSeriesActivations = allSeriesActivations;
            ActiveSeries = activeSeries;
            HighestActivatedStages = highestActivatedStages;
            AllActivatedStages = allActivatedStages;
        }

        /// <summary>查询指定系列的完整激活快照（None 或非法系列返回 null）。</summary>
        public SeriesResonanceActivation GetSeriesActivation(BuffSeries series)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                return null;
            }

            return _activationsBySeries.TryGetValue(series, out SeriesResonanceActivation activation)
                ? activation
                : null;
        }

        /// <summary>查询指定系列当前已激活的最高共鸣阈值（None 或未激活返回 None）。</summary>
        public ResonanceTierThreshold GetHighestThreshold(BuffSeries series)
        {
            SeriesResonanceActivation activation = GetSeriesActivation(series);
            return activation != null ? activation.HighestThreshold : ResonanceTierThreshold.None;
        }

        /// <summary>查询指定系列当前已激活的最高共鸣阶梯定义（None 或未激活返回 null）。</summary>
        public BuffResonanceStageDefinition GetHighestStage(BuffSeries series)
        {
            SeriesResonanceActivation activation = GetSeriesActivation(series);
            return activation?.HighestStage;
        }

        /// <summary>查询指定系列当前已激活的全部共鸣阶梯列表（None 或未激活返回空列表）。</summary>
        public IReadOnlyList<BuffResonanceStageDefinition> GetActivatedStages(BuffSeries series)
        {
            SeriesResonanceActivation activation = GetSeriesActivation(series);
            return activation != null ? activation.ActivatedStages : Array.Empty<BuffResonanceStageDefinition>();
        }
    }

    /// <summary>
    /// 9 大 Buff 系列 4 / 8 / 12 点共鸣阶梯定义表与纯 Core 查询器（零 UnityEngine 依赖）。
    /// </summary>
    public static class BuffResonanceTierTable
    {
        public const int FirstTierPoints = (int)ResonanceTierThreshold.Tier4;
        public const int SecondTierPoints = (int)ResonanceTierThreshold.Tier8;
        public const int ThirdTierPoints = (int)ResonanceTierThreshold.Tier12;

        private static readonly IReadOnlyList<ResonanceTierThreshold> ThresholdList;
        private static readonly IReadOnlyList<int> RequiredPointsList;
        private static readonly IReadOnlyList<BuffResonanceStageDefinition> AllStagesList;
        private static readonly Dictionary<BuffSeries, IReadOnlyList<BuffResonanceStageDefinition>> StagesBySeries;
        private static readonly Dictionary<BuffSeries, IReadOnlyList<BuffResonanceStageDefinition>> PrefixTier4BySeries;
        private static readonly Dictionary<BuffSeries, IReadOnlyList<BuffResonanceStageDefinition>> PrefixTier8BySeries;
        private static readonly Dictionary<string, BuffResonanceStageDefinition> StagesByKey;
        private static readonly Dictionary<string, BuffResonanceStageDefinition> StagesByBuffId;

        static BuffResonanceTierTable()
        {
            ThresholdList = Array.AsReadOnly(new[]
            {
                ResonanceTierThreshold.Tier4,
                ResonanceTierThreshold.Tier8,
                ResonanceTierThreshold.Tier12
            });

            RequiredPointsList = Array.AsReadOnly(new[]
            {
                (int)ResonanceTierThreshold.Tier4,
                (int)ResonanceTierThreshold.Tier8,
                (int)ResonanceTierThreshold.Tier12
            });

            BuffResonanceStageDefinition[] definitions =
            {
                // 1. Collapse（坍缩 / 【爆裂】）
                new BuffResonanceStageDefinition(
                    BuffSeries.Collapse,
                    ResonanceTierThreshold.Tier4,
                    "collapse_tier4",
                    "临界聚能",
                    "触发融化或蒸发反应时积蓄【爆裂】临界能量，使本次爆发伤害获得额外坍缩加成。",
                    "【爆裂】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Collapse,
                    ResonanceTierThreshold.Tier8,
                    "collapse_tier8",
                    "超新星序",
                    "【爆裂】能量达到阈值时引爆目标周边格位，对邻近敌方追加一次高额坍缩爆发伤害。",
                    "【爆裂】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Collapse,
                    ResonanceTierThreshold.Tier12,
                    "collapse_tier12",
                    "坍缩奇点",
                    "展开奇点坍缩领域，每次【爆裂】触发后放大后续反应爆发倍率并引动连锁引爆。",
                    "【爆裂】"),

                // 2. Corrosion（蚀变 / 【蚀痕】）
                new BuffResonanceStageDefinition(
                    BuffSeries.Corrosion,
                    ResonanceTierThreshold.Tier4,
                    "corrosion_tier4",
                    "暗流渗入",
                    "对敌方施加负面效果时同步刻入【蚀痕】，令目标每回合承受持续侵蚀伤害。",
                    "【蚀痕】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Corrosion,
                    ResonanceTierThreshold.Tier8,
                    "corrosion_tier8",
                    "衰变蔓延",
                    "携带【蚀痕】的敌方在回合结算或阵亡时，将部分蚀变层数蔓延至相邻敌方单位。",
                    "【蚀痕】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Corrosion,
                    ResonanceTierThreshold.Tier12,
                    "corrosion_tier12",
                    "终末熵寂",
                    "高叠层【蚀痕】触发终末衰变，按目标身上的负面效果数量大幅放大持续侵蚀与引爆伤害。",
                    "【蚀痕】"),

                // 3. FrostMirror（霜镜 / 【凝滞】）
                new BuffResonanceStageDefinition(
                    BuffSeries.FrostMirror,
                    ResonanceTierThreshold.Tier4,
                    "frost_mirror_tier4",
                    "霜纹初结",
                    "施加冰附着或冻结效果时附带【凝滞】，延缓目标行动节奏并削弱其抗控能力。",
                    "【凝滞】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.FrostMirror,
                    ResonanceTierThreshold.Tier8,
                    "frost_mirror_tier8",
                    "相位停摆",
                    "【凝滞】达到阈值时强制触发冻结停摆，打断目标行动顺序并令其承受额外破冰伤害。",
                    "【凝滞】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.FrostMirror,
                    ResonanceTierThreshold.Tier12,
                    "frost_mirror_tier12",
                    "镜界永冻",
                    "敌方解除冻结时自动将【凝滞】霜纹折射至其余敌方，形成持续压制的镜界控场循环。",
                    "【凝滞】"),

                // 4. Bastion（壁垒 / 【晶甲】）
                new BuffResonanceStageDefinition(
                    BuffSeries.Bastion,
                    ResonanceTierThreshold.Tier4,
                    "bastion_tier4",
                    "棱镜镀层",
                    "我方获得护盾或触发结晶反应时同步凝结【晶甲】，提升护盾承伤效率与阵型稳态。",
                    "【晶甲】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Bastion,
                    ResonanceTierThreshold.Tier8,
                    "bastion_tier8",
                    "星轨堡垒",
                    "持有【晶甲】的友方受击时触发棱镜反制，将部分吸收的伤害回敬给攻击者并巩固护盾。",
                    "【晶甲】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Bastion,
                    ResonanceTierThreshold.Tier12,
                    "bastion_tier12",
                    "不朽穹顶",
                    "全队共享【晶甲】护盾联动，护盾存续期间持续强化减伤并在受致命冲击时构筑庇护屏障。",
                    "【晶甲】"),

                // 5. OrbitShift（变轨 / 【跃频】）
                new BuffResonanceStageDefinition(
                    BuffSeries.OrbitShift,
                    ResonanceTierThreshold.Tier4,
                    "orbit_shift_tier4",
                    "轨道切入",
                    "我方行动或获得加速增益时积累【跃频】，提升先手压制与行动顺位推进效率。",
                    "【跃频】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.OrbitShift,
                    ResonanceTierThreshold.Tier8,
                    "orbit_shift_tier8",
                    "抢拍破序",
                    "【跃频】充能完成后触发轨道插队，使核心单位提前抢占行动位并打乱敌方节奏。",
                    "【跃频】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.OrbitShift,
                    ResonanceTierThreshold.Tier12,
                    "orbit_shift_tier12",
                    "时空改写",
                    "连续【跃频】触发额外再动机会，改写敌我行动时序并对被抢拍的敌方施加压制效果。",
                    "【跃频】"),

                // 6. Resonance（谐振 / 【余波】）
                new BuffResonanceStageDefinition(
                    BuffSeries.Resonance,
                    ResonanceTierThreshold.Tier4,
                    "resonance_tier4",
                    "频段初鸣",
                    "触发扩散或任意元素反应时激起【余波】，对受影响目标追加一次元素共鸣伤害。",
                    "【余波】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Resonance,
                    ResonanceTierThreshold.Tier8,
                    "resonance_tier8",
                    "涟漪扩散",
                    "【余波】向周围敌方传导元素附着并触发二次连锁反应，显著扩大元素反应覆盖面。",
                    "【余波】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Resonance,
                    ResonanceTierThreshold.Tier12,
                    "resonance_tier12",
                    "全域共振",
                    "每次连锁反应均放大全场【余波】频段，引动多目标全域元素共鸣与连续反应爆发。",
                    "【余波】"),

                // 7. TwinStar（连星 / 【连振】）
                new BuffResonanceStageDefinition(
                    BuffSeries.TwinStar,
                    ResonanceTierThreshold.Tier4,
                    "twin_star_tier4",
                    "双星呼应",
                    "触发连击或连携攻击时叠蓄【连振】，强化同回合后续追击的伤害与命中稳定性。",
                    "【连振】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.TwinStar,
                    ResonanceTierThreshold.Tier8,
                    "twin_star_tier8",
                    "频率叠浪",
                    "【连振】达到阈值时额外激发一次协同追击，将连击节奏放大为多段叠浪攻势。",
                    "【连振】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.TwinStar,
                    ResonanceTierThreshold.Tier12,
                    "twin_star_tier12",
                    "无限重奏",
                    "每次连携或连击均可刷新并叠加【连振】倍率，驱使双星协同进入持续重奏爆发循环。",
                    "【连振】"),

                // 8. Starfall（星雨 / 【齐射】）
                new BuffResonanceStageDefinition(
                    BuffSeries.Starfall,
                    ResonanceTierThreshold.Tier4,
                    "starfall_tier4",
                    "扇区校准",
                    "释放群攻或范围技能命中多名敌方时激活【齐射】，提升多目标覆盖打击伤害。",
                    "【齐射】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Starfall,
                    ResonanceTierThreshold.Tier8,
                    "starfall_tier8",
                    "矩阵漫灌",
                    "【齐射】按命中目标数量追加星雨弹幕，对横向或纵向阵位敌方进行额外溅射打击。",
                    "【齐射】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Starfall,
                    ResonanceTierThreshold.Tier12,
                    "starfall_tier12",
                    "终末弹幕",
                    "全屏覆盖型【齐射】进入饱和倾泻状态，每次群攻额外呼唤星雨终末齐射扫荡敌阵。",
                    "【齐射】"),

                // 9. Void（虚无 / 【融合】）
                new BuffResonanceStageDefinition(
                    BuffSeries.Void,
                    ResonanceTierThreshold.Tier4,
                    "void_tier_4",
                    "逆相初融",
                    "开战触发【融合】逆转己方 1 项负面为等额正面增益；受负面时获【灵盾-15】（每【完整大回合】限 1 次）。",
                    "【融合】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Void,
                    ResonanceTierThreshold.Tier8,
                    "void_tier_8",
                    "虚空反噬",
                    "每【完整大回合】开始触发【融合】逆转最多 2 项负面并转移原负面给随机敌方；无负面则全队【战役激增-15】。",
                    "【融合】"),
                new BuffResonanceStageDefinition(
                    BuffSeries.Void,
                    ResonanceTierThreshold.Tier12,
                    "void_tier_12",
                    "归墟主宰",
                    "虚无系常驻负面 100% 强制逆转为 1.5 倍正面增益，并在每【完整大回合】开始将逆转效果以反面施加给敌方全体。",
                    "【融合】")
            };

            AllStagesList = Array.AsReadOnly(definitions);
            StagesBySeries = new Dictionary<BuffSeries, IReadOnlyList<BuffResonanceStageDefinition>>(9);
            PrefixTier4BySeries = new Dictionary<BuffSeries, IReadOnlyList<BuffResonanceStageDefinition>>(9);
            PrefixTier8BySeries = new Dictionary<BuffSeries, IReadOnlyList<BuffResonanceStageDefinition>>(9);
            StagesByKey = new Dictionary<string, BuffResonanceStageDefinition>(definitions.Length, StringComparer.Ordinal);
            StagesByBuffId = new Dictionary<string, BuffResonanceStageDefinition>(definitions.Length, StringComparer.Ordinal);

            var grouped = new Dictionary<BuffSeries, List<BuffResonanceStageDefinition>>(9);
            for (int i = 0; i < definitions.Length; i++)
            {
                BuffResonanceStageDefinition def = definitions[i];
                if (StagesByKey.ContainsKey(def.StageKey))
                {
                    throw new InvalidOperationException($"Duplicate resonance StageKey '{def.StageKey}'.");
                }

                StagesByKey[def.StageKey] = def;
                StagesByBuffId[def.BuffId] = def;

                if (!grouped.TryGetValue(def.Series, out List<BuffResonanceStageDefinition> list))
                {
                    list = new List<BuffResonanceStageDefinition>(3);
                    grouped[def.Series] = list;
                }

                list.Add(def);
            }

            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            for (int i = 0; i < allSeries.Count; i++)
            {
                BuffSeries series = allSeries[i];
                if (!grouped.TryGetValue(series, out List<BuffResonanceStageDefinition> list) || list.Count != 3)
                {
                    throw new InvalidOperationException($"Series '{series}' must define exactly 3 resonance stages (4/8/12).");
                }

                list.Sort((a, b) => a.RequiredPoints.CompareTo(b.RequiredPoints));
                if (list[0].Threshold != ResonanceTierThreshold.Tier4 ||
                    list[1].Threshold != ResonanceTierThreshold.Tier8 ||
                    list[2].Threshold != ResonanceTierThreshold.Tier12)
                {
                    throw new InvalidOperationException($"Series '{series}' must define exact thresholds 4, 8, and 12.");
                }

                BuffResonanceStageDefinition[] arr = list.ToArray();
                StagesBySeries[series] = Array.AsReadOnly(arr);
                PrefixTier4BySeries[series] = Array.AsReadOnly(new[] { arr[0] });
                PrefixTier8BySeries[series] = Array.AsReadOnly(new[] { arr[0], arr[1] });
            }
        }

        /// <summary>全部有效共鸣阈值列表（按升序：Tier4 / Tier8 / Tier12）。</summary>
        public static IReadOnlyList<ResonanceTierThreshold> AllThresholds => ThresholdList;

        /// <summary>全部有效共鸣点数阈值列表（按升序：4 / 8 / 12）。</summary>
        public static IReadOnlyList<int> RequiredPointThresholds => RequiredPointsList;

        /// <summary>全部 9 系列 × 3 档共 27 条共鸣阶梯定义（按系列枚举顺序与点数升序）。</summary>
        public static IReadOnlyList<BuffResonanceStageDefinition> AllStages => AllStagesList;

        /// <summary>判断阈值是否为合法的激活档位（4 / 8 / 12，排除 None）。</summary>
        public static bool IsValidThreshold(ResonanceTierThreshold threshold)
        {
            return threshold == ResonanceTierThreshold.Tier4
                || threshold == ResonanceTierThreshold.Tier8
                || threshold == ResonanceTierThreshold.Tier12;
        }

        /// <summary>尝试将整数点数档位（4 / 8 / 12）解析为 <see cref="ResonanceTierThreshold"/>。</summary>
        public static bool TryParseThreshold(int requiredPoints, out ResonanceTierThreshold threshold)
        {
            switch (requiredPoints)
            {
                case 4:
                    threshold = ResonanceTierThreshold.Tier4;
                    return true;
                case 8:
                    threshold = ResonanceTierThreshold.Tier8;
                    return true;
                case 12:
                    threshold = ResonanceTierThreshold.Tier12;
                    return true;
                default:
                    threshold = ResonanceTierThreshold.None;
                    return false;
            }
        }

        /// <summary>
        /// 根据单个系列的共鸣点数解析已激活的最高档位阈值：
        /// &lt;= 3 返回 None；4..7 返回 Tier4；8..11 返回 Tier8；&gt;= 12 返回 Tier12。
        /// </summary>
        public static ResonanceTierThreshold ResolveHighestThreshold(int points)
        {
            if (points >= (int)ResonanceTierThreshold.Tier12)
            {
                return ResonanceTierThreshold.Tier12;
            }

            if (points >= (int)ResonanceTierThreshold.Tier8)
            {
                return ResonanceTierThreshold.Tier8;
            }

            if (points >= (int)ResonanceTierThreshold.Tier4)
            {
                return ResonanceTierThreshold.Tier4;
            }

            return ResonanceTierThreshold.None;
        }

        /// <summary>获取指定合法系列的全部 3 档（4 / 8 / 12）共鸣阶梯定义。</summary>
        public static IReadOnlyList<BuffResonanceStageDefinition> GetStagesForSeries(BuffSeries series)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(series),
                    series,
                    "GetStagesForSeries requires a valid non-None BuffSeries.");
            }

            return StagesBySeries[series];
        }

        /// <summary>按系列与阈值获取对应共鸣阶梯定义。</summary>
        public static BuffResonanceStageDefinition GetStage(BuffSeries series, ResonanceTierThreshold threshold)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(series),
                    series,
                    "GetStage requires a valid non-None BuffSeries.");
            }

            if (!IsValidThreshold(threshold))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(threshold),
                    threshold,
                    "GetStage requires Tier4 (4), Tier8 (8), or Tier12 (12).");
            }

            IReadOnlyList<BuffResonanceStageDefinition> stages = StagesBySeries[series];
            switch (threshold)
            {
                case ResonanceTierThreshold.Tier4:
                    return stages[0];
                case ResonanceTierThreshold.Tier8:
                    return stages[1];
                case ResonanceTierThreshold.Tier12:
                    return stages[2];
                default:
                    throw new ArgumentOutOfRangeException(nameof(threshold), threshold, null);
            }
        }

        /// <summary>按系列与整数档位点数（4 / 8 / 12）获取对应共鸣阶梯定义。</summary>
        public static BuffResonanceStageDefinition GetStage(BuffSeries series, int requiredPoints)
        {
            if (!TryParseThreshold(requiredPoints, out ResonanceTierThreshold threshold))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(requiredPoints),
                    requiredPoints,
                    "RequiredPoints must be 4, 8, or 12.");
            }

            return GetStage(series, threshold);
        }

        /// <summary>尝试按系列与阈值获取共鸣阶梯定义。</summary>
        public static bool TryGetStage(
            BuffSeries series,
            ResonanceTierThreshold threshold,
            out BuffResonanceStageDefinition stage)
        {
            if (!BuffSeriesHelper.IsValidSeries(series) || !IsValidThreshold(threshold))
            {
                stage = null;
                return false;
            }

            stage = GetStage(series, threshold);
            return true;
        }

        /// <summary>尝试按系列与整数档位点数（4 / 8 / 12）获取共鸣阶梯定义。</summary>
        public static bool TryGetStage(
            BuffSeries series,
            int requiredPoints,
            out BuffResonanceStageDefinition stage)
        {
            if (!TryParseThreshold(requiredPoints, out ResonanceTierThreshold threshold))
            {
                stage = null;
                return false;
            }

            return TryGetStage(series, threshold, out stage);
        }

        /// <summary>尝试按唯一 <see cref="BuffResonanceStageDefinition.StageKey"/> 查询共鸣阶梯定义。</summary>
        public static bool TryGetStageByKey(string stageKey, out BuffResonanceStageDefinition stage)
        {
            if (string.IsNullOrWhiteSpace(stageKey))
            {
                stage = null;
                return false;
            }

            return StagesByKey.TryGetValue(stageKey.Trim(), out stage);
        }

        /// <summary>尝试按共鸣 Buff ID（如 <c>buff_resonance_collapse_tier4</c>）反查共鸣阶梯定义。</summary>
        public static bool TryGetStageByBuffId(string buffId, out BuffResonanceStageDefinition stage)
        {
            if (string.IsNullOrWhiteSpace(buffId))
            {
                stage = null;
                return false;
            }

            return StagesByBuffId.TryGetValue(buffId.Trim(), out stage);
        }

        /// <summary>
        /// 获取指定系列在给定点数下已激活的最高阶梯定义（未激活或非法系列返回 null）。
        /// </summary>
        public static BuffResonanceStageDefinition GetHighestActivatedStage(BuffSeries series, int points)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                return null;
            }

            ResonanceTierThreshold highest = ResolveHighestThreshold(points);
            return highest == ResonanceTierThreshold.None ? null : GetStage(series, highest);
        }

        /// <summary>
        /// 获取指定系列在给定点数下已激活的全部阶梯列表（0..3 返回空，4..7 返回 [4]，8..11 返回 [4,8]，>=12 返回 [4,8,12]）。
        /// </summary>
        public static IReadOnlyList<BuffResonanceStageDefinition> GetActivatedStages(BuffSeries series, int points)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                return Array.Empty<BuffResonanceStageDefinition>();
            }

            ResonanceTierThreshold highest = ResolveHighestThreshold(points);
            switch (highest)
            {
                case ResonanceTierThreshold.Tier4:
                    return PrefixTier4BySeries[series];
                case ResonanceTierThreshold.Tier8:
                    return PrefixTier8BySeries[series];
                case ResonanceTierThreshold.Tier12:
                    return StagesBySeries[series];
                default:
                    return Array.Empty<BuffResonanceStageDefinition>();
            }
        }

        /// <summary>评估单个合法系列的当前共鸣激活状态。</summary>
        public static SeriesResonanceActivation EvaluateSeries(BuffSeries series, int points)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(series),
                    series,
                    "EvaluateSeries requires a valid non-None BuffSeries.");
            }

            int normalizedPoints = points > 0 ? points : 0;
            IReadOnlyList<BuffResonanceStageDefinition> stages = StagesBySeries[series];
            ResonanceTierThreshold highest = ResolveHighestThreshold(normalizedPoints);

            BuffResonanceStageDefinition highestStage;
            IReadOnlyList<BuffResonanceStageDefinition> activatedStages;
            BuffResonanceStageDefinition nextStage;

            switch (highest)
            {
                case ResonanceTierThreshold.Tier4:
                    highestStage = stages[0];
                    activatedStages = PrefixTier4BySeries[series];
                    nextStage = stages[1];
                    break;
                case ResonanceTierThreshold.Tier8:
                    highestStage = stages[1];
                    activatedStages = PrefixTier8BySeries[series];
                    nextStage = stages[2];
                    break;
                case ResonanceTierThreshold.Tier12:
                    highestStage = stages[2];
                    activatedStages = stages;
                    nextStage = null;
                    break;
                default:
                    highestStage = null;
                    activatedStages = Array.Empty<BuffResonanceStageDefinition>();
                    nextStage = stages[0];
                    break;
            }

            return new SeriesResonanceActivation(
                series,
                normalizedPoints,
                highest,
                highestStage,
                activatedStages,
                nextStage);
        }

        /// <summary>
        /// 根据 <see cref="BuffResonanceCalculator.CalculateSeriesPoints(IEnumerable{BuffDefinition})"/> 等输出的各系列点数字典，
        /// 计算全部 8 个系列的最高激活档位与全部已激活阶梯（支持多系同时激活）。
        /// </summary>
        public static BuffResonanceEvaluation Evaluate(IReadOnlyDictionary<BuffSeries, int> seriesPoints)
        {
            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            int seriesCount = allSeries.Count;

            var normalizedPoints = new Dictionary<BuffSeries, int>(seriesCount);
            var highestThresholds = new Dictionary<BuffSeries, ResonanceTierThreshold>(seriesCount);
            var highestStagesBySeries = new Dictionary<BuffSeries, BuffResonanceStageDefinition>();
            var activationsBySeries = new Dictionary<BuffSeries, SeriesResonanceActivation>(seriesCount);
            var allActivations = new SeriesResonanceActivation[seriesCount];
            var activeSeries = new List<SeriesResonanceActivation>();
            var highestActivatedStages = new List<BuffResonanceStageDefinition>();
            var allActivatedStages = new List<BuffResonanceStageDefinition>();

            for (int i = 0; i < seriesCount; i++)
            {
                BuffSeries series = allSeries[i];
                int rawPoints = BuffResonanceCalculator.GetSeriesPoint(seriesPoints, series);
                SeriesResonanceActivation activation = EvaluateSeries(series, rawPoints);

                normalizedPoints[series] = activation.Points;
                highestThresholds[series] = activation.HighestThreshold;
                activationsBySeries[series] = activation;
                allActivations[i] = activation;

                if (activation.IsActivated)
                {
                    activeSeries.Add(activation);
                    highestStagesBySeries[series] = activation.HighestStage;
                    highestActivatedStages.Add(activation.HighestStage);

                    IReadOnlyList<BuffResonanceStageDefinition> stages = activation.ActivatedStages;
                    for (int s = 0; s < stages.Count; s++)
                    {
                        allActivatedStages.Add(stages[s]);
                    }
                }
            }

            return new BuffResonanceEvaluation(
                new ReadOnlyDictionary<BuffSeries, int>(normalizedPoints),
                new ReadOnlyDictionary<BuffSeries, ResonanceTierThreshold>(highestThresholds),
                new ReadOnlyDictionary<BuffSeries, BuffResonanceStageDefinition>(highestStagesBySeries),
                activationsBySeries,
                Array.AsReadOnly(allActivations),
                activeSeries.Count == 0
                    ? Array.Empty<SeriesResonanceActivation>()
                    : Array.AsReadOnly(activeSeries.ToArray()),
                highestActivatedStages.Count == 0
                    ? Array.Empty<BuffResonanceStageDefinition>()
                    : Array.AsReadOnly(highestActivatedStages.ToArray()),
                allActivatedStages.Count == 0
                    ? Array.Empty<BuffResonanceStageDefinition>()
                    : Array.AsReadOnly(allActivatedStages.ToArray()));
        }

        /// <summary>
        /// 便捷重载：直接统计持有 Buff 列表的共鸣点数并计算全部激活档位与阶梯。
        /// </summary>
        public static BuffResonanceEvaluation Evaluate(IEnumerable<BuffDefinition> buffs)
        {
            return Evaluate(BuffResonanceCalculator.CalculateSeriesPoints(buffs));
        }

        /// <summary>
        /// 便捷重载：直接统计一组 <see cref="BuffSeriesPoint"/> 的共鸣点数并计算全部激活档位与阶梯。
        /// </summary>
        public static BuffResonanceEvaluation Evaluate(IEnumerable<BuffSeriesPoint> points)
        {
            return Evaluate(BuffResonanceCalculator.CalculateSeriesPoints(points));
        }

        /// <summary>
        /// 便捷查询：返回所有已激活系列的最高共鸣阶梯字典（支持多系同时激活）。
        /// </summary>
        public static IReadOnlyDictionary<BuffSeries, BuffResonanceStageDefinition> GetHighestActivatedStages(
            IReadOnlyDictionary<BuffSeries, int> seriesPoints)
        {
            return Evaluate(seriesPoints).HighestStagesBySeries;
        }

        /// <summary>
        /// 便捷查询：返回所有系列已激活的全部共鸣阶梯列表（支持多系同时激活）。
        /// </summary>
        public static IReadOnlyList<BuffResonanceStageDefinition> GetAllActivatedStages(
            IReadOnlyDictionary<BuffSeries, int> seriesPoints)
        {
            return Evaluate(seriesPoints).AllActivatedStages;
        }
    }
}
