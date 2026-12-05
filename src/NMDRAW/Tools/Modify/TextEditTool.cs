using System;
using System.Collections.Generic;
using System.Linq;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    /// <summary>
    /// Metin Düzenleme Aracı (ED / DDEDIT): Seçili veya tıklanan CadText nesnesini sağ panelde anında düzenlemeye açar.
    /// </summary>
    public class TextEditTool : IEditorTool
    {
        private EditorContext _ctx;
        public Action<CadText> OpenTextInPropertiesEditor { get; set; }

        public string Name => "DDEDIT";
        public bool ShowPickbox => true;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _ctx.LogMessage("Komut: ED (Metin Düzenle)");

            var preText = _ctx.Document.GetSelectedEntities().OfType<CadText>().FirstOrDefault();
            if (preText != null)
            {
                _ctx.Document.ClearSelection();
                preText.IsSelected = true;
                _ctx.Document.NotifySelectionChanged();
                _ctx.ReturnToDefaultTool();
                OpenTextInPropertiesEditor?.Invoke(preText);
                return;
            }

            _ctx.Document.ClearSelection();
            _ctx.SetPrompt("ED (DDEDIT) — Düzenlenecek metin (Text) nesnesine tıklayın:");
        }

        public void OnCancel() { }
        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap) { }
        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            double pickTol = SelectionTool.PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hit = _ctx.Document.FindAllEntitiesAt(rawWorld, pickTol).OfType<CadText>().FirstOrDefault();
            if (hit != null)
            {
                _ctx.Document.ClearSelection();
                hit.IsSelected = true;
                _ctx.Document.NotifySelectionChanged();
                _ctx.ReturnToDefaultTool();
                OpenTextInPropertiesEditor?.Invoke(hit);
            }
            else
            {
                _ctx.LogMessage("Tıklanan konumda düzenlenebilir bir metin (TEXT) bulunamadı.");
            }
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

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera) { }
    }
}
