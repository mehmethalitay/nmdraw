using System.Collections.Generic;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class ExplodeTool : IEditorTool
    {
        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;

        public string Name => "EXPLODE";
        public bool ShowPickbox => _selHelper == null || !_selHelper.IsBoxSelecting;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: EXPLODE");

            var pre = _ctx.Document.GetSelectedEntities();
            if (pre.Count > 0)
            {
                ExecuteExplode(pre);
            }
            else
            {
                _ctx.SetPrompt("EXPLODE — Patlatılacak Polyline / Ölçü nesnelerini seçin (Enter / Sağ Tık):");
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
                ExecuteExplode(_ctx.Document.GetSelectedEntities());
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
                ExecuteExplode(_ctx.Document.GetSelectedEntities());
                return true;
            }
            return false;
        }

        private void ExecuteExplode(List<CadEntity> selected)
        {
            var toRemove = new List<CadEntity>();
            var toAdd = new List<CadEntity>();

            foreach (var ent in selected)
            {
                var parts = EntityTransformService.ExplodeEntity(ent);
                if (parts.Count > 0)
                {
                    toRemove.Add(ent);
                    toAdd.AddRange(parts);
                }
            }

            if (toRemove.Count > 0)
            {
                _ctx.Document.ApplyBatchEditWithUndo(toRemove, toAdd, "Patlat (Explode)");
                _ctx.LogMessage(string.Format("{0} birleşik nesne {1} alt parçaya patlatıldı.", toRemove.Count, toAdd.Count));
            }
            else
            {
                _ctx.LogMessage("Patlatılabilir Polyline veya Dimension nesnesi seçilmedi.");
            }
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            _selHelper.RenderBoxPreview(canvas, camera);
        }
    }
}
