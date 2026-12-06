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
    public class LineTool : IEditorTool
    {
        private EditorContext _ctx;
        private readonly List<Point2D> _chainPoints = new List<Point2D>();
        private readonly Stack<CadLine> _createdSegments = new Stack<CadLine>();
        private Point2D _previewWorld;
        private Point2D _rawCursorWorld;
        private SKPoint _cursorScreen;

        public string Name => "LINE";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            return _chainPoints.Count > 0 ? _chainPoints : null;
        }

        public Point2D? GetDynamicBasePoint()
        {
            return _chainPoints.Count > 0 ? _chainPoints[_chainPoints.Count - 1] : (Point2D?)null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _chainPoints.Clear();
            _createdSegments.Clear();
            _ctx.Document.ClearSelection();
            _ctx.SetPrompt("LINE — İlk noktayı belirtin (veya X,Y girin):");
            _ctx.LogMessage("Komut: LINE");
        }

        public void OnCancel()
        {
            _chainPoints.Clear();
            _createdSegments.Clear();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursorWorld = rawWorld;
            _cursorScreen = screenPos;
            Point2D? basePt = _chainPoints.Count > 0 ? _chainPoints[_chainPoints.Count - 1] : (Point2D?)null;
            _previewWorld = _ctx.ApplyConstraint(basePt, snappedOrConstrainedWorld, hasSnap, rawWorld);
            if (_chainPoints.Count > 0)
                _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1) // Sağ tık komutu bitirir
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            Point2D? basePt = _chainPoints.Count > 0 ? _chainPoints[_chainPoints.Count - 1] : (Point2D?)null;
            Point2D pt = _ctx.ApplyConstraint(basePt, snappedOrConstrainedWorld, hasSnap, rawWorld);
            AddPoint(pt);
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
            if (string.Equals(trimmed, "C", StringComparison.OrdinalIgnoreCase) && _chainPoints.Count >= 3)
            {
                AddPoint(_chainPoints[0]);
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (string.Equals(trimmed, "U", StringComparison.OrdinalIgnoreCase) && _chainPoints.Count >= 2)
            {
                _chainPoints.RemoveAt(_chainPoints.Count - 1);
                if (_createdSegments.Count > 0)
                {
                    _createdSegments.Pop();
                    _ctx.Document.UndoRedo.Undo();
                }
                UpdateNextPrompt();
                _ctx.RequestRedraw();
                return true;
            }

            Point2D? basePt = _chainPoints.Count > 0 ? _chainPoints[_chainPoints.Count - 1] : (Point2D?)null;
            if (CommandInputParser.TryParsePointOrDistance(trimmed, basePt, _rawCursorWorld, _ctx.IsOrthoEnabled, out Point2D parsed))
            {
                AddPoint(parsed);
                return true;
            }

            _ctx.LogMessage("Geçersiz nokta/mesafe. Örn: 250 veya 100,200 veya @100<45");
            return true;
        }

        private void AddPoint(Point2D pt)
        {
            if (_chainPoints.Count > 0)
            {
                Point2D prev = _chainPoints[_chainPoints.Count - 1];
                if (prev.DistanceTo(pt) < 1e-7)
                    return;

                var line = new CadLine(prev, pt);
                _ctx.Document.AddEntityWithUndo(line, "Çizgi (Line)");
                _createdSegments.Push(line);
            }

            _chainPoints.Add(pt);
            _previewWorld = pt;
            UpdateNextPrompt();
            _ctx.RequestRedraw();
        }

        private void UpdateNextPrompt()
        {
            if (_chainPoints.Count >= 3)
                _ctx.SetPrompt("LINE — Sonraki nokta / mesafe [Kapat(C) / Geri(U) / Bitir(Enter)]:");
            else
                _ctx.SetPrompt("LINE — Sonraki nokta veya mesafe girin [Bitir(Enter)]:");
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_chainPoints.Count == 0) return;

            Point2D last = _chainPoints[_chainPoints.Count - 1];
            var paint = ToolPreviewHelper.GetDashedPaint(_ctx.Document.ResolvePreviewColor());
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, last, _previewWorld, paint);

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
