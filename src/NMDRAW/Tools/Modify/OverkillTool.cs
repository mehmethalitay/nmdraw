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
    public class OverkillTool : IEditorTool
    {
        private enum Step { SelectOrAll, EnterTolerance }

        private static double _lastTolerance = OverkillEngine.DefaultTolerance;

        private readonly OverkillEngine _engine = new OverkillEngine();
        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();

        public string Name => "OVERKILL";
        public bool ShowPickbox => _step == Step.SelectOrAll && (_selHelper == null || !_selHelper.IsBoxSelecting);
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: OVERKILL");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                _step = Step.EnterTolerance;
                PromptTolerance(isAll: false);
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectOrAll;
                _ctx.SetPrompt("OVERKILL — Nesneleri seçin veya <Tüm Çizim> için Enter / Sağ Tık:");
            }
        }

        public void OnCancel()
        {
            _targets.Clear();
            _selHelper?.Reset();
        }

        private void PromptTolerance(bool isAll)
        {
            string scope = isAll ? "Tüm Çizim" : (_targets.Count + " seçili nesne");
            _ctx.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "OVERKILL ({0}) — Tolerans değerini girin (mm) <{1:F3}>:",
                scope,
                _lastTolerance));
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            if (_step == Step.SelectOrAll)
                _selHelper.OnMouseMove(rawWorld);
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectOrAll)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    AdvanceToTolerance();
                return;
            }

            if (_step == Step.EnterTolerance && mouseButton == 1)
            {
                RunOverkill(_lastTolerance);
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (_step == Step.SelectOrAll)
                _selHelper.OnMouseUp(screenPos, mouseButton);
        }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.SelectOrAll)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    AdvanceToTolerance();
                    return true;
                }
                return false;
            }

            if (_step == Step.EnterTolerance)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    RunOverkill(_lastTolerance);
                    return true;
                }

                if (CommandInputParser.TryParseDouble(trimmed, out double tol) && tol >= 0.0)
                {
                    _lastTolerance = Math.Max(1e-6, tol);
                    RunOverkill(_lastTolerance);
                    return true;
                }

                _ctx.LogMessage("Geçersiz tolerans. Örn: 0.01 veya 0.05");
                return true;
            }

            return false;
        }

        private void AdvanceToTolerance()
        {
            var sel = _ctx.Document.GetSelectedEntities();
            bool useAll = sel.Count == 0;
            _targets = useAll ? _ctx.Document.Entities.ToList() : sel;

            if (_targets.Count == 0)
            {
                _ctx.LogMessage("Çizimde temizlenecek nesne yok.");
                _ctx.ReturnToDefaultTool();
                return;
            }

            _step = Step.EnterTolerance;
            PromptTolerance(useAll);
        }

        private void RunOverkill(double tolerance)
        {
            var res = _engine.Execute(_targets, tolerance);
            if (res.RemovedEntities.Count > 0 || res.AddedEntities.Count > 0)
            {
                _ctx.Document.ClearSelection();
                _ctx.Document.ApplyBatchEditWithUndo(res.RemovedEntities, res.AddedEntities, "Çakışan Çizgileri Temizle (Overkill)");
                _ctx.LogMessage(string.Format(
                    CultureInfo.InvariantCulture,
                    "Overkill tamamlandı: {0} çakışan nesne temizlendi.",
                    res.CleanedCount));
            }
            else
            {
                _ctx.Document.ClearSelection();
                _ctx.LogMessage("Overkill tamamlandı: 0 çakışan nesne temizlendi (çizim zaten temiz).");
            }

            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectOrAll)
                _selHelper.RenderBoxPreview(canvas, camera);
        }
    }
}
