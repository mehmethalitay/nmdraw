using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class CopyWithBasePointTool : IEditorTool
    {
        private enum Step { SelectEntities, PickBasePoint }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private Point2D _rawCursor;

        public string Name => "COPYBASE";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: COPYBASE (Ctrl+Shift+C — Baz Noktalı Kopyala)");

            var pre = _ctx.Document.GetSelectedEntities();
            if (pre.Count > 0)
            {
                _targets = pre;
                _step = Step.PickBasePoint;
                _ctx.SetPrompt(string.Format("BAZ NOKTALI KOPYALA ({0} nesne) — OSNAP ile baz noktayı tıklayın:", _targets.Count));
            }
            else
            {
                _step = Step.SelectEntities;
                _ctx.SetPrompt("BAZ NOKTALI KOPYALA — Nesneleri seçin (Enter / Sağ Tık):");
            }
        }

        public void OnCancel() => _selHelper?.Reset();

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            if (_step == Step.SelectEntities)
                _selHelper.OnMouseMove(rawWorld);
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    AdvanceSelection();
                return;
            }

            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton == 0 && _step == Step.PickBasePoint)
            {
                FinishCopyBase(snappedOrConstrainedWorld);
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
            if (_step == Step.SelectEntities && string.IsNullOrEmpty(trimmed))
            {
                AdvanceSelection();
                return true;
            }
            if (_step == Step.PickBasePoint && CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D bp))
            {
                FinishCopyBase(bp);
                return true;
            }
            return false;
        }

        private void AdvanceSelection()
        {
            _targets = _ctx.Document.GetSelectedEntities();
            if (_targets.Count == 0)
            {
                _ctx.LogMessage("Kopyalanacak nesne seçilmedi.");
                _ctx.ReturnToDefaultTool();
                return;
            }
            _step = Step.PickBasePoint;
            _ctx.SetPrompt(string.Format("BAZ NOKTALI KOPYALA ({0} nesne) — Baz noktayı tıklayın:", _targets.Count));
        }

        private void FinishCopyBase(Point2D basePoint)
        {
            int count = CadClipboard.Copy(_targets, basePoint);
            _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Panoya {0} nesne baz noktası ({1:F3}, {2:F3}) ile kopyalandı.", count, basePoint.X, basePoint.Y));
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
                _selHelper.RenderBoxPreview(canvas, camera);
        }
    }
}
