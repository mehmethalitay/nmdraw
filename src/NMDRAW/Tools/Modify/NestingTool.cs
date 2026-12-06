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
    /// Gelişmiş Çok Yöntemli Yerleştirme (Nesting — Kaç Adet Çıkar?) Aracı:
    /// - 9 farklı dizilim yöntemi (Otomatik Maksimum, Düz Izgara, Yatay/Dikey Petek, 0°+180° / 90°+270° Çift,
    ///   Satır Dönüşümlü Ters-Düz, Karma 0°+90° Tam Alan, 15° Çok Açılı Hassas)
    /// - Bağımsız Sol / Sağ / Alt / Üst kenar boşlukları ve Tek Tık Tam Kullanım Alanı (0 Pay)
    /// - Sol-Alt Yasla, Alana Ortala ve Eşit Dağıt hizalama seçenekleri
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

        private static double _defaultMarginLeft = 5.0;
        private static double _defaultMarginRight = 5.0;
        private static double _defaultMarginBottom = 5.0;
        private static double _defaultMarginTop = 5.0;

        public static double DefaultSheetWidth { get; set; } = 1000.0;
        public static double DefaultSheetHeight { get; set; } = 500.0;
        public static double DefaultPartSpacing { get; set; } = 2.0;

        public static double DefaultEdgeMargin
        {
            get => _defaultMarginLeft;
            set
            {
                double v = Math.Max(0.0, value);
                _defaultMarginLeft = v;
                _defaultMarginRight = v;
                _defaultMarginBottom = v;
                _defaultMarginTop = v;
            }
        }

        public static double DefaultMarginLeft
        {
            get => _defaultMarginLeft;
            set => _defaultMarginLeft = Math.Max(0.0, value);
        }

        public static double DefaultMarginRight
        {
            get => _defaultMarginRight;
            set => _defaultMarginRight = Math.Max(0.0, value);
        }

        public static double DefaultMarginBottom
        {
            get => _defaultMarginBottom;
            set => _defaultMarginBottom = Math.Max(0.0, value);
        }

        public static double DefaultMarginTop
        {
            get => _defaultMarginTop;
            set => _defaultMarginTop = Math.Max(0.0, value);
        }

        public static NestRotationMode DefaultRotationMode { get; set; } = NestRotationMode.AllAnglesInterlock;
        public static NestLayoutMethod DefaultLayoutMethod { get; set; } = NestLayoutMethod.AutoMax;
        public static NestAlignmentMode DefaultAlignment { get; set; } = NestAlignmentMode.BottomLeft;
        public static bool DefaultFillResidualGaps { get; set; } = true;
        public static bool DefaultCreateSheetBorder { get; set; } = true;

        private double _sheetWidth = DefaultSheetWidth;
        private double _sheetHeight = DefaultSheetHeight;
        private double _partSpacing = DefaultPartSpacing;
        private double _marginLeft = DefaultMarginLeft;
        private double _marginRight = DefaultMarginRight;
        private double _marginBottom = DefaultMarginBottom;
        private double _marginTop = DefaultMarginTop;
        private NestRotationMode _rotationMode = DefaultRotationMode;
        private NestLayoutMethod _layoutMethod = DefaultLayoutMethod;
        private NestAlignmentMode _alignment = DefaultAlignment;
        private bool _fillResidualGaps = DefaultFillResidualGaps;
        private bool _createSheetBorder = DefaultCreateSheetBorder;

        public double SheetWidth
        {
            get => _sheetWidth;
            set { _sheetWidth = Math.Max(0.5, value); DefaultSheetWidth = _sheetWidth; }
        }

        public double SheetHeight
        {
            get => _sheetHeight;
            set { _sheetHeight = Math.Max(0.5, value); DefaultSheetHeight = _sheetHeight; }
        }

        public double PartSpacing
        {
            get => _partSpacing;
            set { _partSpacing = Math.Max(0.0, value); DefaultPartSpacing = _partSpacing; }
        }

        public double EdgeMargin
        {
            get => _marginLeft;
            set
            {
                double v = Math.Max(0.0, value);
                _marginLeft = v;
                _marginRight = v;
                _marginBottom = v;
                _marginTop = v;
                DefaultEdgeMargin = v;
            }
        }

        public double MarginLeft
        {
            get => _marginLeft;
            set { _marginLeft = Math.Max(0.0, value); DefaultMarginLeft = _marginLeft; }
        }

        public double MarginRight
        {
            get => _marginRight;
            set { _marginRight = Math.Max(0.0, value); DefaultMarginRight = _marginRight; }
        }

        public double MarginBottom
        {
            get => _marginBottom;
            set { _marginBottom = Math.Max(0.0, value); DefaultMarginBottom = _marginBottom; }
        }

        public double MarginTop
        {
            get => _marginTop;
            set { _marginTop = Math.Max(0.0, value); DefaultMarginTop = _marginTop; }
        }

        public double UsableWidthMm => Math.Max(0.0, _sheetWidth - _marginLeft - _marginRight);
        public double UsableHeightMm => Math.Max(0.0, _sheetHeight - _marginBottom - _marginTop);

        public NestRotationMode RotationMode
        {
            get => _rotationMode;
            set { _rotationMode = value; DefaultRotationMode = value; }
        }

        public NestLayoutMethod LayoutMethod
        {
            get => _layoutMethod;
            set { _layoutMethod = value; DefaultLayoutMethod = value; }
        }

        public NestAlignmentMode Alignment
        {
            get => _alignment;
            set { _alignment = value; DefaultAlignment = value; }
        }

        public bool FillResidualGaps
        {
            get => _fillResidualGaps;
            set { _fillResidualGaps = value; DefaultFillResidualGaps = value; }
        }

        public bool CreateSheetBorder
        {
            get => _createSheetBorder;
            set { _createSheetBorder = value; DefaultCreateSheetBorder = value; }
        }

        public Point2D SheetOrigin { get; set; } = Point2D.Zero;
        public double SelectedPartWidthMm { get; private set; }
        public double SelectedPartHeightMm { get; private set; }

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

        private readonly SKPaint _usableAreaPreviewPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            Color = new SKColor(0x38, 0xBD, 0xF8, 0xCC),
            PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0f),
            IsAntialias = true
        };

        private readonly SKPaint _badgeBgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x12, 0x17, 0x1F, 0xF0),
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
            TextSize = 13.0f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        private readonly SKPaint _badgeSubTextPaint = new SKPaint
        {
            Color = new SKColor(0x93, 0xC5, 0xFD),
            TextSize = 11.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Normal)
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
            _marginLeft = DefaultMarginLeft;
            _marginRight = DefaultMarginRight;
            _marginBottom = DefaultMarginBottom;
            _marginTop = DefaultMarginTop;
            _rotationMode = DefaultRotationMode;
            _layoutMethod = DefaultLayoutMethod;
            _alignment = DefaultAlignment;
            _fillResidualGaps = DefaultFillResidualGaps;
            _createSheetBorder = DefaultCreateSheetBorder;

            _ctx.LogMessage("Komut: NEST (Gelişmiş Çok Yöntemli Dizilim & Tam Alan Hesaplama)");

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
                _ctx.SetPrompt("NEST — Yerleştirilecek şekli/grubu seçip Enter veya Sağ Tık yapın:");
            }
        }

        public void OnCancel()
        {
            _partEntities.Clear();
            CurrentPreviewResult = null;
            _selHelper?.Reset();
            OnDetachBar?.Invoke();
        }

        public void SetZeroMarginsOnly()
        {
            MarginLeft = 0.0;
            MarginRight = 0.0;
            MarginBottom = 0.0;
            MarginTop = 0.0;
            RecomputeNestingPreview();
        }

        public void SetExactFullAreaZeroGap()
        {
            PartSpacing = 0.0;
            MarginLeft = 0.0;
            MarginRight = 0.0;
            MarginBottom = 0.0;
            MarginTop = 0.0;
            RecomputeNestingPreview();
        }

        private void EnterConfigureMode()
        {
            BoundingBox2D partBounds = BoundingBox2D.Empty;
            foreach (var e in _partEntities)
                partBounds.Include(e.GetBounds());

            if (!partBounds.IsEmpty)
            {
                SelectedPartWidthMm = partBounds.Width;
                SelectedPartHeightMm = partBounds.Height;
                SheetOrigin = new Point2D(partBounds.MaxX + Math.Max(30.0, partBounds.Width * 0.35), partBounds.MinY);
            }
            else
            {
                SelectedPartWidthMm = 0.0;
                SelectedPartHeightMm = 0.0;
            }

            _step = Step.ConfigureAndPlace;
            OnAttachBar?.Invoke(this);
            RecomputeNestingPreview();
            UpdateConfigurePrompt();
        }

        private void UpdateConfigurePrompt()
        {
            int cnt = CurrentPreviewResult != null ? CurrentPreviewResult.TotalCount : 0;
            double util = CurrentPreviewResult != null ? CurrentPreviewResult.NetUsableUtilizationPercent : 0.0;
            string u = WorkspaceUnitSystem.UnitSuffix;
            _ctx?.SetPrompt(string.Format(
                CultureInfo.InvariantCulture,
                "NEST [{0} ADET | Net Verim %{1:F1}] — En,Boy ({2}) yazın (örn. 100,54), '0' ile sıfır boşluk tam sığdırın, çerçeveye tıklayın veya Enter ile onaylayın:",
                cnt,
                util,
                u));
        }

        public void BeginPickAreaFromCanvas()
        {
            if (_partEntities.Count == 0) return;
            _step = Step.PickAreaFirstCorner;
            _ctx.SetPrompt("NEST — Mevcut bir dikdörtgen çerçeveye tıklayın veya dizilim alanının 1. köşesini belirtin:");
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
                MarginLeft = MarginLeft,
                MarginRight = MarginRight,
                MarginBottom = MarginBottom,
                MarginTop = MarginTop,
                RotationMode = RotationMode,
                LayoutMethod = LayoutMethod,
                Alignment = Alignment,
                FillResidualGaps = FillResidualGaps,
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
                _ctx?.LogMessage("Belirtilen kullanım alanına şekil sığmadı. Lütfen alan ebadını büyütün veya kenar/ara boşluk paylarını azaltın.");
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
            _ctx.Document.AddEntitiesWithUndo(toAdd, "Gelişmiş Dizilim (Nesting)", applyActiveLayerColor: false);

            string u = WorkspaceUnitSystem.UnitSuffix;
            _ctx.LogMessage(string.Format(
                CultureInfo.InvariantCulture,
                "Dizilim Tamamlandı: {0}×{1} {2} (Net Alan: {3}×{4} {2}) içinde {5} ADET yerleştirildi (Net Verim: %{6:F1} | Yöntem: {7}).",
                WorkspaceUnitSystem.FormatCompact(SheetWidth),
                WorkspaceUnitSystem.FormatCompact(SheetHeight),
                u,
                WorkspaceUnitSystem.FormatCompact(CurrentPreviewResult.UsableWidthMm),
                WorkspaceUnitSystem.FormatCompact(CurrentPreviewResult.UsableHeightMm),
                CurrentPreviewResult.TotalCount,
                CurrentPreviewResult.NetUsableUtilizationPercent,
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
                if (TryAdoptClickedRectangle(rawWorld))
                    return;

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
                _ctx.SetPrompt("NEST — Dizilim alanının karşı (2.) köşesini tıklayın:");
                _ctx.RequestRedraw();
                return;
            }

            if (_step == Step.PickAreaSecondCorner)
            {
                Point2D c2 = snappedOrConstrainedWorld;
                double w = Math.Abs(c2.X - _areaCorner1.X);
                double h = Math.Abs(c2.Y - _areaCorner1.Y);
                if (w > 0.5 && h > 0.5)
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
                    if (b.Width > 1.0 && b.Height > 1.0)
                    {
                        _existingSheetBorderToReplace = poly;
                        SheetOrigin = new Point2D(b.MinX, b.MinY);
                        SheetWidth = b.Width;
                        SheetHeight = b.Height;
                        RecomputeNestingPreview();
                        _ctx.LogMessage(string.Format(
                            CultureInfo.InvariantCulture,
                            "Seçilen çerçeve alanı alındı: {0} × {1} {2} -> {3} ADET sığıyor.",
                            WorkspaceUnitSystem.FormatCompact(SheetWidth),
                            WorkspaceUnitSystem.FormatCompact(SheetHeight),
                            WorkspaceUnitSystem.UnitSuffix,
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

            string upper = trimmed.ToUpperInvariant();
            if (upper == "0" || upper == "SIFIR" || upper == "TAM" || upper == "FULL")
            {
                SetExactFullAreaZeroGap();
                _ctx?.LogMessage("Tam kullanım alanı aktif: Ara boşluk = 0, Sol/Sağ/Alt/Üst kenar payları = 0 yapıldı.");
                return true;
            }

            // "100,54" veya "100x54" (aktif çalışma birimi mm veya cm ile) alan boyutu girişi!
            if (CommandInputParser.TryParseDimensionsPair(trimmed, out double wMm, out double hMm) && wMm > 0.5 && hMm > 0.5)
            {
                SheetWidth = wMm;
                SheetHeight = hMm;
                _step = Step.ConfigureAndPlace;
                RecomputeNestingPreview();
                return true;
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

            // 1) Dış alan çerçevesini çiz
            DrawWorldRect(canvas, camera, SheetOrigin.X, SheetOrigin.Y, SheetWidth, SheetHeight, _sheetBorderPreviewPaint);

            // 2) Herhangi bir kenar boşluğu varsa içerideki Net Kullanım Alanı dikdörtgenini mavi kesikli çiz
            bool hasAnyMargin = MarginLeft > 0.01 || MarginRight > 0.01 || MarginBottom > 0.01 || MarginTop > 0.01;
            double uw = UsableWidthMm;
            double uh = UsableHeightMm;
            if (hasAnyMargin && uw > 0.05 && uh > 0.05)
            {
                DrawWorldRect(
                    canvas,
                    camera,
                    SheetOrigin.X + MarginLeft,
                    SheetOrigin.Y + MarginBottom,
                    uw,
                    uh,
                    _usableAreaPreviewPaint);
            }

            // 3) Yerleşen parçaların canlı hayalet önizlemesi
            if (CurrentPreviewResult != null && CurrentPreviewResult.GeneratedEntities.Count > 0)
            {
                ModifySelectionHelper.RenderGhostEntities(canvas, camera, CurrentPreviewResult.GeneratedEntities);
            }

            // 4) Çerçeve üstünde iki satırlı canlı Adet, Net Alan, Yöntem ve Kalan Pay Bilgi Etiketi
            SKPoint topLeft = camera.WorldToScreen(new Point2D(SheetOrigin.X, SheetOrigin.Y + SheetHeight));
            int count = CurrentPreviewResult != null ? CurrentPreviewResult.TotalCount : 0;
            double netUtil = CurrentPreviewResult != null ? CurrentPreviewResult.NetUsableUtilizationPercent : 0.0;
            string u = WorkspaceUnitSystem.UnitSuffix;

            string line1 = string.Format(
                CultureInfo.InvariantCulture,
                "✦ DİZİLİM: {0} ADET  |  Alan: {1}×{2} {3}{4}  |  Net Verim: %{5:F1}",
                count,
                WorkspaceUnitSystem.FormatCompact(SheetWidth),
                WorkspaceUnitSystem.FormatCompact(SheetHeight),
                u,
                hasAnyMargin
                    ? string.Format(CultureInfo.InvariantCulture, " (Net: {0}×{1})", WorkspaceUnitSystem.FormatCompact(uw), WorkspaceUnitSystem.FormatCompact(uh))
                    : "",
                netUtil);

            string strat = CurrentPreviewResult != null && !string.IsNullOrEmpty(CurrentPreviewResult.StrategyName)
                ? CurrentPreviewResult.StrategyName
                : "Hesaplanıyor";
            double usedW = CurrentPreviewResult != null ? CurrentPreviewResult.UsedBoundsWidthMm : 0.0;
            double usedH = CurrentPreviewResult != null ? CurrentPreviewResult.UsedBoundsHeightMm : 0.0;
            double remX = CurrentPreviewResult != null ? CurrentPreviewResult.RemainingSlackXMm : 0.0;
            double remY = CurrentPreviewResult != null ? CurrentPreviewResult.RemainingSlackYMm : 0.0;

            string line2 = string.Format(
                CultureInfo.InvariantCulture,
                "Yöntem: {0}  •  Kaplanan: {1}×{2} {3}  •  Boşta Kalan: X={4} {3}, Y={5} {3}",
                strat,
                WorkspaceUnitSystem.FormatCompact(usedW),
                WorkspaceUnitSystem.FormatCompact(usedH),
                u,
                WorkspaceUnitSystem.FormatCompact(remX),
                WorkspaceUnitSystem.FormatCompact(remY));

            float tw1 = _badgeTextPaint.MeasureText(line1);
            float tw2 = _badgeSubTextPaint.MeasureText(line2);
            float tw = Math.Max(tw1, tw2) + 22f;
            float bh = 44f;
            float bx = Math.Max(8f, Math.Min((float)camera.ViewportWidth - tw - 8f, topLeft.X));
            float by = Math.Max(8f, topLeft.Y - bh - 6f);
            var badgeRect = new SKRect(bx, by, bx + tw, by + bh);
            canvas.DrawRoundRect(badgeRect, 5f, 5f, _badgeBgPaint);
            canvas.DrawRoundRect(badgeRect, 5f, 5f, _badgeBorderPaint);
            canvas.DrawText(line1, bx + 11f, by + 17.5f, _badgeTextPaint);
            canvas.DrawText(line2, bx + 11f, by + 35.5f, _badgeSubTextPaint);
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
