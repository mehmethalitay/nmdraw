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
    /// Otomatik En İyi Yerleştirme (Nesting — Kaç Adet Çıkar?) Aracı:
    /// 1) Seçilen parça grubunu alır.
    /// 2) Kullanıcı plaka ebadını (En x Boy) üst çubuktan/klavyeden girebilir, mevcut bir dikdörtgene tıklayabilir
    ///    veya tuvalde iki köşe tıklayarak alanı belirleyebilir.
    /// 3) Canlı önizlemede maksimum çıkacak ADET ve doluluk yüzdesini anlık gösterir; Enter/Onayla ile yerleştirir.
    /// </summary>
    public class NestingTool : IEditorTool
    {
        private enum Step
        {
            SelectPart,
            ConfigureAndPlace,
            PickAreaFirstCorner,
            PickAreaSecondCorner
        }

        private readonly NestingEngine _engine = new NestingEngine();
        private EditorContext _ctx;
        private ModifySelectionHelper _selHelper;
        private Step _step;

        private List<CadEntity> _partEntities = new List<CadEntity>();
        private Point2D _areaCorner1;
        private Point2D _areaPreviewCorner2;
        private Point2D _rawCursor;
        private SKPoint _cursorScreen;
        private CadPolyline _existingSheetBorderToReplace;

        public static double DefaultSheetWidth { get; set; } = 1000.0;
        public static double DefaultSheetHeight { get; set; } = 500.0;
        public static double DefaultPartSpacing { get; set; } = 2.0;
        public static double DefaultEdgeMargin { get; set; } = 5.0;
        public static NestRotationMode DefaultRotationMode { get; set; } = NestRotationMode.AllAnglesInterlock;
        public static bool DefaultCreateSheetBorder { get; set; } = true;

        private double _sheetWidth = DefaultSheetWidth;
        private double _sheetHeight = DefaultSheetHeight;
        private double _partSpacing = DefaultPartSpacing;
        private double _edgeMargin = DefaultEdgeMargin;
        private NestRotationMode _rotationMode = DefaultRotationMode;
        private bool _createSheetBorder = DefaultCreateSheetBorder;

        public double SheetWidth
        {
            get => _sheetWidth;
            set { _sheetWidth = Math.Max(1.0, value); DefaultSheetWidth = _sheetWidth; }
        }

        public double SheetHeight
        {
            get => _sheetHeight;
            set { _sheetHeight = Math.Max(1.0, value); DefaultSheetHeight = _sheetHeight; }
        }

        public double PartSpacing
        {
            get => _partSpacing;
            set { _partSpacing = Math.Max(0.0, value); DefaultPartSpacing = _partSpacing; }
        }

        public double EdgeMargin
        {
            get => _edgeMargin;
            set { _edgeMargin = Math.Max(0.0, value); DefaultEdgeMargin = _edgeMargin; }
        }

        public NestRotationMode RotationMode
        {
            get => _rotationMode;
            set { _rotationMode = value; DefaultRotationMode = value; }
        }

        public bool CreateSheetBorder
        {
            get => _createSheetBorder;
            set { _createSheetBorder = value; DefaultCreateSheetBorder = value; }
        }

        public Point2D SheetOrigin { get; set; } = Point2D.Zero;

        public NestingResult CurrentPreviewResult { get; private set; }

        public Action<NestingTool> OnAttachBar { get; set; }
        public Action OnDetachBar { get; set; }
        public Action OnStatsUpdated { get; set; }

        private readonly SKPaint _sheetBorderPreviewPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = new SKColor(0xFA, 0xCC, 0x15),
            PathEffect = SKPathEffect.CreateDash(new[] { 8f, 5f }, 0f),
            IsAntialias = true
        };

        private readonly SKPaint _marginPreviewPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.0f,
            Color = new SKColor(0x9C, 0xA3, 0xAF, 0x80),
            PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0f),
            IsAntialias = true
        };

        private readonly SKPaint _badgeBgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x14, 0x18, 0x20, 0xEC),
            IsAntialias = true
        };

        private readonly SKPaint _badgeBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            Color = new SKColor(0x4A, 0xDE, 0x80),
            IsAntialias = true
        };

        private readonly SKPaint _badgeTextPaint = new SKPaint
        {
            Color = new SKColor(0x4A, 0xDE, 0x80),
            TextSize = 13.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        public string Name => "NEST";
        public bool ShowPickbox => _step == Step.SelectPart && (_selHelper == null || !_selHelper.IsBoxSelecting);
        public IEnumerable<Point2D> GetExtraSnapPoints() => null;

        public Point2D? GetDynamicBasePoint()
        {
            return _step == Step.PickAreaSecondCorner ? _areaCorner1 : (Point2D?)null;
        }

        public void OnActivate(EditorContext context)
        {
            _ctx = context;
            _selHelper = new ModifySelectionHelper(context);
            _existingSheetBorderToReplace = null;
            CurrentPreviewResult = null;
            _sheetWidth = DefaultSheetWidth;
            _sheetHeight = DefaultSheetHeight;
            _partSpacing = DefaultPartSpacing;
            _edgeMargin = DefaultEdgeMargin;
            _rotationMode = DefaultRotationMode;
            _createSheetBorder = DefaultCreateSheetBorder;
            _ctx.LogMessage("Komut: NEST (En İyi Yerleştirme / Kaç Adet Çıkar?)");

            var preSelected = _ctx.Document.GetSelectedEntities();
            if (preSelected.Count > 0)
            {
                _partEntities = preSelected;
                EnterConfigureMode();
            }
            else
            {
                _partEntities.Clear();
                _step = Step.SelectPart;
                _ctx.SetPrompt("NEST — Yerleştirilecek şekli/parçayı seçip Enter veya Sağ Tık yapın:");
            }
        }

        public void OnCancel()
        {
            _partEntities.Clear();
            CurrentPreviewResult = null;
            _selHelper?.Reset();
            OnDetachBar?.Invoke();
        }

        private void EnterConfigureMode()
        {
            BoundingBox2D partBounds = BoundingBox2D.Empty;
            foreach (var e in _partEntities)
                partBounds.Include(e.GetBounds());

            // Varsayılan olarak şeklin hemen sağ tarafına plaka önizlemesini konumlandır
            if (!partBounds.IsEmpty)
            {
                SheetOrigin = new Point2D(partBounds.MaxX + Math.Max(30.0, partBounds.Width * 0.35), partBounds.MinY);
            }

            _step = Step.ConfigureAndPlace;
            OnAttachBar?.Invoke(this);
            RecomputeNestingPreview();
            UpdateConfigurePrompt();
        }

        private void UpdateConfigurePrompt()
        {
            int cnt = CurrentPreviewResult != null ? CurrentPreviewResult.TotalCount : 0;
            double util = CurrentPreviewResult != null ? CurrentPreviewResult.UtilizationPercent : 0.0;
            _ctx?.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "NEST [{0} ADET | %{1:F1} Verim] — En,Boy yazın (örn. 1200,600), çizimdeki çerçeveye tıklayın veya Enter ile onaylayın:",
                cnt,
                util));
        }

        public void BeginPickAreaFromCanvas()
        {
            if (_partEntities.Count == 0) return;
            _step = Step.PickAreaFirstCorner;
            _ctx.SetPrompt("NEST — Mevcut bir dikdörtgen çerçeveye tıklayın veya alanın 1. köşesini belirtin:");
            _ctx.RequestRedraw();
        }

        public void RecomputeNestingPreview()
        {
            if (_partEntities == null || _partEntities.Count == 0)
                return;

            var prms = new NestingParameters
            {
                SheetOrigin = SheetOrigin,
                SheetWidth = SheetWidth,
                SheetHeight = SheetHeight,
                PartSpacing = PartSpacing,
                EdgeMargin = EdgeMargin,
                RotationMode = RotationMode,
                CreateSheetBorder = CreateSheetBorder && _existingSheetBorderToReplace == null
            };

            CurrentPreviewResult = _engine.ComputeBestNesting(_partEntities, prms);
            OnStatsUpdated?.Invoke();
            UpdateConfigurePrompt();
            _ctx?.RequestRedraw();
        }

        public void CommitNestingAndFinish()
        {
            if (CurrentPreviewResult == null || CurrentPreviewResult.TotalCount == 0)
            {
                _ctx?.LogMessage("Belirtilen alana parça sığmadı. Lütfen plaka ebadını büyütün veya kenar/boşluk payını azaltın.");
                return;
            }

            var toAdd = new List<CadEntity>(CurrentPreviewResult.GeneratedEntities.Count + 1);
            if (CreateSheetBorder && _existingSheetBorderToReplace == null && CurrentPreviewResult.SheetBorderEntity != null)
            {
                _ctx.Document.AddOrGetLayer("REFERANS", CadColor.Red);
                toAdd.Add(CurrentPreviewResult.SheetBorderEntity);
            }
            toAdd.AddRange(CurrentPreviewResult.GeneratedEntities);

            _ctx.Document.ClearSelection();
            _ctx.Document.AddEntitiesWithUndo(toAdd, "Otomatik Dizilim (Nesting)", applyActiveLayerColor: false);

            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "En İyi Yerleştirme Tamamlandı: {0:0.##} x {1:0.##} mm alanda maksimum {2} ADET parça yerleştirildi (Verim: %{3:F1} | Yöntem: {4}).",
                SheetWidth,
                SheetHeight,
                CurrentPreviewResult.TotalCount,
                CurrentPreviewResult.UtilizationPercent,
                CurrentPreviewResult.StrategyName));

            OnDetachBar?.Invoke();
            _ctx.ReturnToDefaultTool();
        }

        public void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap)
        {
            _rawCursor = rawWorld;
            _cursorScreen = screenPos;

            if (_step == Step.SelectPart)
            {
                _selHelper.OnMouseMove(rawWorld);
                return;
            }

            if (_step == Step.PickAreaSecondCorner)
            {
                _areaPreviewCorner2 = snappedOrConstrainedWorld;
                _ctx.RequestRedraw();
            }
        }

        public void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap)
        {
            if (_step == Step.SelectPart)
            {
                if (_selHelper.OnMouseDown(rawWorld, screenPos, mouseButton, isShiftDown))
                    AdvanceFromSelection();
                return;
            }

            if (mouseButton == 1)
            {
                if (_step == Step.PickAreaFirstCorner || _step == Step.PickAreaSecondCorner)
                {
                    _step = Step.ConfigureAndPlace;
                    UpdateConfigurePrompt();
                    _ctx.RequestRedraw();
                    return;
                }
                CommitNestingAndFinish();
                return;
            }

            if (mouseButton != 0) return;

            if (_step == Step.ConfigureAndPlace)
            {
                // Kullanıcı çizimdeki mevcut bir kapalı dikdörtgen çerçeveye tıklarsa o çerçeveyi plaka alanı olarak al!
                if (TryAdoptClickedRectangle(rawWorld))
                    return;

                // Boş bir yere tıklarsa plakanın sol-alt köşesini oraya taşı
                _existingSheetBorderToReplace = null;
                SheetOrigin = snappedOrConstrainedWorld;
                RecomputeNestingPreview();
                return;
            }

            if (_step == Step.PickAreaFirstCorner)
            {
                if (TryAdoptClickedRectangle(rawWorld))
                {
                    _step = Step.ConfigureAndPlace;
                    return;
                }

                _areaCorner1 = snappedOrConstrainedWorld;
                _areaPreviewCorner2 = snappedOrConstrainedWorld;
                _step = Step.PickAreaSecondCorner;
                _ctx.SetPrompt("NEST — Alanın karşı (2.) köşesini tıklayın:");
                _ctx.RequestRedraw();
                return;
            }

            if (_step == Step.PickAreaSecondCorner)
            {
                Point2D c2 = snappedOrConstrainedWorld;
                double w = Math.Abs(c2.X - _areaCorner1.X);
                double h = Math.Abs(c2.Y - _areaCorner1.Y);
                if (w > 1.0 && h > 1.0)
                {
                    _existingSheetBorderToReplace = null;
                    SheetOrigin = new Point2D(Math.Min(_areaCorner1.X, c2.X), Math.Min(_areaCorner1.Y, c2.Y));
                    SheetWidth = w;
                    SheetHeight = h;
                    _step = Step.ConfigureAndPlace;
                    RecomputeNestingPreview();
                }
            }
        }

        private bool TryAdoptClickedRectangle(Point2D rawWorld)
        {
            double pickTol = SelectionTool.PickboxRadiusPixels / Math.Max(_ctx.Camera.ZoomScale, 1e-6);
            var hits = _ctx.Document.FindAllEntitiesAt(rawWorld, pickTol);
            foreach (var h in hits)
            {
                if (_partEntities.Contains(h)) continue;
                if (h is CadPolyline poly && poly.IsClosed && poly.Vertices.Count >= 4)
                {
                    var b = poly.GetBounds();
                    if (b.Width > 5.0 && b.Height > 5.0)
                    {
                        _existingSheetBorderToReplace = poly;
                        SheetOrigin = new Point2D(b.MinX, b.MinY);
                        SheetWidth = b.Width;
                        SheetHeight = b.Height;
                        RecomputeNestingPreview();
                        _ctx.LogMessage(string.Format(
                            CultureInfo.InvariantCulture,
                            "Seçilen çerçeve alanı alındı: {0:0.##} x {1:0.##} mm -> Maksimum {2} ADET sığıyor.",
                            SheetWidth,
                            SheetHeight,
                            CurrentPreviewResult != null ? CurrentPreviewResult.TotalCount : 0));
                        return true;
                    }
                }
            }
            return false;
        }

        public void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton)
        {
            if (_step == Step.SelectPart)
                _selHelper.OnMouseUp(screenPos, mouseButton);
        }

        public bool OnCommandInput(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();

            if (_step == Step.SelectPart)
            {
                if (string.IsNullOrEmpty(trimmed))
                {
                    AdvanceFromSelection();
                    return true;
                }
                return false;
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                CommitNestingAndFinish();
                return true;
            }

            // "1200,600" veya "2000x1000" veya "2000;1000" plaka boyutu girişi!
            string cleaned = trimmed.TrimStart('@').Replace('x', ',').Replace('X', ',').Replace(';', ',');
            if (cleaned.Contains(","))
            {
                string[] parts = cleaned.Split(',');
                if (parts.Length == 2 &&
                    CommandInputParser.TryParseDouble(parts[0], out double w) && w > 1.0 &&
                    CommandInputParser.TryParseDouble(parts[1], out double h) && h > 1.0)
                {
                    SheetWidth = w;
                    SheetHeight = h;
                    _step = Step.ConfigureAndPlace;
                    RecomputeNestingPreview();
                    return true;
                }
            }

            return false;
        }

        private void AdvanceFromSelection()
        {
            _partEntities = _ctx.Document.GetSelectedEntities();
            if (_partEntities.Count == 0)
            {
                _ctx.LogMessage("Hiçbir şekil seçilmedi.");
                _ctx.ReturnToDefaultTool();
                return;
            }
            EnterConfigureMode();
        }

        public void RenderPreview(SKCanvas canvas, ViewportCamera camera)
        {
            if (_step == Step.SelectPart)
            {
                _selHelper.RenderBoxPreview(canvas, camera);
                return;
            }

            if (_step == Step.PickAreaSecondCorner)
            {
                Point2D c1 = _areaCorner1;
                Point2D c2 = _areaPreviewCorner2;
                DrawWorldRect(canvas, camera, Math.Min(c1.X, c2.X), Math.Min(c1.Y, c2.Y), Math.Abs(c2.X - c1.X), Math.Abs(c2.Y - c1.Y), _sheetBorderPreviewPaint);
                return;
            }

            // Plaka dış çerçevesini ve kenar payını çiz
            DrawWorldRect(canvas, camera, SheetOrigin.X, SheetOrigin.Y, SheetWidth, SheetHeight, _sheetBorderPreviewPaint);
            if (EdgeMargin > 0.1 && SheetWidth > 2 * EdgeMargin && SheetHeight > 2 * EdgeMargin)
            {
                DrawWorldRect(
                    canvas,
                    camera,
                    SheetOrigin.X + EdgeMargin,
                    SheetOrigin.Y + EdgeMargin,
                    SheetWidth - 2.0 * EdgeMargin,
                    SheetHeight - 2.0 * EdgeMargin,
                    _marginPreviewPaint);
            }

            // Yerleşen parçaların canlı önizlemesini çiz
            if (CurrentPreviewResult != null && CurrentPreviewResult.GeneratedEntities.Count > 0)
            {
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, CurrentPreviewResult.GeneratedEntities);
            }

            // Plaka üstünde canlı Adet & Verim Bilgi Etiketi
            SKPoint topLeft = camera.WorldToScreen(new Point2D(SheetOrigin.X, SheetOrigin.Y + SheetHeight));
            int count = CurrentPreviewResult != null ? CurrentPreviewResult.TotalCount : 0;
            double util = CurrentPreviewResult != null ? CurrentPreviewResult.UtilizationPercent : 0.0;
            string summary = string.Format(
                CultureInfo.InvariantCulture,
                "✦ EN İYİ DİZİLİM: {0} ADET  |  Plaka: {1:0.#}x{2:0.#} mm  |  Verim: %{3:F1}",
                count,
                SheetWidth,
                SheetHeight,
                util);

            float tw = _badgeTextPaint.MeasureText(summary) + 20f;
            float bx = Math.Max(8f, Math.Min((float)camera.ViewportWidth - tw - 8f, topLeft.X));
            float by = Math.Max(8f, topLeft.Y - 32f);
            var badgeRect = new SKRect(bx, by, bx + tw, by + 26f);
            canvas.DrawRoundRect(badgeRect, 4f, 4f, _badgeBgPaint);
            canvas.DrawRoundRect(badgeRect, 4f, 4f, _badgeBorderPaint);
            canvas.DrawText(summary, bx + 10f, by + 17.5f, _badgeTextPaint);
        }

        private static void DrawWorldRect(SKCanvas canvas, ViewportCamera camera, double x, double y, double w, double h, SKPaint paint)
        {
            Point2D p1 = new Point2D(x, y);
            Point2D p2 = new Point2D(x + w, y);
            Point2D p3 = new Point2D(x + w, y + h);
            Point2D p4 = new Point2D(x, y + h);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, p1, p2, paint);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, p2, p3, paint);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, p3, p4, paint);
            SkiaCanvasRenderer.DrawClippedWorldSegment(canvas, camera, p4, p1, paint);
        }
    }
}
