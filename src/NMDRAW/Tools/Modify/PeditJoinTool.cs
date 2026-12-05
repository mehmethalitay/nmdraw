using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class PeditJoinTool : IEditorTool
    {
        private enum Step { SelectEntities, EnterTolerance }

        private static double _lastTolerance = PeditJoinService.DefaultJoinTolerance;

        private readonly PeditJoinService _joinService = new PeditJoinService();
        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();

        public string Name => "PEDIT";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: PE (Pedit Join)");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                _step = Step.EnterTolerance;
                PromptTolerance();
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectEntities;
                _ctx.SetPrompt("PE (Join) — Birleştirilecek çizgi/yay/polyline nesnelerini seçin (Enter / Sağ Tık):");
            }
        }

        public void OnCancel()
        {
            _targets.Clear();
            _selHelper?.Reset();
        }

        private void PromptTolerance()
        {
            _ctx.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "PE ({0} nesne) — Birleştirme toleransı girin (mm) <{1:0.####}>:",
                _targets.Count,
                _lastTolerance));
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
                _selHelper.OnMouseMove(rawWorld);
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    AdvanceFromSelection();
                return;
            }

            if (_step == Step.EnterTolerance && mouseButton == 1)
            {
                ExecuteJoin(_lastTolerance);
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
                    AdvanceFromSelection();
                    return true;
                }
                return false;
            }

            if (_step == Step.EnterTolerance)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    ExecuteJoin(_lastTolerance);
                    return true;
                }

                if (CommandInputParser.TryParseDouble(trimmed, out double tol) && tol >= 0.0)
                {
                    _lastTolerance = Math.Max(1e-6, tol);
                    ExecuteJoin(_lastTolerance);
                    return true;
                }

                _ctx.LogMessage("Geçersiz tolerans değeri. Örn: 0.01 veya 0.05");
                return true;
            }

            return false;
        }

        private void AdvanceFromSelection()
        {
            _targets = _ctx.Document.GetSelectedEntities();
            if (_targets.Count == 0)
            {
                _ctx.LogMessage("Hiçbir nesne seçilmedi.");
                _ctx.ReturnToDefaultTool();
                return;
            }
            _step = Step.EnterTolerance;
            PromptTolerance();
        }

        private void ExecuteJoin(double tolerance)
        {
            var res = _joinService.JoinEntities(_targets, tolerance);
            if (res.CreatedPolylines.Count > 0)
            {
                _ctx.Document.ApplyBatchEditWithUndo(res.RemovedEntities, res.CreatedPolylines, "Kontur Birleştir (Pedit Join)");
                _ctx.LogMessage(string.Format(
                    CultureInfo.InvariantCulture,
                    "Pedit Join tamamlandı: {0} parça -> {1} Polyline ({2} kapalı kontur, tolerans={3:0.####} mm).",
                    res.JoinedEntityCount,
                    res.CreatedPolylines.Count,
                    res.ClosedContourCount,
                    tolerance));
            }
            else
            {
                _ctx.LogMessage(string.Format(
                    CultureInfo.InvariantCulture,
                    "Belirtilen tolerans ({0:0.####} mm) içinde uç uca birleşebilen açık çizgi/yay bulunamadı.",
                    tolerance));
            }

            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
                _selHelper.RenderBoxPreview(canvas, camera);
        }
    }
}
