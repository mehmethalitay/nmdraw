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
    public class ScaleTool : IEditorTool
    {
        private enum Step
        {
            SelectEntities,
            PickBasePoint,
            PickScaleOrOption,
            PickRefFirstOrLength,
            PickRefSecondPoint,
            PickNewLength
        }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private Point2D _basePoint;
        private Point2D _refFirstPoint;
        private double _referenceLength = 1.0;
        private double _previewFactor = 1.0;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public string Name => "SCALE";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            if (_step == Step.PickRefSecondPoint) return new[] { _refFirstPoint };
            if (_step == Step.PickScaleOrOption || _step == Step.PickNewLength) return new[] { _basePoint };
            return null;
        }

        public Point2D? GetDynamicBasePoint()
        {
            if (_step == Step.PickRefSecondPoint) return _refFirstPoint;
            if (_step == Step.PickNewLength) return _basePoint;
            return null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: SCALE");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                _step = Step.PickBasePoint;
                _ctx.SetPrompt(string.Format("SCALE ({0} nesne) — Baz noktayı belirtin:", _targets.Count));
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectEntities;
                _ctx.SetPrompt("SCALE — Ölçeklenecek nesneleri seçin (Enter / Sağ Tık):");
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

            if (_step == Step.PickScaleOrOption)
            {
                double dist = _basePoint.DistanceTo(snappedOrConstrainedWorld);
                _previewFactor = Math.Max(0.02, dist / 50.0);
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickNewLength && _referenceLength > 1e-6)
            {
                double newDist = _basePoint.DistanceTo(snappedOrConstrainedWorld);
                if (newDist > 1e-6)
                    _previewFactor = newDist / _referenceLength;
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

            switch (_step)
            {
                case Step.PickBasePoint:
                    _basePoint = snappedOrConstrainedWorld;
                    _previewFactor = 1.0;
                    _step = Step.PickScaleOrOption;
                    _ctx.SetPrompt("SCALE — Ölçek katsayısı girin (örn. 0.5, 2.0) veya [Referans için R yazın]:");
                    _ctx.RequestRedraw();
                    break;

                case Step.PickScaleOrOption:
                    if (_previewFactor > 1e-6)
                        CommitScale(_previewFactor);
                    break;

                case Step.PickRefFirstOrLength:
                    _refFirstPoint = snappedOrConstrainedWorld;
                    _step = Step.PickRefSecondPoint;
                    _ctx.SetPrompt("SCALE (Referans) — Referans 2. noktayı tıklayın:");
                    break;

                case Step.PickRefSecondPoint:
                    double rLen = _refFirstPoint.DistanceTo(snappedOrConstrainedWorld);
                    if (rLen > 1e-6)
                    {
                        _referenceLength = rLen;
                        _step = Step.PickNewLength;
                        _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "SCALE (Referans={0:F2}) — Yeni uzunluğu girin veya nokta tıklayın:", _referenceLength));
                    }
                    break;

                case Step.PickNewLength:
                    double nLen = _basePoint.DistanceTo(snappedOrConstrainedWorld);
                    if (nLen > 1e-6 && _referenceLength > 1e-6)
                        CommitScale(nLen / _referenceLength);
                    break;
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

            switch (_step)
            {
                case Step.PickBasePoint:
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D bp))
                    {
                        _basePoint = bp;
                        _previewFactor = 1.0;
                        _step = Step.PickScaleOrOption;
                        _ctx.SetPrompt("SCALE — Ölçek katsayısı girin (örn. 0.5, 2.0) veya [Referans için R yazın]:");
                        _ctx.RequestRedraw();
                    }
                    return true;

                case Step.PickScaleOrOption:
                    if (string.Equals(trimmed, "R", StringComparison.OrdinalIgnoreCase))
                    {
                        _step = Step.PickRefFirstOrLength;
                        _ctx.SetPrompt("SCALE (Referans) — Referans uzunluğu girin veya 1. noktayı tıklayın:");
                        return true;
                    }
                    if (CommandInputParser.TryParseDouble(trimmed, out double factor) && factor > 1e-6)
                    {
                        CommitScale(factor);
                        return true;
                    }
                    _ctx.LogMessage("Geçersiz ölçek katsayısı. Pozitif bir sayı veya R girin.");
                    return true;

                case Step.PickRefFirstOrLength:
                    if (CommandInputParser.TryParseDouble(trimmed, out double refVal) && refVal > 1e-6)
                    {
                        _referenceLength = refVal;
                        _step = Step.PickNewLength;
                        _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "SCALE (Referans={0:F2}) — Yeni uzunluğu girin:", _referenceLength));
                        return true;
                    }
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D rp1))
                    {
                        _refFirstPoint = rp1;
                        _step = Step.PickRefSecondPoint;
                        _ctx.SetPrompt("SCALE (Referans) — Referans 2. noktayı tıklayın:");
                        return true;
                    }
                    return true;

                case Step.PickRefSecondPoint:
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, _refFirstPoint, _rawCursor, _ctx.IsOrthoEnabled, out Point2D rp2))
                    {
                        double rLen = _refFirstPoint.DistanceTo(rp2);
                        if (rLen > 1e-6)
                        {
                            _referenceLength = rLen;
                            _step = Step.PickNewLength;
                            _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "SCALE (Referans={0:F2}) — Yeni uzunluğu girin:", _referenceLength));
                        }
                    }
                    return true;

                case Step.PickNewLength:
                    if (CommandInputParser.TryParseDouble(trimmed, out double newLen) && newLen > 1e-6)
                    {
                        CommitScale(newLen / _referenceLength);
                        return true;
                    }
                    _ctx.LogMessage("Geçersiz yeni uzunluk değeri.");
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
            _ctx.SetPrompt(string.Format("SCALE ({0} nesne) — Baz noktayı belirtin:", _targets.Count));
        }

        private void CommitScale(double factor)
        {
            if (factor <= 1e-6 || Math.Abs(factor - 1.0) <= 1e-6)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }

            var scaled = _targets.Select(e => EntityTransformService.ScaleClone(e, _basePoint, factor)).ToList();
            _ctx.Document.ApplyBatchEditWithUndo(_targets, scaled, "Ölçekle (Scale)");
            _ctx.LogMessage(string.Format(CultureInfo.InvariantCulture, "{0} nesne {1:F4}x ölçeklendi.", scaled.Count, factor));
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            if ((_step == Step.PickScaleOrOption || _step == Step.PickNewLength) &&
                _targets.Count > 0 && _previewFactor > 1e-6)
            {
                var ghosts = _targets.Select(t => EntityTransformService.ScaleClone(t, _basePoint, _previewFactor));
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

                string badge = string.Format(CultureInfo.InvariantCulture, "Ölçek = {0:F3}x", _previewFactor);
                ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge);
            }
        }
    }
}
