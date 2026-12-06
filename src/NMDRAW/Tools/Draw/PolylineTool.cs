using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Draw
{
    public class PolylineTool : IEditorTool
    {
        private EditorContext _ctx;
        private readonly List<PolylineVertex> _vertices = new List<PolylineVertex>();
        private Point2D _previewWorld;
        private Point2D _rawCursorWorld;
        private SKPoint _cursorScreen;

        public string Name => "PLINE";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            return _vertices.Select(v => v.Position);
        }

        public Point2D? GetDynamicBasePoint()
        {
            return _vertices.Count > 0 ? _vertices[_vertices.Count - 1].Position : (Point2D?)null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _vertices.Clear();
            _ctx.Document.ClearSelection();
            _ctx.SetPrompt("PLINE — Başlangıç noktasını belirtin:");
            _ctx.LogMessage("Komut: PLINE");
        }

        public void OnCancel()
        {
            _vertices.Clear();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursorWorld = rawWorld;
            _cursorScreen = screenPos;
            Point2D? basePt = _vertices.Count > 0 ? _vertices[_vertices.Count - 1].Position : (Point2D?)null;
            _previewWorld = _ctx.ApplyConstraint(basePt, snappedOrConstrainedWorld, hasSnap, rawWorld);
            if (_vertices.Count > 0)
                _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                CommitPolyline(close: false);
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            Point2D? basePt = _vertices.Count > 0 ? _vertices[_vertices.Count - 1].Position : (Point2D?)null;
            Point2D pt = _ctx.ApplyConstraint(basePt, snappedOrConstrainedWorld, hasSnap, rawWorld);
            AddVertex(pt);
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                CommitPolyline(close: false);
                _ctx.ReturnToDefaultTool();
                return true;
            }

            string trimmed = input.Trim();
            if (string.Equals(trimmed, "C", StringComparison.OrdinalIgnoreCase) && _vertices.Count >= 3)
            {
                CommitPolyline(close: true);
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (string.Equals(trimmed, "U", StringComparison.OrdinalIgnoreCase) && _vertices.Count > 0)
            {
                _vertices.RemoveAt(_vertices.Count - 1);
                UpdatePrompt();
                _ctx.RequestRedraw();
                return true;
            }

            Point2D? basePt = _vertices.Count > 0 ? _vertices[_vertices.Count - 1].Position : (Point2D?)null;
            if (CommandInputParser.TryParsePointOrDistance(trimmed, basePt, _rawCursorWorld, _ctx.IsOrthoEnabled, out Point2D parsed))
            {
                AddVertex(parsed);
                return true;
            }

            _ctx.LogMessage("Geçersiz girdi. Örn: 200, 100,150, C (Kapat) veya U (Geri).");
            return true;
        }

        private void AddVertex(Point2D pt)
        {
            if (_vertices.Count >= 3 && pt.DistanceTo(_vertices[0].Position) < 1e-7)
            {
                // Başlangıç noktasına yakalandıysa konturu kapalı polyline olarak tamamla
                CommitPolyline(close: true);
                _ctx.LogMessage("Polyline kapalı kontur olarak tamamlandı.");
                _ctx.ReturnToDefaultTool();
                return;
            }

            if (_vertices.Count > 0 && pt.DistanceTo(_vertices[_vertices.Count - 1].Position) < 1e-7)
                return;

            _vertices.Add(new PolylineVertex(pt, 0.0));
            _previewWorld = pt;
            UpdatePrompt();
            _ctx.RequestRedraw();
        }

        private void CommitPolyline(bool close)
        {
            if (_vertices.Count < 2)
            {
                _vertices.Clear();
                return;
            }

            var poly = new CadPolyline(_vertices, close);
            _ctx.Document.AddEntityWithUndo(poly, "Polyline");
            _vertices.Clear();
        }

        private void UpdatePrompt()
        {
            if (_vertices.Count == 0)
                _ctx.SetPrompt("PLINE — Başlangıç noktasını belirtin:");
            else if (_vertices.Count < 3)
                _ctx.SetPrompt("PLINE — Sonraki nokta / mesafe [Geri(U) / Bitir(Enter)]:");
            else
                _ctx.SetPrompt("PLINE — Sonraki nokta / mesafe [Kapat(C) / Geri(U) / Bitir(Enter)]:");
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_vertices.Count == 0) return;

            var color = _ctx.Document.ResolvePreviewColor();
            var solidPaint = ToolPreviewHelper.GetSolidPaint(color);
            var dashPaint = ToolPreviewHelper.GetDashedPaint(color);

            for (int i = 0; i < _vertices.Count - 1; i++)
            {
                SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _vertices[i].Position, _vertices[i + 1].Position, solidPaint);
            }

            Point2D last = _vertices[_vertices.Count - 1].Position;
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, last, _previewWorld, dashPaint);

            double len = last.DistanceTo(_previewWorld);
            double ang = last.AngleToDegrees(_previewWorld);
            string info = string.Format(
                CultureInfo.InvariantCulture,
                "L={0} {1}  ∠{2:F1}°",
                WorkspaceUnitSystem.FormatFixed(len, 3, 2),
                WorkspaceUnitSystem.UnitSuffix,
                ang);
            ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, info, _ctx.IsDynamicInputEnabled);
        }
    }
}
