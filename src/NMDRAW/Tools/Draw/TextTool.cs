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
    public class TextTool : IEditorTool
    {
        private enum Step { PickPosition, EnterHeight, EnterContent }

        public static double DefaultHeight
        {
            get => _lastHeight;
            set { if (value > 0.1) _lastHeight = value; }
        }

        public static string DefaultFontFamily { get; set; } = "Arial";

        private static double _lastHeight = 12.0;

        private EditorContext _ctx;
        private Step _step;
        private Point2D _position;
        private Point2D _rawCursor;
        public Action<bool> SetSpaceAllowedInCommandBox { get; set; }

        public string Name => "TEXT";
        public bool ShowPickbox => false;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _step = Step.PickPosition;
            _ctx.Document.ClearSelection();
            SetSpaceAllowedInCommandBox?.Invoke(false);
            _ctx.LogMessage("Komut: TEXT");
            _ctx.SetPrompt("TEXT — Yazı başlangıç noktasını belirtin:");
        }

        public void OnCancel()
        {
            SetSpaceAllowedInCommandBox?.Invoke(false);
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                SetSpaceAllowedInCommandBox?.Invoke(false);
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton == 0 && _step == Step.PickPosition)
            {
                _position = snappedOrConstrainedWorld;
                _step = Step.EnterHeight;
                _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "TEXT — Yazı yüksekliğini girin ({1}) <{0}>:", WorkspaceUnitSystem.FormatCompact(_lastHeight), WorkspaceUnitSystem.UnitSuffix));
            }
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            if (_step == Step.PickPosition)
            {
                if (string.IsNullOrWhiteSpace(input))
                {
                    _ctx.ReturnToDefaultTool();
                    return true;
                }
                if (CommandInputParser.TryParsePointOrDistance(input.Trim(), null, _rawCursor, false, out Point2D pt))
                {
                    _position = pt;
                    _step = Step.EnterHeight;
                    _ctx.SetPrompt(string.Format(CultureInfo.InvariantCulture, "TEXT — Yazı yüksekliğini girin ({1}) <{0}>:", WorkspaceUnitSystem.FormatCompact(_lastHeight), WorkspaceUnitSystem.UnitSuffix));
                }
                return true;
            }

            if (_step == Step.EnterHeight)
            {
                string trimmed = (input ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    if (CommandInputParser.TryParseLengthMm(trimmed, out double h) && h > 0.1)
                        _lastHeight = h;
                }
                _step = Step.EnterContent;
                SetSpaceAllowedInCommandBox?.Invoke(true);
                _ctx.SetPrompt("TEXT — Metni yazıp Enter tuşuna basın:");
                return true;
            }

            if (_step == Step.EnterContent)
            {
                SetSpaceAllowedInCommandBox?.Invoke(false);
                if (!string.IsNullOrWhiteSpace(input))
                {
                    var txt = new CadText(_position, input, _lastHeight, 0.0, DefaultFontFamily ?? "Arial") { IsSelected = true };
                    _ctx.Document.AddEntityWithUndo(txt, "Yazı (Text)");
                    _ctx.Document.NotifySelectionChanged();
                }
                _ctx.ReturnToDefaultTool();
                return true;
            }

            return false;
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera) { }
    }
}
