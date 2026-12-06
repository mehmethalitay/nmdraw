using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Draw
{
    public class DimensionTool : IEditorTool
    {
        private enum Step { PickFirstOrigin, PickSecondOrigin, PickDimLineLocation }

        public static double DefaultTextHeight { get; set; } = 6.0;
        public static double DefaultArrowSize { get; set; } = 3.5;
        public static int DefaultPrecision { get; set; } = 2;
        public static double DefaultLinearScale { get; set; } = 1.0;
        public static string DefaultSuffix { get; set; } = string.Empty;

        private EditorContext _ctx;
        private Step _step;
        private Point2D _firstPt;
        private Point2D _secondPt;
        private Point2D _previewPt;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public string Name => "DIMLINEAR";
        public bool ShowPickbox => false;

        public IEnumerable<Point2D> GetExtraSnapPoints()
        {
            if (_step == Step.PickSecondOrigin) return new[] { _firstPt };
            if (_step == Step.PickDimLineLocation) return new[] { _firstPt, _secondPt };
            return null;
        }

        public Point2D? GetDynamicBasePoint()
        {
            if (_step == Step.PickSecondOrigin) return _firstPt;
            return null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _step = Step.PickFirstOrigin;
            _ctx.Document.ClearSelection();
            _ctx.LogMessage("Komut: DLI (Linear Dimension)");
            _ctx.SetPrompt("DLI — İlk uzantı başlangıç noktasını belirtin:");
        }

        public void OnCancel() { }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _cursorScreen = screenPos;

            if (_step == Step.PickSecondOrigin)
            {
                _previewPt = _ctx.ApplyConstraint(_firstPt, snappedOrConstrainedWorld, hasSnap);
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickDimLineLocation)
            {
                _previewPt = hasSnap ? snappedOrConstrainedWorld : rawWorld;
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            switch (_step)
            {
                case Step.PickFirstOrigin:
                    _firstPt = snappedOrConstrainedWorld;
                    _previewPt = _firstPt;
                    _step = Step.PickSecondOrigin;
                    _ctx.SetPrompt("DLI — İkinci uzantı başlangıç noktasını belirtin:");
                    _ctx.RequestRedraw();
                    break;

                case Step.PickSecondOrigin:
                    Point2D p2 = _ctx.ApplyConstraint(_firstPt, snappedOrConstrainedWorld, hasSnap);
                    if (_firstPt.DistanceTo(p2) <= 1e-6) return;
                    _secondPt = p2;
                    _previewPt = rawWorld;
                    _step = Step.PickDimLineLocation;
                    _ctx.SetPrompt("DLI — Ölçü çizgisi konumunu tıklayın (fare hareketiyle otomatik Yatay/Dikey):");
                    _ctx.RequestRedraw();
                    break;

                case Step.PickDimLineLocation:
                    CommitDimension(hasSnap ? snappedOrConstrainedWorld : rawWorld);
                    break;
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

            switch (_step)
            {
                case Step.PickFirstOrigin:
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D p1))
                    {
                        _firstPt = p1;
                        _previewPt = p1;
                        _step = Step.PickSecondOrigin;
                        _ctx.SetPrompt("DLI — İkinci uzantı başlangıç noktasını belirtin:");
                        _ctx.RequestRedraw();
                    }
                    return true;

                case Step.PickSecondOrigin:
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, _firstPt, _rawCursor, _ctx.IsOrthoEnabled, out Point2D p2) &&
                        _firstPt.DistanceTo(p2) > 1e-6)
                    {
                        _secondPt = p2;
                        _previewPt = _rawCursor;
                        _step = Step.PickDimLineLocation;
                        _ctx.SetPrompt("DLI — Ölçü çizgisi konumunu tıklayın veya mesafe girin:");
                        _ctx.RequestRedraw();
                    }
                    return true;

                case Step.PickDimLineLocation:
                    if (CommandInputParser.TryParseLengthMm(trimmed, out double offsetVal))
                    {
                        bool isVert = CadDimension.DetermineIsVertical(_firstPt, _secondPt, _rawCursor);
                        Point2D mid = Point2D.Midpoint(_firstPt, _secondPt);
                        Point2D dimLoc = isVert
                            ? new Point2D(mid.X + (_rawCursor.X >= mid.X ? offsetVal : -offsetVal), mid.Y)
                            : new Point2D(mid.X, mid.Y + (_rawCursor.Y >= mid.Y ? offsetVal : -offsetVal));
                        CommitDimension(dimLoc);
                        return true;
                    }
                    if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D locPt))
                    {
                        CommitDimension(locPt);
                        return true;
                    }
                    return true;
            }

            return false;
        }

        private void CommitDimension(Point2D dimLineLocation)
        {
            bool isVert = CadDimension.DetermineIsVertical(_firstPt, _secondPt, dimLineLocation);
            var dim = new CadDimension(_firstPt, _secondPt, dimLineLocation, isVert)
            {
                TextHeight = DefaultTextHeight,
                ArrowSize = DefaultArrowSize,
                Precision = DefaultPrecision,
                LinearScale = DefaultLinearScale,
                Suffix = DefaultSuffix ?? string.Empty
            };

            if (dim.MeasuredLength <= 1e-6)
            {
                _ctx.LogMessage("Seçilen yönde ölçü uzunluğu 0.00 mm; imleci diğer eksene kaydırın.");
                return;
            }

            _ctx.Document.AddEntityWithUndo(dim, "Doğrusal Ölçü (Dimension)");
            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "Ölçü eklendi ({0}): {1}",
                isVert ? "Dikey" : "Yatay",
                dim.FormatDisplayText()));
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            var color = _ctx.Document.ResolvePreviewColor();
            var dashPaint = ToolPreviewHelper.GetDashedPaint(color);
            var solidPaint = ToolPreviewHelper.GetSolidPaint(color);

            if (_step == Step.PickSecondOrigin)
            {
                SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, _firstPt, _previewPt, dashPaint);
                return;
            }

            if (_step == Step.PickDimLineLocation)
            {
                bool isVert = CadDimension.DetermineIsVertical(_firstPt, _secondPt, _previewPt);
                var previewDim = new CadDimension(_firstPt, _secondPt, _previewPt, isVert)
                {
                    TextHeight = DefaultTextHeight,
                    ArrowSize = DefaultArrowSize,
                    Precision = DefaultPrecision,
                    LinearScale = DefaultLinearScale,
                    Suffix = DefaultSuffix ?? string.Empty
                };
                SkiaCanvasRenderer.DrawDimensionEntity(canvas, camera, previewDim, solidPaint);

                string modeStr = isVert ? "Dikey" : "Yatay";
                string badge = string.Format(CultureInfo.InvariantCulture, "{0}: {1}", modeStr, previewDim.FormatDisplayText());
                ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge);
            }
        }
    }
}
