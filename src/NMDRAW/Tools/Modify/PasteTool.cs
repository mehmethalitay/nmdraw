using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class PasteTool : IEditorTool
    {
        private EditorContext _ctx;
        private Point2D _previewTarget;
        private Point2D _rawCursor;

        public string Name => "PASTE";
        public bool ShowPickbox => false;
        public IEnumerable<Point2D> GetExtraSnapPoints() => CadClipboard.HasItems ? new[] { CadClipboard.BasePoint } : null;
        public Point2D? GetDynamicBasePoint() => CadClipboard.HasItems ? CadClipboard.BasePoint : (Point2D?)null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            if (!CadClipboard.HasItems)
            {
                _ctx.LogMessage("Pano boş — önce Ctrl+C veya Ctrl+Shift+C ile nesne kopyalayın.");
                _ctx.ReturnToDefaultTool();
                return;
            }

            _ctx.Document.ClearSelection();
            _ctx.SetPrompt(string.Format("YAPIŞTIR ({0} nesne) — Yerleşim noktasını tıklayın veya X,Y girin [F8/Shift: Eksen Hizalı]:", CadClipboard.Count));
        }

        public void OnCancel() { }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _previewTarget = _ctx.ApplyConstraint(GetDynamicBasePoint(), snappedOrConstrainedWorld, hasSnap, rawWorld);
            _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton == 0)
            {
                Point2D target = _ctx.ApplyConstraint(GetDynamicBasePoint(), snappedOrConstrainedWorld, hasSnap, rawWorld);
                CommitPaste(target);
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D pt))
            {
                CommitPaste(pt);
                return true;
            }

            _ctx.LogMessage("Geçerli bir X,Y koordinatı girin (örn. 100,50).");
            return true;
        }

        private void CommitPaste(Point2D targetPt)
        {
            List<CadEntity> clones = CadClipboard.GetClonesAtTarget(targetPt);
            if (clones.Count > 0)
            {
                foreach (var c in clones) c.IsSelected = true;
                _ctx.Document.AddEntitiesWithUndo(clones, "Yapıştır (Paste)", applyActiveLayerColor: false);
                _ctx.Document.NotifySelectionChanged();
                _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "{0} nesne ({1:F3}, {2:F3}) konumuna yapıştırıldı.", clones.Count, targetPt.X, targetPt.Y));
            }
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!CadClipboard.HasItems) return;
            var ghosts = CadClipboard.GetClonesAtTarget(_previewTarget);
            ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);
        }
    }
}
