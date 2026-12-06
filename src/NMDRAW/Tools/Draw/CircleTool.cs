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
    public class CircleTool : IEditorTool
    {
        private EditorContext _ctx;
        private Point2D? _center;
        private Point2D _previewWorld;
        private Point2D _rawCursorWorld;
        private SKPoint _cursorScreen;
        private bool _diameterMode;

        public string Name => "CIRCLE";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            return _center.HasValue ? new[] { _center.Value } : null;
        }

        public Point2D? GetDynamicBasePoint() => _center;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _center = null;
            _diameterMode = false;
            _ctx.Document.ClearSelection();
            _ctx.SetPrompt("CIRCLE — Merkez noktasını belirtin (veya X,Y girin):");
            _ctx.LogMessage("Komut: CIRCLE");
        }

        public void OnCancel()
        {
            _center = null;
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursorWorld = rawWorld;
            _cursorScreen = screenPos;
            _previewWorld = snappedOrConstrainedWorld;
            if (_center.HasValue)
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

            if (!_center.HasValue)
            {
                _center = snappedOrConstrainedWorld;
                _previewWorld = snappedOrConstrainedWorld;
                _ctx.SetPrompt("CIRCLE — Yarıçap belirtin [Çap için D yazın]:");
                _ctx.RequestRedraw();
            }
            else
            {
                double dist = _center.Value.DistanceTo(snappedOrConstrainedWorld);
                double radius = _diameterMode ? dist * 0.5 : dist;
                CommitCircle(radius);
            }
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
            if (!_center.HasValue)
            {
                if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursorWorld, false, out Point2D centerPt))
                {
                    _center = centerPt;
                    _previewWorld = centerPt;
                    _ctx.SetPrompt("CIRCLE — Yarıçap belirtin [Çap için D yazın]:");
                    _ctx.RequestRedraw();
                    return true;
                }
                _ctx.LogMessage("Geçersiz merkez koordinatı. Örn: 100,100");
                return true;
            }

            if (string.Equals(trimmed, "D", StringComparison.OrdinalIgnoreCase))
            {
                _diameterMode = true;
                _ctx.SetPrompt("CIRCLE — Çap (Diameter) değerini girin:");
                return true;
            }

            // Doğrudan "D100" veya "Ø100" yazarak tek adımda çap girme kolaylığı
            if ((trimmed.StartsWith("D", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("Ø", StringComparison.Ordinal)) &&
                trimmed.Length > 1 &&
                CommandInputParser.TryParseLengthMm(trimmed.Substring(1), out double directDiam) && directDiam > 1e-7)
            {
                CommitCircle(directDiam * 0.5);
                return true;
            }

            if (CommandInputParser.TryParseLengthMm(trimmed, out double val) && val > 1e-7)
            {
                double radius = _diameterMode ? val * 0.5 : val;
                CommitCircle(radius);
                return true;
            }

            if (CommandInputParser.TryParsePointOrDistance(trimmed, _center, _rawCursorWorld, false, out Point2D rimPt))
            {
                double dist = _center.Value.DistanceTo(rimPt);
                CommitCircle(_diameterMode ? dist * 0.5 : dist);
                return true;
            }

            _ctx.LogMessage("Geçersiz yarıçap/çap değeri.");
            return true;
        }

        private void CommitCircle(double radius)
        {
            if (!_center.HasValue || radius <= 1e-7) return;

            var circle = new CadCircle(_center.Value, radius);
            _ctx.Document.AddEntityWithUndo(circle, "Çember (Circle)");
            _center = null;
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!_center.HasValue) return;

            double dist = _center.Value.DistanceTo(_previewWorld);
            double radius = _diameterMode ? dist * 0.5 : dist;
            if (radius < 1e-7) return;

            var color = _ctx.Document.ResolvePreviewColor();
            var solidPaint = ToolPreviewHelper.GetSolidPaint(color);
            var dashPaint = ToolPreviewHelper.GetDashedPaint(color);

            SkiaCanvasRenderer.DrawWorldArc(canvas, camera, _center.Value, radius, 0.0, 360.0, solidPaint, forceFullCircle: true);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _center.Value, _previewWorld, dashPaint);

            string info = string.Format(
                CultureInfo.InvariantCulture,
                "R={0}  Ø={1} {2}",
                WorkspaceUnitSystem.FormatFixed(radius, 3, 2),
                WorkspaceUnitSystem.FormatFixed(radius * 2.0, 3, 2),
                WorkspaceUnitSystem.UnitSuffix);
            ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, info, _ctx.IsDynamicInputEnabled);
        }
    }
}
