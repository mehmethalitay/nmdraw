using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Draw
{
    /// <summary>
    /// Gelişmiş AutoCAD RECTANG (REC) Aracı:
    /// - 1. köşeye tıklayıp doğrudan "200,100" veya "200x100" veya "200" Tab/Virgül/Enter "100" ile net ölçülü çizim,
    /// - Veya üstteki Canlı Dikdörtgen Ölçü Çubuğundan doğrudan En × Boy (ve isteğe bağlı Köşe Yarıçapı R) girip tek tıkla yerleştirme!
    /// </summary>
    public class RectangleTool : IEditorTool
    {
        private EditorContext _ctx;
        private Point2D? _firstCorner;
        private Point2D _currentCorner;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        // Doğrudan sabit ölçülü (Stamp) yerleştirme modu
        private bool _useFixedSizeStamp;
        private double _fixedWidthMm = 100.0;
        private double _fixedHeightMm = 50.0;
        private double _cornerRadiusMm = 0.0;

        public Action<RectangleTool> OnAttachBar { get; set; }
        public Action OnDetachBar { get; set; }

        public bool UseFixedSizeStamp
        {
            get => _useFixedSizeStamp;
            set
            {
                _useFixedSizeStamp = value;
                _ctx?.RequestRedraw();
            }
        }

        public double FixedWidthMm
        {
            get => _fixedWidthMm;
            set { if (value > 0.01) { _fixedWidthMm = value; _ctx?.RequestRedraw(); } }
        }

        public double FixedHeightMm
        {
            get => _fixedHeightMm;
            set { if (value > 0.01) { _fixedHeightMm = value; _ctx?.RequestRedraw(); } }
        }

        public double CornerRadiusMm
        {
            get => _cornerRadiusMm;
            set { if (value >= 0.0) { _cornerRadiusMm = value; _ctx?.RequestRedraw(); } }
        }

        public string Name => "RECTANG";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            return _firstCorner.HasValue ? new[] { _firstCorner.Value } : null;
        }

        public Point2D? GetDynamicBasePoint() => _useFixedSizeStamp ? null : _firstCorner;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _firstCorner = null;
            _ctx.Document.ClearSelection();
            OnAttachBar?.Invoke(this);
            _ctx.LogMessage("Komut: REC (Dikdörtgen — 1. köşeye tıklayıp En,Boy [örn. 200,100 veya 200x100] yazabilirsiniz)");
            UpdatePrompt();
        }

        public void OnCancel()
        {
            _firstCorner = null;
            OnDetachBar?.Invoke();
        }

        private void UpdatePrompt()
        {
            if (_useFixedSizeStamp)
            {
                _ctx?.SetPrompt(string.Format(
                    CultureInfo.InvariantCulture,
                    "RECTANG ({0} × {1} {2}) — Sol-alt yerleşim noktasını tıklayın:",
                    WorkspaceUnitSystem.FormatCompact(_fixedWidthMm),
                    WorkspaceUnitSystem.FormatCompact(_fixedHeightMm),
                    WorkspaceUnitSystem.UnitSuffix));
            }
            else if (!_firstCorner.HasValue)
            {
                _ctx?.SetPrompt("RECTANG — 1. köşeyi tıklayın (veya doğrudan EnxBoy [örn. 200x100] yazıp tıklayın):");
            }
            else
            {
                _ctx?.SetPrompt("RECTANG — Karşı köşeyi tıklayın veya En,Boy girin (örn. 200,100 / 200x100 / Tab):");
            }
        }

        public void SetPresetDimensionsFromBar(double widthMm, double heightMm, double cornerRadiusMm, bool enableStampMode)
        {
            if (widthMm > 0.01) _fixedWidthMm = widthMm;
            if (heightMm > 0.01) _fixedHeightMm = heightMm;
            _cornerRadiusMm = Math.Max(0.0, cornerRadiusMm);
            _useFixedSizeStamp = enableStampMode;
            UpdatePrompt();
            _ctx?.RequestRedraw();
        }

        public void CommitWithDimensionsFromBar(double widthMm, double heightMm, double cornerRadiusMm)
        {
            if (widthMm <= 1e-4 || heightMm <= 1e-4) return;
            _cornerRadiusMm = Math.Max(0.0, cornerRadiusMm);

            if (_firstCorner.HasValue)
            {
                double sx = (_currentCorner.X >= _firstCorner.Value.X - 1e-6) ? 1.0 : -1.0;
                double sy = (_currentCorner.Y >= _firstCorner.Value.Y - 1e-6) ? 1.0 : -1.0;
                Point2D c2 = new Point2D(_firstCorner.Value.X + sx * widthMm, _firstCorner.Value.Y + sy * heightMm);
                CommitRectangle(_firstCorner.Value, c2);
            }
            else
            {
                _fixedWidthMm = widthMm;
                _fixedHeightMm = heightMm;
                _useFixedSizeStamp = true;
                UpdatePrompt();
                _ctx?.RequestRedraw();
            }
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _cursorScreen = screenPos;
            _currentCorner = snappedOrConstrainedWorld;
            if (_firstCorner.HasValue || _useFixedSizeStamp)
                _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                OnDetachBar?.Invoke();
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            if (_useFixedSizeStamp)
            {
                Point2D c1 = snappedOrConstrainedWorld;
                Point2D c2 = new Point2D(c1.X + _fixedWidthMm, c1.Y + _fixedHeightMm);
                CommitRectangle(c1, c2);
                return;
            }

            if (!_firstCorner.HasValue)
            {
                _firstCorner = snappedOrConstrainedWorld;
                _currentCorner = snappedOrConstrainedWorld;
                UpdatePrompt();
                _ctx.RequestRedraw();
            }
            else
            {
                CommitRectangle(_firstCorner.Value, snappedOrConstrainedWorld);
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                OnDetachBar?.Invoke();
                _ctx.ReturnToDefaultTool();
                return true;
            }

            // Köşe yarıçapı (Fillet) seçeneği: R10 veya F10
            if ((trimmed.StartsWith("R", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("F", StringComparison.OrdinalIgnoreCase)) &&
                trimmed.Length > 1 &&
                CommandInputParser.TryParseLengthMm(trimmed.Substring(1), out double rVal) && rVal >= 0.0)
            {
                _cornerRadiusMm = rVal;
                _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Dikdörtgen köşe yarıçapı R={0} {1} ayarlandı.", WorkspaceUnitSystem.FormatCompact(_cornerRadiusMm), WorkspaceUnitSystem.UnitSuffix));
                _ctx.RequestRedraw();
                return true;
            }

            if (!_firstCorner.HasValue)
            {
                // Kullanıcı 1. köşeye tıklamadan doğrudan "200x100" yazdıysa hazır ölçü damga moduna geç!
                if ((trimmed.IndexOf('x') > 0 || trimmed.IndexOf('X') > 0 || trimmed.IndexOf('*') > 0) &&
                    CommandInputParser.TryParseDimensionsPair(trimmed, out double presetW, out double presetH) &&
                    Math.Abs(presetW) > 1e-4 && Math.Abs(presetH) > 1e-4)
                {
                    _fixedWidthMm = Math.Abs(presetW);
                    _fixedHeightMm = Math.Abs(presetH);
                    _useFixedSizeStamp = true;
                    UpdatePrompt();
                    _ctx.RequestRedraw();
                    return true;
                }

                if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D p1))
                {
                    _firstCorner = p1;
                    _currentCorner = p1;
                    UpdatePrompt();
                    _ctx.RequestRedraw();
                    return true;
                }
                return false;
            }

            // İkinci adımda "200,100", "200;100", "200x100", "200 100" veya "140cm,80cm" -> imleç kadran yönünde En × Boy!
            if (!trimmed.StartsWith("@", StringComparison.Ordinal) &&
                CommandInputParser.TryParseDimensionsPair(trimmed, out double wDim, out double hDim) &&
                Math.Abs(wDim) > 1e-6 && Math.Abs(hDim) > 1e-6)
            {
                double sx = (_rawCursor.X >= _firstCorner.Value.X - 1e-6) ? 1.0 : -1.0;
                double sy = (_rawCursor.Y >= _firstCorner.Value.Y - 1e-6) ? 1.0 : -1.0;
                double dx = wDim < 0 ? wDim : (sx * wDim);
                double dy = hDim < 0 ? hDim : (sy * hDim);
                CommitRectangle(_firstCorner.Value, new Point2D(_firstCorner.Value.X + dx, _firstCorner.Value.Y + dy));
                return true;
            }

            if (CommandInputParser.TryParsePointOrDistance(trimmed, _firstCorner, _rawCursor, false, out Point2D p2))
            {
                CommitRectangle(_firstCorner.Value, p2);
                return true;
            }

            // Tek sayı girildiyse kare olarak kabul et
            if (CommandInputParser.TryParseLengthMm(trimmed, out double sqSide) && sqSide > 1e-4)
            {
                double sx = (_rawCursor.X >= _firstCorner.Value.X - 1e-6) ? 1.0 : -1.0;
                double sy = (_rawCursor.Y >= _firstCorner.Value.Y - 1e-6) ? 1.0 : -1.0;
                CommitRectangle(_firstCorner.Value, new Point2D(_firstCorner.Value.X + sx * sqSide, _firstCorner.Value.Y + sy * sqSide));
                return true;
            }

            return false;
        }

        public static CadPolyline BuildRectanglePolyline(Point2D c1, Point2D c2, double cornerRadius = 0.0)
        {
            double minX = Math.Min(c1.X, c2.X);
            double maxX = Math.Max(c1.X, c2.X);
            double minY = Math.Min(c1.Y, c2.Y);
            double maxY = Math.Max(c1.Y, c2.Y);
            double w = maxX - minX;
            double h = maxY - minY;

            double r = Math.Max(0.0, Math.Min(cornerRadius, Math.Min(w, h) * 0.4999));
            if (r <= 1e-5)
            {
                var verts = new[]
                {
                    new PolylineVertex(new Point2D(minX, minY), 0.0),
                    new PolylineVertex(new Point2D(maxX, minY), 0.0),
                    new PolylineVertex(new Point2D(maxX, maxY), 0.0),
                    new PolylineVertex(new Point2D(minX, maxY), 0.0)
                };
                return new CadPolyline(verts, isClosed: true);
            }

            // 90° CCW çeyrek daire yay bulge değeri = tan(90° / 4) = sqrt(2) - 1 ≈ 0.414213562373095
            double b90 = Math.Tan(Math.PI / 8.0);
            var rVerts = new List<PolylineVertex>(8)
            {
                new PolylineVertex(new Point2D(minX + r, minY), 0.0),
                new PolylineVertex(new Point2D(maxX - r, minY), b90),
                new PolylineVertex(new Point2D(maxX, minY + r), 0.0),
                new PolylineVertex(new Point2D(maxX, maxY - r), b90),
                new PolylineVertex(new Point2D(maxX - r, maxY), 0.0),
                new PolylineVertex(new Point2D(minX + r, maxY), b90),
                new PolylineVertex(new Point2D(minX, maxY - r), 0.0),
                new PolylineVertex(new Point2D(minX, minY + r), b90)
            };
            return new CadPolyline(rVerts, isClosed: true);
        }

        private void CommitRectangle(Point2D c1, Point2D c2)
        {
            double w = Math.Abs(c2.X - c1.X);
            double h = Math.Abs(c2.Y - c1.Y);
            if (w <= 1e-6 || h <= 1e-6)
            {
                _ctx.LogMessage("Dikdörtgen genişliği ve yüksekliği sıfırdan büyük olmalıdır.");
                return;
            }

            var rectPoly = BuildRectanglePolyline(c1, c2, _cornerRadiusMm);
            _ctx.Document.AddEntityWithUndo(rectPoly, "Dikdörtgen (Rectang)");
            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "Dikdörtgen oluşturuldu: {0} × {1} {2}.",
                WorkspaceUnitSystem.FormatFixed(w, 2, 2),
                WorkspaceUnitSystem.FormatFixed(h, 2, 2),
                WorkspaceUnitSystem.UnitSuffix));
            OnDetachBar?.Invoke();
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            Point2D c1;
            Point2D c2;

            if (_useFixedSizeStamp)
            {
                c1 = _currentCorner;
                c2 = new Point2D(c1.X + _fixedWidthMm, c1.Y + _fixedHeightMm);
            }
            else if (_firstCorner.HasValue)
            {
                c1 = _firstCorner.Value;
                c2 = _currentCorner;
            }
            else
            {
                return;
            }

            if (Math.Abs(c2.X - c1.X) <= 1e-7 && Math.Abs(c2.Y - c1.Y) <= 1e-7)
                return;

            var previewPaint = ToolPreviewHelper.GetDashedPaint(_ctx.Document.ResolvePreviewColor());
            var previewPoly = BuildRectanglePolyline(c1, c2, _cornerRadiusMm);
            SkiaCanvasRenderer.DrawSingleEntity(canvas, camera, previewPoly, previewPaint);

            string badge = string.Format(
                CultureInfo.InvariantCulture,
                "{0} × {1} {2}",
                WorkspaceUnitSystem.FormatFixed(Math.Abs(c2.X - c1.X), 2, 2),
                WorkspaceUnitSystem.FormatFixed(Math.Abs(c2.Y - c1.Y), 2, 2),
                WorkspaceUnitSystem.UnitSuffix);
            ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge, _ctx.IsDynamicInputEnabled && !_useFixedSizeStamp);
        }
    }
}
