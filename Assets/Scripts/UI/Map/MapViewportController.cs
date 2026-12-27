using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace StarGrid.UI.Map
{
    /// <summary>
    /// 纯数学大地图视口变换状态机（无 MonoBehaviour / Input 依赖，便于 EditMode 单元测试）：
    /// 负责缩放钳制、以锚点缩放不漂移计算、自由画布平移偏移安全校验、节点居中特写与适应全图缩放计算。
    /// 坐标系约定：mapContentRect 以 (0.5, 0.5) 为锚点与中心，
    /// 其内部点 localPos 映射到 viewportRect 局部坐标为：viewportPos = offset + localPos * zoom。
    /// </summary>
    public static class MapViewportMath
    {
        public const float MinZoom = 0.15f;
        public const float MaxZoom = 4.0f;
        public const float DefaultZoom = 1.0f;
        public const float DefaultFocusZoom = 1.45f;
        public const float ZoomButtonStep = 0.15f;
        public const float WheelZoomSensitivity = 0.16f;
        public const float DragThresholdPx = 6f;

        /// <summary>将缩放系数安全钳制到 [minZoom, maxZoom]。</summary>
        public static float ClampZoom(float zoom, float minZoom = MinZoom, float maxZoom = MaxZoom)
        {
            if (float.IsNaN(zoom) || float.IsInfinity(zoom))
            {
                return Mathf.Clamp(DefaultZoom, minZoom, maxZoom);
            }

            if (maxZoom < minZoom)
            {
                float tmp = minZoom;
                minZoom = maxZoom;
                maxZoom = tmp;
            }

            return Mathf.Clamp(zoom, minZoom, maxZoom);
        }

        /// <summary>
        /// 自由画布平移偏移安全校验：取消硬性平移边界钳制，允许四向自由拖拽，
        /// 仅对 NaN / Infinity 异常分量执行安全归零处理（保留 4 参数签名以兼容既有调用）。
        /// </summary>
        public static Vector2 ClampPanOffset(
            Vector2 offset,
            float zoom,
            Vector2 viewportSize,
            Vector2 contentSize)
        {
            float x = float.IsNaN(offset.x) || float.IsInfinity(offset.x) ? 0f : offset.x;
            float y = float.IsNaN(offset.y) || float.IsInfinity(offset.y) ? 0f : offset.y;
            return new Vector2(x, y);
        }

        /// <summary>
        /// 以视口内锚点 <paramref name="anchorViewportLocalPos"/> 为中心缩放到 <paramref name="targetZoom"/>，
        /// 保证锚点正下方的地图世界点在缩放前后屏幕位置完全不漂移（仅做 NaN / Infinity 安全校验）。
        /// </summary>
        public static Vector2 ComputeZoomAroundAnchor(
            Vector2 currentOffset,
            float currentZoom,
            float targetZoom,
            Vector2 anchorViewportLocalPos,
            Vector2 viewportSize,
            Vector2 contentSize,
            out float clampedZoom,
            float minZoom = MinZoom,
            float maxZoom = MaxZoom)
        {
            float safeCurrentZoom = ClampZoom(currentZoom, minZoom, maxZoom);
            clampedZoom = ClampZoom(targetZoom, minZoom, maxZoom);

            // 缩放前位于锚点下的地图局部坐标点
            Vector2 contentPointUnderAnchor = (anchorViewportLocalPos - currentOffset) / safeCurrentZoom;
            // 缩放后保持该点仍在同一视口坐标
            Vector2 desiredOffset = anchorViewportLocalPos - (contentPointUnderAnchor * clampedZoom);
            return ClampPanOffset(desiredOffset, clampedZoom, viewportSize, contentSize);
        }

        /// <summary>
        /// 计算将地图局部坐标 <paramref name="targetLocalPos"/> 平滑/立即居中特写所需的目标偏移量。
        /// </summary>
        public static Vector2 ComputeFocusOffset(
            Vector2 targetLocalPos,
            float targetZoom,
            Vector2 viewportSize,
            Vector2 contentSize,
            out float clampedZoom,
            float minZoom = MinZoom,
            float maxZoom = MaxZoom)
        {
            clampedZoom = ClampZoom(targetZoom, minZoom, maxZoom);
            Vector2 centeredOffset = -targetLocalPos * clampedZoom;
            return ClampPanOffset(centeredOffset, clampedZoom, viewportSize, contentSize);
        }

        /// <summary>
        /// 计算使整张地图内容完整落入视口内的推荐缩放值（钳制在 [minZoom, maxZoom]）。
        /// </summary>
        public static float ComputeFitZoom(
            Vector2 viewportSize,
            Vector2 contentSize,
            float paddingRatio = 0.94f,
            float minZoom = MinZoom,
            float maxZoom = MaxZoom)
        {
            if (viewportSize.x <= 1f || viewportSize.y <= 1f || contentSize.x <= 1f || contentSize.y <= 1f)
            {
                return ClampZoom(DefaultZoom, minZoom, maxZoom);
            }

            float safePadding = Mathf.Clamp(paddingRatio, 0.5f, 1.0f);
            float zoomX = (viewportSize.x * safePadding) / contentSize.x;
            float zoomY = (viewportSize.y * safePadding) / contentSize.y;
            return ClampZoom(Mathf.Min(zoomX, zoomY), minZoom, maxZoom);
        }
    }

    /// <summary>
    /// 大地图视口交互控制器（自由画布模式）：
    /// - 缩放（Zoom）：鼠标滚轮（以指针为锚点不漂移）+ 工具栏 +/-/适应全图；范围 [0.15, 4.0]；
    /// - 平移（Pan）：按住鼠标右键四向自由拖动平移（移动 >= DragThresholdPx 判定为拖拽，无边界锁死）；
    /// - 短按区分：右键移动 &lt; DragThresholdPx 判定为右键短按点击（无平移残差）；左键空白区短按触发 BlankLeftClicked；
    /// - 左键拖拽路由：左键移动 >= DragThresholdPx 触发 LeftDragUpdated / LeftDragEnded 供画图层落笔；
    /// - 特写节点（FocusOnPosition / JumpToPosition）：平滑插值或立即居中特写任意节点坐标。
    /// </summary>
    public sealed class MapViewportController
        : MonoBehaviour, IScrollHandler, IPointerDownHandler, IPointerUpHandler, IPointerMoveHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public const float DragThresholdPx = MapViewportMath.DragThresholdPx;

        [SerializeField] private RectTransform viewportRect;
        [SerializeField] private RectTransform contentRect;
        [SerializeField] private float smoothLerpSpeed = 12f;

        private float _currentZoom = MapViewportMath.DefaultZoom;
        private float _targetZoom = MapViewportMath.DefaultZoom;
        private Vector2 _currentOffset = Vector2.zero;
        private Vector2 _targetOffset = Vector2.zero;
        private bool _isAnimating;
        private bool _panEnabled = true;

        private bool _isRightPointerDown;
        private bool _isRightDragging;
        private Vector2 _rightDownScreenPos;
        private Vector2 _lastRightDragScreenPos;

        private bool _isLeftPointerDown;
        private bool _isLeftDragging;
        private Vector2 _leftDownScreenPos;

        /// <summary>当前缩放比例变化时通知（供工具栏刷新缩放百分比显示）。</summary>
        public event Action<float> ZoomChanged;

        /// <summary>右键按下且在释放前移动距离 &lt; DragThresholdPx 时触发（不产生平移残差）。</summary>
        public event Action<PointerEventData> RightClicked;

        /// <summary>右键按下且移动距离 >= DragThresholdPx 进入平移状态时触发。</summary>
        public event Action<PointerEventData> RightDragStarted;

        /// <summary>空白视口区左键短按（移动 &lt; DragThresholdPx）时触发。</summary>
        public event Action<PointerEventData> BlankLeftClicked;

        /// <summary>左键移动距离 >= DragThresholdPx 时持续触发（供画图层落笔绘制）。</summary>
        public event Action<PointerEventData> LeftDragUpdated;

        /// <summary>左键拖拽结束时触发（供画图层收笔入栈）。</summary>
        public event Action<PointerEventData> LeftDragEnded;

        public float CurrentZoom => _currentZoom;
        public float TargetZoom => _targetZoom;
        public Vector2 CurrentOffset => _currentOffset;
        public Vector2 TargetOffset => _targetOffset;
        public bool IsAnimating => _isAnimating;
        public bool IsRightDragging => _isRightDragging;
        public bool IsLeftDragging => _isLeftDragging;

        /// <summary>是否允许右键拖拽平移。</summary>
        public bool PanEnabled
        {
            get => _panEnabled;
            set => _panEnabled = value;
        }

        /// <summary>绑定视口与可缩放/平移的内容根节点。</summary>
        public void Bind(RectTransform viewport, RectTransform content)
        {
            viewportRect = viewport;
            contentRect = content;
            ApplyTransformImmediate(_currentOffset, _currentZoom, notify: true);
        }

        /// <summary>以视口中心为锚点缩放到指定倍率。</summary>
        public void SetZoom(float targetZoom, bool immediate = false)
        {
            ZoomAroundViewportPoint(targetZoom, Vector2.zero, immediate);
        }

        /// <summary>按增量缩放（可选指定视口局部锚点）。</summary>
        public void ZoomBy(float deltaZoom, Vector2? anchorViewportLocalPos = null, bool immediate = false)
        {
            float baseZoom = _isAnimating ? _targetZoom : _currentZoom;
            ZoomAroundViewportPoint(baseZoom + deltaZoom, anchorViewportLocalPos ?? Vector2.zero, immediate);
        }

        /// <summary>工具栏放大一步。</summary>
        public void ZoomIn()
        {
            ZoomBy(MapViewportMath.ZoomButtonStep, Vector2.zero, immediate: false);
        }

        /// <summary>工具栏缩小一步。</summary>
        public void ZoomOut()
        {
            ZoomBy(-MapViewportMath.ZoomButtonStep, Vector2.zero, immediate: false);
        }

        /// <summary>适应全图：缩放至完整显示整张大地图并居中。</summary>
        public void FitAll(bool immediate = false)
        {
            float fitZoom = MapViewportMath.ComputeFitZoom(ResolveViewportSize(), ResolveContentSize());
            Vector2 clampedOffset = MapViewportMath.ClampPanOffset(
                Vector2.zero,
                fitZoom,
                ResolveViewportSize(),
                ResolveContentSize());

            if (immediate || !Application.isPlaying)
            {
                ApplyTransformImmediate(clampedOffset, fitZoom, notify: true);
            }
            else
            {
                _targetZoom = fitZoom;
                _targetOffset = clampedOffset;
                _isAnimating = true;
            }
        }

        /// <summary>平滑插值居中特写到地图局部坐标 <paramref name="localPos"/>。</summary>
        public void FocusOnPosition(Vector2 localPos, float targetZoom = MapViewportMath.DefaultFocusZoom)
        {
            Vector2 goalOffset = MapViewportMath.ComputeFocusOffset(
                localPos,
                targetZoom,
                ResolveViewportSize(),
                ResolveContentSize(),
                out float clampedZoom);

            if (!Application.isPlaying)
            {
                ApplyTransformImmediate(goalOffset, clampedZoom, notify: true);
                return;
            }

            _targetZoom = clampedZoom;
            _targetOffset = goalOffset;
            _isAnimating = true;
        }

        /// <summary>立即无动画定位并特写到地图局部坐标 <paramref name="localPos"/>（供首帧定位与单元测试使用）。</summary>
        public void JumpToPosition(Vector2 localPos, float targetZoom = MapViewportMath.DefaultFocusZoom)
        {
            Vector2 goalOffset = MapViewportMath.ComputeFocusOffset(
                localPos,
                targetZoom,
                ResolveViewportSize(),
                ResolveContentSize(),
                out float clampedZoom);

            ApplyTransformImmediate(goalOffset, clampedZoom, notify: true);
        }

        /// <summary>当内容尺寸或视口尺寸更新后，重新钳制当前偏移并应用。</summary>
        public void ClampCurrentView()
        {
            Vector2 clamped = MapViewportMath.ClampPanOffset(
                _currentOffset,
                _currentZoom,
                ResolveViewportSize(),
                ResolveContentSize());
            ApplyTransformImmediate(clamped, _currentZoom, notify: false);
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (eventData == null || viewportRect == null || contentRect == null)
            {
                return;
            }

            float scrollY = eventData.scrollDelta.y;
            if (Mathf.Approximately(scrollY, 0f))
            {
                return;
            }

            Vector2 anchorLocal = Vector2.zero;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                viewportRect,
                eventData.position,
                eventData.pressEventCamera ?? eventData.enterEventCamera,
                out anchorLocal);

            float deltaZoom = scrollY * MapViewportMath.WheelZoomSensitivity;
            ZoomAroundViewportPoint(_currentZoom + deltaZoom, anchorLocal, immediate: true);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null)
            {
                return;
            }

            if (eventData.button == PointerEventData.InputButton.Right)
            {
                _isRightPointerDown = true;
                _isRightDragging = false;
                _rightDownScreenPos = eventData.position;
                _lastRightDragScreenPos = eventData.position;
            }
            else if (eventData.button == PointerEventData.InputButton.Left)
            {
                _isLeftPointerDown = true;
                _isLeftDragging = false;
                _leftDownScreenPos = eventData.position;
            }
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (eventData == null || viewportRect == null || contentRect == null)
            {
                return;
            }

            if (_isRightPointerDown && _panEnabled)
            {
                ProcessRightDragMove(eventData);
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData == null || viewportRect == null || contentRect == null)
            {
                return;
            }

            if (eventData.button == PointerEventData.InputButton.Right)
            {
                if (!_isRightPointerDown)
                {
                    _rightDownScreenPos = ResolvePressOrigin(eventData);
                    _lastRightDragScreenPos = _rightDownScreenPos;
                }

                if (_panEnabled && Vector2.Distance(eventData.position, _rightDownScreenPos) >= DragThresholdPx)
                {
                    StartRightDragAndApply(eventData);
                }
            }
            else if (eventData.button == PointerEventData.InputButton.Left)
            {
                if (!_isLeftPointerDown)
                {
                    _leftDownScreenPos = ResolvePressOrigin(eventData);
                }

                if (Vector2.Distance(eventData.position, _leftDownScreenPos) >= DragThresholdPx)
                {
                    _isLeftDragging = true;
                    LeftDragUpdated?.Invoke(eventData);
                }
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData == null || viewportRect == null || contentRect == null)
            {
                return;
            }

            if (eventData.button == PointerEventData.InputButton.Right)
            {
                ProcessRightDragMove(eventData);
            }
            else if (eventData.button == PointerEventData.InputButton.Left)
            {
                Vector2 origin = _isLeftPointerDown ? _leftDownScreenPos : ResolvePressOrigin(eventData);
                if (!_isLeftDragging)
                {
                    if (Vector2.Distance(eventData.position, origin) < DragThresholdPx)
                    {
                        return;
                    }

                    _leftDownScreenPos = origin;
                    _isLeftDragging = true;
                }

                LeftDragUpdated?.Invoke(eventData);
            }
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (eventData == null)
            {
                _isRightDragging = false;
                if (_isLeftDragging)
                {
                    _isLeftDragging = false;
                    LeftDragEnded?.Invoke(null);
                }

                return;
            }

            if (eventData.button == PointerEventData.InputButton.Right)
            {
                _isRightDragging = false;
            }
            else if (eventData.button == PointerEventData.InputButton.Left)
            {
                if (_isLeftDragging)
                {
                    _isLeftDragging = false;
                    LeftDragEnded?.Invoke(eventData);
                }
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData == null)
            {
                return;
            }

            if (eventData.button == PointerEventData.InputButton.Right && _isRightPointerDown)
            {
                bool isShortClick = !_isRightDragging
                    && Vector2.Distance(eventData.position, _rightDownScreenPos) < DragThresholdPx;
                _isRightPointerDown = false;
                _isRightDragging = false;

                if (isShortClick)
                {
                    RightClicked?.Invoke(eventData);
                }
            }
            else if (eventData.button == PointerEventData.InputButton.Left && _isLeftPointerDown)
            {
                bool wasDragging = _isLeftDragging;
                bool isShortClick = !wasDragging
                    && Vector2.Distance(eventData.position, _leftDownScreenPos) < DragThresholdPx;
                _isLeftPointerDown = false;
                _isLeftDragging = false;

                if (wasDragging)
                {
                    LeftDragEnded?.Invoke(eventData);
                }
                else if (isShortClick)
                {
                    BlankLeftClicked?.Invoke(eventData);
                }
            }
        }

        private void ProcessRightDragMove(PointerEventData eventData)
        {
            if (!_panEnabled)
            {
                return;
            }

            if (!_isRightDragging)
            {
                Vector2 origin = _isRightPointerDown ? _rightDownScreenPos : ResolvePressOrigin(eventData);
                if (Vector2.Distance(eventData.position, origin) < DragThresholdPx)
                {
                    return;
                }

                _rightDownScreenPos = origin;
                _lastRightDragScreenPos = origin;
                StartRightDragAndApply(eventData);
                return;
            }

            ApplyRightPanTo(eventData.position, eventData.pressEventCamera ?? eventData.enterEventCamera);
        }

        private void StartRightDragAndApply(PointerEventData eventData)
        {
            _isRightDragging = true;
            _isAnimating = false;
            RightDragStarted?.Invoke(eventData);
            ApplyRightPanTo(eventData.position, eventData.pressEventCamera ?? eventData.enterEventCamera);
        }

        private void ApplyRightPanTo(Vector2 currentScreenPos, Camera eventCamera)
        {
            Vector2 localDelta = ResolveLocalDeltaBetween(_lastRightDragScreenPos, currentScreenPos, eventCamera);
            _lastRightDragScreenPos = currentScreenPos;

            Vector2 nextOffset = MapViewportMath.ClampPanOffset(
                _currentOffset + localDelta,
                _currentZoom,
                ResolveViewportSize(),
                ResolveContentSize());

            ApplyTransformImmediate(nextOffset, _currentZoom, notify: false);
        }

        private static Vector2 ResolvePressOrigin(PointerEventData eventData)
        {
            if (eventData.pressPosition != Vector2.zero || eventData.position == Vector2.zero)
            {
                return eventData.pressPosition;
            }

            return eventData.position - eventData.delta;
        }

        private void Update()
        {
            if (!_isAnimating)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            float factor = 1f - Mathf.Exp(-Mathf.Max(1f, smoothLerpSpeed) * dt);
            float nextZoom = Mathf.Lerp(_currentZoom, _targetZoom, factor);
            Vector2 nextOffset = Vector2.Lerp(_currentOffset, _targetOffset, factor);

            bool zoomDone = Mathf.Abs(nextZoom - _targetZoom) <= 0.002f;
            bool offsetDone = (nextOffset - _targetOffset).sqrMagnitude <= 0.25f;
            if (zoomDone && offsetDone)
            {
                ApplyTransformImmediate(_targetOffset, _targetZoom, notify: true);
                _isAnimating = false;
                return;
            }

            ApplyTransformImmediate(nextOffset, nextZoom, notify: true);
        }

        private void ZoomAroundViewportPoint(float targetZoom, Vector2 anchorViewportLocalPos, bool immediate)
        {
            Vector2 nextOffset = MapViewportMath.ComputeZoomAroundAnchor(
                _currentOffset,
                _currentZoom,
                targetZoom,
                anchorViewportLocalPos,
                ResolveViewportSize(),
                ResolveContentSize(),
                out float clampedZoom);

            if (immediate || !Application.isPlaying)
            {
                ApplyTransformImmediate(nextOffset, clampedZoom, notify: true);
            }
            else
            {
                _targetZoom = clampedZoom;
                _targetOffset = nextOffset;
                _isAnimating = true;
            }
        }

        private void ApplyTransformImmediate(Vector2 offset, float zoom, bool notify)
        {
            float clampedZoom = MapViewportMath.ClampZoom(zoom);
            bool zoomChanged = !Mathf.Approximately(_currentZoom, clampedZoom);

            _currentZoom = clampedZoom;
            _targetZoom = clampedZoom;
            _currentOffset = offset;
            _targetOffset = offset;
            _isAnimating = false;

            if (contentRect != null)
            {
                contentRect.localScale = new Vector3(_currentZoom, _currentZoom, 1f);
                contentRect.anchoredPosition = _currentOffset;
            }

            if (notify || zoomChanged)
            {
                ZoomChanged?.Invoke(_currentZoom);
            }
        }

        private Vector2 ResolveLocalDeltaBetween(Vector2 fromScreenPos, Vector2 toScreenPos, Camera eventCamera)
        {
            if (viewportRect != null
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    viewportRect,
                    toScreenPos,
                    eventCamera,
                    out Vector2 curLocal)
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    viewportRect,
                    fromScreenPos,
                    eventCamera,
                    out Vector2 prevLocal))
            {
                return curLocal - prevLocal;
            }

            return toScreenPos - fromScreenPos;
        }

        private Vector2 ResolveViewportSize()
        {
            if (viewportRect != null)
            {
                Rect rect = viewportRect.rect;
                if (rect.width > 1f && rect.height > 1f)
                {
                    return rect.size;
                }

                if (viewportRect.sizeDelta.x > 1f && viewportRect.sizeDelta.y > 1f)
                {
                    return viewportRect.sizeDelta;
                }
            }

            return new Vector2(1380f, 1000f);
        }

        private Vector2 ResolveContentSize()
        {
            if (contentRect != null)
            {
                Rect rect = contentRect.rect;
                if (rect.width > 1f && rect.height > 1f)
                {
                    return rect.size;
                }

                if (contentRect.sizeDelta.x > 1f && contentRect.sizeDelta.y > 1f)
                {
                    return contentRect.sizeDelta;
                }
            }

            return ResolveViewportSize();
        }
    }
}
