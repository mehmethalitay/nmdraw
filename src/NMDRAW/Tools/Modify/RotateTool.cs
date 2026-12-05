using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class RotateTool : IEditorTool
    {
        private enum Step { SelectEntities, PickCenter, PickAngle }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private Point2D _center;
        private double _previewAngleDeg;
        private Point2D _previewCursor;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public string Name => "ROTATE";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);

        /// <summary>Açı seçimi adımında Ortho/Polar/Otrack/OSNAP kilitlerini devre dışı bırakarak 360° sonsuz serbest dönüş sağlar.</summary>
        public bool IsFreeAngleStep => _step == Step.PickAngle;

        public IEnumerable<Point2D> GetExtraSnapPoints() => null;

        public Point2D? GetDynamicBasePoint()
        {
            return _step == Step.PickAngle ? _center : (Point2D?)null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: ROTATE");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                _step = Step.PickCenter;
                _ctx.SetPrompt(string.Format("ROTATE ({0} nesne) — Döndürme merkezini belirtin:", _targets.Count));
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectEntities;
                _ctx.SetPrompt("ROTATE — Döndürülecek nesneleri seçin (Enter / Sağ Tık):");
            }
        }

        public void OnCancel()
        {
            _targets.Clear();
            _selHelper?.Reset();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _cursorScreen = screenPos;

            if (_step == Step.SelectEntities)
            {
                _selHelper.OnMouseMove(rawWorld);
                return;
            }

            if (_step == Step.PickAngle)
            {
                // F8 (Ortho) veya Shift aktifse anlık olarak 0°/90°/180°/270° eksenlerine kilitle; kapalıysa 360° serbest döndür!
                bool orthoLock = _ctx != null && _ctx.IsEffectiveOrtho;
                Point2D target = hasSnap
                    ? snappedOrConstrainedWorld
                    : (orthoLock ? GeometryMath.ApplyOrtho(_center, rawWorld) : rawWorld);

                _previewCursor = target;
                if (_center.DistanceTo(target) > 1e-6)
                    _previewAngleDeg = _center.AngleToDegrees(target);

                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    TryAdvanceFromSelection();
                return;
            }

            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            if (_step == Step.PickCenter)
            {
                _center = snappedOrConstrainedWorld;
                _previewCursor = _center;
                _previewAngleDeg = 0.0;
                _step = Step.PickAngle;
                _ctx.SetPrompt("ROTATE — Çevirip tıklayın veya açı girin [F8 / Shift: Anlık 90° Eksen Kilidi]:");
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickAngle)
            {
                bool orthoLock = (_ctx != null && _ctx.IsOrthoEnabled) ^ isShiftDown;
                Point2D target = hasSnap
                    ? snappedOrConstrainedWorld
                    : (orthoLock ? GeometryMath.ApplyOrtho(_center, rawWorld) : rawWorld);

                if (_center.DistanceTo(target) > 1e-6)
                {
                    CommitRotate(_center.AngleToDegrees(target));
                }
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (_step == Step.SelectEntities)
                _selHelper.OnMouseUp(screenPos, mouseButton);
        }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.SelectEntities)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    TryAdvanceFromSelection();
                    return true;
                }
                return false;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (_step == Step.PickCenter)
            {
                if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D cp))
                {
                    _center = cp;
                    _previewCursor = cp;
                    _previewAngleDeg = 0.0;
                    _step = Step.PickAngle;
                    _ctx.SetPrompt("ROTATE — Çevirip tıklayın veya açı girin [F8 / Shift: Anlık 90° Eksen Kilidi]:");
                    _ctx.RequestRedraw();
                    return true;
                }
                _ctx.LogMessage("Geçersiz merkez nokta.");
                return true;
            }

            if (_step == Step.PickAngle)
            {
                string cleanAng = trimmed.StartsWith("<", StringComparison.Ordinal) ? trimmed.Substring(1).Trim() : trimmed;
                if (CommandInputParser.TryParseDouble(cleanAng, out double angleDeg))
                {
                    CommitRotate(angleDeg);
                    return true;
                }
                if (CommandInputParser.TryParsePointOrDistance(trimmed, _center, _rawCursor, false, out Point2D pt) &&
                    _center.DistanceTo(pt) > 1e-6)
                {
                    CommitRotate(_center.AngleToDegrees(pt));
                    return true;
                }
                _ctx.LogMessage("Geçersiz açı değeri. Örn: 37.5, 45 veya -90");
                return true;
            }

            return false;
        }

        private void TryAdvanceFromSelection()
        {
            _targets = _ctx.Document.GetSelectedEntities();
            if (_targets.Count == 0)
            {
                _ctx.LogMessage("Hiçbir nesne seçilmedi.");
                _ctx.ReturnToDefaultTool();
                return;
            }
            _step = Step.PickCenter;
            _ctx.SetPrompt(string.Format("ROTATE ({0} nesne) — Döndürme merkezini belirtin:", _targets.Count));
        }

        private void CommitRotate(double angleDeg)
        {
            if (Math.Abs(angleDeg % 360.0) <= 1e-6)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }

            var rotated = _targets.Select(e => EntityTransformService.RotateClone(e, _center, angleDeg)).ToList();
            _ctx.Document.ApplyBatchEditWithUndo(_targets, rotated, "Döndür (Rotate)");
            _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "{0} nesne {1:F2}° döndürüldü.", rotated.Count, angleDeg));
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            if (_step != Step.PickAngle || _targets.Count == 0)
                return;

            var ghosts = _targets.Select(t => EntityTransformService.RotateClone(t, _center, _previewAngleDeg));
            ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

            var dash = ToolPreviewHelper.GetDashedPaint(Core.CadColor.Yellow);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _center, _previewCursor, dash);

            // Merkez etrafında görsel dönüş dairesi
            SKPoint cScreen = camera.WorldToScreen(_center);
            using (var ringPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.1f,
                Color = new SKColor(0xFA, 0xCC, 0x15, 0x70),
                IsAntialias = true
            })
            {
                canvas.DrawCircle(cScreen.X, cScreen.Y, 22f, ringPaint);
            }

            string badge = string.Format(CultureInfo.InvariantCulture, "∠ {0:F2}°", _previewAngleDeg);
            ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge, _ctx.IsDynamicInputEnabled);
        }
    }
}
