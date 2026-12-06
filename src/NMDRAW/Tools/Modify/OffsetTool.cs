using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class OffsetTool : IEditorTool
    {
        private enum Step { EnterDistance, SelectEntity, PickSide }

        public static double DefaultDistance
        {
            get => _lastDistance;
            set { if (value > 1e-6) _lastDistance = value; }
        }

        private static double _lastDistance = 10.0;

        private readonly ClipperOffsetService _offsetService = new ClipperOffsetService();
        private EditorContext _ctx;
        private Step _step;
        private CadEntity _sourceEntity;
        private List<CadEntity> _previewEntities;
        private SKPoint _cursorScreen;

        public string Name => "OFFSET";
        public bool ShowPickbox => _step == Step.SelectEntity;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _sourceEntity = null;
            _previewEntities = null;
            _ctx.Document.ClearSelection();
            _step = Step.EnterDistance;
            _ctx.LogMessage("Komut: OFFSET");
            _ctx.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "OFFSET — Öteleme mesafesini girin ({1}) <{0}>:",
                WorkspaceUnitSystem.FormatCompact(_lastDistance),
                WorkspaceUnitSystem.UnitSuffix));
        }

        public void OnCancel()
        {
            _sourceEntity = null;
            _previewEntities = null;
            _ctx?.Document?.ClearSelection();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _cursorScreen = screenPos;
            if (_step == Step.PickSide && _sourceEntity != null)
            {
                _previewEntities = _offsetService.OffsetEntity(_sourceEntity, _lastDistance, rawWorld);
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.Document.ClearSelection();
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            if (_step == Step.SelectEntity)
            {
                double pickTol = 7.0 / Math.Max(_ctx.Camera.Zoom, 1e-6);
                var hit = _ctx.Document.FindEntityAt(rawWorld, pickTol);
                if (hit is CadLine || hit is CadPolyline || hit is CadCircle || hit is CadArc)
                {
                    _ctx.Document.ClearSelection();
                    hit.IsSelected = true;
                    _ctx.Document.NotifySelectionChanged();
                    _sourceEntity = hit;
                    _previewEntities = _offsetService.OffsetEntity(_sourceEntity, _lastDistance, rawWorld);
                    _step = Step.PickSide;
                    _ctx.SetPrompt("OFFSET — Ötelenecek tarafı (içeri/dışarı) tıklayın:");
                    _ctx.RequestRedraw();
                }
                else if (hit != null)
                {
                    _ctx.LogMessage("Bu nesne tipi ötelenecek geometrik kontur değil (Line, Polyline, Circle, Arc seçin).");
                }
            }
            else if (_step == Step.PickSide && _sourceEntity != null)
            {
                var created = _offsetService.OffsetEntity(_sourceEntity, _lastDistance, rawWorld);
                if (created.Count > 0)
                {
                    _ctx.Document.ClearSelection();
                    _ctx.Document.AddEntitiesWithUndo(created, "Ötele (Offset)", applyActiveLayerColor: false);
                    _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "Nesne {0} ötelendi.", WorkspaceUnitSystem.FormatWithUnit(_lastDistance, 2, 2)));
                }
                else
                {
                    _ctx.LogMessage("Bu yönde geçerli öteleme oluşturulamadı (yarıçap mesafeden küçük olabilir).");
                    _ctx.Document.ClearSelection();
                }

                // Ardışık ötelemeye devam et
                _sourceEntity = null;
                _previewEntities = null;
                _step = Step.SelectEntity;
                _ctx.SetPrompt(string.Format(
                    CultureInfo.InvariantCulture,
                    "OFFSET (Mesafe={0}) — Ötelenecek nesneyi seçin [Çıkış: Enter/Esc]:",
                    WorkspaceUnitSystem.FormatWithUnit(_lastDistance, 2, 2)));
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.EnterDistance)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    AdvanceToSelectEntity();
                    return true;
                }

                if (CommandInputParser.TryParseLengthMm(trimmed, out double d) && d > 1e-6)
                {
                    _lastDistance = d;
                    AdvanceToSelectEntity();
                    return true;
                }

                _ctx.LogMessage("Geçersiz mesafe. Pozitif bir sayı girin (örn. 10 veya 2.5).");
                return true;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.Document.ClearSelection();
                _ctx.ReturnToDefaultTool();
                return true;
            }

            // Seçim aşamasında doğrudan yeni mesafe girilmesine de izin ver
            if (_step == Step.SelectEntity && CommandInputParser.TryParseLengthMm(trimmed, out double newDist) && newDist > 1e-6)
            {
                _lastDistance = newDist;
                AdvanceToSelectEntity();
                return true;
            }

            return false;
        }

        private void AdvanceToSelectEntity()
        {
            _step = Step.SelectEntity;
            _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "OFFSET (Mesafe={0:F2}) — Ötelenecek nesneyi seçin [Çıkış: Enter/Esc]:", _lastDistance));
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.PickSide && _previewEntities != null && _previewEntities.Count > 0)
            {
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, _previewEntities);
                string badge = string.Format(CultureInfo.InvariantCulture, "Offset = {0:F2} mm", _lastDistance);
                ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge);
            }
        }
    }
}
