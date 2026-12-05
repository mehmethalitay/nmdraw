using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class TextExplodeTool : IEditorTool
    {
        private readonly TextExplodeService _explodeService = new TextExplodeService();
        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;

        public string Name => "TXTEXP";
        public bool ShowPickbox => _selHelper == null || !_selHelper.IsBoxSelecting;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: TXTEXP (Modify Text Explode)");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.OfType<CadText>().Any())
            {
                ExecuteTextExplode(preSelected);
            }
            else
            {
                _ctx.Document.ClearSelection();
                _ctx.SetPrompt("TXTEXP — Vektör kontura patlatılacak yazı (Text) nesnelerini seçin (Enter / Sağ Tık):");
            }
        }

        public void OnCancel() => _selHelper?.Reset();

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _selHelper.OnMouseMove(rawWorld);
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
            {
                ExecuteTextExplode(_ctx.Document.GetSelectedEntities());
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            _selHelper.OnMouseUp(screenPos, mouseButton);
        }

        public bool OnCommandInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                ExecuteTextExplode(_ctx.Document.GetSelectedEntities());
                return true;
            }
            return false;
        }

        private void ExecuteTextExplode(List<CadEntity> selected)
        {
            var texts = selected.OfType<CadText>().ToList();
            if (texts.Count == 0)
            {
                _ctx.LogMessage("Seçili yazı (TEXT) nesnesi bulunamadı.");
                _ctx.ReturnToDefaultTool();
                return;
            }

            var toRemove = new List<CadEntity>();
            var toAdd = new List<CadEntity>();

            foreach (var txt in texts)
            {
                var polys = _explodeService.ExplodeText(txt);
                if (polys.Count > 0)
                {
                    toRemove.Add(txt);
                    toAdd.AddRange(polys);
                }
            }

            if (toRemove.Count > 0)
            {
                _ctx.Document.ApplyBatchEditWithUndo(toRemove, toAdd, "Yazı Patlat (TXTEXP)");
                _ctx.LogMessage(string.Format(
                    "TXTEXP tamamlandı: {0} yazı nesnesi {1} kapalı kesim konturuna dönüştürüldü.",
                    toRemove.Count,
                    toAdd.Count));
            }
            else
            {
                _ctx.LogMessage("Yazı nesnesi vektör kontura dönüştürülemedi.");
            }

            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            _selHelper.RenderBoxPreview(canvas, camera);
        }
    }
}
