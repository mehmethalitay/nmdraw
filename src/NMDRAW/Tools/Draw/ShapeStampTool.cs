using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using NMDRAW.Tools.Modify;
using SkiaSharp;

namespace NMDRAW.Tools.Draw
{
    /// <summary>
    /// Hazır Şekil Kütüphanesinden seçilen şekli (Kalp, Yıldız, Hilal, Flanş, Çokgen vb.)
    /// imleç ucunda canlı önizlemeyle (ve tam OSNAP desteğiyle) tuvale yerleştiren araç.
    /// </summary>
    public class ShapeStampTool : IEditorTool
    {
        private EditorContext _ctx;
        private ShapePresetDefinition _preset;
        private double _widthMm;
        private double _heightMm;
        private double _rotationDeg;
        private List<CadEntity> _templateAtOrigin = new List<CadEntity>();
        private Point2D _cursorWorld;
        private Point2D _rawWorld;
        private bool _hasCursor;

        public Action OnRequestReopenDialog { get; set; }

        public string Name => "SHAPE";
        public bool ShowPickbox => false;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public ShapeStampTool(ShapePresetDefinition preset, double widthMm, double heightMm, double rotationDeg)
        {
            Configure(preset, widthMm, heightMm, rotationDeg);
        }

        public void Configure(ShapePresetDefinition preset, double widthMm, double heightMm, double rotationDeg)
        {
            _preset = preset ?? ShapeLibraryService.AllPresets[0];
            _widthMm = Math.Max(0.1, widthMm);
            _heightMm = Math.Max(0.1, heightMm);
            _rotationDeg = rotationDeg;
            RebuildTemplate();
            UpdatePrompt();
            _ctx?.RequestRedraw();
        }

        private void RebuildTemplate()
        {
            _templateAtOrigin = _preset != null
                ? _preset.BuildEntities(Point2D.Zero, _widthMm, _heightMm, _rotationDeg)
                : new List<CadEntity>();
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _hasCursor = false;
            _ctx.Document.ClearSelection();
            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "Komut: ŞEKİL ({0} — {1} × {2} {3}, Açı: {4:0.#}°)",
                _preset.Name,
                WorkspaceUnitSystem.FormatCompact(_widthMm),
                WorkspaceUnitSystem.FormatCompact(_heightMm),
                WorkspaceUnitSystem.UnitSuffix,
                _rotationDeg));
            UpdatePrompt();
        }

        public void OnCancel()
        {
            _hasCursor = false;
        }

        private void UpdatePrompt()
        {
            if (_ctx == null || _preset == null) return;
            _ctx.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "ŞEKİL [{0}: {1}×{2} {3}] — Merkez noktasını tıklayın (EnxBoy değiştirmek için 150x100, Açı için A45, Liste için S, Bitir: Sağ Tık/Esc):",
                _preset.Name,
                WorkspaceUnitSystem.FormatCompact(_widthMm),
                WorkspaceUnitSystem.FormatCompact(_heightMm),
                WorkspaceUnitSystem.UnitSuffix));
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawWorld = rawWorld;
            _cursorWorld = snappedOrConstrainedWorld;
            _hasCursor = true;
            _ctx.RequestRedraw();
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            PlaceAt(snappedOrConstrainedWorld);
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

            if (string.Equals(trimmed, "S", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "LISTE", StringComparison.OrdinalIgnoreCase))
            {
                OnRequestReopenDialog?.Invoke();
                return true;
            }

            if ((trimmed.StartsWith("A", StringComparison.OrdinalIgnoreCase) ||
                 trimmed.StartsWith("R", StringComparison.OrdinalIgnoreCase)) &&
                trimmed.Length > 1 &&
                CommandInputParser.TryParseDouble(trimmed.Substring(1), out double ang))
            {
                _rotationDeg = ang;
                RebuildTemplate();
                UpdatePrompt();
                _ctx.RequestRedraw();
                return true;
            }

            if ((trimmed.IndexOf('x') > 0 || trimmed.IndexOf('X') > 0 || trimmed.IndexOf('*') > 0) &&
                CommandInputParser.TryParseDimensionsPair(trimmed, out double nw, out double nh))
            {
                _widthMm = nw;
                _heightMm = nh;
                RebuildTemplate();
                UpdatePrompt();
                _ctx.RequestRedraw();
                return true;
            }

            if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawWorld, false, out Point2D pt))
            {
                PlaceAt(pt);
                return true;
            }

            _ctx.LogMessage("Geçersiz girdi. Konum için X,Y (örn: 100,100), ölçü için 120x80 veya açı için A45 yazın.");
            return true;
        }

        private void PlaceAt(Point2D center)
        {
            if (_templateAtOrigin == null || _templateAtOrigin.Count == 0)
                return;

            var placed = _templateAtOrigin
                .Select(e => EntityTransformService.TranslateClone(e, center.X, center.Y))
                .ToList();

            _ctx.Document.AddEntitiesWithUndo(placed, "Hazır Şekil: " + _preset.Name, applyActiveLayerColor: true);
            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "{0} yerleştirildi ({1} × {2} {3} @ X={4}, Y={5}).",
                _preset.Name,
                WorkspaceUnitSystem.FormatCompact(_widthMm),
                WorkspaceUnitSystem.FormatCompact(_heightMm),
                WorkspaceUnitSystem.UnitSuffix,
                WorkspaceUnitSystem.FormatFixed(center.X, 2, 2),
                WorkspaceUnitSystem.FormatFixed(center.Y, 2, 2)));
            _ctx.RequestRedraw();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!_hasCursor || _templateAtOrigin == null || _templateAtOrigin.Count == 0)
                return;

            var ghosts = _templateAtOrigin.Select(t => EntityTransformService.TranslateClone(t, _cursorWorld.X, _cursorWorld.Y));
            ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

            SKPoint sc = camera.WorldToScreen(_cursorWorld);
            var markerPaint = ToolPreviewHelper.GetSolidPaint(CadColor.Yellow);
            canvas.DrawLine(sc.X - 5f, sc.Y, sc.X + 5f, sc.Y, markerPaint);
            canvas.DrawLine(sc.X, sc.Y - 5f, sc.X, sc.Y + 5f, markerPaint);
        }
    }
}
