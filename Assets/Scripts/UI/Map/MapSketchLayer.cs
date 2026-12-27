using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI.Map
{
    /// <summary>
    /// 跟随 mapContentRect 同步缩放/平移的自由画图标记层：
    /// - 作为 mapContentRect 顶层子节点铺满整张地图，标注随地图一起放大/缩小/平移，永不跑偏；
    /// - 默认启用左键拖动绘制（按住左键且移动距离 >= DragThresholdPx 时才开始落笔），短按不落笔、不留下孤立噪点；
    /// - RawImage.raycastTarget 保持为 false，确保短按左/右键与悬停顺畅穿透给下方节点，同时由视口统一路由左键拖拽；
    /// - 内置 3 种高对比战术荧光色（青蓝/琥珀/玫红）、可调线宽、撤销上一笔（Undo）与一键清空（Clear）；
    /// - 采用轻量 Texture2D + Bresenham 圆形笔刷与笔触历史栈，仅在落笔/撤销/清空时更新像素，严禁每帧重建 Canvas。
    /// </summary>
    public sealed class MapSketchLayer : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public const int DefaultTextureWidth = 1024;
        public const int DefaultTextureHeight = 512;
        public const int MinBrushRadius = 1;
        public const int MaxBrushRadius = 16;
        public const int DefaultBrushRadius = 3;
        public const float DragThresholdPx = MapViewportMath.DragThresholdPx;

        /// <summary>单条自由绘制笔触记录（归一化坐标 [0,1]x[0,1]，便于撤销与测试）。</summary>
        public sealed class SketchStroke
        {
            public Color32 Color { get; }
            public int BrushRadius { get; }
            public List<Vector2> Points { get; }

            public SketchStroke(Color32 color, int brushRadius)
            {
                Color = color;
                BrushRadius = Mathf.Clamp(brushRadius, MinBrushRadius, MaxBrushRadius);
                Points = new List<Vector2>(16);
            }
        }

        /// <summary>3 种高对比战术荧光色：青蓝 / 琥珀 / 玫红。</summary>
        public static readonly Color32[] TacticalPalette =
        {
            new Color32(56, 224, 255, 235),  // 青蓝
            new Color32(255, 196, 46, 235),  // 琥珀
            new Color32(255, 72, 146, 235)   // 玫红
        };

        public static readonly string[] TacticalPaletteNames =
        {
            "青蓝",
            "琥珀",
            "玫红"
        };

        private readonly List<SketchStroke> _strokes = new List<SketchStroke>();

        private RectTransform _rectTransform;
        private RawImage _rawImage;
        private Texture2D _canvasTexture;
        private Color32[] _pixelBuffer;
        private int _texWidth = DefaultTextureWidth;
        private int _texHeight = DefaultTextureHeight;

        private bool _isDrawingEnabled = true;
        private int _activeColorIndex;
        private int _brushRadius = DefaultBrushRadius;
        private SketchStroke _activeStroke;
        private bool _isLeftPointerDown;
        private bool _hasExceededDragThreshold;
        private Vector2 _pointerDownScreenPos;
        private bool _initialized;

        public event Action<int> StrokeCountChanged;
        public event Action<bool> DrawingModeChanged;
        public event Action<int> ActiveColorChanged;

        public bool IsDrawingEnabled => _isDrawingEnabled;
        public int ActiveColorIndex => _activeColorIndex;
        public Color32 ActiveColor => TacticalPalette[_activeColorIndex];
        public string ActiveColorName => TacticalPaletteNames[_activeColorIndex];
        public int BrushRadius => _brushRadius;
        public int StrokeCount => _strokes.Count;
        public bool IsRaycastBlocking => _rawImage != null && _rawImage.raycastTarget;
        public IReadOnlyList<SketchStroke> Strokes => _strokes;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            if (_canvasTexture != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_canvasTexture);
                }
                else
                {
                    DestroyImmediate(_canvasTexture);
                }

                _canvasTexture = null;
            }
        }

        /// <summary>幂等初始化 RawImage 与轻量透明画布纹理。</summary>
        public void InitializeIfNeeded(int textureWidth = DefaultTextureWidth, int textureHeight = DefaultTextureHeight)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            _texWidth = Mathf.Clamp(textureWidth, 64, 2048);
            _texHeight = Mathf.Clamp(textureHeight, 64, 1024);

            _rectTransform = GetComponent<RectTransform>();
            if (_rectTransform == null)
            {
                _rectTransform = gameObject.AddComponent<RectTransform>();
            }

            _rawImage = GetComponent<RawImage>();
            if (_rawImage == null)
            {
                _rawImage = gameObject.AddComponent<RawImage>();
            }

            _canvasTexture = new Texture2D(_texWidth, _texHeight, TextureFormat.RGBA32, mipChain: false)
            {
                name = "MapSketchLayer_Texture",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            _pixelBuffer = new Color32[_texWidth * _texHeight];
            ClearPixelBuffer();
            UploadTexture();

            _rawImage.texture = _canvasTexture;
            _rawImage.color = Color.white;
            _rawImage.raycastTarget = false;
        }

        /// <summary>开启或关闭左键拖动绘制总开关；raycastTarget 始终保持 false 以免阻挡节点单击与悬停。</summary>
        public void SetDrawingEnabled(bool enabled)
        {
            InitializeIfNeeded();
            if (_rawImage != null)
            {
                _rawImage.raycastTarget = false;
            }

            if (_isDrawingEnabled == enabled)
            {
                return;
            }

            _isDrawingEnabled = enabled;
            if (!enabled)
            {
                ResetPointerDragState();
                _activeStroke = null;
            }

            DrawingModeChanged?.Invoke(_isDrawingEnabled);
        }

        /// <summary>切换画笔模式开关。</summary>
        public bool ToggleDrawingEnabled()
        {
            SetDrawingEnabled(!_isDrawingEnabled);
            return _isDrawingEnabled;
        }

        /// <summary>设置当前画笔颜色索引（0=青蓝，1=琥珀，2=玫红）。</summary>
        public void SetColorIndex(int index)
        {
            int count = TacticalPalette.Length;
            int normalized = ((index % count) + count) % count;
            if (_activeColorIndex == normalized)
            {
                return;
            }

            _activeColorIndex = normalized;
            ActiveColorChanged?.Invoke(_activeColorIndex);
        }

        /// <summary>循环切换到下一种战术荧光色。</summary>
        public int CycleNextColor()
        {
            SetColorIndex(_activeColorIndex + 1);
            return _activeColorIndex;
        }

        /// <summary>设置笔刷半径（像素单位，范围 [1..16]）。</summary>
        public void SetBrushRadius(int radius)
        {
            _brushRadius = Mathf.Clamp(radius, MinBrushRadius, MaxBrushRadius);
        }

        /// <summary>开始一条新笔触（归一化坐标 [0,1]x[0,1]）。</summary>
        public void BeginStroke(Vector2 normalizedPoint)
        {
            InitializeIfNeeded();
            Vector2 clamped = ClampNormalized(normalizedPoint);
            _activeStroke = new SketchStroke(ActiveColor, _brushRadius);
            _activeStroke.Points.Add(clamped);
            _strokes.Add(_activeStroke);

            DrawDiscNormalized(clamped, _activeStroke.BrushRadius, _activeStroke.Color);
            UploadTexture();
            StrokeCountChanged?.Invoke(_strokes.Count);
        }

        /// <summary>向当前笔触追加新点并光栅化线段。</summary>
        public void AppendStrokePoint(Vector2 normalizedPoint)
        {
            if (_activeStroke == null)
            {
                return;
            }

            Vector2 clamped = ClampNormalized(normalizedPoint);
            Vector2 prev = _activeStroke.Points[_activeStroke.Points.Count - 1];
            if ((clamped - prev).sqrMagnitude < 0.000004f)
            {
                return;
            }

            _activeStroke.Points.Add(clamped);
            DrawSegmentNormalized(prev, clamped, _activeStroke.BrushRadius, _activeStroke.Color);
            UploadTexture();
        }

        /// <summary>结束当前笔触。</summary>
        public void EndStroke()
        {
            _activeStroke = null;
        }

        /// <summary>一次性添加一条完整笔触（便捷接口，供程序化标注或单元测试使用）。</summary>
        public void AddStroke(IReadOnlyList<Vector2> normalizedPoints, int? colorIndex = null, int? brushRadius = null)
        {
            if (normalizedPoints == null || normalizedPoints.Count == 0)
            {
                return;
            }

            InitializeIfNeeded();
            int prevColor = _activeColorIndex;
            int prevRadius = _brushRadius;
            if (colorIndex.HasValue)
            {
                SetColorIndex(colorIndex.Value);
            }

            if (brushRadius.HasValue)
            {
                SetBrushRadius(brushRadius.Value);
            }

            BeginStroke(normalizedPoints[0]);
            for (int i = 1; i < normalizedPoints.Count; i++)
            {
                AppendStrokePoint(normalizedPoints[i]);
            }

            EndStroke();
            _activeColorIndex = prevColor;
            _brushRadius = prevRadius;
        }

        /// <summary>撤销上一笔并重绘剩余笔触历史栈；无笔触可撤销时返回 false。</summary>
        public bool UndoLastStroke()
        {
            InitializeIfNeeded();
            _activeStroke = null;
            if (_strokes.Count == 0)
            {
                return false;
            }

            _strokes.RemoveAt(_strokes.Count - 1);
            RedrawAllStrokes();
            StrokeCountChanged?.Invoke(_strokes.Count);
            return true;
        }

        /// <summary>一键清空全部笔触并重置透明纹理。</summary>
        public void ClearAllStrokes()
        {
            InitializeIfNeeded();
            _activeStroke = null;
            bool hadStrokes = _strokes.Count > 0;
            _strokes.Clear();
            ClearPixelBuffer();
            UploadTexture();

            if (hadStrokes)
            {
                StrokeCountChanged?.Invoke(0);
            }
        }

        /// <summary>读取指定归一化坐标处的像素颜色（主要用于单测验证落笔/撤销/清空结果）。</summary>
        public Color32 SamplePixelAtNormalized(Vector2 normalizedPoint)
        {
            InitializeIfNeeded();
            Vector2 clamped = ClampNormalized(normalizedPoint);
            int px = Mathf.Clamp(Mathf.RoundToInt(clamped.x * (_texWidth - 1)), 0, _texWidth - 1);
            int py = Mathf.Clamp(Mathf.RoundToInt(clamped.y * (_texHeight - 1)), 0, _texHeight - 1);
            return _pixelBuffer[(py * _texWidth) + px];
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!_isDrawingEnabled || eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _isLeftPointerDown = true;
            _hasExceededDragThreshold = false;
            _pointerDownScreenPos = eventData.position;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDrawingEnabled || eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            Vector2 origin = _isLeftPointerDown ? _pointerDownScreenPos : ResolvePressOrigin(eventData);
            HandleLeftDragInternal(origin, eventData.position, eventData.pressEventCamera);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData != null && eventData.button == PointerEventData.InputButton.Left)
            {
                ResetPointerDragState();
                EndStroke();
            }
        }

        /// <summary>供大地图视口路由左键拖拽事件（移动距离 >= DragThresholdPx 才开始落笔）。</summary>
        public void HandleExternalLeftDrag(PointerEventData eventData)
        {
            if (!_isDrawingEnabled || eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            Vector2 origin = _isLeftPointerDown ? _pointerDownScreenPos : ResolvePressOrigin(eventData);
            HandleLeftDragInternal(origin, eventData.position, eventData.pressEventCamera);
        }

        /// <summary>供大地图视口在左键拖拽结束时收笔入栈。</summary>
        public void EndExternalLeftDrag()
        {
            ResetPointerDragState();
            EndStroke();
        }

        private void HandleLeftDragInternal(Vector2 originScreenPos, Vector2 currentScreenPos, Camera eventCamera)
        {
            if (!_hasExceededDragThreshold)
            {
                if (Vector2.Distance(currentScreenPos, originScreenPos) < DragThresholdPx)
                {
                    return;
                }

                _hasExceededDragThreshold = true;
                if (TryScreenPointToNormalized(originScreenPos, eventCamera, out Vector2 startNorm))
                {
                    BeginStroke(startNorm);
                }
                else if (TryScreenPointToNormalized(currentScreenPos, eventCamera, out Vector2 fallbackNorm))
                {
                    BeginStroke(fallbackNorm);
                }
            }

            if (_activeStroke != null && TryScreenPointToNormalized(currentScreenPos, eventCamera, out Vector2 curNorm))
            {
                AppendStrokePoint(curNorm);
            }
        }

        private void ResetPointerDragState()
        {
            _isLeftPointerDown = false;
            _hasExceededDragThreshold = false;
        }

        private static Vector2 ResolvePressOrigin(PointerEventData eventData)
        {
            if (eventData.pressPosition != Vector2.zero || eventData.position == Vector2.zero)
            {
                return eventData.pressPosition;
            }

            return eventData.position - eventData.delta;
        }

        private bool TryScreenPointToNormalized(Vector2 screenPoint, Camera eventCamera, out Vector2 normalized)
        {
            normalized = Vector2.zero;
            if (_rectTransform == null)
            {
                return false;
            }

            Rect rect = _rectTransform.rect;
            if (rect.width <= 1f || rect.height <= 1f)
            {
                return false;
            }

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _rectTransform,
                screenPoint,
                eventCamera,
                out Vector2 localPoint))
            {
                return false;
            }

            float nx = (localPoint.x - rect.xMin) / rect.width;
            float ny = (localPoint.y - rect.yMin) / rect.height;
            normalized = ClampNormalized(new Vector2(nx, ny));
            return true;
        }

        private void RedrawAllStrokes()
        {
            ClearPixelBuffer();
            for (int s = 0; s < _strokes.Count; s++)
            {
                SketchStroke stroke = _strokes[s];
                if (stroke.Points.Count == 0)
                {
                    continue;
                }

                DrawDiscNormalized(stroke.Points[0], stroke.BrushRadius, stroke.Color);
                for (int i = 1; i < stroke.Points.Count; i++)
                {
                    DrawSegmentNormalized(stroke.Points[i - 1], stroke.Points[i], stroke.BrushRadius, stroke.Color);
                }
            }

            UploadTexture();
        }

        private void DrawSegmentNormalized(Vector2 fromNorm, Vector2 toNorm, int radius, Color32 color)
        {
            int x0 = Mathf.RoundToInt(fromNorm.x * (_texWidth - 1));
            int y0 = Mathf.RoundToInt(fromNorm.y * (_texHeight - 1));
            int x1 = Mathf.RoundToInt(toNorm.x * (_texWidth - 1));
            int y1 = Mathf.RoundToInt(toNorm.y * (_texHeight - 1));

            // Bresenham 直线步进 + 圆形笔刷
            int dx = Math.Abs(x1 - x0);
            int dy = Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;

            while (true)
            {
                DrawDiscPixels(x0, y0, radius, color);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                int e2 = err * 2;
                if (e2 > -dy)
                {
                    err -= dy;
                    x0 += sx;
                }

                if (e2 < dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        private void DrawDiscNormalized(Vector2 norm, int radius, Color32 color)
        {
            int cx = Mathf.RoundToInt(norm.x * (_texWidth - 1));
            int cy = Mathf.RoundToInt(norm.y * (_texHeight - 1));
            DrawDiscPixels(cx, cy, radius, color);
        }

        private void DrawDiscPixels(int cx, int cy, int radius, Color32 color)
        {
            int r = Mathf.Clamp(radius, MinBrushRadius, MaxBrushRadius);
            int rSq = r * r;
            int minY = Mathf.Max(0, cy - r);
            int maxY = Mathf.Min(_texHeight - 1, cy + r);
            int minX = Mathf.Max(0, cx - r);
            int maxX = Mathf.Min(_texWidth - 1, cx + r);

            for (int y = minY; y <= maxY; y++)
            {
                int dy = y - cy;
                int rowOffset = y * _texWidth;
                for (int x = minX; x <= maxX; x++)
                {
                    int dx = x - cx;
                    if ((dx * dx) + (dy * dy) <= rSq)
                    {
                        _pixelBuffer[rowOffset + x] = color;
                    }
                }
            }
        }

        private void ClearPixelBuffer()
        {
            if (_pixelBuffer == null)
            {
                return;
            }

            Array.Clear(_pixelBuffer, 0, _pixelBuffer.Length);
        }

        private void UploadTexture()
        {
            if (_canvasTexture == null || _pixelBuffer == null)
            {
                return;
            }

            _canvasTexture.SetPixels32(_pixelBuffer);
            _canvasTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        private static Vector2 ClampNormalized(Vector2 p)
        {
            return new Vector2(Mathf.Clamp01(p.x), Mathf.Clamp01(p.y));
        }
    }
}
