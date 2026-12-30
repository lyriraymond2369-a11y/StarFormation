using System;
using System.Collections.Generic;
using StarGrid.Core.Map;

namespace StarGrid.Core.Stage
{
    /// <summary>
    /// 终局四重结局枚举（对应世界观与剧情大纲 v0.3）。
    /// </summary>
    public enum RunEndingType
    {
        /// <summary>星盘修复·轮回：修补星盘继承权限，但【虚无】仍在无尽时间中重新累积。</summary>
        AstrolabeRestoredCycle = 0,

        /// <summary>星盘修复·一瞬：集齐完整星盘并击败隐藏终局 Boss，强行抹平当前裂隙。</summary>
        AstrolabeRestoredMoment = 1,

        /// <summary>星盘毁灭·重启：清醒摧毁星盘架构，切断侵蚀温床，将星海投向未知重启。</summary>
        AstrolabeDestroyedReboot = 2,

        /// <summary>星盘毁灭·绝望：【虚无侵蚀度】达到阈值，分意识彻底坍缩，宇宙归于无声虚无。</summary>
        AstrolabeDestroyedDespair = 3
    }

    /// <summary>
    /// 整局多幕推进与终局状态契约（纯 C#，零 UnityEngine 依赖）：
    /// 维护三幕章节顺序、已击败关底 Boss 记录、【虚无侵蚀度】、主线星盘遗物持有标记与四重结局判定。
    /// </summary>
    public sealed class RunProgressionState
    {
        /// <summary>关底 Boss 专属二星主线遗物 ID（星盘·碎片）。</summary>
        public const string AstrolabeShardRelicId = "relic_astrolabe_shard";

        /// <summary>关底 Boss 专属三星主线遗物 ID（星盘）。</summary>
        public const string AstrolabeCoreRelicId = "relic_astrolabe_core";

        /// <summary>默认【虚无侵蚀度】绝望结局判定阈值。</summary>
        public const int DefaultVoidErosionThreshold = 100;

        private static readonly IReadOnlyList<string> DefaultActOrderList = Array.AsReadOnly(new[]
        {
            MapConfigCatalog.DefaultAct1MapId,
            MapConfigCatalog.DefaultAct2MapId,
            MapConfigCatalog.DefaultAct3MapId
        });

        private readonly IReadOnlyList<string> _actOrder;
        private readonly List<string> _defeatedBossRoomIds = new List<string>();
        private readonly HashSet<string> _defeatedBossRoomIdSet = new HashSet<string>(StringComparer.Ordinal);
        private readonly int _voidErosionThreshold;

        private int _currentActIndex;
        private int _voidErosion;
        private bool _hasAstrolabeShard;
        private bool _hasAstrolabeCore;
        private bool _chooseDestroyAstrolabe;
        private RunEndingType? _resolvedEnding;

        /// <summary>默认三幕推进顺序（MAP_DEFAULT_ACT1 > MAP_DEFAULT_ACT2 > MAP_DEFAULT_ACT3）。</summary>
        public static IReadOnlyList<string> DefaultActOrder => DefaultActOrderList;

        /// <summary>当前局配置的章节顺序只读列表。</summary>
        public IReadOnlyList<string> ActOrder => _actOrder;

        /// <summary>当前所在章节索引（0 起始）。</summary>
        public int CurrentActIndex => _currentActIndex;

        /// <summary>当前所在章节大地图 ID。</summary>
        public string CurrentActId => _actOrder[_currentActIndex];

        /// <summary>当前是否处于最后一幕。</summary>
        public bool IsFinalAct => _currentActIndex >= _actOrder.Count - 1;

        /// <summary>本局已击败的关底 Boss 房间 ID 列表（去重、保持击败顺序）。</summary>
        public IReadOnlyList<string> DefeatedBossRoomIds =>
            _defeatedBossRoomIds.Count == 0
                ? Array.Empty<string>()
                : Array.AsReadOnly(_defeatedBossRoomIds.ToArray());

        /// <summary>当前【虚无侵蚀度】（非负整数，默认 0）。</summary>
        public int VoidErosion => _voidErosion;

        /// <summary>触发【星盘毁灭·绝望】的【虚无侵蚀度】阈值（默认 100）。</summary>
        public int VoidErosionThreshold => _voidErosionThreshold;

        /// <summary>当前【虚无侵蚀度】是否已达到或超过绝望阈值。</summary>
        public bool IsVoidErosionAtThreshold => _voidErosion >= _voidErosionThreshold;

        /// <summary>本局是否已持有主线遗物【星盘·碎片】。</summary>
        public bool HasAstrolabeShard => _hasAstrolabeShard;

        /// <summary>本局是否已持有完整主线遗物【星盘】。</summary>
        public bool HasAstrolabeCore => _hasAstrolabeCore;

        /// <summary>玩家在终局是否选择亲手摧毁星盘（用于【星盘毁灭·重启】分支）。</summary>
        public bool ChooseDestroyAstrolabe => _chooseDestroyAstrolabe;

        /// <summary>最近一次判定的终局结局（未结算时为 null）。</summary>
        public RunEndingType? ResolvedEnding => _resolvedEnding;

        public RunProgressionState(
            IReadOnlyList<string> actOrder = null,
            int voidErosionThreshold = DefaultVoidErosionThreshold,
            int initialVoidErosion = 0)
        {
            if (voidErosionThreshold <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(voidErosionThreshold),
                    voidErosionThreshold,
                    "VoidErosionThreshold must be > 0.");
            }

            if (actOrder == null)
            {
                _actOrder = DefaultActOrderList;
            }
            else
            {
                if (actOrder.Count == 0)
                {
                    throw new ArgumentException("ActOrder must contain at least one mapId.", nameof(actOrder));
                }

                var copied = new List<string>(actOrder.Count);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < actOrder.Count; i++)
                {
                    string raw = actOrder[i];
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        throw new ArgumentException($"ActOrder[{i}] cannot be null or whitespace.", nameof(actOrder));
                    }

                    string trimmed = raw.Trim();
                    if (!seen.Add(trimmed))
                    {
                        throw new ArgumentException($"Duplicate actId '{trimmed}' in ActOrder.", nameof(actOrder));
                    }

                    copied.Add(trimmed);
                }

                _actOrder = Array.AsReadOnly(copied.ToArray());
            }

            _voidErosionThreshold = voidErosionThreshold;
            _voidErosion = Math.Max(0, initialVoidErosion);
            _currentActIndex = 0;
        }

        /// <summary>按大地图 ID 同步当前章节索引（若不在 ActOrder 中则返回 false）。</summary>
        public bool TrySetCurrentActById(string actId)
        {
            if (string.IsNullOrWhiteSpace(actId))
            {
                return false;
            }

            string trimmed = actId.Trim();
            for (int i = 0; i < _actOrder.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_actOrder[i], trimmed))
                {
                    _currentActIndex = i;
                    return true;
                }
            }

            return false;
        }

        /// <summary>记录已击败的关底 Boss 房间 ID（忽略空白与重复记录）。</summary>
        public bool RecordDefeatedBossRoom(string bossRoomId)
        {
            if (string.IsNullOrWhiteSpace(bossRoomId))
            {
                return false;
            }

            string trimmed = bossRoomId.Trim();
            if (!_defeatedBossRoomIdSet.Add(trimmed))
            {
                return false;
            }

            _defeatedBossRoomIds.Add(trimmed);
            return true;
        }

        /// <summary>增减【虚无侵蚀度】（结果下限钳制为 0），返回调整后的最新值。</summary>
        public int AdjustVoidErosion(int delta)
        {
            long next = (long)_voidErosion + delta;
            if (next <= 0)
            {
                _voidErosion = 0;
            }
            else if (next >= int.MaxValue)
            {
                _voidErosion = int.MaxValue;
            }
            else
            {
                _voidErosion = (int)next;
            }

            return _voidErosion;
        }

        /// <summary>直接设定【虚无侵蚀度】（下限钳制为 0）。</summary>
        public void SetVoidErosion(int value)
        {
            _voidErosion = Math.Max(0, value);
        }

        /// <summary>标记已获得【星盘·碎片】。</summary>
        public void MarkAstrolabeShardAcquired()
        {
            _hasAstrolabeShard = true;
        }

        /// <summary>标记已获得完整【星盘】。</summary>
        public void MarkAstrolabeCoreAcquired()
        {
            _hasAstrolabeCore = true;
        }

        /// <summary>设定终局是否选择亲手摧毁星盘（用于【星盘毁灭·重启】分支）。</summary>
        public void SetChooseDestroyAstrolabe(bool chooseDestroy)
        {
            _chooseDestroyAstrolabe = chooseDestroy;
        }

        /// <summary>根据当前已持有遗物 ID 集合同步主线星盘持有状态。</summary>
        public void SyncOwnedRelics(IEnumerable<string> ownedRelicIds)
        {
            if (ownedRelicIds == null)
            {
                return;
            }

            foreach (string relicId in ownedRelicIds)
            {
                if (string.IsNullOrWhiteSpace(relicId))
                {
                    continue;
                }

                string trimmed = relicId.Trim();
                if (StringComparer.Ordinal.Equals(trimmed, AstrolabeShardRelicId))
                {
                    _hasAstrolabeShard = true;
                }
                else if (StringComparer.Ordinal.Equals(trimmed, AstrolabeCoreRelicId))
                {
                    _hasAstrolabeCore = true;
                }
            }
        }

        /// <summary>
        /// 尝试推进至下一幕地图：若尚未处于最后一幕则递增 CurrentActIndex 并输出 <paramref name="nextActId"/> 返回 true；
        /// 若已处于最后一幕则返回 false 且 <paramref name="nextActId"/> 为 null。
        /// </summary>
        public bool TryAdvanceToNextAct(out string nextActId)
        {
            if (_currentActIndex + 1 < _actOrder.Count)
            {
                _currentActIndex++;
                nextActId = _actOrder[_currentActIndex];
                return true;
            }

            nextActId = null;
            return false;
        }

        /// <summary>
        /// 按剧本 v0.3 规则判定四重结局（使用当前记录的主线星盘持有状态与终局抉择标记）。
        /// 判定优先级：虚无侵蚀阈值（绝望） > 主动毁盘（重启） > 集齐完整星盘且击败隐藏终局 Boss（一瞬） > 修复轮回。
        /// </summary>
        public RunEndingType ResolveEnding(bool defeatedHiddenBoss)
        {
            return ResolveEnding(
                defeatedHiddenBoss: defeatedHiddenBoss,
                hasCompleteAstrolabe: _hasAstrolabeCore,
                chooseDestroyAstrolabe: _chooseDestroyAstrolabe);
        }

        /// <summary>
        /// 按剧本 v0.3 规则判定四重结局（显式传入完整星盘持有状态与毁盘抉择）。
        /// </summary>
        public RunEndingType ResolveEnding(
            bool defeatedHiddenBoss,
            bool hasCompleteAstrolabe,
            bool chooseDestroyAstrolabe = false)
        {
            RunEndingType ending;
            if (IsVoidErosionAtThreshold)
            {
                ending = RunEndingType.AstrolabeDestroyedDespair;
            }
            else if (chooseDestroyAstrolabe)
            {
                ending = RunEndingType.AstrolabeDestroyedReboot;
            }
            else if (defeatedHiddenBoss && hasCompleteAstrolabe)
            {
                ending = RunEndingType.AstrolabeRestoredMoment;
            }
            else
            {
                ending = RunEndingType.AstrolabeRestoredCycle;
            }

            _resolvedEnding = ending;
            return ending;
        }

        /// <summary>返回四重结局中文名称。</summary>
        public static string GetEndingDisplayName(RunEndingType ending)
        {
            switch (ending)
            {
                case RunEndingType.AstrolabeRestoredCycle:
                    return "星盘修复·轮回";
                case RunEndingType.AstrolabeRestoredMoment:
                    return "星盘修复·一瞬";
                case RunEndingType.AstrolabeDestroyedReboot:
                    return "星盘毁灭·重启";
                case RunEndingType.AstrolabeDestroyedDespair:
                    return "星盘毁灭·绝望";
                default:
                    return "未知结局";
            }
        }

        /// <summary>返回对应终局结局的黑匣子日志文本（无禁用字符 U+25B6）。</summary>
        public static string GetEndingBlackboxText(RunEndingType ending)
        {
            switch (ending)
            {
                case RunEndingType.AstrolabeRestoredMoment:
                    return "[黑匣子记录 · 零号坐标]\n完整星盘已与主轴同频，上一代执棋人的虚无残影被短暂抹平。\n星海重归冷峻秩序，但下一次微小误差已在无尽时间深处悄然计数。";
                case RunEndingType.AstrolabeDestroyedReboot:
                    return "[黑匣子记录 · 零号坐标]\n你亲手拉断了最后一根基准星轨，将既有的恒星钟盘彻底归零。\n在没有坐标的未知深空里，新的纪元或许将从空白重新起搏。";
                case RunEndingType.AstrolabeDestroyedDespair:
                    return "[黑匣子记录 · 致命报错]\n【虚无侵蚀度】突破临界阈值，分意识最后的校准锚点已完全失联。\n主星盘在无声中坍缩为灰白噪声，整片星海归于寂静的【虚无】。";
                case RunEndingType.AstrolabeRestoredCycle:
                default:
                    return "[黑匣子记录 · 零号坐标]\n碎裂的星盘重新闭合，你接过了停摆恒星钟盘的调度权限。\n齿轮恢复转动，而【虚无】仍在航道尽头静候下一轮宿命般的误差累积。";
            }
        }

        /// <summary>返回幕间过渡黑匣子文本（Act 1 > Act 2 或 Act 2 > Act 3）。</summary>
        public static string GetActTransitionBlackboxText(
            string completedActId,
            string nextActId,
            string grantedMainlineRelicName = null)
        {
            string relicSegment = string.IsNullOrWhiteSpace(grantedMainlineRelicName)
                ? string.Empty
                : $"\n已回收主线遗物：【{grantedMainlineRelicName}】";

            if (StringComparer.Ordinal.Equals(nextActId, MapConfigCatalog.DefaultAct2MapId))
            {
                return $"[黑匣子记录 · 航段跃迁]\n已突破第一幕星环封锁，同步率上升至 33.4%。{relicSegment}\n下一航道坐标已锁定 > 第二幕：寂静观测台（保留当前编队、遗物、Buff 与星尘）。";
            }

            if (StringComparer.Ordinal.Equals(nextActId, MapConfigCatalog.DefaultAct3MapId))
            {
                return $"[黑匣子记录 · 航段跃迁]\n寂静观测台的静止钟摆已重新起搏，同步率上升至 66.8%。{relicSegment}\n下一航道坐标已锁定 > 第三幕：裂隙核心 / 冻结星环（保留当前编队、遗物、Buff 与星尘）。";
            }

            return $"[黑匣子记录 · 航段跃迁]\n已完成 {completedActId} 关底清算。{relicSegment}\n准备跃迁至下一幕：{nextActId}。";
        }
    }
}
