using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Map;

namespace StarGrid.Core.Draft
{
    /// <summary>
    /// 选角色流程模式（开局 4 轮 3 选 1 / 战后 1 轮 3 选 1 可跳过）。
    /// </summary>
    public enum CharacterDraftMode
    {
        Opening = 0,
        PostBattle = 1
    }

    /// <summary>
    /// 选角状态机只读快照（涵盖开局 4×3 选 1 与战后 3 选 1 状态，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class OpeningDraftState
    {
        public CharacterDraftMode Mode { get; }

        /// <summary>当前轮次（1-based；完成后保持为最后完成的轮次或 TotalRounds）。</summary>
        public int CurrentRound { get; }

        /// <summary>总轮次（开局固定 4，战后固定 1）。</summary>
        public int TotalRounds { get; }

        /// <summary>当前模式是否允许跳过（开局为 false，战后为 true）。</summary>
        public bool AllowSkip { get; }

        /// <summary>当前选角流程是否已结束。</summary>
        public bool IsCompleted { get; }

        /// <summary>是否以跳过方式结束（含战后池空自动跳过）。</summary>
        public bool WasSkipped { get; }

        /// <summary>当前轮次展示的候选角色（最多 3 名且彼此不重复；完成后为空）。</summary>
        public IReadOnlyList<UnitTemplate> CurrentCandidates { get; }

        /// <summary>本次选角流程中已选中的角色列表（按选择顺序）。</summary>
        public IReadOnlyList<UnitTemplate> PickedUnits { get; }

        /// <summary>当前轮次是否允许出现 3★ 角色候选（T86 稀有度硬锁）。</summary>
        public bool AllowThreeStar { get; }

        /// <summary>剩余待选轮数（完成后为 0）。</summary>
        public int RemainingRounds => IsCompleted ? 0 : Math.Max(0, TotalRounds - CurrentRound + 1);

        public OpeningDraftState(
            CharacterDraftMode mode,
            int currentRound,
            int totalRounds,
            bool allowSkip,
            bool isCompleted,
            bool wasSkipped,
            IReadOnlyList<UnitTemplate> currentCandidates,
            IReadOnlyList<UnitTemplate> pickedUnits,
            bool allowThreeStar = false)
        {
            Mode = mode;
            CurrentRound = currentRound;
            TotalRounds = totalRounds;
            AllowSkip = allowSkip;
            IsCompleted = isCompleted;
            WasSkipped = wasSkipped;
            CurrentCandidates = CopyList(currentCandidates);
            PickedUnits = CopyList(pickedUnits);
            AllowThreeStar = allowThreeStar;
        }

        private static IReadOnlyList<UnitTemplate> CopyList(IReadOnlyList<UnitTemplate> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var copy = new UnitTemplate[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                copy[i] = source[i];
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// T61 选角色抽样与状态机服务（纯 C#，零 UnityEngine 依赖）：
    /// - 开局选角：固定 4 轮、每轮 3 名不重复候选，跨轮自动排除已拥有角色，不可跳过，第 4 轮选毕自动收口；
    /// - 战后选角：Battle / Elite / Boss 胜利后 1 轮 3 选 1，不足 3 人按剩余数展示，池空自动跳过，允许主动跳过；
    /// - 支持注入确定性 <see cref="IRandomSource"/> 或整数 Seed，便于 EditMode 单测复现与边界验证。
    /// </summary>
    public sealed class CharacterDraftService
    {
        public const int OpeningTotalRounds = 4;
        public const int PostBattleTotalRounds = 1;
        public const int DefaultCandidatesPerRound = 3;
        public const int DefaultOpeningThreeStarRound = 1;

        private readonly List<UnitTemplate> _fullPool;
        private readonly Dictionary<string, UnitTemplate> _poolById;
        private readonly IRandomSource _random;
        private readonly int _candidatesPerRound;
        private readonly HashSet<string> _ownedUnitIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<UnitTemplate> _pickedUnits = new List<UnitTemplate>();
        private OpeningDraftState _state;
        private int _openingThreeStarRound = DefaultOpeningThreeStarRound;
        private bool _postBattleAllowThreeStar;

        public OpeningDraftState State => _state;
        public bool IsActive => _state != null && !_state.IsCompleted;
        public int CandidatesPerRound => _candidatesPerRound;
        public int OpeningThreeStarRound => _openingThreeStarRound;
        public IReadOnlyList<UnitTemplate> FullPool => Array.AsReadOnly(_fullPool.ToArray());

        /// <summary>
        /// T86 战后招募 3★ 稀有度硬锁规则：普通 Battle 严禁出现 3★，Elite / Boss 允许最多 1 名未拥有 3★ 候选。
        /// </summary>
        public static bool IsThreeStarAllowedForPostBattleNode(MapNodeType sourceNodeType)
        {
            return sourceNodeType == MapNodeType.Elite || sourceNodeType == MapNodeType.Boss;
        }

        public CharacterDraftService(
            IReadOnlyList<UnitTemplate> fullPool,
            IRandomSource random = null,
            int candidatesPerRound = DefaultCandidatesPerRound)
        {
            if (fullPool == null)
            {
                throw new ArgumentNullException(nameof(fullPool));
            }

            if (candidatesPerRound <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(candidatesPerRound), "CandidatesPerRound must be positive.");
            }

            _fullPool = new List<UnitTemplate>(fullPool.Count);
            _poolById = new Dictionary<string, UnitTemplate>(fullPool.Count, StringComparer.Ordinal);

            for (int i = 0; i < fullPool.Count; i++)
            {
                UnitTemplate template = fullPool[i];
                if (template == null)
                {
                    throw new ArgumentException("FullPool cannot contain null UnitTemplate.", nameof(fullPool));
                }

                if (_poolById.ContainsKey(template.UnitId))
                {
                    throw new ArgumentException(
                        $"Duplicate UnitId '{template.UnitId}' detected in CharacterDraftService pool.",
                        nameof(fullPool));
                }

                _fullPool.Add(template);
                _poolById.Add(template.UnitId, template);
            }

            _random = random ?? new SeededRandomSource(Environment.TickCount);
            _candidatesPerRound = candidatesPerRound;
        }

        public CharacterDraftService(
            IReadOnlyList<UnitTemplate> fullPool,
            int seed,
            int candidatesPerRound = DefaultCandidatesPerRound)
            : this(fullPool, new SeededRandomSource(seed), candidatesPerRound)
        {
        }

        /// <summary>
        /// 开启开局 4 轮「3 选 1」选角流程（不可跳过，默认排除已拥有角色）。
        /// T86 稀有度硬锁：整次开局 4 轮内最多且仅在 <paramref name="openingThreeStarRound"/>（默认第 1 轮）出现 1 名未拥有 3★ 候选，
        /// 其余 3 轮严禁出现 3★；若所有 3★ 均已拥有则优雅回退为非 3★ 候选。
        /// </summary>
        public OpeningDraftState StartOpeningDraft(
            IEnumerable<string> alreadyOwnedUnitIds = null,
            int openingThreeStarRound = DefaultOpeningThreeStarRound)
        {
            if (openingThreeStarRound < 1 || openingThreeStarRound > OpeningTotalRounds)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(openingThreeStarRound),
                    openingThreeStarRound,
                    $"OpeningThreeStarRound must be within [1..{OpeningTotalRounds}].");
            }

            ResetOwnedAndPicked(alreadyOwnedUnitIds);
            _openingThreeStarRound = openingThreeStarRound;
            _postBattleAllowThreeStar = false;

            bool allowThreeStarRound1 = _openingThreeStarRound == 1;
            IReadOnlyList<UnitTemplate> firstCandidates = RollUniqueCandidatesForCurrentRound(allowThreeStarRound1);
            if (firstCandidates.Count == 0)
            {
                _state = new OpeningDraftState(
                    mode: CharacterDraftMode.Opening,
                    currentRound: OpeningTotalRounds,
                    totalRounds: OpeningTotalRounds,
                    allowSkip: false,
                    isCompleted: true,
                    wasSkipped: false,
                    currentCandidates: Array.Empty<UnitTemplate>(),
                    pickedUnits: _pickedUnits,
                    allowThreeStar: allowThreeStarRound1);
                return _state;
            }

            _state = new OpeningDraftState(
                mode: CharacterDraftMode.Opening,
                currentRound: 1,
                totalRounds: OpeningTotalRounds,
                allowSkip: false,
                isCompleted: false,
                wasSkipped: false,
                currentCandidates: firstCandidates,
                pickedUnits: _pickedUnits,
                allowThreeStar: allowThreeStarRound1);
            return _state;
        }

        /// <summary>
        /// 开启战后 1 轮「3 选 1」选角流程（默认按普通 Battle 处理，严禁出现 3★；允许跳过，池空自动跳过）。
        /// </summary>
        public OpeningDraftState StartPostBattleDraft(IEnumerable<string> ownedUnitIds)
        {
            return StartPostBattleDraft(ownedUnitIds, allowThreeStar: false);
        }

        /// <summary>
        /// 按战斗节点类型开启战后 1 轮「3 选 1」选角流程：
        /// 普通 Battle 严禁出现 3★；Elite / Boss 允许最多纳入 1 名未拥有 3★ 候选（已全拥有时优雅回退非 3★）。
        /// </summary>
        public OpeningDraftState StartPostBattleDraft(
            IEnumerable<string> ownedUnitIds,
            MapNodeType sourceNodeType)
        {
            return StartPostBattleDraft(ownedUnitIds, IsThreeStarAllowedForPostBattleNode(sourceNodeType));
        }

        /// <summary>
        /// 开启战后 1 轮「3 选 1」选角流程（显式指定是否允许纳入最多 1 名未拥有 3★ 候选；允许跳过，池空自动跳过）。
        /// </summary>
        public OpeningDraftState StartPostBattleDraft(
            IEnumerable<string> ownedUnitIds,
            bool allowThreeStar)
        {
            ResetOwnedAndPicked(ownedUnitIds);
            _postBattleAllowThreeStar = allowThreeStar;

            IReadOnlyList<UnitTemplate> candidates = RollUniqueCandidatesForCurrentRound(allowThreeStar);
            if (candidates.Count == 0)
            {
                _state = new OpeningDraftState(
                    mode: CharacterDraftMode.PostBattle,
                    currentRound: PostBattleTotalRounds,
                    totalRounds: PostBattleTotalRounds,
                    allowSkip: true,
                    isCompleted: true,
                    wasSkipped: true,
                    currentCandidates: Array.Empty<UnitTemplate>(),
                    pickedUnits: _pickedUnits,
                    allowThreeStar: allowThreeStar);
                return _state;
            }

            _state = new OpeningDraftState(
                mode: CharacterDraftMode.PostBattle,
                currentRound: 1,
                totalRounds: PostBattleTotalRounds,
                allowSkip: true,
                isCompleted: false,
                wasSkipped: false,
                currentCandidates: candidates,
                pickedUnits: _pickedUnits,
                allowThreeStar: allowThreeStar);
            return _state;
        }

        /// <summary>
        /// 在当前轮次选择一名候选角色，经 <see cref="CharacterAcquisitionGuard"/> 校验后加入结果（及可选目标持有池），并推进轮次。
        /// </summary>
        public bool TrySelectCandidate(
            string unitId,
            out UnitTemplate selectedUnit,
            out string errorMessage,
            SpriteDraftService targetRoster = null,
            Action<string> diagnosticSink = null)
        {
            selectedUnit = null;
            errorMessage = string.Empty;

            if (!IsActive)
            {
                errorMessage = "当前没有进行中的选角流程。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(unitId))
            {
                errorMessage = "请选择有效的角色。";
                return false;
            }

            string normalizedId = unitId.Trim();
            UnitTemplate matchedCandidate = null;
            for (int i = 0; i < _state.CurrentCandidates.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_state.CurrentCandidates[i].UnitId, normalizedId))
                {
                    matchedCandidate = _state.CurrentCandidates[i];
                    break;
                }
            }

            if (matchedCandidate == null)
            {
                errorMessage = $"角色 '{normalizedId}' 不在当前轮次候选中。";
                return false;
            }

            CharacterAcquisitionContext guardContext = _state.Mode == CharacterDraftMode.Opening
                ? CharacterAcquisitionContext.ForOpeningDraft(_state.CurrentRound)
                : CharacterAcquisitionContext.ForPostBattleDraft(isPostBattleSettlement: true);

            if (targetRoster != null)
            {
                if (!CharacterAcquisitionGuard.TryAcquireUnit(
                        targetRoster,
                        matchedCandidate,
                        guardContext,
                        out CharacterAcquisitionDecision acquireDecision,
                        diagnosticSink))
                {
                    errorMessage = acquireDecision.DiagnosticMessage;
                    return false;
                }
            }
            else
            {
                CharacterAcquisitionDecision decision = CharacterAcquisitionGuard.Evaluate(
                    guardContext,
                    matchedCandidate.UnitId,
                    _ownedUnitIds);
                if (!decision.IsAllowed)
                {
                    diagnosticSink?.Invoke(decision.DiagnosticMessage);
                    errorMessage = decision.DiagnosticMessage;
                    return false;
                }
            }

            _ownedUnitIds.Add(matchedCandidate.UnitId);
            _pickedUnits.Add(matchedCandidate);
            selectedUnit = matchedCandidate;

            if (_state.CurrentRound >= _state.TotalRounds)
            {
                _state = new OpeningDraftState(
                    mode: _state.Mode,
                    currentRound: _state.TotalRounds,
                    totalRounds: _state.TotalRounds,
                    allowSkip: _state.AllowSkip,
                    isCompleted: true,
                    wasSkipped: false,
                    currentCandidates: Array.Empty<UnitTemplate>(),
                    pickedUnits: _pickedUnits);
                return true;
            }

            int nextRound = _state.CurrentRound + 1;
            bool allowThreeStarNextRound = _state.Mode == CharacterDraftMode.Opening
                ? nextRound == _openingThreeStarRound
                : _postBattleAllowThreeStar;
            IReadOnlyList<UnitTemplate> nextCandidates = RollUniqueCandidatesForCurrentRound(allowThreeStarNextRound);
            if (nextCandidates.Count == 0)
            {
                _state = new OpeningDraftState(
                    mode: _state.Mode,
                    currentRound: _state.CurrentRound,
                    totalRounds: _state.TotalRounds,
                    allowSkip: _state.AllowSkip,
                    isCompleted: true,
                    wasSkipped: false,
                    currentCandidates: Array.Empty<UnitTemplate>(),
                    pickedUnits: _pickedUnits,
                    allowThreeStar: allowThreeStarNextRound);
                return true;
            }

            _state = new OpeningDraftState(
                mode: _state.Mode,
                currentRound: nextRound,
                totalRounds: _state.TotalRounds,
                allowSkip: _state.AllowSkip,
                isCompleted: false,
                wasSkipped: false,
                currentCandidates: nextCandidates,
                pickedUnits: _pickedUnits,
                allowThreeStar: allowThreeStarNextRound);
            return true;
        }

        /// <summary>
        /// 尝试跳过当前选角流程（仅战后选角模式允许；开局 4 轮选角一律拒绝跳过）。
        /// </summary>
        public bool TrySkip(out string errorMessage)
        {
            errorMessage = string.Empty;

            if (!IsActive)
            {
                errorMessage = "当前没有进行中的选角流程。";
                return false;
            }

            if (!_state.AllowSkip)
            {
                errorMessage = "开局选角阶段不可跳过，请完成 4 轮选人。";
                return false;
            }

            _state = new OpeningDraftState(
                mode: _state.Mode,
                currentRound: _state.CurrentRound,
                totalRounds: _state.TotalRounds,
                allowSkip: true,
                isCompleted: true,
                wasSkipped: true,
                currentCandidates: Array.Empty<UnitTemplate>(),
                pickedUnits: _pickedUnits);
            return true;
        }

        private void ResetOwnedAndPicked(IEnumerable<string> ownedUnitIds)
        {
            _ownedUnitIds.Clear();
            _pickedUnits.Clear();

            if (ownedUnitIds == null)
            {
                return;
            }

            foreach (string id in ownedUnitIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    _ownedUnitIds.Add(id.Trim());
                }
            }
        }

        private IReadOnlyList<UnitTemplate> RollUniqueCandidatesForCurrentRound(bool allowThreeStar)
        {
            var availableThreeStar = new List<UnitTemplate>();
            var availableNonThreeStar = new List<UnitTemplate>(_fullPool.Count);
            for (int i = 0; i < _fullPool.Count; i++)
            {
                UnitTemplate candidate = _fullPool[i];
                if (_ownedUnitIds.Contains(candidate.UnitId))
                {
                    continue;
                }

                if (candidate.Rarity == RarityTier.ThreeStar)
                {
                    availableThreeStar.Add(candidate);
                }
                else
                {
                    availableNonThreeStar.Add(candidate);
                }
            }

            var rolled = new List<UnitTemplate>(_candidatesPerRound);

            if (allowThreeStar && availableThreeStar.Count > 0)
            {
                int threeStarIndex = _random.NextInclusive(0, availableThreeStar.Count - 1);
                rolled.Add(availableThreeStar[threeStarIndex]);
            }

            int remainingSlots = _candidatesPerRound - rolled.Count;
            if (remainingSlots > 0 && availableNonThreeStar.Count > 0)
            {
                int pickCount = Math.Min(remainingSlots, availableNonThreeStar.Count);
                for (int i = 0; i < pickCount; i++)
                {
                    int swapIndex = _random.NextInclusive(i, availableNonThreeStar.Count - 1);
                    UnitTemplate chosen = availableNonThreeStar[swapIndex];
                    availableNonThreeStar[swapIndex] = availableNonThreeStar[i];
                    availableNonThreeStar[i] = chosen;
                    rolled.Add(chosen);
                }
            }

            if (rolled.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            // 若混入了 1 名 3★，按确定性随机打乱展示位序，避免永远固定在首格
            if (allowThreeStar && rolled.Count > 1)
            {
                for (int i = rolled.Count - 1; i > 0; i--)
                {
                    int swapIndex = _random.NextInclusive(0, i);
                    UnitTemplate temp = rolled[i];
                    rolled[i] = rolled[swapIndex];
                    rolled[swapIndex] = temp;
                }
            }

            return Array.AsReadOnly(rolled.ToArray());
        }
    }
}
