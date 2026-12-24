using System.Collections.Generic;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 轻量级 UI 微震控制器（基于基准 anchoredPosition 绝对偏移，绝不逐帧累加导致漂移）。
    /// 支持倍速推进、连续受击防漂移重触发、以及 Skip / Reset / OnDisable 立即干净复位。
    /// </summary>
    public sealed class UiMicroShake
    {
        private struct TargetEntry
        {
            public RectTransform Rect;
            public Vector2 BaselineAnchoredPosition;
        }

        private readonly List<TargetEntry> _targets = new List<TargetEntry>(2);
        private bool _isActive;
        private float _elapsed;
        private float _duration;
        private float _amplitude;
        private float _phaseSeed;
        private Vector2 _currentOffset;

        public bool IsActive => _isActive;
        public Vector2 CurrentOffset => _currentOffset;

        /// <summary>
        /// 绑定单个震动目标容器；若当前正在震动，会先复位旧目标再切换。
        /// </summary>
        public void SetTarget(RectTransform target)
        {
            if (_targets.Count == 1 && _targets[0].Rect == target)
            {
                return;
            }

            ResetImmediate();
            _targets.Clear();
            if (target != null)
            {
                _targets.Add(new TargetEntry
                {
                    Rect = target,
                    BaselineAnchoredPosition = target.anchoredPosition
                });
            }
        }

        /// <summary>
        /// 绑定双目标容器（例如无独立棋盘父容器时，同步轻微震动我方/敌方双棋盘根节点）。
        /// </summary>
        public void SetTargets(RectTransform first, RectTransform second)
        {
            if (first == second)
            {
                SetTarget(first);
                return;
            }

            int expectedCount = (first != null ? 1 : 0) + (second != null ? 1 : 0);
            if (_targets.Count == expectedCount)
            {
                bool matches = true;
                int index = 0;
                if (first != null && _targets[index++].Rect != first)
                {
                    matches = false;
                }

                if (second != null && _targets[index].Rect != second)
                {
                    matches = false;
                }

                if (matches)
                {
                    return;
                }
            }

            ResetImmediate();
            _targets.Clear();
            if (first != null)
            {
                _targets.Add(new TargetEntry
                {
                    Rect = first,
                    BaselineAnchoredPosition = first.anchoredPosition
                });
            }

            if (second != null)
            {
                _targets.Add(new TargetEntry
                {
                    Rect = second,
                    BaselineAnchoredPosition = second.anchoredPosition
                });
            }
        }

        /// <summary>
        /// 触发一次短促衰减微震。仅在静止状态缓存基准 anchoredPosition，连续触发不覆盖基准坐标。
        /// </summary>
        public void Trigger(float amplitude, float duration)
        {
            if (_targets.Count == 0 || amplitude <= 0f || duration <= 0f)
            {
                return;
            }

            if (!_isActive)
            {
                for (int i = 0; i < _targets.Count; i++)
                {
                    TargetEntry entry = _targets[i];
                    if (entry.Rect != null)
                    {
                        entry.BaselineAnchoredPosition = entry.Rect.anchoredPosition;
                        _targets[i] = entry;
                    }
                }

                _amplitude = amplitude;
                _duration = duration;
            }
            else
            {
                _amplitude = Mathf.Max(_amplitude, amplitude);
                _duration = Mathf.Max(_duration, duration);
            }

            _elapsed = 0f;
            _phaseSeed += 2.399963f; // 黄金角相位递增，连击时方向自然变化且确定性可测
            _isActive = true;
            ApplyOffsetForCurrentElapsed();
        }

        /// <summary>
        /// 推进震动计时器（支持倍速缩放），结束后严格归零复位至基准坐标。
        /// </summary>
        public void Tick(float deltaTime, float speedMultiplier = 1f)
        {
            if (!_isActive)
            {
                return;
            }

            float safeDt = Mathf.Max(0f, deltaTime);
            float safeSpeed = Mathf.Max(1f, speedMultiplier);
            _elapsed += safeDt * safeSpeed;

            if (_elapsed >= _duration)
            {
                ResetImmediate();
                return;
            }

            ApplyOffsetForCurrentElapsed();
        }

        /// <summary>
        /// 立即停止震动并将所有目标严格复位至基准 anchoredPosition。
        /// </summary>
        public void ResetImmediate()
        {
            if (_isActive)
            {
                for (int i = 0; i < _targets.Count; i++)
                {
                    TargetEntry entry = _targets[i];
                    if (entry.Rect != null)
                    {
                        entry.Rect.anchoredPosition = entry.BaselineAnchoredPosition;
                    }
                }
            }

            _isActive = false;
            _elapsed = 0f;
            _duration = 0f;
            _amplitude = 0f;
            _currentOffset = Vector2.zero;
        }

        private void ApplyOffsetForCurrentElapsed()
        {
            float progress = _duration > 0f ? Mathf.Clamp01(_elapsed / _duration) : 1f;
            float damper = 1f - progress;
            float angle = progress * Mathf.PI * 6f + _phaseSeed;

            float offsetX = Mathf.Sin(angle) * _amplitude * damper;
            float offsetY = Mathf.Cos(angle * 1.37f) * (_amplitude * 0.55f) * damper;
            _currentOffset = new Vector2(offsetX, offsetY);

            for (int i = 0; i < _targets.Count; i++)
            {
                TargetEntry entry = _targets[i];
                if (entry.Rect != null)
                {
                    entry.Rect.anchoredPosition = entry.BaselineAnchoredPosition + _currentOffset;
                }
            }
        }
    }
}
