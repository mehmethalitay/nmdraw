using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Tools;
using SkiaSharp;

namespace NMDRAW.Rendering
{
    public class SkiaCanvasRenderer
    {
        public static readonly SKColor BackgroundColor = new SKColor(0x12, 0x12, 0x12);

        private static readonly SKPathEffect DashEffect = SKPathEffect.CreateDash(new[] { 8f, 4f }, 0f);
        private static readonly SKPathEffect CenterEffect = SKPathEffect.CreateDash(new[] { 12f, 4f, 3f, 4f }, 0f);
        private static readonly SKPathEffect DotEffect = SKPathEffect.CreateDash(new[] { 2f, 4f }, 0f);

        private static readonly Dictionary<string, SKTypeface> TypefaceCache = new Dictionary<string, SKTypeface>(StringComparer.OrdinalIgnoreCase);
        private static readonly object TypefaceLock = new object();

        [ThreadStatic]
        private static SKPath _threadPolylinePath;

        [ThreadStatic]
        private static SKPath _threadArrowPath;

        [ThreadStatic]
        private static SKPaint _threadTextPaint;

        [ThreadStatic]
        private static SKPaint _threadDimLinePaint;

        [ThreadStatic]
        private static SKPaint _threadDimArrowFill;

        [ThreadStatic]
        private static SKPaint _threadDimMaskPaint;

        [ThreadStatic]
        private static SKPaint _threadImagePaint;

        [ThreadStatic]
        private static SKPaint _threadImageBorderPaint;

        private readonly SKPaint _minorGridPaint = new SKPaint
        {
            Color = new SKColor(0x1D, 0x1F, 0x24),
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = false
        };

        private readonly SKPaint _majorGridPaint = new SKPaint
        {
            Color = new SKColor(0x2B, 0x2F, 0x37),
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = false
        };

        private readonly SKPaint _axisXPaint = new SKPaint
        {
            Color = new SKColor(0x88, 0x2E, 0x2E),
            StrokeWidth = 1.4f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = false
        };

        private readonly SKPaint _axisYPaint = new SKPaint
        {
            Color = new SKColor(0x2E, 0x7D, 0x47),
            StrokeWidth = 1.4f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = false
        };

        // Sabit ekran pikseli ana çizgi kalemi (1.5f px — 0.001 mm zoomda kalınlaşmaz)
        private readonly SKPaint _entityPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        // Sabit ekran pikselli Seçim Işıması (Selection Glow: #5500A8FF, 5.0f px)
        private readonly SKPaint _selectionGlowPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 5.0f,
            Color = new SKColor(0x00, 0xA8, 0xFF, 0x55),
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        // Sabit ekran pikselli keskin seçili nesne çizgisi (#33CCFF, 2.0f px)
        private readonly SKPaint _selectionCorePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = new SKColor(0x33, 0xCC, 0xFF),
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        // 7x7 px mavi kare tutamaç (Grip) ve #FF4500 turuncu/kırmızı hover/aktif tutamaç
        private readonly SKPaint _gripNormalFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x00, 0x78, 0xD7),
            IsAntialias = false
        };

        private readonly SKPaint _gripHotFill = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xFF, 0x45, 0x00),
            IsAntialias = false
        };

        private readonly SKPaint _gripBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            Color = new SKColor(0xE5, 0xE7, 0xEB),
            IsAntialias = false
        };

        private readonly SKPaint _crosshairPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.0f,
            Color = new SKColor(0xC8, 0xC8, 0xC8),
            IsAntialias = false
        };

        private readonly SKPaint _ucsTextPaint = new SKPaint
        {
            Color = new SKColor(0x9C, 0xA3, 0xAF),
            TextSize = 11f,
            IsAntialias = true,
            Typeface = GetCachedTypeface("Consolas", SKFontStyle.Bold)
        };

        private readonly SKPaint _openEndpointCirclePaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.2f,
            Color = new SKColor(0xFF, 0x3B, 0x30),
            IsAntialias = true
        };

        private readonly SKPaint _openEndpointOuterHaloPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.2f,
            Color = new SKColor(0xFF, 0x3B, 0x30, 0x88),
            IsAntialias = true
        };

        private readonly SKPaint _openEndpointFillPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xFF, 0x3B, 0x30, 0x30),
            IsAntialias = true
        };

        private readonly SKPaint _branchJunctionPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.1f,
            Color = new SKColor(0xFF, 0x95, 0x00),
            IsAntialias = true
        };

        private readonly SKPaint _branchJunctionFillPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0xFF, 0x95, 0x00, 0x2E),
            IsAntialias = true
        };

        private readonly SnapOverlayRenderer _snapOverlay = new SnapOverlayRenderer();
        private readonly List<CadEntity> _visibleEntitiesScratch = new List<CadEntity>(4096);

        // Statik sahne (Grid + Nesneler + Seçim Parlaması) offscreen SKBitmap önbelleği:
        // MouseMove, Snap, Seçim kutusu ve aktif çizim önizlemeleri sırasında 100.000+ nesneyi 0.2 ms'de basar!
        private SKBitmap _sceneCacheBitmap;
        private bool _sceneCacheForceDirty = true;
        private CadDocument _cachedDocRef;
        private int _cachedDocRev = -1;
        private int _cachedSelRev = -1;
        private int _cachedWidth = -1;
        private int _cachedHeight = -1;
        private double _cachedPanX = double.NaN;
        private double _cachedPanY = double.NaN;
        private double _cachedZoom = double.NaN;
        private bool _cachedShowGrid;
        private int _cachedOpenMarkerCount = -1;
        private int _cachedBranchMarkerCount = -1;

        public bool ShowGrid { get; set; } = true;
        public List<Point2D> OpenContourMarkers { get; } = new List<Point2D>();
        public List<Point2D> BranchContourMarkers { get; } = new List<Point2D>();
        public DynamicInputState DynamicInput { get; } = new DynamicInputState();
        public TrackingEngine Tracking { get; } = new TrackingEngine();
        public QuickMeasureService QuickMeasure { get; } = new QuickMeasureService();

        public void InvalidateSceneCache()
        {
            _sceneCacheForceDirty = true;
        }

        private static SKTypeface GetCachedTypeface(string familyName, SKFontStyle style)
        {
            string safeFamily = string.IsNullOrWhiteSpace(familyName) ? "Arial" : familyName.Trim();
            string key = string.Concat(safeFamily, "|", (int)style.Weight, "|", (int)style.Slant);

            lock (TypefaceLock)
            {
                if (TypefaceCache.TryGetValue(key, out SKTypeface cached) && cached != null)
                    return cached;

                SKTypeface created = SKTypeface.FromFamilyName(safeFamily, style) ?? SKTypeface.Default;
                TypefaceCache[key] = created;
                return created;
            }
        }

        public void Render(
            SKCanvas canvas,
            float width,
            float height,
            ViewportCamera camera,
            CadDocument document,
            IEditorTool activeTool,
            SnapResult? currentSnap,
            SKPoint? cursorScreen,
            Point2D cursorWorldForHud,
            bool showPickbox,
            IReadOnlyList<GripHandle> grips = null,
            GripHandle? hoveredOrActiveGrip = null,
            QuickMeasureResult? quickMeasureResult = null)
        {
            camera.UpdateViewportSize(width, height);

            int pixelW = Math.Max(1, (int)Math.Round(width));
            int pixelH = Math.Max(1, (int)Math.Round(height));

            EnsureSceneCacheRendered(pixelW, pixelH, width, height, camera, document);
            if (_sceneCacheBitmap != null)
            {
                canvas.DrawBitmap(_sceneCacheBitmap, 0f, 0f);
            }
            else
            {
                RenderStaticSceneDirect(canvas, width, height, camera, document);
            }

            activeTool?.RenderPreview(canvas, camera);

            Tracking.Render(canvas, camera);
            QuickMeasure.Render(canvas, camera, quickMeasureResult);

            if (grips != null && grips.Count > 0)
            {
                DrawGrips(canvas, camera, grips, hoveredOrActiveGrip);
            }

            _snapOverlay.Render(canvas, camera, currentSnap);

            DrawUcsCornerIcon(canvas, height);

            if (cursorScreen.HasValue)
            {
                DrawCrosshair(canvas, width, height, cursorScreen.Value, showPickbox);
                DynamicInput.Render(
                    canvas,
                    width,
                    height,
                    cursorScreen.Value,
                    cursorWorldForHud,
                    activeTool?.GetDynamicBasePoint(),
                    activeTool?.Name ?? "SELECT");
            }
        }

        private void EnsureSceneCacheRendered(
            int pixelW,
            int pixelH,
            float width,
            float height,
            ViewportCamera camera,
            CadDocument document)
        {
            int docRev = document != null ? document.DocumentRevision : 0;
            int selRev = document != null ? document.SelectionRevision : 0;
            int markerCount = OpenContourMarkers.Count;
            int branchCount = BranchContourMarkers.Count;

            bool isSameState =
                !_sceneCacheForceDirty &&
                _sceneCacheBitmap != null &&
                ReferenceEquals(_cachedDocRef, document) &&
                _cachedDocRev == docRev &&
                _cachedSelRev == selRev &&
                _cachedWidth == pixelW &&
                _cachedHeight == pixelH &&
                _cachedPanX == camera.PanX &&
                _cachedPanY == camera.PanY &&
                _cachedZoom == camera.ZoomScale &&
                _cachedShowGrid == ShowGrid &&
                _cachedOpenMarkerCount == markerCount &&
                _cachedBranchMarkerCount == branchCount;

            if (isSameState)
                return;

            if (_sceneCacheBitmap == null || _sceneCacheBitmap.Width != pixelW || _sceneCacheBitmap.Height != pixelH)
            {
                _sceneCacheBitmap?.Dispose();
                _sceneCacheBitmap = new SKBitmap(pixelW, pixelH, SKColorType.Bgra8888, SKAlphaType.Premul);
            }

            using (var offCanvas = new SKCanvas(_sceneCacheBitmap))
            {
                RenderStaticSceneDirect(offCanvas, width, height, camera, document);
            }

            _sceneCacheForceDirty = false;
            _cachedDocRef = document;
            _cachedDocRev = docRev;
            _cachedSelRev = selRev;
            _cachedWidth = pixelW;
            _cachedHeight = pixelH;
            _cachedPanX = camera.PanX;
            _cachedPanY = camera.PanY;
            _cachedZoom = camera.ZoomScale;
            _cachedShowGrid = ShowGrid;
            _cachedOpenMarkerCount = markerCount;
            _cachedBranchMarkerCount = branchCount;
        }

        private void RenderStaticSceneDirect(
            SKCanvas canvas,
            float width,
            float height,
            ViewportCamera camera,
            CadDocument document)
        {
            canvas.Clear(BackgroundColor);

            if (ShowGrid)
            {
                DrawDecadeGridAndAxes(canvas, width, height, camera);
            }
            else
            {
                DrawOriginMarkerOnly(canvas, width, height, camera);
            }

            if (document != null)
            {
                DrawEntities(canvas, camera, document);
            }

            if (OpenContourMarkers.Count > 0 || BranchContourMarkers.Count > 0)
            {
                DrawOpenContourMarkers(canvas, camera);
            }
        }

        private void DrawDecadeGridAndAxes(SKCanvas canvas, float width, float height, ViewportCamera camera)
        {
            double step = camera.GetDecadeGridStep();
            Point2D topLeft = camera.ScreenToWorld(0.0, 0.0);
            Point2D bottomRight = camera.ScreenToWorld(width, height);

            double minX = Math.Min(topLeft.X, bottomRight.X);
            double maxX = Math.Max(topLeft.X, bottomRight.X);
            double minY = Math.Min(topLeft.Y, bottomRight.Y);
            double maxY = Math.Max(topLeft.Y, bottomRight.Y);

            long startIdxX = (long)Math.Floor(minX / step);
            long endIdxX = (long)Math.Ceiling(maxX / step);
            long startIdxY = (long)Math.Floor(minY / step);
            long endIdxY = (long)Math.Ceiling(maxY / step);

            if (endIdxX - startIdxX <= 500)
            {
                for (long ix = startIdxX; ix <= endIdxX; ix++)
                {
                    if (ix == 0) continue;
                    double wx = ix * step;
                    camera.WorldToScreenDouble(wx, 0.0, out double sx, out _);
                    if (sx < -2.0 || sx > width + 2.0) continue;
                    var paint = (ix % 10 == 0) ? _majorGridPaint : _minorGridPaint;
                    canvas.DrawLine((float)sx, 0f, (float)sx, height, paint);
                }
            }

            if (endIdxY - startIdxY <= 500)
            {
                for (long iy = startIdxY; iy <= endIdxY; iy++)
                {
                    if (iy == 0) continue;
                    double wy = iy * step;
                    camera.WorldToScreenDouble(0.0, wy, out _, out double sy);
                    if (sy < -2.0 || sy > height + 2.0) continue;
                    var paint = (iy % 10 == 0) ? _majorGridPaint : _minorGridPaint;
                    canvas.DrawLine(0f, (float)sy, width, (float)sy, paint);
                }
            }

            // Dünya eksenleri (X=0, Y=0)
            camera.WorldToScreenDouble(0.0, 0.0, out double ox, out double oy);
            if (oy >= -2.0 && oy <= height + 2.0)
                canvas.DrawLine(0f, (float)oy, width, (float)oy, _axisXPaint);
            if (ox >= -2.0 && ox <= width + 2.0)
                canvas.DrawLine((float)ox, 0f, (float)ox, height, _axisYPaint);
        }

        private void DrawOriginMarkerOnly(SKCanvas canvas, float width, float height, ViewportCamera camera)
        {
            camera.WorldToScreenDouble(0.0, 0.0, out double ox, out double oy);
            if (ox >= -20.0 && ox <= width + 20.0 && oy >= -20.0 && oy <= height + 20.0)
            {
                canvas.DrawLine((float)ox - 12f, (float)oy, (float)ox + 12f, (float)oy, _axisXPaint);
                canvas.DrawLine((float)ox, (float)oy - 12f, (float)ox, (float)oy + 12f, _axisYPaint);
            }
        }

        private void DrawOpenContourMarkers(SKCanvas canvas, ViewportCamera camera)
        {
            // 1. Açık kontur uçları (kırmızı hedef halkası; 0.001 mm gibi çok yakın çift uçlarda zoom'a göre birbirine karışmadan ayrışır)
            int openCount = OpenContourMarkers.Count;
            for (int i = 0; i < openCount; i++)
            {
                camera.WorldToScreenDouble(OpenContourMarkers[i].X, OpenContourMarkers[i].Y, out double sx, out double sy);
                if (sx < -36 || sx > camera.ViewportWidth + 36 || sy < -36 || sy > camera.ViewportHeight + 36)
                    continue;

                double nearestOtherPx = double.PositiveInfinity;
                if (openCount <= 512)
                {
                    for (int j = 0; j < openCount; j++)
                    {
                        if (i == j) continue;
                        camera.WorldToScreenDouble(OpenContourMarkers[j].X, OpenContourMarkers[j].Y, out double ox, out double oy);
                        double dx = sx - ox;
                        double dy = sy - oy;
                        double dPx = Math.Sqrt(dx * dx + dy * dy);
                        if (dPx < nearestOtherPx) nearestOtherPx = dPx;
                    }
                }

                float radius = 11.5f;
                bool drawOuterBeacon = false;
                if (nearestOtherPx < 2.5)
                {
                    // Uzak zoom'da 0.001 mm aralığın iki ucu üst üste bindiğinde uzaktan hemen fark edilen çift halka çiz
                    radius = 11.5f;
                    drawOuterBeacon = true;
                }
                else if (nearestOtherPx < 28.0)
                {
                    // Mikro-zoom'da iki uç birbirinden ayrılırken halkaları örtüşmeyecek şekilde ölçekle
                    radius = (float)Math.Max(4.5, Math.Min(11.5, nearestOtherPx * 0.38));
                }

                var sp = new SKPoint((float)sx, (float)sy);
                canvas.DrawCircle(sp, radius, _openEndpointFillPaint);
                canvas.DrawCircle(sp, radius, _openEndpointCirclePaint);
                if (drawOuterBeacon)
                {
                    canvas.DrawCircle(sp, 16.5f, _openEndpointOuterHaloPaint);
                }
                canvas.DrawCircle(sp, 2.0f, _openEndpointCirclePaint);
            }

            // 2. Kesilmemiş 3'lü T-kavşak / dallanma noktaları (turuncu elmas + merkez nokta)
            for (int i = 0; i < BranchContourMarkers.Count; i++)
            {
                camera.WorldToScreenDouble(BranchContourMarkers[i].X, BranchContourMarkers[i].Y, out double sx, out double sy);
                if (sx < -36 || sx > camera.ViewportWidth + 36 || sy < -36 || sy > camera.ViewportHeight + 36)
                    continue;

                float fx = (float)sx;
                float fy = (float)sy;
                const float r = 10.5f;
                if (_threadArrowPath == null)
                    _threadArrowPath = new SKPath();
                else
                    _threadArrowPath.Reset();

                _threadArrowPath.MoveTo(fx, fy - r);
                _threadArrowPath.LineTo(fx + r, fy);
                _threadArrowPath.LineTo(fx, fy + r);
                _threadArrowPath.LineTo(fx - r, fy);
                _threadArrowPath.Close();

                canvas.DrawPath(_threadArrowPath, _branchJunctionFillPaint);
                canvas.DrawPath(_threadArrowPath, _branchJunctionPaint);
                _threadArrowPath.Reset();
                canvas.DrawCircle(fx, fy, 2.0f, _branchJunctionPaint);
            }
        }

        private void DrawEntities(SKCanvas canvas, ViewportCamera camera, CadDocument document)
        {
            int totalCount = document.Entities.Count;
            if (totalCount == 0)
                return;

            Point2D wTL = camera.ScreenToWorld(-24.0, -24.0);
            Point2D wBR = camera.ScreenToWorld(camera.ViewportWidth + 24.0, camera.ViewportHeight + 24.0);
            var viewWorldBox = new BoundingBox2D(wTL, wBR);

            IReadOnlyList<CadEntity> drawList;
            if (totalCount > 250)
            {
                document.QuerySpatial(viewWorldBox, _visibleEntitiesScratch);
                if (_visibleEntitiesScratch.Count == 0)
                    return;
                if (_visibleEntitiesScratch.Count > 1)
                    _visibleEntitiesScratch.Sort((a, b) => a.DrawOrderIndex.CompareTo(b.DrawOrderIndex));
                drawList = _visibleEntitiesScratch;
            }
            else
            {
                drawList = document.Entities;
            }

            double zoom = camera.ZoomScale;
            bool denseScene = drawList.Count > 15000;
            _entityPaint.IsAntialias = !denseScene;

            // 1. Aşama: Altlık referans görselleri (CadRasterImage) tüm vektör çizgilerin altına çiz
            //    böylece görselin üzerinden çizilen çizgiler her zaman net ve üstte görünür!
            for (int i = 0; i < drawList.Count; i++)
            {
                if (!(drawList[i] is CadRasterImage bgImg))
                    continue;
                if (!document.IsLayerVisible(bgImg.Layer))
                    continue;

                BoundingBox2D ib = bgImg.GetBounds();
                if (ib.IsEmpty || !viewWorldBox.Intersects(ib))
                    continue;

                DrawRasterImageEntity(canvas, camera, bgImg, isGhostPreview: false);
                if (bgImg.IsSelected)
                {
                    bgImg.GetWorldCorners(out Point2D bl, out Point2D br, out Point2D tr, out Point2D tl);
                    DrawClippedWorldSegment(canvas, camera, bl, br, _selectionGlowPaint);
                    DrawClippedWorldSegment(canvas, camera, br, tr, _selectionGlowPaint);
                    DrawClippedWorldSegment(canvas, camera, tr, tl, _selectionGlowPaint);
                    DrawClippedWorldSegment(canvas, camera, tl, bl, _selectionGlowPaint);
                    DrawClippedWorldSegment(canvas, camera, bl, br, _selectionCorePaint);
                    DrawClippedWorldSegment(canvas, camera, br, tr, _selectionCorePaint);
                    DrawClippedWorldSegment(canvas, camera, tr, tl, _selectionCorePaint);
                    DrawClippedWorldSegment(canvas, camera, tl, bl, _selectionCorePaint);
                }
            }

            // 2. Aşama: Tüm CAD vektör nesneleri
            for (int i = 0; i < drawList.Count; i++)
            {
                var entity = drawList[i];
                if (entity is CadRasterImage)
                    continue;
                if (!document.IsLayerVisible(entity.Layer))
                    continue;

                BoundingBox2D eb = entity.GetBounds();
                if (eb.IsEmpty || !viewWorldBox.Intersects(eb))
                    continue;

                // Gözle görülemeyecek çeyrek piksel altı mikro-detayları atla, ~1 px olanları tek nokta/çizgi olarak sadeleştir
                double screenSpan = Math.Max(eb.Width, eb.Height) * zoom;
                if (screenSpan < 0.30 && !entity.IsSelected)
                    continue;

                if (entity.IsSelected)
                {
                    if (screenSpan < 0.45 && !(entity is CadText))
                    {
                        camera.WorldToScreenDouble(eb.MinX, eb.MinY, out double sx, out double sy);
                        float fx = (float)sx;
                        float fy = (float)sy;
                        canvas.DrawLine(fx - 0.6f, fy, fx + 0.6f, fy, _selectionGlowPaint);
                        canvas.DrawLine(fx - 0.6f, fy, fx + 0.6f, fy, _selectionCorePaint);
                        continue;
                    }

                    _selectionCorePaint.PathEffect = GetLineTypeEffect(entity.LineType);
                    DrawSingleEntity(canvas, camera, entity, _selectionGlowPaint);
                    DrawSingleEntity(canvas, camera, entity, _selectionCorePaint);
                    _selectionCorePaint.PathEffect = null;
                }
                else
                {
                    CadColor resolved = document.ResolveEntityColor(entity);
                    _entityPaint.Color = new SKColor(resolved.R, resolved.G, resolved.B);

                    if (screenSpan < 0.45 && !(entity is CadText))
                    {
                        camera.WorldToScreenDouble(eb.MinX, eb.MinY, out double sx, out double sy);
                        float fx = (float)sx;
                        float fy = (float)sy;
                        _entityPaint.PathEffect = null;
                        canvas.DrawLine(fx, fy, fx + 0.65f, fy, _entityPaint);
                        continue;
                    }

                    _entityPaint.PathEffect = GetLineTypeEffect(entity.LineType);
                    DrawSingleEntity(canvas, camera, entity, _entityPaint);
                    _entityPaint.PathEffect = null;
                }
            }

            _entityPaint.IsAntialias = true;
        }

        private static SKPathEffect GetLineTypeEffect(string lineType)
        {
            if (string.IsNullOrEmpty(lineType) || string.Equals(lineType, "Continuous", StringComparison.OrdinalIgnoreCase))
                return null;
            if (string.Equals(lineType, "Dashed", StringComparison.OrdinalIgnoreCase))
                return DashEffect;
            if (string.Equals(lineType, "Center", StringComparison.OrdinalIgnoreCase))
                return CenterEffect;
            if (string.Equals(lineType, "Dot", StringComparison.OrdinalIgnoreCase))
                return DotEffect;
            return null;
        }

        public static void DrawSingleEntity(SKCanvas canvas, ViewportCamera camera, CadEntity entity, SKPaint paint)
        {
            switch (entity)
            {
                case CadLine line:
                {
                    DrawClippedWorldSegment(canvas, camera, line.Start, line.End, paint);
                    break;
                }

                case CadPolyline poly:
                {
                    DrawPolylineOptimized(canvas, camera, poly, paint);
                    break;
                }

                case CadCircle circle:
                {
                    DrawWorldArc(canvas, camera, circle.Center, circle.Radius, 0.0, 360.0, paint, forceFullCircle: true);
                    break;
                }

                case CadArc arc:
                {
                    DrawWorldArc(
                        canvas,
                        camera,
                        arc.Center,
                        arc.Radius,
                        arc.StartAngle,
                        arc.EndAngle,
                        paint,
                        forceFullCircle: false,
                        exactStartOverride: arc.StartPoint,
                        exactEndOverride: arc.EndPoint);
                    break;
                }

                case CadText text:
                {
                    DrawTextEntity(canvas, camera, text, paint.Color);
                    break;
                }

                case CadDimension dim:
                {
                    DrawDimensionEntity(canvas, camera, dim, paint);
                    break;
                }

                case CadRasterImage img:
                {
                    DrawRasterImageEntity(canvas, camera, img, isGhostPreview: true);
                    img.GetWorldCorners(out Point2D bl, out Point2D br, out Point2D tr, out Point2D tl);
                    DrawClippedWorldSegment(canvas, camera, bl, br, paint);
                    DrawClippedWorldSegment(canvas, camera, br, tr, paint);
                    DrawClippedWorldSegment(canvas, camera, tr, tl, paint);
                    DrawClippedWorldSegment(canvas, camera, tl, bl, paint);
                    break;
                }
            }
        }

        private static void DrawPolylineOptimized(SKCanvas canvas, ViewportCamera camera, CadPolyline poly, SKPaint paint)
        {
            int segs = poly.SegmentCount;
            if (segs == 0) return;

            if (segs <= 2)
            {
                for (int s = 0; s < segs; s++)
                {
                    poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                    if (Math.Abs(bulge) > 1e-6 &&
                        GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                    {
                        Point2D ccwStart = bulge > 0.0 ? p1 : p2;
                        Point2D ccwEnd = bulge > 0.0 ? p2 : p1;
                        DrawWorldArc(canvas, camera, c, r, sDeg, eDeg, paint, false, ccwStart, ccwEnd);
                    }
                    else
                    {
                        DrawClippedWorldSegment(canvas, camera, p1, p2, paint);
                    }
                }
                return;
            }

            if (_threadPolylinePath == null)
                _threadPolylinePath = new SKPath();
            else
                _threadPolylinePath.Reset();

            const double margin = 2048.0;
            double minX = -margin;
            double maxX = camera.ViewportWidth + margin;
            double minY = -margin;
            double maxY = camera.ViewportHeight + margin;

            bool hasPathChain = false;
            float lastPx = float.NaN;
            float lastPy = float.NaN;

            for (int s = 0; s < segs; s++)
            {
                poly.GetSegment(s, out Point2D p1, out Point2D p2, out double bulge);
                if (Math.Abs(bulge) > 1e-6 &&
                    GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D c, out double r, out double sDeg, out double eDeg))
                {
                    if (!_threadPolylinePath.IsEmpty)
                    {
                        canvas.DrawPath(_threadPolylinePath, paint);
                        _threadPolylinePath.Reset();
                    }
                    hasPathChain = false;
                    Point2D ccwStart = bulge > 0.0 ? p1 : p2;
                    Point2D ccwEnd = bulge > 0.0 ? p2 : p1;
                    DrawWorldArc(canvas, camera, c, r, sDeg, eDeg, paint, false, ccwStart, ccwEnd);
                    continue;
                }

                camera.WorldToScreenDouble(p1.X, p1.Y, out double x0, out double y0);
                camera.WorldToScreenDouble(p2.X, p2.Y, out double x1, out double y1);

                double dx = x1 - x0;
                double dy = y1 - y0;
                double t0 = 0.0;
                double t1 = 1.0;

                if (!ClipTest(-dx, x0 - minX, ref t0, ref t1) ||
                    !ClipTest(dx, maxX - x0, ref t0, ref t1) ||
                    !ClipTest(-dy, y0 - minY, ref t0, ref t1) ||
                    !ClipTest(dy, maxY - y0, ref t0, ref t1))
                {
                    hasPathChain = false;
                    continue;
                }

                float cx0 = (float)(x0 + t0 * dx);
                float cy0 = (float)(y0 + t0 * dy);
                float cx1 = (float)(x0 + t1 * dx);
                float cy1 = (float)(y0 + t1 * dy);

                // Piksel-altı (< 0.45 px) yoğun ara köşeleri zinciri koparmadan birleştir
                if (hasPathChain && t0 == 0.0 && Math.Abs(cx0 - lastPx) <= 0.65f && Math.Abs(cy0 - lastPy) <= 0.65f)
                {
                    float stepDx = cx1 - lastPx;
                    float stepDy = cy1 - lastPy;
                    if (stepDx * stepDx + stepDy * stepDy < 0.20f && s < segs - 1)
                    {
                        continue;
                    }
                    _threadPolylinePath.LineTo(cx1, cy1);
                }
                else
                {
                    _threadPolylinePath.MoveTo(cx0, cy0);
                    _threadPolylinePath.LineTo(cx1, cy1);
                }

                lastPx = cx1;
                lastPy = cy1;
                hasPathChain = (t1 == 1.0);
            }

            if (!_threadPolylinePath.IsEmpty)
            {
                canvas.DrawPath(_threadPolylinePath, paint);
                _threadPolylinePath.Reset();
            }
        }

        /// <summary>
        /// Liang-Barsky 64-bit double ekran uzayı kırpması:
        /// 0.001 mm mikro-zoom seviyelerinde ±50.000.000 px koordinatların float32 titremesini %100 engeller.
        /// </summary>
        public static void DrawClippedWorldSegment(
            SKCanvas canvas,
            ViewportCamera camera,
            Point2D w1,
            Point2D w2,
            SKPaint paint)
        {
            camera.WorldToScreenDouble(w1.X, w1.Y, out double x0, out double y0);
            camera.WorldToScreenDouble(w2.X, w2.Y, out double x1, out double y1);

            const double margin = 2048.0;
            double minX = -margin;
            double maxX = camera.ViewportWidth + margin;
            double minY = -margin;
            double maxY = camera.ViewportHeight + margin;

            double dx = x1 - x0;
            double dy = y1 - y0;
            double t0 = 0.0;
            double t1 = 1.0;

            if (!ClipTest(-dx, x0 - minX, ref t0, ref t1)) return;
            if (!ClipTest(dx, maxX - x0, ref t0, ref t1)) return;
            if (!ClipTest(-dy, y0 - minY, ref t0, ref t1)) return;
            if (!ClipTest(dy, maxY - y0, ref t0, ref t1)) return;

            double cx0 = x0 + t0 * dx;
            double cy0 = y0 + t0 * dy;
            double cx1 = x0 + t1 * dx;
            double cy1 = y0 + t1 * dy;

            canvas.DrawLine((float)cx0, (float)cy0, (float)cx1, (float)cy1, paint);
        }

        private static bool ClipTest(double p, double q, ref double t0, ref double t1)
        {
            if (Math.Abs(p) < 1e-12)
                return q >= 0.0;

            double r = q / p;
            if (p < 0.0)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }

        public static void DrawWorldArc(
            SKCanvas canvas,
            ViewportCamera camera,
            Point2D center,
            double radius,
            double startAngleWorldCCW,
            double endAngleWorldCCW,
            SKPaint paint,
            bool forceFullCircle = false,
            Point2D? exactStartOverride = null,
            Point2D? exactEndOverride = null)
        {
            double srDouble = radius * camera.ZoomScale;
            if (srDouble < 0.35) return;

            camera.WorldToScreenDouble(center.X, center.Y, out double scx, out double scy);

            // Görünüm penceresi çemberin tamamen dışındaysa veya tamamen boş içindeyse erken çık
            double nearestX = Math.Max(0.0, Math.Min(scx, camera.ViewportWidth));
            double nearestY = Math.Max(0.0, Math.Min(scy, camera.ViewportHeight));
            double minDistToViewport = Math.Sqrt((scx - nearestX) * (scx - nearestX) + (scy - nearestY) * (scy - nearestY));
            if (minDistToViewport > srDouble + 24.0)
                return;

            double dCorner1 = Math.Sqrt(scx * scx + scy * scy);
            double dCorner2 = Math.Sqrt((scx - camera.ViewportWidth) * (scx - camera.ViewportWidth) + scy * scy);
            double dCorner3 = Math.Sqrt(scx * scx + (scy - camera.ViewportHeight) * (scy - camera.ViewportHeight));
            double dCorner4 = Math.Sqrt((scx - camera.ViewportWidth) * (scx - camera.ViewportWidth) + (scy - camera.ViewportHeight) * (scy - camera.ViewportHeight));
            double maxDistToViewport = Math.Max(Math.Max(dCorner1, dCorner2), Math.Max(dCorner3, dCorner4));
            if (maxDistToViewport < srDouble - 24.0)
                return;

            double sweep = forceFullCircle ? 360.0 : GeometryMath.GetSweepDegreesCCW(startAngleWorldCCW, endAngleWorldCCW);
            bool isFullCircle = forceFullCircle || sweep >= 359.999999;

            // Normal/uzak zoom seviyelerinde (sr <= 512 px) doğrudan donanım hızlandırmalı SKCanvas.DrawCircle / DrawArc kullan
            if (srDouble <= 512.0)
            {
                float fx = (float)scx;
                float fy = (float)scy;
                float fr = (float)srDouble;

                if (isFullCircle)
                {
                    canvas.DrawCircle(fx, fy, fr, paint);
                }
                else
                {
                    var oval = new SKRect(fx - fr, fy - fr, fx + fr, fy + fr);
                    canvas.DrawArc(oval, (float)(-startAngleWorldCCW), (float)(-sweep), false, paint);
                }
                return;
            }

            // Yakın ve ekstrem mikro-zoom (sr > 512 px, 0.001 mm ve altı dahil):
            // Float32 titremesini ve yay uçlarında oluşan sahte kopuklukları %100 önlemek için
            // görünür açı penceresini 64-bit double hassasiyetle tam başlangıç/bitiş noktalarına kilitleyerek çiz!
            Point2D wTL = camera.ScreenToWorld(-64.0, -64.0);
            Point2D wBR = camera.ScreenToWorld(camera.ViewportWidth + 64.0, camera.ViewportHeight + 64.0);
            double viewMinX = Math.Min(wTL.X, wBR.X);
            double viewMaxX = Math.Max(wTL.X, wBR.X);
            double viewMinY = Math.Min(wTL.Y, wBR.Y);
            double viewMaxY = Math.Max(wTL.Y, wBR.Y);

            double winStartDeg;
            double winSpanDeg;

            if (center.X >= viewMinX && center.X <= viewMaxX && center.Y >= viewMinY && center.Y <= viewMaxY)
            {
                winStartDeg = 0.0;
                winSpanDeg = 360.0;
            }
            else
            {
                Point2D boxCenter = new Point2D((viewMinX + viewMaxX) * 0.5, (viewMinY + viewMaxY) * 0.5);
                double refAng = center.AngleToDegrees(boxCenter);

                double minDelta = double.PositiveInfinity;
                double maxDelta = double.NegativeInfinity;
                Point2D[] corners =
                {
                    new Point2D(viewMinX, viewMinY),
                    new Point2D(viewMaxX, viewMinY),
                    new Point2D(viewMaxX, viewMaxY),
                    new Point2D(viewMinX, viewMaxY)
                };

                for (int k = 0; k < 4; k++)
                {
                    double cAng = center.AngleToDegrees(corners[k]);
                    double signedDiff = ((cAng - refAng + 540.0) % 360.0) - 180.0;
                    if (signedDiff < minDelta) minDelta = signedDiff;
                    if (signedDiff > maxDelta) maxDelta = signedDiff;
                }

                double padDeg = Math.Max(1e-5, (48.0 / srDouble) * (180.0 / Math.PI));
                winStartDeg = refAng + minDelta - padDeg;
                winSpanDeg = Math.Min(360.0, (maxDelta - minDelta) + 2.0 * padDeg);
            }

            if (isFullCircle)
            {
                DrawArcSweepInterval(
                    canvas,
                    camera,
                    center,
                    radius,
                    srDouble,
                    winStartDeg,
                    0.0,
                    winSpanDeg,
                    360.0,
                    true,
                    Point2D.Zero,
                    Point2D.Zero,
                    paint);
                return;
            }

            if (sweep <= 1e-11)
                return;

            Point2D exactStart = exactStartOverride ?? Point2D.Polar(center, radius, startAngleWorldCCW);
            Point2D exactEnd = exactEndOverride ?? Point2D.Polar(center, radius, endAngleWorldCCW);

            if (winSpanDeg >= 359.999)
            {
                DrawArcSweepInterval(
                    canvas,
                    camera,
                    center,
                    radius,
                    srDouble,
                    startAngleWorldCCW,
                    0.0,
                    sweep,
                    sweep,
                    false,
                    exactStart,
                    exactEnd,
                    paint);
                return;
            }

            double u0 = GeometryMath.NormalizeAngleDegrees(winStartDeg - startAngleWorldCCW);
            double u1 = u0 + winSpanDeg;

            double lo1 = Math.Max(0.0, u0);
            double hi1 = Math.Min(sweep, u1);
            if (hi1 - lo1 > 1e-11)
            {
                DrawArcSweepInterval(
                    canvas,
                    camera,
                    center,
                    radius,
                    srDouble,
                    startAngleWorldCCW,
                    lo1,
                    hi1,
                    sweep,
                    false,
                    exactStart,
                    exactEnd,
                    paint);
            }

            double lo2 = Math.Max(0.0, u0 - 360.0);
            double hi2 = Math.Min(sweep, u1 - 360.0);
            if (hi2 - lo2 > 1e-11)
            {
                DrawArcSweepInterval(
                    canvas,
                    camera,
                    center,
                    radius,
                    srDouble,
                    startAngleWorldCCW,
                    lo2,
                    hi2,
                    sweep,
                    false,
                    exactStart,
                    exactEnd,
                    paint);
            }
        }

        private static void DrawArcSweepInterval(
            SKCanvas canvas,
            ViewportCamera camera,
            Point2D center,
            double radius,
            double srDouble,
            double baseStartDeg,
            double offsetLoDeg,
            double offsetHiDeg,
            double totalArcSweepDeg,
            bool isFullCircle,
            Point2D exactStartPt,
            Point2D exactEndPt,
            SKPaint paint)
        {
            double spanDeg = offsetHiDeg - offsetLoDeg;
            if (spanDeg <= 1e-11)
                return;

            double arcPixels = srDouble * (spanDeg * Math.PI / 180.0);
            int steps = Math.Max(4, Math.Min(256, (int)Math.Ceiling(arcPixels / 10.0)));

            Point2D prevPt = (!isFullCircle && offsetLoDeg <= 1e-11)
                ? exactStartPt
                : Point2D.Polar(center, radius, baseStartDeg + offsetLoDeg);

            for (int i = 1; i <= steps; i++)
            {
                Point2D curPt;
                if (!isFullCircle && i == steps && Math.Abs(offsetHiDeg - totalArcSweepDeg) <= 1e-11)
                {
                    curPt = exactEndPt;
                }
                else
                {
                    double off = offsetLoDeg + (spanDeg * i) / steps;
                    curPt = Point2D.Polar(center, radius, baseStartDeg + off);
                }

                DrawClippedWorldSegment(canvas, camera, prevPt, curPt, paint);
                prevPt = curPt;
            }
        }

        public static void DrawDimensionEntity(SKCanvas canvas, ViewportCamera camera, CadDimension dim, SKPaint strokePaint)
        {
            dim.ComputeGeometry(
                out Point2D ext1Start,
                out Point2D ext1End,
                out Point2D ext2Start,
                out Point2D ext2End,
                out Point2D dimLineA,
                out Point2D dimLineB,
                out Point2D textCenter);

            if (_threadDimLinePaint == null)
                _threadDimLinePaint = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true };
            if (_threadDimArrowFill == null)
                _threadDimArrowFill = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
            if (_threadDimMaskPaint == null)
                _threadDimMaskPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = BackgroundColor, IsAntialias = false };
            if (_threadTextPaint == null)
                _threadTextPaint = new SKPaint { IsAntialias = true };

            _threadDimLinePaint.StrokeWidth = Math.Max(1.2f, strokePaint.StrokeWidth * 0.85f);
            _threadDimLinePaint.Color = strokePaint.Color;
            _threadDimLinePaint.PathEffect = strokePaint.PathEffect;
            _threadDimArrowFill.Color = strokePaint.Color;

            DrawClippedWorldSegment(canvas, camera, ext1Start, ext1End, _threadDimLinePaint);
            DrawClippedWorldSegment(canvas, camera, ext2Start, ext2End, _threadDimLinePaint);
            DrawClippedWorldSegment(canvas, camera, dimLineA, dimLineB, _threadDimLinePaint);
            _threadDimLinePaint.PathEffect = null;

            camera.WorldToScreenDouble(dimLineA.X, dimLineA.Y, out double sAx, out double sAy);
            camera.WorldToScreenDouble(dimLineB.X, dimLineB.Y, out double sBx, out double sBy);

            double spanPx = Math.Sqrt((sBx - sAx) * (sBx - sAx) + (sBy - sAy) * (sBy - sAy));
            float arrowLenPx = (float)Math.Max(5.0, Math.Min(26.0, dim.ArrowSize * camera.ZoomScale));

            if (spanPx > 3.0)
            {
                float ux = (float)((sBx - sAx) / spanPx);
                float uy = (float)((sBy - sAy) / spanPx);
                bool arrowsInside = spanPx >= arrowLenPx * 2.4;

                if (sAx >= -100 && sAx <= camera.ViewportWidth + 100 && sAy >= -100 && sAy <= camera.ViewportHeight + 100)
                    DrawArrowhead(canvas, new SKPoint((float)sAx, (float)sAy), arrowsInside ? ux : -ux, arrowsInside ? uy : -uy, arrowLenPx, _threadDimArrowFill);
                if (sBx >= -100 && sBx <= camera.ViewportWidth + 100 && sBy >= -100 && sBy <= camera.ViewportHeight + 100)
                    DrawArrowhead(canvas, new SKPoint((float)sBx, (float)sBy), arrowsInside ? -ux : ux, arrowsInside ? -uy : uy, arrowLenPx, _threadDimArrowFill);
            }

            double rawTextPx = dim.TextHeight * camera.ZoomScale;
            if (rawTextPx < 2.0)
                return;

            camera.WorldToScreenDouble(textCenter.X, textCenter.Y, out double tcx, out double tcy);
            if (tcx >= -400 && tcx <= camera.ViewportWidth + 400 && tcy >= -400 && tcy <= camera.ViewportHeight + 400)
            {
                string label = dim.FormatDisplayText();
                float textPx = (float)Math.Max(9.0, Math.Min(42.0, rawTextPx));

                _threadTextPaint.Color = strokePaint.Color;
                _threadTextPaint.TextSize = textPx;
                _threadTextPaint.Typeface = GetCachedTypeface("Arial", SKFontStyle.Bold);

                float tw = _threadTextPaint.MeasureText(label);
                canvas.Save();
                canvas.Translate((float)tcx, (float)tcy);
                if (dim.IsVertical)
                    canvas.RotateDegrees(-90f);

                var maskRect = new SKRect(-tw * 0.5f - 4f, -textPx * 0.85f, tw * 0.5f + 4f, textPx * 0.25f);
                canvas.DrawRect(maskRect, _threadDimMaskPaint);
                canvas.DrawText(label, -tw * 0.5f, -textPx * 0.08f, _threadTextPaint);
                canvas.Restore();
            }
        }

        private static void DrawArrowhead(SKCanvas canvas, SKPoint tip, float dirX, float dirY, float len, SKPaint fillPaint)
        {
            float halfWidth = len * 0.32f;
            float baseX = tip.X + dirX * len;
            float baseY = tip.Y + dirY * len;
            float nx = -dirY;
            float ny = dirX;

            if (_threadArrowPath == null)
                _threadArrowPath = new SKPath();
            else
                _threadArrowPath.Reset();

            _threadArrowPath.MoveTo(tip);
            _threadArrowPath.LineTo(baseX + nx * halfWidth, baseY + ny * halfWidth);
            _threadArrowPath.LineTo(baseX - nx * halfWidth, baseY - ny * halfWidth);
            _threadArrowPath.Close();
            canvas.DrawPath(_threadArrowPath, fillPaint);
            _threadArrowPath.Reset();
        }

        private void DrawGrips(
            SKCanvas canvas,
            ViewportCamera camera,
            IReadOnlyList<GripHandle> grips,
            GripHandle? hoveredOrActiveGrip)
        {
            const float halfNormal = 3.5f; // 7x7 ekran pikseli
            const float halfHot = 4.2f;    // Hover/aktif tutamaç hafif vurgulu (#FF4500)

            for (int i = 0; i < grips.Count; i++)
            {
                var g = grips[i];
                camera.WorldToScreenDouble(g.WorldPosition.X, g.WorldPosition.Y, out double sx, out double sy);
                if (sx < -20 || sx > camera.ViewportWidth + 20 || sy < -20 || sy > camera.ViewportHeight + 20)
                    continue;

                bool isHot = g.IsSameGrip(hoveredOrActiveGrip);
                float half = isHot ? halfHot : halfNormal;
                var rect = new SKRect((float)sx - half, (float)sy - half, (float)sx + half, (float)sy + half);
                canvas.DrawRect(rect, isHot ? _gripHotFill : _gripNormalFill);
                canvas.DrawRect(rect, _gripBorderPaint);
            }
        }

        private void DrawUcsCornerIcon(SKCanvas canvas, float height)
        {
            float bx = 24f;
            float by = height - 24f;
            float len = 34f;

            canvas.DrawLine(bx, by, bx + len, by, _axisXPaint);
            canvas.DrawLine(bx, by, bx, by - len, _axisYPaint);
            canvas.DrawText("X", bx + len + 4f, by + 4f, _ucsTextPaint);
            canvas.DrawText("Y", bx - 4f, by - len - 6f, _ucsTextPaint);
        }

        public static void WarmupEngine()
        {
            string[] coreFonts = { "Arial", "Consolas", "Segoe UI", "Calibri", "Tahoma", "Times New Roman", "Verdana" };
            for (int i = 0; i < coreFonts.Length; i++)
            {
                GetCachedTypeface(coreFonts[i], SKFontStyle.Normal);
                GetCachedTypeface(coreFonts[i], SKFontStyle.Bold);
            }

            using (var surface = SKSurface.Create(new SKImageInfo(96, 96, SKColorType.Bgra8888, SKAlphaType.Premul)))
            {
                if (surface == null)
                    return;

                var doc = new CadDocument();
                doc.AddEntityWithUndo(new CadLine(new Point2D(0, 0), new Point2D(50, 30)));
                doc.AddEntityWithUndo(new CadCircle(new Point2D(25, 25), 12));
                doc.AddEntityWithUndo(new CadArc(new Point2D(25, 25), 18, 0, 120));
                doc.AddEntityWithUndo(new CadPolyline(new[]
                {
                    new PolylineVertex(new Point2D(0, 0), 0.35),
                    new PolylineVertex(new Point2D(40, 0), 0.0),
                    new PolylineVertex(new Point2D(40, 30), 0.0)
                }, isClosed: true));
                doc.AddEntityWithUndo(new CadText(new Point2D(5, 5), "NMDRAW", 8.0));
                doc.AddEntityWithUndo(new CadDimension(new Point2D(0, 0), new Point2D(40, 0), new Point2D(20, -10), isVertical: false));

                var cam = new ViewportCamera();
                cam.UpdateViewportSize(96, 96);
                cam.ZoomExtents(doc.GetExtents());

                var renderer = new SkiaCanvasRenderer();
                renderer.Render(
                    surface.Canvas,
                    96f,
                    96f,
                    cam,
                    doc,
                    activeTool: null,
                    currentSnap: null,
                    cursorScreen: new SKPoint(48f, 48f),
                    cursorWorldForHud: new Point2D(20, 15),
                    showPickbox: true);
            }
        }

        public static void DrawTextEntity(SKCanvas canvas, ViewportCamera camera, CadText text, SKColor color)
        {
            if (text == null || string.IsNullOrEmpty(text.Text))
                return;

            double rawPx = text.Height * 1.39 * camera.ZoomScale;
            if (rawPx < 1.8)
                return;

            camera.WorldToScreenDouble(text.Position.X, text.Position.Y, out double sx, out double sy);
            if (sx < -4000.0 || sx > camera.ViewportWidth + 4000.0 ||
                sy < -4000.0 || sy > camera.ViewportHeight + 4000.0)
                return;

            float pixelHeight = (float)Math.Max(4.0, Math.Min(2400.0, rawPx));
            SKFontStyle fontStyle = text.IsBold && text.IsItalic ? SKFontStyle.BoldItalic
                : text.IsBold ? SKFontStyle.Bold
                : text.IsItalic ? SKFontStyle.Italic
                : SKFontStyle.Normal;

            if (_threadTextPaint == null)
                _threadTextPaint = new SKPaint { IsAntialias = true };

            _threadTextPaint.Color = color;
            _threadTextPaint.TextSize = pixelHeight;
            _threadTextPaint.Typeface = GetCachedTypeface(text.FontFamily, fontStyle);

            canvas.Save();
            canvas.Translate((float)sx, (float)sy);
            canvas.RotateDegrees((float)(-text.Rotation));

            double spacing = Math.Max(0.2, text.LetterSpacing);
            if (Math.Abs(spacing - 1.0) <= 1e-4)
            {
                canvas.DrawText(text.Text, 0f, 0f, _threadTextPaint);
            }
            else
            {
                float curX = 0f;
                string s = text.Text;
                for (int i = 0; i < s.Length; i++)
                {
                    string ch = s[i].ToString();
                    if (!char.IsWhiteSpace(s[i]))
                        canvas.DrawText(ch, curX, 0f, _threadTextPaint);

                    float adv = s[i] == ' '
                        ? pixelHeight * 0.30f
                        : Math.Max(pixelHeight * 0.15f, _threadTextPaint.MeasureText(ch));
                    curX += (float)(adv * spacing);
                }
            }

            canvas.Restore();
        }

        public static void DrawRasterImageEntity(SKCanvas canvas, ViewportCamera camera, CadRasterImage img, bool isGhostPreview)
        {
            if (img?.Resource == null)
                return;

            SKBitmap bmp = img.Resource.GetBitmap();
            if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
                return;

            double wPx = img.WidthMm * camera.ZoomScale;
            double hPx = img.HeightMm * camera.ZoomScale;
            if (wPx < 1.0 && hPx < 1.0)
                return;

            if (_threadImagePaint == null)
                _threadImagePaint = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
            if (_threadImageBorderPaint == null)
                _threadImageBorderPaint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = new SKColor(0x6B, 0x72, 0x80, 0x88), IsAntialias = true };

            byte alpha = (byte)Math.Max(12, Math.Min(255, (int)Math.Round(img.Opacity * (isGhostPreview ? 140.0 : 255.0))));
            _threadImagePaint.Color = new SKColor(255, 255, 255, alpha);
            _threadImagePaint.FilterQuality = (wPx > bmp.Width * 4.0) ? SKFilterQuality.Low : SKFilterQuality.Medium;

            camera.WorldToScreenDouble(img.Position.X, img.Position.Y, out double blX, out double blY);

            if (wPx <= 16384.0 && hPx <= 16384.0)
            {
                canvas.Save();
                canvas.Translate((float)blX, (float)blY);
                if (Math.Abs(img.RotationDegrees) > 1e-4)
                    canvas.RotateDegrees((float)(-img.RotationDegrees));
                if (img.FlipHorizontal)
                {
                    canvas.Translate((float)wPx, 0f);
                    canvas.Scale(-1f, 1f);
                }

                var dstRect = new SKRect(0f, -(float)hPx, (float)wPx, 0f);
                canvas.DrawBitmap(bmp, dstRect, _threadImagePaint);
                canvas.Restore();
            }
            else if (Math.Abs(img.RotationDegrees) <= 1e-4 && !img.FlipHorizontal)
            {
                // Ekstrem yakınlaştırmada yalnızca görünür alt piksel penceresini kırparak float32 taşmasını önle
                double topY = blY - hPx;
                double visL = Math.Max(0.0, blX);
                double visR = Math.Min(camera.ViewportWidth, blX + wPx);
                double visT = Math.Max(0.0, topY);
                double visB = Math.Min(camera.ViewportHeight, blY);

                if (visR > visL && visB > visT)
                {
                    float u0 = (float)(((visL - blX) / wPx) * bmp.Width);
                    float u1 = (float)(((visR - blX) / wPx) * bmp.Width);
                    float v0 = (float)(((visT - topY) / hPx) * bmp.Height);
                    float v1 = (float)(((visB - topY) / hPx) * bmp.Height);

                    var srcRect = new SKRect(u0, v0, u1, v1);
                    var dstRect = new SKRect((float)visL, (float)visT, (float)visR, (float)visB);
                    canvas.DrawBitmap(bmp, srcRect, dstRect, _threadImagePaint);
                }
            }

            if (!isGhostPreview && !img.IsSelected)
            {
                img.GetWorldCorners(out Point2D c0, out Point2D c1, out Point2D c2, out Point2D c3);
                DrawClippedWorldSegment(canvas, camera, c0, c1, _threadImageBorderPaint);
                DrawClippedWorldSegment(canvas, camera, c1, c2, _threadImageBorderPaint);
                DrawClippedWorldSegment(canvas, camera, c2, c3, _threadImageBorderPaint);
                DrawClippedWorldSegment(canvas, camera, c3, c0, _threadImageBorderPaint);
            }
        }

        /// <summary>
        /// AutoCAD 2026 tarzı kısa çubuklu Crosshair imleç (kısa kollar + seçim modunda 8x8 px merkez Pickbox).
        /// </summary>
        private void DrawCrosshair(SKCanvas canvas, float width, float height, SKPoint cursor, bool showPickbox)
        {
            if (cursor.X < 0 || cursor.Y < 0 || cursor.X > width || cursor.Y > height)
                return;

            const float armLength = 28.0f;
            const float halfPickbox = 4.0f; // 8x8 ekran pikseli kare Pickbox

            if (showPickbox)
            {
                var rect = new SKRect(
                    cursor.X - halfPickbox,
                    cursor.Y - halfPickbox,
                    cursor.X + halfPickbox,
                    cursor.Y + halfPickbox);
                canvas.DrawRect(rect, _crosshairPaint);

                canvas.DrawLine(cursor.X - armLength, cursor.Y, cursor.X - halfPickbox, cursor.Y, _crosshairPaint);
                canvas.DrawLine(cursor.X + halfPickbox, cursor.Y, cursor.X + armLength, cursor.Y, _crosshairPaint);
                canvas.DrawLine(cursor.X, cursor.Y - armLength, cursor.X, cursor.Y - halfPickbox, _crosshairPaint);
                canvas.DrawLine(cursor.X, cursor.Y + halfPickbox, cursor.X, cursor.Y + armLength, _crosshairPaint);
            }
            else
            {
                canvas.DrawLine(cursor.X - armLength, cursor.Y, cursor.X + armLength, cursor.Y, _crosshairPaint);
                canvas.DrawLine(cursor.X, cursor.Y - armLength, cursor.X, cursor.Y + armLength, _crosshairPaint);
            }
        }
    }
}
