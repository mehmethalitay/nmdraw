using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    /// <summary>
    /// Özellik Eşleştirme (Match Properties — MA): Kaynak nesnenin Katman, Renk ve Çizgi Tipini
    /// tıklanan veya kutu içine alınan hedef nesnelere anında kopyalar.
    /// </summary>
    public class MatchPropertiesTool : IEditorTool
    {
        private enum Step { PickSource, PaintTargets }

        private static readonly SKPaint BrushBadgeBg = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x1E, 0x1E, 0x1E, 0xE6),
            IsAntialias = true
        };

        private static readonly SKPaint BrushBadgeBorder = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(0xFB, 0xBF, 0x24),
            IsAntialias = true
        };

        private static readonly SKPaint BrushTextPaint = new SKPaint
        {
            Color = new SKColor(0xFB, 0xBF, 0x24),
            TextSize = 11.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        private EditorContext _ctx;
        private Step _step;
        private string _srcLayer;
        private CadColor _srcColor;
        private string _srcLineType;
        private SKPoint _cursorScreen;

        private bool _isBoxDragging;
        private Point2D _boxStartWorld;
        private Point2D _boxCurrentWorld;
        private SKPoint _boxStartScreen;

        public string Name => "MATCHPROP";
        public bool ShowPickbox => !_isBoxDragging;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _isBoxDragging = false;
            _ctx.LogMessage("Komut: MA (Match Properties)");

            var pre = _ctx.Document.GetSelectedEntities();
            if (pre.Count == 1)
            {
                CaptureSource(pre[0]);
            }
            else
            {
                _ctx.Document.ClearSelection();
                _step = Step.PickSource;
                _ctx.SetPrompt("MATCHPROP (MA) — Özellikleri kopyalanacak kaynak nesneyi tıklayın:");
            }
        }

        private void CaptureSource(CadEntity src)
        {
            _srcLayer = src.Layer;
            _srcColor = src.Color;
            _srcLineType = src.LineType ?? "Continuous";
            _step = Step.PaintTargets;
            _ctx.SetPrompt(string.Format("MATCHPROP [{0} | {1}] — Hedef nesnelere tıklayın veya kutu çizin [Bitir: Enter/Esc]:", _srcLayer, _srcColor.Name));
        }

        public void OnCancel() => _isBoxDragging = false;

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _cursorScreen = screenPos;
            if (_isBoxDragging)
            {
                _boxCurrentWorld = rawWorld;
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            double pickTol = 7.5 / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hit = _ctx.Document.FindEntityAt(rawWorld, pickTol);

            if (_step == Step.PickSource)
            {
                if (hit != null)
                {
                    CaptureSource(hit);
                    _ctx.RequestRedraw();
                }
                return;
            }

            if (_isBoxDragging)
            {
                ApplyToBox(rawWorld, screenPos);
                return;
            }

            if (hit != null)
            {
                ApplyPropertiesToEntities(new List<CadEntity> { hit });
                return;
            }

            _isBoxDragging = true;
            _boxStartWorld = rawWorld;
            _boxCurrentWorld = rawWorld;
            _boxStartScreen = screenPos;
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (mouseButton == 0 && _isBoxDragging)
            {
                float drag = Math.Abs(screenPos.X - _boxStartScreen.X) + Math.Abs(screenPos.Y - _boxStartScreen.Y);
                if (drag > 6f)
                {
                    ApplyToBox(_ctx.Camera.ScreenToWorld(screenPos), screenPos);
                }
            }
        }

        private void ApplyToBox(Point2D endWorld, SKPoint endScreen)
        {
            _isBoxDragging = false;
            bool crossing = endScreen.X < _boxStartScreen.X;
            var box = new BoundingBox2D(_boxStartWorld, endWorld);
            var targets = _ctx.Document.Entities.Where(e => e.HitTestWindow(box, crossing)).ToList();
            if (targets.Count > 0)
                ApplyPropertiesToEntities(targets);
            _ctx.RequestRedraw();
        }

        private void ApplyPropertiesToEntities(List<CadEntity> targets)
        {
            var oldStates = targets.Select(t => (t.Layer, t.Color, t.LineType)).ToList();
            string targetLayer = _srcLayer;
            CadColor targetColor = _srcColor;
            string targetLt = _srcLineType;

            _ctx.Document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                "Özellik Eşleştir (MatchProp)",
                () =>
                {
                    foreach (var t in targets)
                    {
                        t.Layer = targetLayer;
                        t.Color = targetColor;
                        t.LineType = targetLt;
                    }
                },
                () =>
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        targets[i].Layer = oldStates[i].Layer;
                        targets[i].Color = oldStates[i].Color;
                        targets[i].LineType = oldStates[i].LineType;
                    }
                }));

            _ctx.RequestRedraw();
        }

        public bool OnCommandInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }
            return false;
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step != Step.PaintTargets) return;

            float x = _cursorScreen.X + 14f;
            float y = _cursorScreen.Y - 26f;
            string tag = "🖌 MA: " + _srcLayer;
            float tw = BrushTextPaint.MeasureText(tag);
            var r = new SKRect(x, y, x + tw + 12f, y + 20f);
            canvas.DrawRoundRect(r, 3f, 3f, BrushBadgeBg);
            canvas.DrawRoundRect(r, 3f, 3f, BrushBadgeBorder);
            canvas.DrawText(tag, x + 6f, y + 14f, BrushTextPaint);

            if (_isBoxDragging)
            {
                SKPoint s1 = camera.WorldToScreen(_boxStartWorld);
                SKPoint s2 = camera.WorldToScreen(_boxCurrentWorld);
                var boxRect = new SKRect(Math.Min(s1.X, s2.X), Math.Min(s1.Y, s2.Y), Math.Max(s1.X, s2.X), Math.Max(s1.Y, s2.Y));
                canvas.DrawRect(boxRect, BrushBadgeBorder);
            }
        }
    }
}
