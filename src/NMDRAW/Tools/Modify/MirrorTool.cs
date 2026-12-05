using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    public class MirrorTool : IEditorTool
    {
        private enum Step { SelectEntities, PickAxisFirst, PickAxisSecond, ConfirmEraseSource }

        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;
        private List<CadEntity> _targets = new List<CadEntity>();
        private Point2D _axisP1;
        private Point2D _axisP2;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;

        public string Name => "MIRROR";
        public bool ShowPickbox => _step == Step.SelectEntities && (_selHelper == null || !_selHelper.IsBoxSelecting);

        /// <summary>Ayna ekseni 2. noktası seçilirken Ortho/Polar/Otrack/OSNAP kilitlerini kapatarak 360° sonsuz serbest eksen dönüşü sağlar.</summary>
        public bool IsFreeAngleStep => _step == Step.PickAxisSecond;

        public IEnumerable<Point2D> GetExtraSnapPoints() => null;

        public Point2D? GetDynamicBasePoint()
        {
            return _step == Step.PickAxisSecond ? _axisP1 : (Point2D?)null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _ctx.LogMessage("Komut: MIRROR");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _targets = preSelected;
                _step = Step.PickAxisFirst;
                _ctx.SetPrompt(string.Format("MIRROR ({0} nesne) — Ayna ekseni 1. noktasını belirtin:", _targets.Count));
            }
            else
            {
                _targets.Clear();
                _step = Step.SelectEntities;
                _ctx.SetPrompt("MIRROR — Aynalanacak nesneleri seçin (Enter / Sağ Tık):");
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

            if (_step == Step.PickAxisSecond)
            {
                // F8 (Ortho) veya Shift aktifse anlık olarak 0°/90°/180°/270° eksenlerine kilitle; kapalıysa 360° serbest döndür!
                bool orthoLock = _ctx != null && _ctx.IsEffectiveOrtho;
                _axisP2 = hasSnap
                    ? snappedOrConstrainedWorld
                    : (orthoLock ? GeometryMath.ApplyOrtho(_axisP1, rawWorld) : rawWorld);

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

            if (_step == Step.ConfirmEraseSource)
            {
                // Sol veya sağ tık varsayılan <H> (kaynak korunsun) ile tamamlar
                if (mouseButton == 0 || mouseButton == 1)
                    CommitMirror(eraseSource: false);
                return;
            }

            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }
            if (mouseButton != 0) return;

            if (_step == Step.PickAxisFirst)
            {
                _axisP1 = snappedOrConstrainedWorld;
                _axisP2 = _axisP1;
                _step = Step.PickAxisSecond;
                _ctx.SetPrompt("MIRROR — Ekseni çevirip 2. noktayı tıklayın veya açı girin [F8 / Shift: Anlık 90° Eksen Kilidi]:");
                _ctx.RequestRedraw();
            }
            else if (_step == Step.PickAxisSecond)
            {
                bool orthoLock = (_ctx != null && _ctx.IsOrthoEnabled) ^ isShiftDown;
                Point2D p2 = hasSnap
                    ? snappedOrConstrainedWorld
                    : (orthoLock ? GeometryMath.ApplyOrtho(_axisP1, rawWorld) : rawWorld);

                if (_axisP1.DistanceTo(p2) <= 1e-6)
                    return;

                _axisP2 = p2;
                _step = Step.ConfirmEraseSource;
                _ctx.SetPrompt("Kaynak nesneler silinsin mi? [E: Evet / H: Hayır] <H> (Enter veya Tık = Koru):");
                _ctx.RequestRedraw();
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

            if (_step == Step.ConfirmEraseSource)
            {
                if (string.IsNullOrEmpty(trimmed) ||
                    string.Equals(trimmed, "H", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "N", StringComparison.OrdinalIgnoreCase))
                {
                    CommitMirror(eraseSource: false);
                    return true;
                }
                if (string.Equals(trimmed, "E", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "Y", StringComparison.OrdinalIgnoreCase))
                {
                    CommitMirror(eraseSource: true);
                    return true;
                }
                _ctx.LogMessage("Lütfen E (Evet) veya H (Hayır) girin <H>.");
                return true;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }

            if (_step == Step.PickAxisFirst)
            {
                if (CommandInputParser.TryParsePointOrDistance(trimmed, null, _rawCursor, false, out Point2D p1))
                {
                    _axisP1 = p1;
                    _axisP2 = p1;
                    _step = Step.PickAxisSecond;
                    _ctx.SetPrompt("MIRROR — Ekseni çevirip 2. noktayı tıklayın veya açı girin [F8 / Shift: Anlık 90° Eksen Kilidi]:");
                    _ctx.RequestRedraw();
                    return true;
                }
                return true;
            }

            if (_step == Step.PickAxisSecond)
            {
                // Doğrudan tek sayı girilirse eksen açısı (derece) olarak kabul et!
                string cleanAng = trimmed.StartsWith("<", StringComparison.Ordinal) ? trimmed.Substring(1).Trim() : trimmed;
                if (CommandInputParser.TryParseDouble(cleanAng, out double axisDeg))
                {
                    _axisP2 = Point2D.Polar(_axisP1, 100.0, axisDeg);
                    _step = Step.ConfirmEraseSource;
                    _ctx.SetPrompt("Kaynak nesneler silinsin mi? [E: Evet / H: Hayır] <H> (Enter veya Tık = Koru):");
                    _ctx.RequestRedraw();
                    return true;
                }

                if (CommandInputParser.TryParsePointOrDistance(trimmed, _axisP1, _rawCursor, false, out Point2D p2) &&
                    _axisP1.DistanceTo(p2) > 1e-6)
                {
                    _axisP2 = p2;
                    _step = Step.ConfirmEraseSource;
                    _ctx.SetPrompt("Kaynak nesneler silinsin mi? [E: Evet / H: Hayır] <H> (Enter veya Tık = Koru):");
                    _ctx.RequestRedraw();
                    return true;
                }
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
            _step = Step.PickAxisFirst;
            _ctx.SetPrompt(string.Format("MIRROR ({0} nesne) — Ayna ekseni 1. noktasını belirtin:", _targets.Count));
        }

        private void CommitMirror(bool eraseSource)
        {
            if (_axisP1.DistanceTo(_axisP2) <= 1e-6)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }

            var mirrored = _targets.Select(e => EntityTransformService.MirrorClone(e, _axisP1, _axisP2)).ToList();
            if (eraseSource)
            {
                _ctx.Document.ApplyBatchEditWithUndo(_targets, mirrored, "Aynala (Mirror)");
                _ctx.LogMessage(string.Format("{0} nesne aynalandı (kaynak nesneler silindi).", mirrored.Count));
            }
            else
            {
                _ctx.Document.ClearSelection();
                _ctx.Document.AddEntitiesWithUndo(mirrored, "Aynala (Mirror)", applyActiveLayerColor: false);
                _ctx.LogMessage(string.Format("{0} nesne aynalandı (kaynak korundu).", mirrored.Count));
            }
            _ctx.ReturnToDefaultTool();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectEntities)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            if ((_step == Step.PickAxisSecond || _step == Step.ConfirmEraseSource) &&
                _axisP1.DistanceTo(_axisP2) > 1e-6)
            {
                var ghosts = _targets.Select(t => EntityTransformService.MirrorClone(t, _axisP1, _axisP2));
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, ghosts);

                // Sonsuz uzanan kesikli ayna ekseni çizgisi (360° her açıda tam boy görünür)
                double axisDeg = _axisP1.AngleToDegrees(_axisP2);
                double spanWorld = Math.Max(camera.ViewportWidth, camera.ViewportHeight) * 2.5 / Math.Max(camera.ZoomScale, 1e-6);
                Point2D infA = Point2D.Polar(_axisP1, spanWorld, axisDeg + 180.0);
                Point2D infB = Point2D.Polar(_axisP1, spanWorld, axisDeg);

                var axisPaint = ToolPreviewHelper.GetDashedPaint(Core.CadColor.Cyan);
                SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, infA, infB, axisPaint);

                string badge = string.Format(CultureInfo.InvariantCulture, "Ayna ∠ {0:F2}°", axisDeg);
                ToolPreviewHelper.DrawDimensionBadge(canvas, _cursorScreen, badge, _ctx.IsDynamicInputEnabled);
            }
        }
    }
}
