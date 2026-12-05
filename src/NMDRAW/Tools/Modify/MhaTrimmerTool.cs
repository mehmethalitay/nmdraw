using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools.Modify
{
    /// <summary>
    /// Evrensel MHA Köprü / Kanal Kesici Aracı:
    /// Kapalı iç boşluklara tel/bıçak giriş-çıkış kanalı (varsayılan Boy=45.0 mm, Aralık=0.001 mm) açar,
    /// kesilecek parçaları canlı turuncu/sarı vurgular ve tek tıklamada MHAY_KESIM köprülerini oluşturur.
    /// </summary>
    public class MhaTrimmerTool : IEditorTool
    {
        public static double CurrentLength { get; set; } = 45.0;
        public static double CurrentGap { get; set; } = 0.001;
        public static MhaOrientation CurrentOrientation { get; set; } = MhaOrientation.Vertical;

        private EditorContext _ctx;
        private Point2D _cursorWorld;
        private bool _hasCursor;
        private MhaSliceResult _previewSlice;

        public Action OnParametersChangedFromTool { get; set; }
        public Action OnEnsureLayerUiSynced { get; set; }

        private readonly SKPaint _knifeGlowPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4.5f,
            Color = new SKColor(0xFF, 0x3B, 0x30, 0x55),
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };

        private readonly SKPaint _knifeCorePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = new SKColor(0xFF, 0x3B, 0x30),
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };

        private readonly SKPaint _sensorGhostPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.1f,
            Color = new SKColor(0xFF, 0x45, 0x3A, 0x55),
            PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0f),
            IsAntialias = true
        };

        private readonly SKPaint _entityHitGlowPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4.2f,
            Color = new SKColor(0xFF, 0x9F, 0x0A, 0x70),
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        private readonly SKPaint _cutFragmentGlowPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 6.5f,
            Color = new SKColor(0xFF, 0x8C, 0x00, 0xB8),
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };

        private readonly SKPaint _cutFragmentCorePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3.0f,
            Color = new SKColor(0xFF, 0xD6, 0x0A),
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };

        private readonly SKPaint _cutPointMarkerPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xFF, 0xD6, 0x0A),
            IsAntialias = true
        };

        public string Name => "MHA";
        public bool ShowPickbox => false;
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;
        public Point2D? GetDynamicBasePoint() => null;

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _hasCursor = false;
            _previewSlice = null;
            _ctx.Document.ClearSelection();
            _ctx.LogMessage("Komut: MHA (Evrensel Köprü / Kanal Kesici)");
            UpdatePrompt();
        }

        public void OnCancel()
        {
            _previewSlice = null;
            _hasCursor = false;
        }

        public void RefreshLivePreview()
        {
            UpdatePrompt();
            if (_ctx != null && _hasCursor)
            {
                var channel = new MhaChannel(_cursorWorld, CurrentLength, CurrentGap, CurrentOrientation);
                _previewSlice = MhaGeometrySlicer.SliceDocumentEntities(_ctx.Document, channel);
                _ctx.RequestRedraw();
            }
        }

        private void UpdatePrompt()
        {
            if (_ctx == null) return;
            string dirStr = CurrentOrientation == MhaOrientation.Vertical ? "Dikey" : "Yatay";
            _ctx.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "MHA [{0} | Boy={1:0.##} | Aralık={2:0.####}] — Köprü merkezini tıklayın [D:Dikey / Y:Yatay / Boy gir / Enter:Bitir]:",
                dirStr,
                CurrentLength,
                CurrentGap));
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _cursorWorld = snappedOrConstrainedWorld;
            _hasCursor = true;

            var channel = new MhaChannel(_cursorWorld, CurrentLength, CurrentGap, CurrentOrientation);
            _previewSlice = MhaGeometrySlicer.SliceDocumentEntities(_ctx.Document, channel);
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (mouseButton == 1)
            {
                _ctx.ReturnToDefaultTool();
                return;
            }

            if (mouseButton != 0)
                return;

            _cursorWorld = snappedOrConstrainedWorld;
            _hasCursor = true;

            var channel = new MhaChannel(_cursorWorld, CurrentLength, CurrentGap, CurrentOrientation);
            var slice = MhaGeometrySlicer.SliceDocumentEntities(_ctx.Document, channel);
            if (slice.SlicedEntityCount == 0)
            {
                _ctx.LogMessage("MHA: Tıklanan aralıkta temas eden kontur bulunamadı (boşluğa çizgi atılmadı).");
                return;
            }

            bool hadBridgeLayer = _ctx.Document.Layers.Any(l =>
                string.Equals(l.Name, MhaGeometrySlicer.BridgeLayerName, StringComparison.OrdinalIgnoreCase));

            var bridgeLayer = _ctx.Document.AddOrGetLayer(MhaGeometrySlicer.BridgeLayerName, CadColor.Red);
            bridgeLayer.Color = CadColor.Red;
            bridgeLayer.IsVisible = true;

            if (!hadBridgeLayer)
                OnEnsureLayerUiSynced?.Invoke();

            // Boşlukta kalan bıçak uçları temas noktalarından otomatik traşlanmış köprü çizgileri!
            var knifeLines = slice.TrimmedBridgeLines;

            var addedEntities = new List<CadEntity>(slice.ReplacementEntities.Count + knifeLines.Count);
            addedEntities.AddRange(slice.ReplacementEntities);
            addedEntities.AddRange(knifeLines);

            _ctx.Document.ApplyBatchEditWithUndo(
                slice.RemovedEntities,
                addedEntities,
                "MHA Köprü Kesim");

            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "MHA Kesim: {0} kontur kesildi, {1} adet uçları temas noktasında traşlanmış köprü çizgisi eklendi ({2}).",
                slice.SlicedEntityCount,
                knifeLines.Count,
                MhaGeometrySlicer.BridgeLayerName));

            // Bir sonraki tıklama için aktif kal ve önizlemeyi tazele
            _previewSlice = MhaGeometrySlicer.SliceDocumentEntities(_ctx.Document, channel);
            UpdatePrompt();
            _ctx.RequestRedraw();
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton) { }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            // Boş Enter komutu tamamlar
            if (string.IsNullOrEmpty(trimmed))
            {
                _ctx.ReturnToDefaultTool();
                return true;
            }

            string upper = trimmed.ToUpperInvariant();
            if (upper == "D" || upper == "V" || upper == "DIKEY" || upper == "DİKEY")
            {
                CurrentOrientation = MhaOrientation.Vertical;
                OnParametersChangedFromTool?.Invoke();
                RefreshLivePreview();
                return true;
            }

            if (upper == "Y" || upper == "H" || upper == "YATAY")
            {
                CurrentOrientation = MhaOrientation.Horizontal;
                OnParametersChangedFromTool?.Invoke();
                RefreshLivePreview();
                return true;
            }

            if (CommandInputParser.TryParseDouble(trimmed, out double newLen) && newLen > 0.05)
            {
                CurrentLength = newLen;
                OnParametersChangedFromTool?.Invoke();
                RefreshLivePreview();
                return true;
            }

            return false;
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (!_hasCursor) return;

            var channel = new MhaChannel(_cursorWorld, CurrentLength, CurrentGap, CurrentOrientation);

            // 1. Kesilecek konturları ve aradaki çıkarılacak parçaları turuncu/sarı olarak vurgula
            if (_previewSlice != null)
            {
                foreach (var hitEnt in _previewSlice.RemovedEntities)
                    DrawEntityOutline(canvas, camera, hitEnt, _entityHitGlowPaint);

                foreach (var frag in _previewSlice.RemovedChannelFragments)
                {
                    DrawEntityOutline(canvas, camera, frag, _cutFragmentGlowPaint);
                    DrawEntityOutline(canvas, camera, frag, _cutFragmentCorePaint);
                }

                foreach (var cp in _previewSlice.CutPoints)
                {
                    SKPoint sp = camera.WorldToScreen(cp);
                    canvas.DrawCircle(sp.X, sp.Y, 3.2f, _cutPointMarkerPaint);
                }
            }

            // 2. Arama menzilini hafif kesikli hayalet olarak çiz, temas noktalarında traşlanmış gerçek köprüleri parlak kırmızı çiz!
            SKPoint k1A = camera.WorldToScreen(channel.FirstKnifeStart);
            SKPoint k1B = camera.WorldToScreen(channel.FirstKnifeEnd);
            SKPoint k2A = camera.WorldToScreen(channel.SecondKnifeStart);
            SKPoint k2B = camera.WorldToScreen(channel.SecondKnifeEnd);

            canvas.DrawLine(k1A, k1B, _sensorGhostPaint);
            canvas.DrawLine(k2A, k2B, _sensorGhostPaint);

            if (_previewSlice != null && _previewSlice.TrimmedBridgeLines.Count > 0)
            {
                foreach (var trimmedBridge in _previewSlice.TrimmedBridgeLines)
                {
                    SKPoint tA = camera.WorldToScreen(trimmedBridge.Start);
                    SKPoint tB = camera.WorldToScreen(trimmedBridge.End);
                    canvas.DrawLine(tA, tB, _knifeGlowPaint);
                    canvas.DrawLine(tA, tB, _knifeCorePaint);
                }
            }

            // Köprü merkez işareti
            SKPoint cScreen = camera.WorldToScreen(channel.Center);
            if (CurrentOrientation == MhaOrientation.Vertical)
                canvas.DrawLine(cScreen.X - 4f, cScreen.Y, cScreen.X + 4f, cScreen.Y, _knifeCorePaint);
            else
                canvas.DrawLine(cScreen.X, cScreen.Y - 4f, cScreen.X, cScreen.Y + 4f, _knifeCorePaint);
        }

        private static void DrawEntityOutline(SKCanvas canvas, ViewportCamera camera, CadEntity entity, SKPaint paint)
        {
            switch (entity)
            {
                case CadLine line:
                    canvas.DrawLine(camera.WorldToScreen(line.Start), camera.WorldToScreen(line.End), paint);
                    break;

                case CadCircle circle:
                {
                    SKPoint c = camera.WorldToScreen(circle.Center);
                    float rPx = (float)(circle.Radius * camera.ZoomScale);
                    if (rPx >= 0.5f && rPx <= 200000f)
                        canvas.DrawCircle(c.X, c.Y, rPx, paint);
                    break;
                }

                case CadArc arc:
                    DrawWorldArc(canvas, camera, arc.Center, arc.Radius, arc.StartAngle, arc.EndAngle, paint);
                    break;

                case CadPolyline poly:
                {
                    int segs = poly.SegmentCount;
                    for (int i = 0; i < segs; i++)
                    {
                        poly.GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                        if (GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                            DrawWorldArc(canvas, camera, c, r, sDeg, eDeg, paint);
                        else
                            canvas.DrawLine(camera.WorldToScreen(p1), camera.WorldToScreen(p2), paint);
                    }
                    break;
                }
            }
        }

        private static void DrawWorldArc(
            SKCanvas canvas,
            ViewportCamera camera,
            Point2D center,
            double radius,
            double startDeg,
            double endDeg,
            SKPaint paint)
        {
            double sweep = GeometryMath.GetSweepDegreesCCW(startDeg, endDeg);
            int steps = Math.Max(4, Math.Min(96, (int)Math.Ceiling(sweep / 4.0)));
            SKPoint prev = camera.WorldToScreen(Point2D.Polar(center, radius, startDeg));
            for (int i = 1; i <= steps; i++)
            {
                double ang = startDeg + sweep * i / steps;
                SKPoint curr = camera.WorldToScreen(Point2D.Polar(center, radius, ang));
                canvas.DrawLine(prev, curr, paint);
                prev = curr;
            }
        }
    }
}
