using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    /// <summary>
    /// AutoCAD 2026 tarzı modalsız, üst Array Ayar Çubuğu + tuval üzeri sürüklenebilir mavi ok tutamaçlı
    /// canlı etkileşimli Dikdörtgen (Rectangular) ve Dairesel (Polar) Array aracı.
    /// </summary>
    public class ArrayTool : IEditorTool
    {
        private enum Step { SelectEntities, InteractivePreview, PickPolarCenter }

        private enum DragHandleKind
        {
            None,
            ColSpacing,
            RowSpacing,
            ColCount,
            RowCount,
            PolarCenter
        }

        private static readonly SKPaint HandleFillPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x00, 0xA8, 0xFF),
            IsAntialias = true
        };

        private static readonly SKPaint HandleHotPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xFF, 0x45, 0x00),
            IsAntialias = true
        };

        private static readonly SKPaint HandleStrokePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = SKColors.White,
            IsAntialias = true
        };

        public bool IsPolar { get; set; } = false;
        public int Rows { get; set; } = 3;
        public int Columns { get; set; } = 3;
        public double RowSpacing { get; set; } = 100.0;
        public double ColSpacing { get; set; } = 100.0;

        public Point2D PolarCenter { get; set; } = Point2D.Zero;
        public int PolarCount { get; set; } = 6;
        public double PolarTotalAngle { get; set; } = 360.0;
        public bool RotatePolarItems { get; set; } = true;

        public Action<ArrayTool> OnAttachBar { get; set; }
        public Action OnDetachBar { get; set; }
        public Action OnParametersUpdatedByDrag { get; set; }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private Point2D _anchorWorld;
        private DragHandleKind _hoveredHandle = DragHandleKind.None;
        private DragHandleKind _draggingHandle = DragHandleKind.None;

        public string Name => "ARRAY";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _draggingHandle = DragHandleKind.None;
            _hoveredHandle = DragHandleKind.None;
            _ctx.LogMessage("Komut: AR (Canlı Etkileşimli Array)");

            var pre = _ctx.Document.GetSelectedEntities();
            if (pre.Count > 0)
            {
                _targets = pre;
                EnterInteractiveMode();
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectEntities;
                _ctx.SetPrompt("ARRAY — Çoğaltılacak nesneleri seçin (Enter / Sağ Tık):");
            }
        }

        public void OnCancel()
        {
            _draggingHandle = DragHandleKind.None;
            OnDetachBar?.Invoke();
            _selHelper?.Reset();
        }

        private void EnterInteractiveMode()
        {
            var bounds = BoundingBox2D.Empty;
            foreach (var t in _targets)
                bounds.Include(t.GetBounds());

            _anchorWorld = bounds.IsEmpty ? Point2D.Zero : bounds.Center;

            // İlk açılışta nesne boyutuna göre üst üste binmeyen temiz 3x3 aralık belirle
            ColSpacing = Math.Max(25.0, Math.Round(Math.Max(bounds.Width, 20.0) * 1.5, 1));
            RowSpacing = Math.Max(25.0, Math.Round(Math.Max(bounds.Height, 20.0) * 1.5, 1));
            Rows = 3;
            Columns = 3;
            PolarCenter = new Point2D(_anchorWorld.X - ColSpacing, _anchorWorld.Y);
            PolarCount = 6;
            PolarTotalAngle = 360.0;

            _step = Step.InteractivePreview;
            OnAttachBar?.Invoke(this);
            _ctx.SetPrompt("ARRAY (Canlı Önizleme) — Üst çubuktan veya mavi ok tutamaçlarından ayarlayın [Onayla: Enter | İptal: Esc]:");
            _ctx.RequestRedraw();
        }

        public void BeginPickPolarCenterMode()
        {
            if (_step != Step.InteractivePreview) return;
            IsPolar = true;
            _step = Step.PickPolarCenter;
            _ctx.SetPrompt("ARRAY (Polar) — Dairesel çoğaltma merkezini tuvalde tıklayın (OSNAP aktif):");
            _ctx.RequestRedraw();
        }

        public void CommitArrayAndFinish()
        {
            var copies = BuildPreviewClones();
            OnDetachBar?.Invoke();

            if (copies.Count > 0)
            {
                _ctx.Document.ClearSelection();
                _ctx.Document.AddEntitiesWithUndo(copies, IsPolar ? "Polar Array" : "Dikdörtgen Array", applyActiveLayerColor: false);
                _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Array tamamlandı: {0} yeni nesne eklendi.", copies.Count));
            }
            _ctx.ReturnToDefaultTool();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.OnMouseMove(rawWorld);
                return;
            }

            if (_step == Step.PickPolarCenter)
            {
                PolarCenter = snappedOrConstrainedWorld;
                OnParametersUpdatedByDrag?.Invoke();
                _ctx.RequestRedraw();
                return;
            }

            if (_step == Step.InteractivePreview)
            {
                if (_draggingHandle != DragHandleKind.None)
                {
                    Point2D pt = hasSnap ? snappedOrConstrainedWorld : rawWorld;
                    UpdateDraggedHandle(pt);
                    OnParametersUpdatedByDrag?.Invoke();
                    _ctx.RequestRedraw();
                    return;
                }

                var hit = HitTestHandles(screenPos);
                if (hit != _hoveredHandle)
                {
                    _hoveredHandle = hit;
                    _ctx.RequestRedraw();
                }
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectEntities)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    AdvanceSelection();
                return;
            }

            if (_step == Step.PickPolarCenter)
            {
                if (mouseButton == 0)
                {
                    PolarCenter = snappedOrConstrainedWorld;
                    _step = Step.InteractivePreview;
                    OnParametersUpdatedByDrag?.Invoke();
                    _ctx.SetPrompt("ARRAY (Polar) — Merkez güncellendi [Onayla: Enter | İptal: Esc]:");
                }
                else if (mouseButton == 1)
                {
                    _step = Step.InteractivePreview;
                }
                _ctx.RequestRedraw();
                return;
            }

            if (mouseButton == 1)
            {
                CommitArrayAndFinish();
                return;
            }

            if (mouseButton == 0 && _step == Step.InteractivePreview)
            {
                var hit = HitTestHandles(screenPos);
                if (hit != DragHandleKind.None)
                {
                    _draggingHandle = hit;
                    _hoveredHandle = hit;
                    _ctx.RequestRedraw();
                }
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.OnMouseUp(screenPos, mouseButton);
                return;
            }
            if (mouseButton == 0 && _draggingHandle != DragHandleKind.None)
            {
                _draggingHandle = DragHandleKind.None;
                _ctx.RequestRedraw();
            }
        }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.SelectEntities)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    AdvanceSelection();
                    return true;
                }
                return false;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                CommitArrayAndFinish();
                return true;
            }
            return true;
        }

        private void AdvanceSelection()
        {
            _targets = _ctx.Document.GetSelectedEntities();
            if (_targets.Count == 0)
            {
                _ctx.LogMessage("Hiçbir nesne seçilmedi.");
                _ctx.ReturnToDefaultTool();
                return;
            }
            EnterInteractiveMode();
        }

        private void UpdateDraggedHandle(Point2D worldPt)
        {
            switch (_draggingHandle)
            {
                case DragHandleKind.ColSpacing:
                {
                    double dx = worldPt.X - _anchorWorld.X;
                    if (Math.Abs(dx) >= 1.0)
                        ColSpacing = Math.Round(dx, 2);
                    break;
                }

                case DragHandleKind.RowSpacing:
                {
                    double dy = worldPt.Y - _anchorWorld.Y;
                    if (Math.Abs(dy) >= 1.0)
                        RowSpacing = Math.Round(dy, 2);
                    break;
                }

                case DragHandleKind.ColCount:
                {
                    if (Math.Abs(ColSpacing) > 1e-3)
                    {
                        int newCols = (int)Math.Round((worldPt.X - _anchorWorld.X) / ColSpacing) + 1;
                        Columns = Math.Max(1, Math.Min(50, newCols));
                    }
                    break;
                }

                case DragHandleKind.RowCount:
                {
                    if (Math.Abs(RowSpacing) > 1e-3)
                    {
                        int newRows = (int)Math.Round((worldPt.Y - _anchorWorld.Y) / RowSpacing) + 1;
                        Rows = Math.Max(1, Math.Min(50, newRows));
                    }
                    break;
                }

                case DragHandleKind.PolarCenter:
                    PolarCenter = worldPt;
                    break;
            }
        }

        private List<(DragHandleKind Kind, Point2D WorldPos)> GetHandlePositions()
        {
            var list = new List<(DragHandleKind, Point2D)>();
            if (IsPolar)
            {
                list.Add((DragHandleKind.PolarCenter, PolarCenter));
            }
            else
            {
                double extraPad = 18.0 / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
                double signX = ColSpacing >= 0 ? 1.0 : -1.0;
                double signY = RowSpacing >= 0 ? 1.0 : -1.0;

                list.Add((DragHandleKind.ColSpacing, new Point2D(_anchorWorld.X + ColSpacing, _anchorWorld.Y)));
                list.Add((DragHandleKind.RowSpacing, new Point2D(_anchorWorld.X, _anchorWorld.Y + RowSpacing)));
                list.Add((DragHandleKind.ColCount, new Point2D(_anchorWorld.X + Math.Max(1, Columns - 1) * ColSpacing + signX * extraPad, _anchorWorld.Y)));
                list.Add((DragHandleKind.RowCount, new Point2D(_anchorWorld.X, _anchorWorld.Y + Math.Max(1, Rows - 1) * RowSpacing + signY * extraPad)));
            }
            return list;
        }

        private DragHandleKind HitTestHandles(SKPoint screenPos)
        {
            var handles = GetHandlePositions();
            foreach (var h in handles)
            {
                _ctx.Camera.WorldToScreenDouble(h.WorldPos.X, h.WorldPos.Y, out double sx, out double sy);
                if (Math.Abs(sx - screenPos.X) <= 10.0 && Math.Abs(sy - screenPos.Y) <= 10.0)
                    return h.Kind;
            }
            return DragHandleKind.None;
        }

        public List<CadEntity> BuildPreviewClones()
        {
            var created = new List<CadEntity>();
            if (_targets.Count == 0) return created;

            if (!IsPolar)
            {
                int safeRows = Math.Max(1, Math.Min(60, Rows));
                int safeCols = Math.Max(1, Math.Min(60, Columns));
                for (int r = 0; r < safeRows; r++)
                {
                    for (int c = 0; c < safeCols; c++)
                    {
                        if (r == 0 && c == 0) continue;
                        double dx = c * ColSpacing;
                        double dy = r * RowSpacing;
                        foreach (var src in _targets)
                            created.Add(EntityTransformService.TranslateClone(src, dx, dy));
                    }
                }
            }
            else
            {
                int count = Math.Max(2, Math.Min(180, PolarCount));
                bool isFull = Math.Abs(Math.Abs(PolarTotalAngle) - 360.0) <= 1e-3;
                double stepAng = isFull ? (PolarTotalAngle / count) : (PolarTotalAngle / (count - 1));

                for (int i = 1; i < count; i++)
                {
                    double ang = stepAng * i;
                    foreach (var src in _targets)
                    {
                        if (RotatePolarItems)
                        {
                            created.Add(EntityTransformService.RotateClone(src, PolarCenter, ang));
                        }
                        else
                        {
                            Point2D bc = src.GetBounds().Center;
                            double rad = ang * Math.PI / 180.0;
                            double rx = bc.X - PolarCenter.X;
                            double ry = bc.Y - PolarCenter.Y;
                            Point2D rotC = new Point2D(
                                PolarCenter.X + rx * Math.Cos(rad) - ry * Math.Sin(rad),
                                PolarCenter.Y + rx * Math.Sin(rad) + ry * Math.Cos(rad));
                            created.Add(EntityTransformService.TranslateClone(src, rotC.X - bc.X, rotC.Y - bc.Y));
                        }
                    }
                }
            }

            return created;
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            var ghosts = BuildPreviewClones();
            ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

            // Sürüklenebilir mavi ok / merkez tutamaçlarını çiz
            var handles = GetHandlePositions();
            foreach (var h in handles)
            {
                camera.WorldToScreenDouble(h.WorldPos.X, h.WorldPos.Y, out double sx, out double sy);
                if (sx < -30 || sx > camera.ViewportWidth + 30 || sy < -30 || sy > camera.ViewportHeight + 30)
                    continue;

                bool isHot = (h.Kind == _draggingHandle) || (h.Kind == _hoveredHandle);
                var fill = isHot ? HandleHotPaint : HandleFillPaint;
                float fx = (float)sx;
                float fy = (float)sy;

                if (h.Kind == DragHandleKind.PolarCenter)
                {
                    canvas.DrawCircle(fx, fy, 6.5f, fill);
                    canvas.DrawCircle(fx, fy, 6.5f, HandleStrokePaint);
                    canvas.DrawLine(fx - 10f, fy, fx + 10f, fy, HandleStrokePaint);
                    canvas.DrawLine(fx, fy - 10f, fx, fy + 10f, HandleStrokePaint);
                }
                else if (h.Kind == DragHandleKind.ColSpacing || h.Kind == DragHandleKind.ColCount)
                {
                    float dir = ColSpacing >= 0 ? 1f : -1f;
                    DrawArrowTriangle(canvas, fx, fy, dir, 0f, h.Kind == DragHandleKind.ColCount ? 9.5f : 7.5f, fill);
                }
                else if (h.Kind == DragHandleKind.RowSpacing || h.Kind == DragHandleKind.RowCount)
                {
                    float dir = RowSpacing < 0 ? 1f : -1f; // ekran Y ekseni ters
                    DrawArrowTriangle(canvas, fx, fy, 0f, dir, h.Kind == DragHandleKind.RowCount ? 9.5f : 7.5f, fill);
                }
            }
        }

        private static void DrawArrowTriangle(SKCanvas canvas, float cx, float cy, float dx, float dy, float size, SKPaint fill)
        {
            float nx = -dy;
            float ny = dx;
            using (var path = new SKPath())
            {
                path.MoveTo(cx + dx * size, cy + dy * size);
                path.LineTo(cx - dx * size * 0.7f + nx * size * 0.7f, cy - dy * size * 0.7f + ny * size * 0.7f);
                path.LineTo(cx - dx * size * 0.7f - nx * size * 0.7f, cy - dy * size * 0.7f - ny * size * 0.7f);
                path.Close();
                canvas.DrawPath(path, fill);
                canvas.DrawPath(path, HandleStrokePaint);
            }
        }
    }
}
