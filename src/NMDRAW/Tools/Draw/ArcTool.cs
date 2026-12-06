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
    public class ArcTool : IEditorTool
    {
        private enum ArcMode
        {
            ThreePoint,
            CenterStartEnd
        }

        private EditorContext _ctx;
        private ArcMode _mode = ArcMode.ThreePoint;
        private Point2D? _firstPt;   // 3P: Başlangıç, CSE: Merkez
        private Point2D? _secondPt;  // 3P: Yay üzeri 2. nokta, CSE: Başlangıç
        private Point2D _previewWorld;
        private Point2D _rawCursorWorld;
        private SKPoint _cursorScreen;

        public string Name => "ARC";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            var pts = new List<Point2D>();
            if (_firstPt.HasValue) pts.Add(_firstPt.Value);
            if (_secondPt.HasValue) pts.Add(_secondPt.Value);
            return pts.Count > 0 ? pts : null;
        }

        public Point2D? GetDynamicBasePoint() => _secondPt ?? _firstPt;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _mode = ArcMode.ThreePoint;
            _firstPt = null;
            _secondPt = null;
            _ctx.Document.ClearSelection();
            _ctx.SetPrompt("ARC — Başlangıç noktasını belirtin [Merkez için C yazın]:");
            _ctx.LogMessage("Komut: ARC");
        }

        public void OnCancel()
        {
            _firstPt = null;
            _secondPt = null;
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursorWorld = rawWorld;
            _cursorScreen = screenPos;
            _previewWorld = snappedOrConstrainedWorld;
            if (_firstPt.HasValue)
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

            HandlePoint(snappedOrConstrainedWorld);
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }

            string trimmed = input.Trim();
            if (!_firstPt.HasValue && string.Equals(trimmed, "C", StringComparison.OrdinalIgnoreCase))
            {
                _mode = ArcMode.CenterStartEnd;
                _ctx.SetPrompt("ARC (Merkez) — Yay merkez noktasını belirtin:");
                return true;
            }

            Point2D? basePt = _secondPt ?? _firstPt;
            if (CommandInputParser.TryParsePointOrDistance(trimmed, basePt, _rawCursorWorld, _ctx.IsOrthoEnabled, out Point2D pt))
            {
                HandlePoint(pt);
                return true;
            }

            _ctx.LogMessage("Geçersiz nokta girdisi.");
            return true;
        }

        private void HandlePoint(Point2D pt)
        {
            if (!_firstPt.HasValue)
            {
                _firstPt = pt;
                _previewWorld = pt;
                _ctx.SetPrompt(_mode == ArcMode.ThreePoint
                    ? "ARC — Yay üzerindeki ikinci noktayı belirtin:"
                    : "ARC (Merkez) — Yay başlangıç noktasını belirtin:");
                _ctx.RequestRedraw();
                return;
            }

            if (!_secondPt.HasValue)
            {
                if (pt.DistanceTo(_firstPt.Value) < 1e-5) return;
                _secondPt = pt;
                _previewWorld = pt;
                _ctx.SetPrompt(_mode == ArcMode.ThreePoint
                    ? "ARC — Yay bitiş noktasını belirtin:"
                    : "ARC (Merkez) — Yay bitiş açısı/noktasını belirtin (CCW):");
                _ctx.RequestRedraw();
                return;
            }

            // 3. Nokta -> Yay oluştur
            if (_mode == ArcMode.ThreePoint)
            {
                if (GeometryMath.TryArcFrom3Points(
                    _firstPt.Value,
                    _secondPt.Value,
                    pt,
                    out Point2D center,
                    out double radius,
                    out double startDeg,
                    out double endDeg))
                {
                    var arc = new CadArc(center, radius, startDeg, endDeg);
                    _ctx.Document.AddEntityWithUndo(arc, "Yay (Arc)");
                    _ctx.ReturnToDefaultTool();
                }
                else
                {
                    _ctx.LogMessage("Üç nokta doğrusal (collinear); geçerli bir bitiş noktası seçin.");
                }
            }
            else
            {
                Point2D center = _firstPt.Value;
                double radius = center.DistanceTo(_secondPt.Value);
                if (radius > 1e-5 && center.DistanceTo(pt) > 1e-5)
                {
                    double startDeg = center.AngleToDegrees(_secondPt.Value);
                    double endDeg = center.AngleToDegrees(pt);
                    var arc = new CadArc(center, radius, startDeg, endDeg);
                    _ctx.Document.AddEntityWithUndo(arc, "Yay (Arc)");
                    _ctx.ReturnToDefaultTool();
                }
            }
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!_firstPt.HasValue) return;

            var color = _ctx.Document.ResolvePreviewColor();
            var solidPaint = ToolPreviewHelper.GetSolidPaint(color);
            var dashPaint = ToolPreviewHelper.GetDashedPaint(color);

            if (!_secondPt.HasValue)
            {
                SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _firstPt.Value, _previewWorld, dashPaint);
                return;
            }

            if (_mode == ArcMode.ThreePoint)
            {
                if (GeometryMath.TryArcFrom3Points(
                    _firstPt.Value,
                    _secondPt.Value,
                    _previewWorld,
                    out Point2D center,
                    out double radius,
                    out double startDeg,
                    out double endDeg))
                {
                    SkiaCanvasRenderer.DrawWorldArc(canvas, camera, center, radius, startDeg, endDeg, solidPaint);
                    double sweep = GeometryMath.GetSweepDegreesCCW(startDeg, endDeg);
                    string info = string.Format(
                        CultureInfo.InvariantCulture,
                        "R={0} {1}  ∠{2:F1}°",
                        WorkspaceUnitSystem.FormatFixed(radius, 2, 2),
                        WorkspaceUnitSystem.UnitSuffix,
                        sweep);
                    ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, info);
                }
            }
            else
            {
                Point2D center = _firstPt.Value;
                double radius = center.DistanceTo(_secondPt.Value);
                if (radius > 1e-5 && center.DistanceTo(_previewWorld) > 1e-5)
                {
                    double startDeg = center.AngleToDegrees(_secondPt.Value);
                    double endDeg = center.AngleToDegrees(_previewWorld);
                    SkiaCanvasRenderer.DrawWorldArc(canvas, camera, center, radius, startDeg, endDeg, solidPaint);
                    canvas.DrawLine(camera.WorldToScreen(center), camera.WorldToScreen(_previewWorld), dashPaint);

                    double sweep = GeometryMath.GetSweepDegreesCCW(startDeg, endDeg);
                    string info = string.Format(
                        CultureInfo.InvariantCulture,
                        "R={0} {1}  ∠{2:F1}°",
                        WorkspaceUnitSystem.FormatFixed(radius, 2, 2),
                        WorkspaceUnitSystem.UnitSuffix,
                        sweep);
                    ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, info);
                }
            }
        }
    }
}
