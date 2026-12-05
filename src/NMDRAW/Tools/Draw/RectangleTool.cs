using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Draw
{
    /// <summary>
    /// AutoCAD RECTANG (REC) Aracı: İki köşe noktasıyla veya @Genişlik,Yükseklik girişiyle kapalı CadPolyline dikdörtgen çizer.
    /// </summary>
    public class RectangleTool : IEditorTool
    {
        private EditorContext _ctx;
        private Point2D? _firstCorner;
        private Point2D _currentCorner;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public string Name => "RECTANG";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            return _firstCorner.HasValue ? new[] { _firstCorner.Value } : null;
        }

        public Point2D? GetDynamicBasePoint() => _firstCorner;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _firstCorner = null;
            _ctx.Document.ClearSelection();
            _ctx.LogMessage("Komut: REC (Dikdörtgen)");
            _ctx.SetPrompt("RECTANG — Birinci köşe noktasını belirtin:");
        }

        public void OnCancel()
        {
            _firstCorner = null;
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _cursorScreen = screenPos;
            _currentCorner = snappedOrConstrainedWorld;
            if (_firstCorner.HasValue)
                _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            if (!_firstCorner.HasValue)
            {
                _firstCorner = snappedOrConstrainedWorld;
                _currentCorner = snappedOrConstrainedWorld;
                _ctx.SetPrompt("RECTANG — Karşı köşe noktasını tıklayın veya Genişlik,Yükseklik girin (örn. 200,100):");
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
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (!_firstCorner.HasValue)
            {
                if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D p1))
                {
                    _firstCorner = p1;
                    _currentCorner = p1;
                    _ctx.SetPrompt("RECTANG — Karşı köşe noktasını tıklayın veya Genişlik,Yükseklik girin (örn. 200,100):");
                    _ctx.RequestRedraw();
                    return true;
                }
                return false;
            }

            // İkinci adımda "200,100" yazıldığında birinci köşeye göre bağıl (@200,100) dikdörtgen boyutu kabul et
            string relAdjusted = (!trimmed.StartsWith("@", StringComparison.Ordinal) &&
                                  (trimmed.Contains(",") || trimmed.Contains(";")))
                ? ("@" + trimmed)
                : trimmed;

            if (CommandInputParser.TryParsePointOrDistance(relAdjusted, _firstCorner, _rawCursor, false, out Point2D p2))
            {
                CommitRectangle(_firstCorner.Value, p2);
                return true;
            }

            return false;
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

            double minX = Math.Min(c1.X, c2.X);
            double maxX = Math.Max(c1.X, c2.X);
            double minY = Math.Min(c1.Y, c2.Y);
            double maxY = Math.Max(c1.Y, c2.Y);

            var verts = new[]
            {
                new PolylineVertex(new Point2D(minX, minY), 0.0),
                new PolylineVertex(new Point2D(maxX, minY), 0.0),
                new PolylineVertex(new Point2D(maxX, maxY), 0.0),
                new PolylineVertex(new Point2D(minX, maxY), 0.0)
            };

            var rectPoly = new CadPolyline(verts, isClosed: true);
            _ctx.Document.AddEntityWithUndo(rectPoly, "Dikdörtgen (Rectang)");
            _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Dikdörtgen oluşturuldu: {0:F2} x {1:F2} mm.", w, h));
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!_firstCorner.HasValue) return;

            Point2D c1 = _firstCorner.Value;
            Point2D c2 = _currentCorner;
            Point2D pA = new Point2D(c1.X, c1.Y);
            Point2D pB = new Point2D(c2.X, c1.Y);
            Point2D pC = new Point2D(c2.X, c2.Y);
            Point2D pD = new Point2D(c1.X, c2.Y);

            var previewPaint = ToolPreviewHelper.GetDashedPaint(_ctx.Document.ResolvePreviewColor());
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, pA, pB, previewPaint);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, pB, pC, previewPaint);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, pC, pD, previewPaint);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, pD, pA, previewPaint);

            string badge = string.Format(
                CultureInfo.InvariantCulture,
                "{0:F2} x {1:F2} mm",
                Math.Abs(c2.X - c1.X),
                Math.Abs(c2.Y - c1.Y));
            ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge, _ctx.IsDynamicInputEnabled);
        }
    }
}
