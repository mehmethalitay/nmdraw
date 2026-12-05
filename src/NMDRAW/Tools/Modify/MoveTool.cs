using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class MoveTool : IEditorTool
    {
        private enum Step { SelectEntities, PickBasePoint, PickTargetPoint }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private Point2D _basePoint;
        private Point2D _previewTarget;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public string Name => "MOVE";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            return _step == Step.PickTargetPoint ? new[] { _basePoint } : null;
        }

        public Point2D? GetDynamicBasePoint()
        {
            return _step == Step.PickTargetPoint ? _basePoint : (Point2D?)null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: MOVE");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                _step = Step.PickBasePoint;
                _ctx.SetPrompt(string.Format("MOVE ({0} nesne) — Baz noktayı belirtin:", _targets.Count));
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectEntities;
                _ctx.SetPrompt("MOVE — Taşınacak nesneleri seçin (Tamamlamak için Enter / Sağ Tık):");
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

            if (_step == Step.PickTargetPoint)
            {
                _previewTarget = _ctx.ApplyConstraint(_basePoint, snappedOrConstrainedWorld, hasSnap, rawWorld);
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

            if (_step == Step.PickBasePoint)
            {
                _basePoint = snappedOrConstrainedWorld;
                _previewTarget = _basePoint;
                _step = Step.PickTargetPoint;
                _ctx.SetPrompt("MOVE — Hedef noktayı belirtin veya mesafe / X,Y girin:");
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickTargetPoint)
            {
                Point2D target = _ctx.ApplyConstraint(_basePoint, snappedOrConstrainedWorld, hasSnap, rawWorld);
                CommitMove(target);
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

            if (_step == Step.PickBasePoint)
            {
                if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D bp))
                {
                    _basePoint = bp;
                    _previewTarget = bp;
                    _step = Step.PickTargetPoint;
                    _ctx.SetPrompt("MOVE — Hedef noktayı belirtin veya mesafe / X,Y girin:");
                    _ctx.RequestRedraw();
                    return true;
                }
                _ctx.LogMessage("Geçersiz baz nokta koordinatı.");
                return true;
            }

            if (_step == Step.PickTargetPoint)
            {
                if (CommandInputParser.TryParsePointOrDistance(trimmed, _basePoint, _rawCursor, _ctx.IsOrthoEnabled, out Point2D tp))
                {
                    CommitMove(tp);
                    return true;
                }
                _ctx.LogMessage("Geçersiz hedef nokta veya mesafe.");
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
            _step = Step.PickBasePoint;
            _ctx.SetPrompt(string.Format("MOVE ({0} nesne) — Baz noktayı belirtin:", _targets.Count));
        }

        private void CommitMove(Point2D target)
        {
            double dx = target.X - _basePoint.X;
            double dy = target.Y - _basePoint.Y;
            if (Math.Abs(dx) <= 1e-8 && Math.Abs(dy) <= 1e-8)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }

            var moved = _targets.Select(e => EntityTransformService.TranslateClone(e, dx, dy)).ToList();
            _ctx.Document.ApplyBatchEditWithUndo(_targets, moved, "Taşı (Move)");
            _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "{0} nesne taşındı (ΔX={1:F3}, ΔY={2:F3}).", moved.Count, dx, dy));
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            if (_step != Step.PickTargetPoint || _targets.Count == 0)
                return;

            double dx = _previewTarget.X - _basePoint.X;
            double dy = _previewTarget.Y - _basePoint.Y;

            var ghosts = _targets.Select(t => EntityTransformService.TranslateClone(t, dx, dy));
            ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

            var dash = ToolPreviewHelper.GetDashedPaint(Core.CadColor.Yellow);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _basePoint, _previewTarget, dash);

            double dist = Math.Sqrt(dx * dx + dy * dy);
            string badge = string.Format(CultureInfo.InvariantCulture, "L={0:F3}  ΔX={1:F3}  ΔY={2:F3}", dist, dx, dy);
            ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge, _ctx.IsDynamicInputEnabled);
        }
    }
}
