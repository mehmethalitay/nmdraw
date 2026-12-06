using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NMDRAW.Core;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.IO;
using NMDRAW.Rendering;
using NMDRAW.Tools;
using NMDRAW.Tools.Draw;
using NMDRAW.Tools.Modify;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace NMDRAW.UI
{
    public partial class MainWindow : Window
    {
        private static readonly string[] SupportedLineTypes = { "Continuous", "Dashed", "Center", "Dot" };
        private static readonly object _systemFontsLock = new object();
        private static List<string> _cachedSystemFonts;

        private readonly List<WorkspaceTabSession> _tabs = new List<WorkspaceTabSession>();
        private WorkspaceTabSession _activeTab;
        private int _nextUntitledTabNumber = 1;

        private CadDocument _document => _activeTab.Document;
        private ViewportCamera _camera => _activeTab.Camera;

        private readonly SnapEngine _snapEngine = new SnapEngine();
        private readonly SkiaCanvasRenderer _renderer = new SkiaCanvasRenderer();
        private readonly DxfService _dxfService = new DxfService();
        private readonly DwgService _dwgService = new DwgService();
        private readonly SvgPdfService _svgPdfService = new SvgPdfService();
        private readonly ExternalClipboardService _externalClipboardService = new ExternalClipboardService();
        private readonly CanvasScreenshotService _screenshotService = new CanvasScreenshotService();
        private readonly AppUpdateService _updateService = new AppUpdateService();
        private readonly UserProfileService _profileService = new UserProfileService();
        private UpdateCheckInfo _latestUpdateInfo;
        private bool _isUpdatingApp;

        private readonly SelectionTool _selectionTool = new SelectionTool();
        private EditorContext _editorContext;
        private IEditorTool _activeTool;
        private ArrayTool _activeArrayTool;
        private NestingTool _activeNestingTool;
        private ScaleTool _activeScaleTool;
        private RectangleTool _activeRectTool;
        private FilletTool _activeFilletTool;
        private string _lastCommandAlias = "L";

        private bool _isPanning;
        private SKPoint _lastPanScreen;
        private SKPoint? _currentCursorScreen;
        private Point2D _lastRawCursorWorld;
        private Point2D _lastHudCursorWorld;
        private SnapResult? _currentSnap;
        private QuickMeasureResult? _currentQuickMeasure;

        private bool _suppressPropertyEvents;
        private bool _suppressArrayBarEvents;
        private bool _suppressNestingBarEvents;
        private bool _suppressScaleBarEvents;
        private bool _suppressRectBarEvents;
        private bool _suppressFilletBarEvents;
        private bool _suppressMhaEvents;
        private bool _suppressProfileEvents;
        private bool _isUiInitialized;
        private bool _isRightPanelCollapsed;
        private bool _isApplyingInlinePropertyEdit;
        private bool _isApplyingSelectionGroupClick;

        // Çoklu seçim grup listesi anlık görüntüsü ve aktif grup ("ALL" veya "LINE", "CIRCLE", "ARC" vb.)
        private readonly List<CadEntity> _selectionGroupSnapshot = new List<CadEntity>();
        private string _activePropertyTypeFilter = "ALL";
        private ComboBox _propDimPrecisionCombo;
        private ComboBox _propDimDisplayUnitCombo;

        // 0.4 sn Polyline tutamaç hover zamanlayıcısı ve yanıp sönen Skia Dynamic Input caret zamanlayıcısı
        private readonly DispatcherTimer _gripHoverTimer;
        private readonly DispatcherTimer _caretBlinkTimer;
        private GripHandle? _pendingMenuGrip;
        private SKPoint _pendingMenuScreenPos;

        // Sağ Özellikler Paneli canlı düzenleme referansları
        private CadEntity _panelBoundEntity;
        private CadText _liveEditTarget;
        private string _liveEditOriginalText;
        private bool _hasUncommittedLiveTextChange;
        private ComboBox _propFontCombo;
        private ToggleButton _propBoldToggle;
        private ToggleButton _propItalicToggle;
        private readonly Dictionary<string, TextBox> _propInputs = new Dictionary<string, TextBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _propReadOnlyLabels = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);

        public MainWindow()
        {
            InitializeComponent();

            var initialSession = CreateSessionObject();
            _tabs.Add(initialSession);
            _activeTab = initialSession;

            _editorContext = new EditorContext
            {
                Document = _document,
                Camera = _camera,
                SnapEngine = _snapEngine,
                IsOrthoEnabled = false,
                IsGridSnapEnabled = false,
                IsDynamicInputEnabled = true,
                SetPrompt = prompt =>
                {
                    CommandLine.SetPrompt(prompt);
                    _renderer.DynamicInput.CurrentStepPrompt = prompt ?? string.Empty;
                },
                LogMessage = msg => CommandLine.AppendLog(msg),
                RequestRedraw = () => SkiaCanvas.InvalidateVisual(),
                ReturnToDefaultTool = () => ActivateTool(_selectionTool)
            };

            _gripHoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _gripHoverTimer.Tick += GripHoverTimer_Tick;

            _caretBlinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _caretBlinkTimer.Tick += (s, e) =>
            {
                if (_renderer.DynamicInput.IsEnabled &&
                    _currentCursorScreen.HasValue &&
                    (_activeTool?.GetDynamicBasePoint() != null ||
                     _renderer.DynamicInput.IsCommandPopupOpen ||
                     _renderer.DynamicInput.HasToolScalarInput))
                {
                    SkiaCanvas.InvalidateVisual();
                }
            };
            _caretBlinkTimer.Start();

            _selectionTool.HoveredGripChanged += SelectionTool_HoveredGripChanged;

            BtnAppUpdate.Content = "🔄 " + AppUpdateService.GetCurrentVersionDisplay();
            UpdateDefaultDxfUiState();
            PopulateRibbonAndPropertySelectors();
            PopulateActiveProfileCombo();
            ApplyActiveProfileToUiAndModes();
            RebuildWorkspaceTabStrip();

            CommandLine.CommandSubmitted += CommandLine_CommandSubmitted;
            CommandLine.EscapePressed += (s, e) => HandleEscape();

            StatusBar.ModesChanged += (s, e) =>
            {
                SyncModesFromStatusBar();
                SaveCurrentStateToActiveProfile();
            };
            SyncModesFromStatusBar();

            ActivateTool(_selectionTool);
            UpdateUndoRedoButtons();
            UpdateDocumentSummary();
            RefreshPropertiesPanel();
            UpdateWindowTitle();
            _isUiInitialized = true;
        }

        private WorkspaceTabSession CreateSessionObject()
        {
            var session = new WorkspaceTabSession(_nextUntitledTabNumber++);

            session.Document.DocumentChanged += (s, e) =>
            {
                session.OpenContourMarkers.Clear();
                session.BranchContourMarkers.Clear();
                if (session != _activeTab)
                {
                    RebuildWorkspaceTabStrip();
                    return;
                }

                bool hadActiveContourOverlay = _renderer.OpenContourMarkers.Count > 0 || _renderer.BranchContourMarkers.Count > 0;
                _renderer.OpenContourMarkers.Clear();
                _renderer.BranchContourMarkers.Clear();

                if (hadActiveContourOverlay && session.Document.Entities.Count > 0 && session.Document.Entities.Count <= 20000)
                {
                    var liveReport = ContourValidator.Analyze(session.Document, ContourValidator.DefaultTolerance, checkUncutCrossings: true);
                    _renderer.OpenContourMarkers.AddRange(liveReport.OpenEndpoints);
                    _renderer.BranchContourMarkers.AddRange(liveReport.BranchJunctions);
                    if (liveReport.IsClean)
                    {
                        CommandLine.AppendLog("✓ Kontur Kontrolü: Açık kalan tüm uçlar ve kesişimler temizlendi (0 hata).");
                    }
                }
                _renderer.InvalidateSceneCache();

                HideGripMiniMenu();
                if (_activeTool == _selectionTool)
                    _selectionTool.RefreshGrips();
                PruneSelectionGroupSnapshotAfterDocChange();
                UpdateUndoRedoButtons();
                UpdateDocumentSummary();
                UpdateSelectionStatusSummary();
                RebuildWorkspaceTabStrip();
                UpdateWindowTitle();
                SkiaCanvas.InvalidateVisual();
            };

            session.Document.SelectionChanged += (s, e) =>
            {
                if (session != _activeTab)
                    return;

                HideGripMiniMenu();
                if (_activeTool == _selectionTool)
                    _selectionTool.RefreshGrips();

                if (_isApplyingInlinePropertyEdit && _panelBoundEntity != null)
                    SyncPropertyControlsFromEntity(_panelBoundEntity);
                else if (!_isApplyingInlinePropertyEdit && !_isApplyingSelectionGroupClick)
                    RefreshPropertiesPanel(preserveTypeFilter: false);

                UpdateSelectionStatusSummary();
                SkiaCanvas.InvalidateVisual();
            };

            return session;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (App.StartupDxfPaths.Count > 0)
            {
                var paths = App.StartupDxfPaths.ToList();
                App.StartupDxfPaths.Clear();
                foreach (string dxfPath in paths)
                {
                    OpenDxfFileIntoWorkspace(dxfPath);
                }
            }

            CanvasHost.Focus();
            await Task.Delay(1800);
            await CheckForAppUpdateSilentAsync();
        }

        public void HandleExternalInvocation(IReadOnlyList<string> dxfPaths)
        {
            SingleInstanceCoordinator.BringWindowToFront(this);

            if (dxfPaths != null && dxfPaths.Count > 0)
            {
                for (int i = 0; i < dxfPaths.Count; i++)
                {
                    OpenDxfFileIntoWorkspace(dxfPaths[i]);
                }
            }

            CanvasHost.Focus();
        }

        #region Katman, ACI Renk, Çizgi Tipi & Sistem Fontu Seçicileri

        public static IReadOnlyList<string> WarmupSystemFonts() => GetSystemFontNames();

        private static List<string> GetSystemFontNames()
        {
            if (_cachedSystemFonts != null)
                return _cachedSystemFonts;

            lock (_systemFontsLock)
            {
                if (_cachedSystemFonts != null)
                    return _cachedSystemFonts;

                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "Arial",
                    "Calibri",
                    "Consolas",
                    "Courier New",
                    "Georgia",
                    "Impact",
                    "Segoe UI",
                    "Tahoma",
                    "Times New Roman",
                    "Trebuchet MS",
                    "Verdana"
                };

                try
                {
                    foreach (var ff in Fonts.SystemFontFamilies)
                    {
                        if (!string.IsNullOrWhiteSpace(ff.Source))
                            set.Add(ff.Source);
                    }
                }
                catch
                {
                    // Bozuk sistem font kaydı varsa varsayılan listeyle devam et
                }

                _cachedSystemFonts = set.OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase).ToList();
                return _cachedSystemFonts;
            }
        }

        private void PopulateRibbonAndPropertySelectors()
        {
            _suppressPropertyEvents = true;

            ActiveLayerCombo.Items.Clear();
            PropLayerCombo.Items.Clear();
            foreach (var layer in _document.Layers)
            {
                ActiveLayerCombo.Items.Add(CreateLayerComboItem(layer));
                PropLayerCombo.Items.Add(CreateLayerComboItem(layer));
            }
            ActiveLayerCombo.SelectedIndex = 0;

            ActiveColorCombo.Items.Clear();
            PropColorCombo.Items.Clear();
            foreach (var color in CadColor.Palette)
            {
                ActiveColorCombo.Items.Add(CreateColorComboItem(color));
                PropColorCombo.Items.Add(CreateColorComboItem(color));
            }
            ActiveColorCombo.SelectedIndex = 0;

            ActiveLineTypeCombo.Items.Clear();
            PropLineTypeCombo.Items.Clear();
            foreach (string lt in SupportedLineTypes)
            {
                ActiveLineTypeCombo.Items.Add(new ComboBoxItem { Content = lt, Tag = lt });
                PropLineTypeCombo.Items.Add(new ComboBoxItem { Content = lt, Tag = lt });
            }
            ActiveLineTypeCombo.SelectedIndex = 0;
            PropLineTypeCombo.SelectedIndex = 0;

            _suppressPropertyEvents = false;
        }

        private static ComboBoxItem CreateLayerComboItem(CadLayer layer)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new WpfRectangle
            {
                Width = 11,
                Height = 11,
                Fill = new SolidColorBrush(Color.FromRgb(layer.Color.R, layer.Color.G, layer.Color.B)),
                Stroke = Brushes.DimGray,
                StrokeThickness = 1,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(new TextBlock
            {
                Text = layer.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            });

            return new ComboBoxItem { Content = panel, Tag = layer.Name };
        }

        private static ComboBoxItem CreateColorComboItem(CadColor color)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new WpfRectangle
            {
                Width = 11,
                Height = 11,
                Fill = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
                Stroke = Brushes.DimGray,
                StrokeThickness = 1,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(new TextBlock
            {
                Text = color.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            });

            return new ComboBoxItem { Content = panel, Tag = color };
        }

        private void ActiveLayerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (ActiveLayerCombo.SelectedItem is ComboBoxItem item && item.Tag is string layerName)
            {
                _document.ActiveLayerName = layerName;
                SkiaCanvas.InvalidateVisual();
            }
        }

        private void ActiveColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (ActiveColorCombo.SelectedItem is ComboBoxItem item && item.Tag is CadColor color)
            {
                _document.ActiveColor = color;
                SkiaCanvas.InvalidateVisual();
            }
        }

        private void ActiveLineTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (ActiveLineTypeCombo.SelectedItem is ComboBoxItem item && item.Tag is string lt)
            {
                _document.ActiveLineType = lt;
                SkiaCanvas.InvalidateVisual();
            }
        }

        #endregion

        #region SkiaSharp Çizim, Hızlı Tıklama Seçim (CaptureMouse), Çift Tık Metin & Dynamic Input

        private SKPoint ToCanvasPixel(Point dipPoint)
        {
            double aw = Math.Max(1.0, SkiaCanvas.ActualWidth);
            double ah = Math.Max(1.0, SkiaCanvas.ActualHeight);
            SKSize canvasSize = SkiaCanvas.CanvasSize;
            if (canvasSize.Width <= 1f || canvasSize.Height <= 1f)
                return new SKPoint((float)dipPoint.X, (float)dipPoint.Y);

            float sx = (float)(dipPoint.X * (canvasSize.Width / aw));
            float sy = (float)(dipPoint.Y * (canvasSize.Height / ah));
            return new SKPoint(sx, sy);
        }

        private Point ToCanvasDip(SKPoint pixelPoint)
        {
            double aw = Math.Max(1.0, SkiaCanvas.ActualWidth);
            double ah = Math.Max(1.0, SkiaCanvas.ActualHeight);
            SKSize canvasSize = SkiaCanvas.CanvasSize;
            if (canvasSize.Width <= 1f || canvasSize.Height <= 1f)
                return new Point(pixelPoint.X, pixelPoint.Y);

            return new Point(pixelPoint.X * (aw / canvasSize.Width), pixelPoint.Y * (ah / canvasSize.Height));
        }

        private bool IsFreeAngleRotationOrMirrorActive()
        {
            return (_activeTool is RotateTool rt && rt.IsFreeAngleStep) ||
                   (_activeTool is MirrorTool mt && mt.IsFreeAngleStep);
        }

        private Point2D ComputeEffectiveWorld(Point2D rawWorld, out bool hasSnapOrLock)
        {
            Point2D? dynBase = _activeTool?.GetDynamicBasePoint();
            _editorContext.HasExplicitTypedAngle = _renderer.DynamicInput.HasTypedAngle;

            // Rotate ve Mirror açı/eksen adımlarında Polar, Otrack ve GridSnap kilitlerini kapatarak
            // boş alanda 360° serbest dönüş sağla; nesne üzerine gelindiğinde OSNAP yakalamasını ve F8/Shift eksen kilidini koru!
            if (IsFreeAngleRotationOrMirrorActive())
            {
                _renderer.Tracking.ActiveRays.Clear();
                hasSnapOrLock = false;

                if (_renderer.DynamicInput.HasAnyTypedValue && dynBase.HasValue)
                {
                    _currentSnap = null;
                    Point2D locked = _renderer.DynamicInput.ApplyAxisLocks(dynBase, rawWorld, _activeTool?.Name ?? "SELECT");
                    hasSnapOrLock = true;
                    return locked;
                }

                _currentSnap = _snapEngine.FindSnap(_document, rawWorld, _camera.ZoomScale, _activeTool?.GetExtraSnapPoints(), dynBase);
                if (_currentSnap.HasValue)
                {
                    hasSnapOrLock = true;
                    return _currentSnap.Value.Point;
                }
                return rawWorld;
            }

            bool canSnap = _activeTool != null &&
                           (_activeTool == _selectionTool ? _selectionTool.IsGripEditingActive : !_activeTool.ShowPickbox);

            _currentSnap = canSnap
                ? _snapEngine.FindSnap(_document, rawWorld, _camera.ZoomScale, _activeTool.GetExtraSnapPoints(), dynBase)
                : null;

            Point2D candidate = rawWorld;
            hasSnapOrLock = false;

            if (_currentSnap.HasValue)
            {
                candidate = _currentSnap.Value.Point;
                hasSnapOrLock = true;
                _renderer.Tracking.RegisterHoveredSnap(candidate);
            }
            else if (canSnap)
            {
                // Polar Tracking (F10) ve Object Snap Tracking (F11)
                candidate = _renderer.Tracking.ApplyTracking(
                    rawWorld,
                    dynBase,
                    _camera.ZoomScale,
                    _editorContext.IsEffectiveOrtho,
                    hasDirectSnap: false,
                    out bool tracked);

                if (tracked)
                {
                    hasSnapOrLock = true;
                }
                else if (_editorContext.IsGridSnapEnabled)
                {
                    candidate = _camera.SnapToGrid(rawWorld);
                    hasSnapOrLock = true;
                }
            }
            else
            {
                _renderer.Tracking.ActiveRays.Clear();
            }

            // Eksen kilidi (F8 veya Shift) aktifken ve doğrudan OSNAP yakalaması yokken hareket eksen yönünde tutulur
            // (Dikdörtgen, Yay ve Ölçü araçlarında iki boyutlu köşe/yarıçap/ofset hareketi korunur)
            if (!hasSnapOrLock &&
                dynBase.HasValue &&
                _editorContext.IsEffectiveOrtho &&
                !_renderer.DynamicInput.HasTypedAngle &&
                !(_activeTool is RectangleTool) &&
                !(_activeTool is ArcTool) &&
                !(_activeTool is DimensionTool))
            {
                candidate = _editorContext.ApplyConstraint(dynBase, candidate, hasSnapOrLock, rawWorld);
            }

            // Kullanıcı Dynamic Input kutusuna rakam girmişse imleci o uzunluk ve/veya açıya kilitle!
            if (_renderer.DynamicInput.HasAnyTypedValue && dynBase.HasValue)
            {
                Point2D orthoAdjusted = _editorContext.ApplyConstraint(dynBase, candidate, hasSnapOrLock, rawWorld);
                candidate = _renderer.DynamicInput.ApplyAxisLocks(dynBase, orthoAdjusted, _activeTool?.Name ?? "SELECT");
                hasSnapOrLock = true;
            }

            return candidate;
        }

        private void SkiaCanvas_PaintSurface(object sender, SKPaintSurfaceEventArgs e)
        {
            IReadOnlyList<GripHandle> grips = (_activeTool == _selectionTool) ? _selectionTool.VisibleGrips : null;
            GripHandle? hotGrip = (_activeTool == _selectionTool) ? _selectionTool.HighlightedGrip : null;

            _renderer.Render(
                e.Surface.Canvas,
                e.Info.Width,
                e.Info.Height,
                _camera,
                _document,
                _activeTool,
                _currentSnap,
                _currentCursorScreen,
                _lastHudCursorWorld,
                _activeTool != null && _activeTool.ShowPickbox,
                grips,
                hotGrip,
                _currentQuickMeasure);
        }

        private void CanvasHost_MouseMove(object sender, MouseEventArgs e)
        {
            Point dipPos = e.GetPosition(SkiaCanvas);
            SKPoint screenPos = ToCanvasPixel(dipPos);
            _currentCursorScreen = screenPos;

            if (GripMiniMenu.Visibility == Visibility.Visible)
            {
                double menuLeft = Canvas.GetLeft(GripMiniMenu);
                double menuTop = Canvas.GetTop(GripMiniMenu);
                if (dipPos.X < menuLeft - 36 || dipPos.X > menuLeft + GripMiniMenu.ActualWidth + 36 ||
                    dipPos.Y < menuTop - 36 || dipPos.Y > menuTop + GripMiniMenu.ActualHeight + 36)
                {
                    HideGripMiniMenu();
                }
            }

            if (_isPanning && e.MiddleButton == MouseButtonState.Pressed)
            {
                double dx = screenPos.X - _lastPanScreen.X;
                double dy = screenPos.Y - _lastPanScreen.Y;
                _camera.Pan(dx, dy);
                _lastPanScreen = screenPos;
                Point2D panWorld = _camera.ScreenToWorld(screenPos);
                _lastRawCursorWorld = panWorld;
                _lastHudCursorWorld = panWorld;
                StatusBar.UpdateCoordinates(panWorld, _camera.ZoomScale, _camera.GetDecadeGridStep());
                SkiaCanvas.InvalidateVisual();
                return;
            }

            Point2D rawWorld = _camera.ScreenToWorld(screenPos);
            _lastRawCursorWorld = rawWorld;
            Point2D effectiveWorld = ComputeEffectiveWorld(rawWorld, out bool hasSnapOrLock);

            if (_activeTool == _selectionTool && _selectionTool.HighlightedGrip.HasValue && _selectionTool.ShowPickbox)
            {
                effectiveWorld = _selectionTool.HighlightedGrip.Value.WorldPosition;
            }

            Point2D? dynBase = _activeTool?.GetDynamicBasePoint();
            if (IsFreeAngleRotationOrMirrorActive())
            {
                bool effOrtho = _editorContext.IsEffectiveOrtho;
                _lastHudCursorWorld = (!hasSnapOrLock && effOrtho && dynBase.HasValue)
                    ? GeometryMath.ApplyOrtho(dynBase.Value, rawWorld)
                    : effectiveWorld;
            }
            else if (!(_activeTool is RectangleTool) && !(_activeTool is ArcTool) && !(_activeTool is DimensionTool))
            {
                _lastHudCursorWorld = _editorContext.ApplyConstraint(dynBase, effectiveWorld, hasSnapOrLock, rawWorld);
            }
            else
            {
                _lastHudCursorWorld = effectiveWorld;
            }

            // Alt tuşu basılıyken Anlık Boşluk Ölçer (Quick Measure)
            if (_activeTool == _selectionTool && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                _currentQuickMeasure = _renderer.QuickMeasure.MeasureAt(_document, rawWorld);
            }
            else
            {
                _currentQuickMeasure = null;
            }

            StatusBar.UpdateCoordinates(_lastHudCursorWorld, _camera.ZoomScale, _camera.GetDecadeGridStep());
            _activeTool?.OnMouseMove(effectiveWorld, rawWorld, screenPos, hasSnapOrLock);
            SkiaCanvas.InvalidateVisual();
        }

        private void CanvasHost_MouseDown(object sender, MouseButtonEventArgs e)
        {
            CommitPendingLiveTextEdit();
            HideGripMiniMenu();

            Point dipPos = e.GetPosition(SkiaCanvas);
            SKPoint screenPos = ToCanvasPixel(dipPos);
            _currentCursorScreen = screenPos;

            if (e.ChangedButton == MouseButton.Middle)
            {
                CanvasHost.Focus();
                if (e.ClickCount == 2)
                {
                    ZoomExtents();
                    e.Handled = true;
                    return;
                }
                _isPanning = true;
                _lastPanScreen = screenPos;
                CanvasHost.CaptureMouse();
                e.Handled = true;
                return;
            }

            Point2D rawWorld = _camera.ScreenToWorld(screenPos);
            _lastRawCursorWorld = rawWorld;

            // ÇİFT TIKLAMA İLE METİN DÜZENLEME (ClickCount == 2 ve nesne CadText ise anında Sağ Panelde aç!)
            if (e.ChangedButton == MouseButton.Left &&
                e.ClickCount == 2 &&
                _activeTool == _selectionTool &&
                !_selectionTool.HighlightedGrip.HasValue)
            {
                double pickTol = SelectionTool.PickboxRadiusPixels / Math.Max(_camera.ZoomScale, 1e-6);
                var hitText = _document.FindAllEntitiesAt(rawWorld, pickTol).OfType<CadText>().FirstOrDefault();
                if (hitText != null)
                {
                    _renderer.DynamicInput.ResetAll();
                    _document.ClearSelection();
                    hitText.IsSelected = true;
                    _document.NotifySelectionChanged();
                    OpenTextInRightPanelEditor(hitText);
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }

            CanvasHost.Focus();
            Point2D effectiveWorld = ComputeEffectiveWorld(rawWorld, out bool hasSnapOrLock);
            bool isShift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            if (e.ChangedButton == MouseButton.Left)
            {
                _renderer.DynamicInput.ResetAll();
                CanvasHost.CaptureMouse();
                _activeTool?.OnMouseDown(effectiveWorld, rawWorld, screenPos, 0, isShift, hasSnapOrLock);
                _snapEngine.OneShotOverrideMode = null;
                _lastHudCursorWorld = effectiveWorld;
            }
            else if (e.ChangedButton == MouseButton.Right)
            {
                if (_activeTool != _selectionTool || !_selectionTool.IsIdleForContextMenu)
                {
                    _renderer.DynamicInput.ResetAll();
                    _activeTool?.OnMouseDown(effectiveWorld, rawWorld, screenPos, 1, isShift, hasSnapOrLock);
                    e.Handled = true;
                }
            }

            SkiaCanvas.InvalidateVisual();
        }

        private void CanvasHost_MouseUp(object sender, MouseButtonEventArgs e)
        {
            Point dipPos = e.GetPosition(SkiaCanvas);
            SKPoint screenPos = ToCanvasPixel(dipPos);
            if (e.ChangedButton == MouseButton.Middle && _isPanning)
            {
                _isPanning = false;
                if (CanvasHost.IsMouseCaptured)
                    CanvasHost.ReleaseMouseCapture();
                return;
            }

            Point2D rawWorld = _camera.ScreenToWorld(screenPos);
            Point2D effectiveWorld = _currentSnap.HasValue ? _currentSnap.Value.Point : rawWorld;
            if (e.ChangedButton == MouseButton.Left)
            {
                _activeTool?.OnMouseUp(effectiveWorld, screenPos, 0);
                if (CanvasHost.IsMouseCaptured && !_isPanning)
                    CanvasHost.ReleaseMouseCapture();
            }
            SkiaCanvas.InvalidateVisual();
        }

        private void CanvasHost_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            HideGripMiniMenu();
            Point dipPos = e.GetPosition(SkiaCanvas);
            SKPoint screenPos = ToCanvasPixel(dipPos);
            double factor = e.Delta > 0 ? 1.22 : (1.0 / 1.22);
            _camera.ZoomAtScreenPoint(screenPos, factor);

            Point2D worldPos = _camera.ScreenToWorld(screenPos);
            _lastRawCursorWorld = worldPos;
            _lastHudCursorWorld = worldPos;
            StatusBar.UpdateCoordinates(worldPos, _camera.ZoomScale, _camera.GetDecadeGridStep());
            SkiaCanvas.InvalidateVisual();
        }

        private void CanvasHost_MouseLeave(object sender, MouseEventArgs e)
        {
            if (GripMiniMenu.IsMouseOver) return;
            if (CanvasHost.IsMouseCaptured) return;
            _currentCursorScreen = null;
            _currentSnap = null;
            _currentQuickMeasure = null;
            SkiaCanvas.InvalidateVisual();
        }

        #endregion

        #region Çok İşlevli Polyline Tutamaç (0.4 sn Hover) Mini-Menüsü

        private void SelectionTool_HoveredGripChanged(GripHandle? grip, SKPoint screenPos)
        {
            _gripHoverTimer.Stop();
            if (!grip.HasValue)
                return;

            var g = grip.Value;
            if (g.Entity is CadPolyline && (g.Kind == GripKind.PolyVertex || g.Kind == GripKind.PolySegmentMid))
            {
                _pendingMenuGrip = g;
                _pendingMenuScreenPos = screenPos;
                _gripHoverTimer.Start();
            }
        }

        private void GripHoverTimer_Tick(object sender, EventArgs e)
        {
            _gripHoverTimer.Stop();
            if (_activeTool != _selectionTool || !_selectionTool.IsIdleForContextMenu || !_pendingMenuGrip.HasValue)
                return;

            var g = _pendingMenuGrip.Value;
            if (!(g.Entity is CadPolyline poly))
                return;

            bool isVertex = g.Kind == GripKind.PolyVertex;
            BtnGripRemoveVertex.Visibility = isVertex ? Visibility.Visible : Visibility.Collapsed;
            BtnGripConvertArc.Visibility = isVertex ? Visibility.Collapsed : Visibility.Visible;

            if (!isVertex && g.Index >= 0 && g.Index < poly.Vertices.Count)
            {
                bool alreadyArc = Math.Abs(poly.Vertices[g.Index].Bulge) > 1e-5;
                BtnGripConvertArc.Content = alreadyArc
                    ? "╱ Doğruya Dönüştür (Convert to Line)"
                    : "⌒ Yaya Dönüştür (Convert to Arc)";
            }

            Point dip = ToCanvasDip(_pendingMenuScreenPos);
            double left = Math.Min(Math.Max(6.0, dip.X + 14.0), Math.Max(20.0, SkiaCanvas.ActualWidth - 210.0));
            double top = Math.Min(Math.Max(6.0, dip.Y - 12.0), Math.Max(20.0, SkiaCanvas.ActualHeight - 130.0));

            Canvas.SetLeft(GripMiniMenu, left);
            Canvas.SetTop(GripMiniMenu, top);
            GripMiniMenu.Visibility = Visibility.Visible;
        }

        private void HideGripMiniMenu()
        {
            _gripHoverTimer.Stop();
            GripMiniMenu.Visibility = Visibility.Collapsed;
        }

        private void BtnGripStretch_Click(object sender, RoutedEventArgs e)
        {
            if (!_pendingMenuGrip.HasValue) return;
            var g = _pendingMenuGrip.Value;
            HideGripMiniMenu();
            _selectionTool.StartCustomGripSession(g);
            CanvasHost.Focus();
        }

        private void BtnGripAddVertex_Click(object sender, RoutedEventArgs e)
        {
            if (!_pendingMenuGrip.HasValue || !(_pendingMenuGrip.Value.Entity is CadPolyline poly))
                return;

            var g = _pendingMenuGrip.Value;
            HideGripMiniMenu();

            var withNewVertex = GripManager.InsertVertexClone(poly, g, out int newIdx);
            _document.ApplyBatchEditWithUndo(new[] { poly }, new[] { withNewVertex }, "Polyline Köşe Ekle");
            withNewVertex.IsSelected = true;
            _document.NotifySelectionChanged();
            _selectionTool.RefreshGrips();

            var startGrip = new GripHandle
            {
                Entity = withNewVertex,
                Kind = GripKind.PolyVertex,
                Index = newIdx,
                WorldPosition = withNewVertex.Vertices[newIdx].Position
            };
            _selectionTool.StartCustomGripSession(startGrip);
            CanvasHost.Focus();
        }

        private void BtnGripRemoveVertex_Click(object sender, RoutedEventArgs e)
        {
            if (!_pendingMenuGrip.HasValue || !(_pendingMenuGrip.Value.Entity is CadPolyline poly))
                return;

            var g = _pendingMenuGrip.Value;
            HideGripMiniMenu();

            var updated = GripManager.RemoveVertexClone(poly, g.Index);
            if (updated == null)
            {
                CommandLine.AppendLog("Bu konturda daha fazla köşe silinemez.");
                return;
            }

            _document.ApplyBatchEditWithUndo(new[] { poly }, new[] { updated }, "Polyline Köşe Sil");
            updated.IsSelected = true;
            _document.NotifySelectionChanged();
            CanvasHost.Focus();
        }

        private void BtnGripConvertArc_Click(object sender, RoutedEventArgs e)
        {
            if (!_pendingMenuGrip.HasValue || !(_pendingMenuGrip.Value.Entity is CadPolyline poly))
                return;

            var g = _pendingMenuGrip.Value;
            HideGripMiniMenu();

            if (g.Index < 0 || g.Index >= poly.SegmentCount) return;

            bool alreadyArc = Math.Abs(poly.Vertices[g.Index].Bulge) > 1e-5;
            if (alreadyArc)
            {
                var flatClone = (CadPolyline)poly.Clone();
                flatClone.IsSelected = true;
                flatClone.Vertices[g.Index] = new PolylineVertex(flatClone.Vertices[g.Index].Position, 0.0);
                _document.ApplyBatchEditWithUndo(new[] { poly }, new[] { flatClone }, "Kenarı Doğruya Dönüştür");
                flatClone.IsSelected = true;
                _document.NotifySelectionChanged();
            }
            else
            {
                var arcGrip = new GripHandle
                {
                    Entity = poly,
                    Kind = GripKind.PolyArcApex,
                    Index = g.Index,
                    WorldPosition = g.WorldPosition
                };
                _selectionTool.StartCustomGripSession(arcGrip);
            }
            CanvasHost.Focus();
        }

        #endregion

        #region Modalsız Canlı Etkileşimli Array Ayar Çubuğu

        private void AttachInteractiveArrayBar(ArrayTool tool)
        {
            _activeArrayTool = tool;
            SyncArrayBarControlsFromTool();
            ArrayContextBar.Visibility = Visibility.Visible;
        }

        private void DetachInteractiveArrayBar()
        {
            _activeArrayTool = null;
            ArrayContextBar.Visibility = Visibility.Collapsed;
        }

        private void SyncArrayBarControlsFromTool()
        {
            if (_activeArrayTool == null) return;
            _suppressArrayBarEvents = true;

            RbArrayPolar.IsChecked = _activeArrayTool.IsPolar;
            RbArrayRect.IsChecked = !_activeArrayTool.IsPolar;
            ArrayRectFields.Visibility = _activeArrayTool.IsPolar ? Visibility.Collapsed : Visibility.Visible;
            ArrayPolarFields.Visibility = _activeArrayTool.IsPolar ? Visibility.Visible : Visibility.Collapsed;

            string u = WorkspaceUnitSystem.UnitSuffix;
            if (LblArrRowSp != null) LblArrRowSp.Text = "ΔY (" + u + "):";
            if (LblArrColSp != null) LblArrColSp.Text = "ΔX (" + u + "):";

            TxtArrRows.Text = _activeArrayTool.Rows.ToString(CultureInfo.InvariantCulture);
            TxtArrCols.Text = _activeArrayTool.Columns.ToString(CultureInfo.InvariantCulture);
            TxtArrRowSp.Text = WorkspaceUnitSystem.FormatCompact(_activeArrayTool.RowSpacing);
            TxtArrColSp.Text = WorkspaceUnitSystem.FormatCompact(_activeArrayTool.ColSpacing);

            TxtArrPolarCount.Text = _activeArrayTool.PolarCount.ToString(CultureInfo.InvariantCulture);
            TxtArrPolarAngle.Text = _activeArrayTool.PolarTotalAngle.ToString("0.##", CultureInfo.InvariantCulture);
            ChkArrRotate.IsChecked = _activeArrayTool.RotatePolarItems;

            _suppressArrayBarEvents = false;
        }

        private void ArrayContextBar_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && _activeArrayTool != null)
            {
                _activeArrayTool.CommitArrayAndFinish();
                CanvasHost.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
        }

        private void ArrayMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressArrayBarEvents || _activeArrayTool == null) return;
            _activeArrayTool.IsPolar = RbArrayPolar.IsChecked == true;
            ArrayRectFields.Visibility = _activeArrayTool.IsPolar ? Visibility.Collapsed : Visibility.Visible;
            ArrayPolarFields.Visibility = _activeArrayTool.IsPolar ? Visibility.Visible : Visibility.Collapsed;
            SkiaCanvas.InvalidateVisual();
        }

        private void ArrayInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressArrayBarEvents || _activeArrayTool == null) return;

            if (int.TryParse(TxtArrRows.Text.Trim(), out int rows) && rows >= 1)
                _activeArrayTool.Rows = Math.Min(60, rows);
            if (int.TryParse(TxtArrCols.Text.Trim(), out int cols) && cols >= 1)
                _activeArrayTool.Columns = Math.Min(60, cols);
            if (CommandInputParser.TryParseLengthMm(TxtArrRowSp.Text, out double rSp))
                _activeArrayTool.RowSpacing = rSp;
            if (CommandInputParser.TryParseLengthMm(TxtArrColSp.Text, out double cSp))
                _activeArrayTool.ColSpacing = cSp;

            if (int.TryParse(TxtArrPolarCount.Text.Trim(), out int pCnt) && pCnt >= 2)
                _activeArrayTool.PolarCount = Math.Min(180, pCnt);
            if (CommandInputParser.TryParseDouble(TxtArrPolarAngle.Text, out double pAng) && Math.Abs(pAng) > 1e-3)
                _activeArrayTool.PolarTotalAngle = pAng;

            SkiaCanvas.InvalidateVisual();
        }

        private void ArrayInput_CheckChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressArrayBarEvents || _activeArrayTool == null) return;
            _activeArrayTool.RotatePolarItems = ChkArrRotate.IsChecked == true;
            SkiaCanvas.InvalidateVisual();
        }

        private void BtnArrayPickCenter_Click(object sender, RoutedEventArgs e)
        {
            _activeArrayTool?.BeginPickPolarCenterMode();
            CanvasHost.Focus();
        }

        private void BtnArrayCommit_Click(object sender, RoutedEventArgs e)
        {
            _activeArrayTool?.CommitArrayAndFinish();
            CanvasHost.Focus();
        }

        private void BtnArrayCancel_Click(object sender, RoutedEventArgs e)
        {
            HandleEscape();
        }

        #endregion

        #region Modalsız Canlı Gelişmiş Dizilim (Nesting — Çoklu Yöntem & Detaylı Kenar Payları) Çubuğu

        private void AttachInteractiveNestingBar(NestingTool tool)
        {
            _activeNestingTool = tool;
            SyncNestingBarFromTool();
            NestingContextBar.Visibility = Visibility.Visible;
        }

        private void DetachInteractiveNestingBar()
        {
            _activeNestingTool = null;
            NestingContextBar.Visibility = Visibility.Collapsed;
        }

        private void SyncNestingBarFromTool()
        {
            if (_activeNestingTool == null) return;
            _suppressNestingBarEvents = true;

            string u = WorkspaceUnitSystem.UnitSuffix;
            if (LblNestBarW != null) LblNestBarW.Text = "En X (" + u + "):";
            if (LblNestBarH != null) LblNestBarH.Text = "Boy Y (" + u + "):";
            if (LblNestBarSp != null) LblNestBarSp.Text = "Ara (" + u + "):";

            if (!TxtNestWidth.IsKeyboardFocused)
                TxtNestWidth.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.SheetWidth);
            if (!TxtNestHeight.IsKeyboardFocused)
                TxtNestHeight.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.SheetHeight);
            if (!TxtNestSpacing.IsKeyboardFocused)
                TxtNestSpacing.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.PartSpacing);

            if (!TxtNestMarginLeft.IsKeyboardFocused)
                TxtNestMarginLeft.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.MarginLeft);
            if (!TxtNestMarginRight.IsKeyboardFocused)
                TxtNestMarginRight.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.MarginRight);
            if (!TxtNestMarginBottom.IsKeyboardFocused)
                TxtNestMarginBottom.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.MarginBottom);
            if (!TxtNestMarginTop.IsKeyboardFocused)
                TxtNestMarginTop.Text = WorkspaceUnitSystem.FormatCompact(_activeNestingTool.MarginTop);

            ChkNestBorder.IsChecked = _activeNestingTool.CreateSheetBorder;
            if (ChkNestFillGaps != null)
                ChkNestFillGaps.IsChecked = _activeNestingTool.FillResidualGaps;

            if (CmbNestMethod != null)
                CmbNestMethod.SelectedIndex = Math.Max(0, Math.Min(8, (int)_activeNestingTool.LayoutMethod));

            CmbNestRot.SelectedIndex = _activeNestingTool.RotationMode == NestRotationMode.AllAnglesInterlock ? 0
                : _activeNestingTool.RotationMode == NestRotationMode.ZeroAnd180Only ? 1
                : 2;

            if (CmbNestAlign != null)
                CmbNestAlign.SelectedIndex = Math.Max(0, Math.Min(2, (int)_activeNestingTool.Alignment));

            int count = _activeNestingTool.CurrentPreviewResult != null ? _activeNestingTool.CurrentPreviewResult.TotalCount : 0;
            double netUtil = _activeNestingTool.CurrentPreviewResult != null ? _activeNestingTool.CurrentPreviewResult.NetUsableUtilizationPercent : 0.0;
            LblNestSummary.Text = string.Format(CultureInfo.InvariantCulture, "{0} ADET (%{1:F1})", count, netUtil);

            if (LblNestNetInfo != null)
            {
                LblNestNetInfo.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Net: {0}×{1} {2} | Şekil: {3}×{4} {2}",
                    WorkspaceUnitSystem.FormatCompact(_activeNestingTool.UsableWidthMm),
                    WorkspaceUnitSystem.FormatCompact(_activeNestingTool.UsableHeightMm),
                    u,
                    WorkspaceUnitSystem.FormatCompact(_activeNestingTool.SelectedPartWidthMm),
                    WorkspaceUnitSystem.FormatCompact(_activeNestingTool.SelectedPartHeightMm));
            }

            _suppressNestingBarEvents = false;
        }

        private void NestingContextBar_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && _activeNestingTool != null)
            {
                _activeNestingTool.CommitNestingAndFinish();
                CanvasHost.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
        }

        private void NestingInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressNestingBarEvents || _activeNestingTool == null) return;

            if (CommandInputParser.TryParseLengthMm(TxtNestWidth.Text, out double w) && w >= 0.5)
                _activeNestingTool.SheetWidth = Math.Min(500000.0, w);
            if (CommandInputParser.TryParseLengthMm(TxtNestHeight.Text, out double h) && h >= 0.5)
                _activeNestingTool.SheetHeight = Math.Min(500000.0, h);
            if (CommandInputParser.TryParseLengthMm(TxtNestSpacing.Text, out double sp) && sp >= 0.0)
                _activeNestingTool.PartSpacing = Math.Min(50000.0, sp);

            if (TxtNestMarginLeft != null && CommandInputParser.TryParseLengthMm(TxtNestMarginLeft.Text, out double ml) && ml >= 0.0)
                _activeNestingTool.MarginLeft = Math.Min(50000.0, ml);
            if (TxtNestMarginRight != null && CommandInputParser.TryParseLengthMm(TxtNestMarginRight.Text, out double mr) && mr >= 0.0)
                _activeNestingTool.MarginRight = Math.Min(50000.0, mr);
            if (TxtNestMarginBottom != null && CommandInputParser.TryParseLengthMm(TxtNestMarginBottom.Text, out double mb) && mb >= 0.0)
                _activeNestingTool.MarginBottom = Math.Min(50000.0, mb);
            if (TxtNestMarginTop != null && CommandInputParser.TryParseLengthMm(TxtNestMarginTop.Text, out double mt) && mt >= 0.0)
                _activeNestingTool.MarginTop = Math.Min(50000.0, mt);

            _activeNestingTool.RecomputeNestingPreview();
            SaveCurrentStateToActiveProfile();
        }

        private void NestingMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressNestingBarEvents || _activeNestingTool == null) return;
            int idx = Math.Max(0, Math.Min(8, CmbNestMethod.SelectedIndex));
            _activeNestingTool.LayoutMethod = (NestLayoutMethod)idx;
            _activeNestingTool.RecomputeNestingPreview();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void NestingRot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressNestingBarEvents || _activeNestingTool == null) return;
            int idx = CmbNestRot.SelectedIndex;
            _activeNestingTool.RotationMode = idx == 1 ? NestRotationMode.ZeroAnd180Only
                : idx == 2 ? NestRotationMode.FixedZeroOnly
                : NestRotationMode.AllAnglesInterlock;
            _activeNestingTool.RecomputeNestingPreview();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void NestingAlign_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressNestingBarEvents || _activeNestingTool == null) return;
            int idx = Math.Max(0, Math.Min(2, CmbNestAlign.SelectedIndex));
            _activeNestingTool.Alignment = (NestAlignmentMode)idx;
            _activeNestingTool.RecomputeNestingPreview();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void NestingFillGaps_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressNestingBarEvents || _activeNestingTool == null) return;
            _activeNestingTool.FillResidualGaps = ChkNestFillGaps.IsChecked == true;
            _activeNestingTool.RecomputeNestingPreview();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void NestingBorder_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressNestingBarEvents || _activeNestingTool == null) return;
            _activeNestingTool.CreateSheetBorder = ChkNestBorder.IsChecked == true;
            _activeNestingTool.RecomputeNestingPreview();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void BtnNestZeroMargins_Click(object sender, RoutedEventArgs e)
        {
            if (_activeNestingTool == null) return;
            _activeNestingTool.SetZeroMarginsOnly();
            SyncNestingBarFromTool();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void BtnNestExactZeroAll_Click(object sender, RoutedEventArgs e)
        {
            if (_activeNestingTool == null) return;
            _activeNestingTool.SetExactFullAreaZeroGap();
            SyncNestingBarFromTool();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void BtnNestPickArea_Click(object sender, RoutedEventArgs e)
        {
            _activeNestingTool?.BeginPickAreaFromCanvas();
            CanvasHost.Focus();
        }

        private void BtnNestCommit_Click(object sender, RoutedEventArgs e)
        {
            _activeNestingTool?.CommitNestingAndFinish();
            CanvasHost.Focus();
        }

        private void BtnNestCancel_Click(object sender, RoutedEventArgs e)
        {
            HandleEscape();
        }

        #endregion

        #region Modalsız Canlı Hedef Boyutlu Scale & Tek Eksen Ölçekleme (SC / SCX) Çubuğu

        private void AttachInteractiveScaleBar(ScaleTool tool)
        {
            _activeScaleTool = tool;
            SyncScaleBarFromTool();
            ScaleContextBar.Visibility = Visibility.Visible;
        }

        private void DetachInteractiveScaleBar()
        {
            _activeScaleTool = null;
            ScaleContextBar.Visibility = Visibility.Collapsed;
        }

        private void SyncScaleBarFromTool()
        {
            if (_activeScaleTool == null) return;
            _suppressScaleBarEvents = true;

            CmbScaleMode.SelectedIndex = _activeScaleTool.AxisMode == ScaleAxisLockMode.ProportionalXY ? 0
                : _activeScaleTool.AxisMode == ScaleAxisLockMode.SingleAxisX ? 1
                : _activeScaleTool.AxisMode == ScaleAxisLockMode.SingleAxisY ? 2
                : 3;

            CmbScaleUnit.SelectedIndex = _activeScaleTool.DisplayUnit == ScaleDisplayUnit.Centimeter ? 1 : 0;

            double uf = _activeScaleTool.UnitFactor;
            string unit = _activeScaleTool.UnitSuffix;

            LblScaleOrigSize.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Mevcut: {0:0.##} x {1:0.##} {2}",
                _activeScaleTool.OriginalWidthMm / uf,
                _activeScaleTool.OriginalHeightMm / uf,
                unit);

            if (!TxtScaleTargetX.IsKeyboardFocused)
                TxtScaleTargetX.Text = (_activeScaleTool.TargetWidthMm / uf).ToString("0.###", CultureInfo.InvariantCulture);
            if (!TxtScaleTargetY.IsKeyboardFocused)
                TxtScaleTargetY.Text = (_activeScaleTool.TargetHeightMm / uf).ToString("0.###", CultureInfo.InvariantCulture);

            if (!TxtScaleFactor.IsKeyboardFocused)
            {
                double displayFactor = _activeScaleTool.AxisMode == ScaleAxisLockMode.SingleAxisY
                    ? _activeScaleTool.ScaleY
                    : _activeScaleTool.ScaleX;
                TxtScaleFactor.Text = displayFactor.ToString("0.####", CultureInfo.InvariantCulture);
            }

            _suppressScaleBarEvents = false;
        }

        private void ScaleContextBar_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && _activeScaleTool != null)
            {
                _activeScaleTool.CommitCurrentScaleAndFinish();
                CanvasHost.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
        }

        private void ScaleMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressScaleBarEvents || _activeScaleTool == null) return;
            int idx = CmbScaleMode.SelectedIndex;
            var mode = idx == 1 ? ScaleAxisLockMode.SingleAxisX
                : idx == 2 ? ScaleAxisLockMode.SingleAxisY
                : idx == 3 ? ScaleAxisLockMode.IndependentXY
                : ScaleAxisLockMode.ProportionalXY;
            _activeScaleTool.SetAxisModeFromUi(mode);
            HighlightActiveToolbarButton();
            CanvasHost.Focus();
        }

        private void ScaleUnit_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressScaleBarEvents || _activeScaleTool == null) return;
            _activeScaleTool.DisplayUnit = CmbScaleUnit.SelectedIndex == 1
                ? ScaleDisplayUnit.Centimeter
                : ScaleDisplayUnit.Millimeter;
            SyncScaleBarFromTool();
            CanvasHost.Focus();
        }

        private void TxtScaleTargetX_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressScaleBarEvents || _activeScaleTool == null) return;
            if (CommandInputParser.TryParseLengthMm(TxtScaleTargetX.Text, out double targetXMm, _activeScaleTool.UnitFactor) &&
                targetXMm > 0.01)
            {
                _activeScaleTool.SetTargetWidthMmFromUi(targetXMm);
            }
        }

        private void TxtScaleTargetY_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressScaleBarEvents || _activeScaleTool == null) return;
            if (CommandInputParser.TryParseLengthMm(TxtScaleTargetY.Text, out double targetYMm, _activeScaleTool.UnitFactor) &&
                targetYMm > 0.01)
            {
                _activeScaleTool.SetTargetHeightMmFromUi(targetYMm);
            }
        }

        private void TxtScaleFactor_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressScaleBarEvents || _activeScaleTool == null) return;
            if (CommandInputParser.TryParseDouble(TxtScaleFactor.Text, out double factor) && factor > 1e-4)
            {
                _activeScaleTool.SetUniformOrAxisFactorFromUi(factor);
            }
        }

        private void BtnScalePickBase_Click(object sender, RoutedEventArgs e)
        {
            _activeScaleTool?.BeginRepickBasePoint();
            CanvasHost.Focus();
        }

        private void BtnScaleCommit_Click(object sender, RoutedEventArgs e)
        {
            _activeScaleTool?.CommitCurrentScaleAndFinish();
            CanvasHost.Focus();
        }

        private void BtnScaleCancel_Click(object sender, RoutedEventArgs e)
        {
            HandleEscape();
        }

        #endregion

        #region Modalsız Canlı Dikdörtgen (REC) ve Fillet (F) Çubukları

        private void AttachInteractiveRectBar(RectangleTool tool)
        {
            _activeRectTool = tool;
            SyncRectBarFromTool();
            RectContextBar.Visibility = Visibility.Visible;
        }

        private void DetachInteractiveRectBar()
        {
            _activeRectTool = null;
            RectContextBar.Visibility = Visibility.Collapsed;
        }

        private void SyncRectBarFromTool()
        {
            if (_activeRectTool == null) return;
            _suppressRectBarEvents = true;
            string u = WorkspaceUnitSystem.UnitSuffix;
            if (LblRectW != null) LblRectW.Text = "En X (" + u + "):";
            if (LblRectH != null) LblRectH.Text = "Boy Y (" + u + "):";
            if (LblRectR != null) LblRectR.Text = "Köşe R (" + u + "):";
            ChkRectFixedStamp.IsChecked = _activeRectTool.UseFixedSizeStamp;
            if (!TxtRectWidth.IsKeyboardFocused)
                TxtRectWidth.Text = WorkspaceUnitSystem.FormatCompact(_activeRectTool.FixedWidthMm);
            if (!TxtRectHeight.IsKeyboardFocused)
                TxtRectHeight.Text = WorkspaceUnitSystem.FormatCompact(_activeRectTool.FixedHeightMm);
            if (!TxtRectRadius.IsKeyboardFocused)
                TxtRectRadius.Text = WorkspaceUnitSystem.FormatCompact(_activeRectTool.CornerRadiusMm);
            _suppressRectBarEvents = false;
        }

        private void ChkRectFixedStamp_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressRectBarEvents || _activeRectTool == null) return;
            _activeRectTool.UseFixedSizeStamp = ChkRectFixedStamp.IsChecked == true;
            CanvasHost.Focus();
        }

        private void RectBarInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressRectBarEvents || _activeRectTool == null) return;
            if (CommandInputParser.TryParseLengthMm(TxtRectWidth.Text, out double w) && w > 0.01)
                _activeRectTool.FixedWidthMm = w;
            if (CommandInputParser.TryParseLengthMm(TxtRectHeight.Text, out double h) && h > 0.01)
                _activeRectTool.FixedHeightMm = h;
            if (!_suppressRectBarEvents && (TxtRectWidth.IsKeyboardFocused || TxtRectHeight.IsKeyboardFocused))
            {
                _suppressRectBarEvents = true;
                ChkRectFixedStamp.IsChecked = true;
                _suppressRectBarEvents = false;
                _activeRectTool.UseFixedSizeStamp = true;
            }
        }

        private void RectBarRadius_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressRectBarEvents || _activeRectTool == null) return;
            if (CommandInputParser.TryParseLengthMm(TxtRectRadius.Text, out double r) && r >= 0.0)
                _activeRectTool.CornerRadiusMm = r;
        }

        private void RectContextBar_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CanvasHost.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
        }

        private void AttachInteractiveFilletBar(FilletTool tool)
        {
            _activeFilletTool = tool;
            SyncFilletBarFromTool();
            FilletContextBar.Visibility = Visibility.Visible;
        }

        private void DetachInteractiveFilletBar()
        {
            _activeFilletTool = null;
            FilletContextBar.Visibility = Visibility.Collapsed;
        }

        private void SyncFilletBarFromTool()
        {
            if (_activeFilletTool == null) return;
            _suppressFilletBarEvents = true;
            if (LblFilletBarR != null)
                LblFilletBarR.Text = "Yarıçap R (" + WorkspaceUnitSystem.UnitSuffix + "):";
            if (!TxtFilletRadius.IsKeyboardFocused)
                TxtFilletRadius.Text = WorkspaceUnitSystem.FormatCompact(FilletTool.DefaultRadius);
            UpdateFilletPolyAllButtonVisual();
            _suppressFilletBarEvents = false;
        }

        private void UpdateFilletPolyAllButtonVisual()
        {
            if (BtnFilletPolyAll == null) return;
            bool polyMode = _activeFilletTool != null && _activeFilletTool.IsWholePolylineMode;
            BtnFilletPolyAll.BorderBrush = polyMode
                ? new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80))
                : new SolidColorBrush(Color.FromRgb(0x3E, 0x3E, 0x42));
            BtnFilletPolyAll.Content = polyMode
                ? "⛓ Tüm Polyline Köşeleri: AÇIK"
                : "⛓ Tüm Polyline Köşeleri (P)";
        }

        private void TxtFilletRadius_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressFilletBarEvents || _activeFilletTool == null) return;
            if (CommandInputParser.TryParseLengthMm(TxtFilletRadius.Text, out double r) && r >= 0.0)
            {
                _activeFilletTool.SetRadiusFromUi(r);
                SaveCurrentStateToActiveProfile();
            }
        }

        private void BtnFilletSetZero_Click(object sender, RoutedEventArgs e)
        {
            if (_activeFilletTool == null) return;
            _activeFilletTool.SetRadiusFromUi(0.0);
            SyncFilletBarFromTool();
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void BtnFilletPolyAll_Click(object sender, RoutedEventArgs e)
        {
            if (_activeFilletTool == null) return;
            _activeFilletTool.ToggleWholePolylineModeFromUi(!_activeFilletTool.IsWholePolylineMode);
            UpdateFilletPolyAllButtonVisual();
            CanvasHost.Focus();
        }

        private void FilletContextBar_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SaveCurrentStateToActiveProfile();
                CanvasHost.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
        }

        #endregion

        #region Komut Satırı, İmleç Üzerinde Komut Autocomplete & Tam Klavye Kısayolları

        private void ActivateTool(IEditorTool tool)
        {
            CommitPendingLiveTextEdit();
            HideGripMiniMenu();
            CommandLine.AllowSpaceInInput = false;
            _renderer.DynamicInput.ResetAll();
            _snapEngine.OneShotOverrideMode = null;
            _snapEngine.ClearAcquiredExtensions();

            if (_activeTool is ArrayTool && !(tool is ArrayTool))
                DetachInteractiveArrayBar();
            if (_activeTool is NestingTool && !(tool is NestingTool))
                DetachInteractiveNestingBar();
            if (_activeTool is ScaleTool && !(tool is ScaleTool))
                DetachInteractiveScaleBar();
            if (_activeTool is RectangleTool && !(tool is RectangleTool))
                DetachInteractiveRectBar();
            if (_activeTool is FilletTool && !(tool is FilletTool))
                DetachInteractiveFilletBar();
            MhaContextBar.Visibility = tool is MhaTrimmerTool ? Visibility.Visible : Visibility.Collapsed;
            if (tool is MhaTrimmerTool)
                SyncMhaRibbonControlsFromTool();

            if (tool == null) tool = _selectionTool;
            _activeTool = tool;
            HighlightActiveToolbarButton();
            _activeTool.OnActivate(_editorContext);
            SkiaCanvas.InvalidateVisual();
        }

        private void HighlightActiveToolbarButton()
        {
            var normalBorder = new SolidColorBrush(Color.FromRgb(0x3E, 0x3E, 0x42));
            var activeBorder = new SolidColorBrush(Color.FromRgb(0x33, 0xCC, 0xFF));

            // Sekme 1: Giriş (Home)
            BtnLine.BorderBrush = _activeTool is LineTool ? activeBorder : normalBorder;
            BtnPolyline.BorderBrush = _activeTool is PolylineTool ? activeBorder : normalBorder;
            BtnRectangle.BorderBrush = _activeTool is RectangleTool ? activeBorder : normalBorder;
            BtnArc.BorderBrush = _activeTool is ArcTool ? activeBorder : normalBorder;
            BtnCircle.BorderBrush = _activeTool is CircleTool ? activeBorder : normalBorder;
            BtnText.BorderBrush = (_activeTool is TextTool || _activeTool is TextEditTool) ? activeBorder : normalBorder;
            if (BtnShapes != null)
                BtnShapes.BorderBrush = _activeTool is ShapeStampTool ? activeBorder : normalBorder;
            BtnCopyRibbon.BorderBrush = _activeTool is CopyTool ? activeBorder : normalBorder;
            BtnDimension.BorderBrush = _activeTool is DimensionTool ? activeBorder : normalBorder;

            BtnMove.BorderBrush = _activeTool is MoveTool ? activeBorder : normalBorder;
            BtnRotate.BorderBrush = _activeTool is RotateTool ? activeBorder : normalBorder;
            BtnTrim.BorderBrush = (_activeTool is TrimTool && !(_activeTool is ExtendTool)) ? activeBorder : normalBorder;
            BtnExtend.BorderBrush = _activeTool is ExtendTool ? activeBorder : normalBorder;
            BtnMirror.BorderBrush = _activeTool is MirrorTool ? activeBorder : normalBorder;
            BtnFillet.BorderBrush = _activeTool is FilletTool ? activeBorder : normalBorder;
            BtnArray.BorderBrush = _activeTool is ArrayTool ? activeBorder : normalBorder;
            BtnOffset.BorderBrush = _activeTool is OffsetTool ? activeBorder : normalBorder;
            BtnScale.BorderBrush = (_activeTool is ScaleTool st && !st.IsSingleAxisCommand) ? activeBorder : normalBorder;
            BtnSingleAxisScale.BorderBrush = (_activeTool is ScaleTool stx && stx.IsSingleAxisCommand) ? activeBorder : normalBorder;
            BtnMatchProp.BorderBrush = _activeTool is MatchPropertiesTool ? activeBorder : normalBorder;

            // Sekme 2: Kontur & Araçlar
            BtnMha.BorderBrush = _activeTool is MhaTrimmerTool ? activeBorder : normalBorder;
            BtnPeditJoin.BorderBrush = _activeTool is PeditJoinTool ? activeBorder : normalBorder;
            BtnExplode.BorderBrush = _activeTool is ExplodeTool ? activeBorder : normalBorder;
            BtnOverkill.BorderBrush = _activeTool is OverkillTool ? activeBorder : normalBorder;
            BtnBreak.BorderBrush = _activeTool is BreakAtPointTool ? activeBorder : normalBorder;
            BtnTextExplode.BorderBrush = _activeTool is TextExplodeTool ? activeBorder : normalBorder;
            BtnNest.BorderBrush = _activeTool is NestingTool ? activeBorder : normalBorder;
        }

        private void CommandLine_CommandSubmitted(object sender, string rawInput)
        {
            string input = CommandLine.AllowSpaceInInput
                ? (rawInput ?? string.Empty)
                : (rawInput ?? string.Empty).Trim();

            if (_activeTool != null && (_activeTool != _selectionTool || !_selectionTool.IsIdleForContextMenu))
            {
                // Çizim/düzenleme sırasında tek seferlik AutoCAD OSNAP geçersiz kılma (TAN, PER, QUA, GCEN, MID, END, CEN, INT, EXT, NOD, INS, NEA)
                bool canOverrideOsnap = _activeTool == _selectionTool
                    ? _selectionTool.IsGripEditingActive
                    : !_activeTool.ShowPickbox;

                if (!CommandLine.AllowSpaceInInput &&
                    canOverrideOsnap &&
                    SnapEngine.TryParseOverrideKeyword(input, out SnapMode oneShotMode, out string oneShotLabel))
                {
                    _snapEngine.OneShotOverrideMode = oneShotMode;
                    _renderer.DynamicInput.ResetBuffer();
                    CommandLine.AppendLog("Tek seferlik OSNAP aktif: " + oneShotLabel + " — Hedef nesneyi tıklayın.");
                    RefreshDynamicLockedPreview();
                    if (CommandLine.HasInputFocus)
                        CanvasHost.Focus();
                    return;
                }

                if (_activeTool.OnCommandInput(input))
                {
                    _renderer.DynamicInput.ResetBuffer();
                    if (!CommandLine.AllowSpaceInInput && CommandLine.HasInputFocus)
                        CanvasHost.Focus();
                    SkiaCanvas.InvalidateVisual();
                    return;
                }
            }

            if (string.IsNullOrEmpty(input))
            {
                if (!string.IsNullOrEmpty(_lastCommandAlias))
                    ExecuteCommandByAlias(_lastCommandAlias);
                if (!CommandLine.AllowSpaceInInput && CommandLine.HasInputFocus)
                    CanvasHost.Focus();
                return;
            }

            ExecuteCommandByAlias(input);
            if (!CommandLine.AllowSpaceInInput && CommandLine.HasInputFocus)
                CanvasHost.Focus();
        }

        private void ExecuteCommandByAlias(string cmdText)
        {
            if (string.IsNullOrWhiteSpace(cmdText)) return;
            string upper = cmdText.Trim().ToUpperInvariant();

            switch (upper)
            {
                case "L":
                case "LINE":
                    _lastCommandAlias = "L";
                    ActivateTool(new LineTool());
                    break;

                case "PL":
                case "PLINE":
                case "POLYLINE":
                    _lastCommandAlias = "PL";
                    ActivateTool(new PolylineTool());
                    break;

                case "REC":
                case "RECT":
                case "RECTANG":
                case "RECTANGLE":
                    _lastCommandAlias = "REC";
                    ActivateTool(new RectangleTool
                    {
                        OnAttachBar = AttachInteractiveRectBar,
                        OnDetachBar = DetachInteractiveRectBar
                    });
                    break;

                case "SEKIL":
                case "SEKILLER":
                case "SHAPE":
                case "SHAPES":
                case "EMOJI":
                case "EMOJILER":
                    OpenShapeLibraryAndActivateStamp();
                    break;

                case "C":
                case "CIRCLE":
                    _lastCommandAlias = "C";
                    ActivateTool(new CircleTool());
                    break;

                case "A":
                case "ARC":
                    _lastCommandAlias = "A";
                    ActivateTool(new ArcTool());
                    break;

                case "T":
                case "TEXT":
                    _lastCommandAlias = "T";
                    ActivateTool(new TextTool { SetSpaceAllowedInCommandBox = allow => CommandLine.AllowSpaceInInput = allow });
                    break;

                case "ED":
                case "DDEDIT":
                case "TEXTEDIT":
                    _lastCommandAlias = "ED";
                    ActivateTool(new TextEditTool { OpenTextInPropertiesEditor = OpenTextInRightPanelEditor });
                    break;

                case "DLI":
                case "DIMLINEAR":
                case "DIM":
                    _lastCommandAlias = "DLI";
                    ActivateTool(new DimensionTool());
                    break;

                case "M":
                case "MOVE":
                    _lastCommandAlias = "M";
                    ActivateTool(new MoveTool());
                    break;

                case "CO":
                case "CP":
                case "COPY":
                    _lastCommandAlias = "CO";
                    ActivateTool(new CopyTool());
                    break;

                case "COPYBASE":
                    ActivateTool(new CopyWithBasePointTool());
                    break;

                case "PASTE":
                case "PASTECLIP":
                    HandleSmartPaste();
                    break;

                case "IMPORT":
                case "ICEAKTAR":
                    OpenImportDialog();
                    break;

                case "EXPORT":
                case "DISAAKTAR":
                    OpenExportDialog();
                    break;

                case "IMG2DXF":
                case "CONVERT":
                case "VEKTOR":
                    ConvertSelectedOrPickedImageToVectors();
                    break;

                case "RO":
                case "ROTATE":
                    _lastCommandAlias = "RO";
                    ActivateTool(new RotateTool());
                    break;

                case "MI":
                case "MIRROR":
                    _lastCommandAlias = "MI";
                    ActivateTool(new MirrorTool());
                    break;

                case "SC":
                case "SCALE":
                {
                    _lastCommandAlias = "SC";
                    var scTool = new ScaleTool(singleAxisDefault: false)
                    {
                        OnAttachBar = AttachInteractiveScaleBar,
                        OnDetachBar = DetachInteractiveScaleBar,
                        OnStatsUpdated = SyncScaleBarFromTool
                    };
                    if (WorkspaceUnitSystem.IsCentimeter || (_profileService.ActiveProfile != null && _profileService.ActiveProfile.ScalePreferCm))
                        scTool.DisplayUnit = ScaleDisplayUnit.Centimeter;
                    ActivateTool(scTool);
                    break;
                }

                case "SCX":
                case "SCY":
                case "SC1":
                case "TEKEKSEN":
                case "STRETCHSCALE":
                {
                    _lastCommandAlias = "SCX";
                    var scxTool = new ScaleTool(singleAxisDefault: true)
                    {
                        OnAttachBar = AttachInteractiveScaleBar,
                        OnDetachBar = DetachInteractiveScaleBar,
                        OnStatsUpdated = SyncScaleBarFromTool
                    };
                    if (WorkspaceUnitSystem.IsCentimeter || (_profileService.ActiveProfile != null && _profileService.ActiveProfile.ScalePreferCm))
                        scxTool.DisplayUnit = ScaleDisplayUnit.Centimeter;
                    if (upper == "SCY")
                        scxTool.AxisMode = ScaleAxisLockMode.SingleAxisY;
                    ActivateTool(scxTool);
                    break;
                }

                case "O":
                case "OFFSET":
                    _lastCommandAlias = "O";
                    ActivateTool(new OffsetTool());
                    break;

                case "TR":
                case "TRIM":
                    _lastCommandAlias = "TR";
                    ActivateTool(new TrimTool(defaultExtendMode: false));
                    break;

                case "EX":
                case "EXTEND":
                    _lastCommandAlias = "EX";
                    ActivateTool(new ExtendTool());
                    break;

                case "F":
                case "FILLET":
                    _lastCommandAlias = "F";
                    ActivateTool(new FilletTool
                    {
                        OnAttachBar = AttachInteractiveFilletBar,
                        OnDetachBar = DetachInteractiveFilletBar,
                        OnRadiusUpdated = () =>
                        {
                            SyncFilletBarFromTool();
                            SaveCurrentStateToActiveProfile();
                        }
                    });
                    break;

                case "AR":
                case "ARRAY":
                    _lastCommandAlias = "AR";
                    ActivateTool(new ArrayTool
                    {
                        OnAttachBar = AttachInteractiveArrayBar,
                        OnDetachBar = DetachInteractiveArrayBar,
                        OnParametersUpdatedByDrag = SyncArrayBarControlsFromTool
                    });
                    break;

                case "MA":
                case "MATCHPROP":
                    _lastCommandAlias = "MA";
                    ActivateTool(new MatchPropertiesTool());
                    break;

                case "BR":
                case "BREAK":
                    _lastCommandAlias = "BR";
                    ActivateTool(new BreakAtPointTool());
                    break;

                case "MHA":
                    _lastCommandAlias = "MHA";
                    ActivateTool(new MhaTrimmerTool
                    {
                        OnParametersChangedFromTool = SyncMhaRibbonControlsFromTool,
                        OnEnsureLayerUiSynced = RefreshLayerCombosPreservingSelection
                    });
                    break;

                case "NEST":
                case "NESTING":
                case "DIZ":
                case "DIZILIM":
                    _lastCommandAlias = "NEST";
                    ActivateTool(new NestingTool
                    {
                        OnAttachBar = AttachInteractiveNestingBar,
                        OnDetachBar = DetachInteractiveNestingBar,
                        OnStatsUpdated = SyncNestingBarFromTool
                    });
                    break;

                case "PNG":
                case "SS":
                case "GORUNTU":
                case "EKRANGORUNTUSU":
                case "SCREENSHOT":
                    CaptureAutoFitScreenshotDialog();
                    break;

                case "X":
                case "EXPLODE":
                    _lastCommandAlias = "X";
                    ActivateTool(new ExplodeTool());
                    break;

                case "PE":
                case "PEDIT":
                case "JOIN":
                    _lastCommandAlias = "PE";
                    ActivateTool(new PeditJoinTool());
                    break;

                case "TXTEXP":
                case "TEXTEXPLODE":
                    _lastCommandAlias = "TXTEXP";
                    ActivateTool(new TextExplodeTool());
                    break;

                case "OVERKILL":
                case "OV":
                    _lastCommandAlias = "OVERKILL";
                    ActivateTool(new OverkillTool());
                    break;

                case "SELECTSIMILAR":
                    ExecuteSelectSimilar();
                    break;

                case "CHECK":
                case "KONTUR":
                    RunContourCheck();
                    break;

                case "DEL":
                case "ERASE":
                case "E":
                    DeleteSelectedEntities();
                    break;

                case "U":
                case "UNDO":
                    PerformUndo();
                    break;

                case "REDO":
                    PerformRedo();
                    break;

                case "ZE":
                case "ZOOM":
                    ZoomExtents();
                    break;

                case "ZS":
                case "ZOOMSEL":
                    ZoomToSelection();
                    break;

                case "OPEN":
                case "DXFIN":
                    OpenDxfDialog();
                    break;

                case "SAVE":
                    SaveQuickOrAs(forceSaveAs: false);
                    break;

                case "SAVEAS":
                case "DXFOUT":
                    SaveQuickOrAs(forceSaveAs: true);
                    break;

                case "NEW":
                case "NEWTAB":
                    NewDrawing();
                    break;

                case "CLOSETAB":
                    CloseWorkspaceTab(_activeTab);
                    break;

                case "DEFAULTDXF":
                    RegisterDefaultDxfWithFeedback();
                    break;

                case "PROFIL":
                case "PROFILE":
                case "DIMSTYLE":
                case "D":
                case "AYAR":
                case "AYARLAR":
                    OpenProfileSettingsDialog();
                    break;

                case "OSNAP":
                case "OS":
                    StatusBar.BtnOsnapPopupToggle.IsChecked = true;
                    break;

                case "UPDATE":
                case "GUNCELLE":
                    _ = TriggerInteractiveAppUpdateAsync();
                    break;

                default:
                    CommandLine.AppendLog("Bilinmeyen komut: " + upper + " (F1 ile Kısayol Rehberini açabilirsiniz)");
                    break;
            }
        }

        private void HandleEscape()
        {
            HideGripMiniMenu();
            CommandLine.AllowSpaceInInput = false;
            CommandLine.ClearInput();
            _renderer.DynamicInput.ResetAll();
            _snapEngine.OneShotOverrideMode = null;
            _snapEngine.ClearAcquiredExtensions();
            if (_renderer.OpenContourMarkers.Count > 0 || _renderer.BranchContourMarkers.Count > 0)
            {
                _renderer.OpenContourMarkers.Clear();
                _renderer.BranchContourMarkers.Clear();
                _renderer.InvalidateSceneCache();
            }
            _currentQuickMeasure = null;

            if (_activeTool != null && _activeTool != _selectionTool)
            {
                _activeTool.OnCancel();
                CommandLine.AppendLog("*İptal*");
                ActivateTool(_selectionTool);
            }
            else
            {
                _selectionTool.OnCancel();
            }
            CanvasHost.Focus();
        }

        private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox)
                return;

            Key effectiveKey = (e.Key == Key.System) ? e.SystemKey : e.Key;

            if (effectiveKey == Key.LeftAlt || effectiveKey == Key.RightAlt)
            {
                if (_currentQuickMeasure.HasValue)
                {
                    _currentQuickMeasure = null;
                    SkiaCanvas.InvalidateVisual();
                }
                e.Handled = true;
            }
            else if (effectiveKey == Key.F10)
            {
                e.Handled = true;
            }
            else if (effectiveKey == Key.LeftShift || effectiveKey == Key.RightShift)
            {
                RefreshDynamicLockedPreview();
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // KRİTİK ODAK KURALI: Sağ Panel, Array Çubuğu veya Alt Komut Satırındaki bir TextBox odaklıyken
            // tuşları asla yakalama (Enter ve ESC kendi TextBox olaylarında tuvale odak döndürür).
            if (Keyboard.FocusedElement is TextBox)
                return;

            // WPF'de F10 ve Alt kombinasyonları e.Key == Key.System ve gerçek tuşu e.SystemKey içinde üretir!
            Key effectiveKey = (e.Key == Key.System) ? e.SystemKey : e.Key;

            ModifierKeys mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;

            // Alt+F4 standart pencere kapatma kısayoluna izin ver
            if (alt && effectiveKey == Key.F4)
                return;

            // Alt tuşu: Anlık Boşluk Ölçer + Win32 görünmez sistem menüsü kilitlenmesini %100 engelle!
            if (effectiveKey == Key.LeftAlt || effectiveKey == Key.RightAlt)
            {
                if (_activeTool == _selectionTool && _currentCursorScreen.HasValue)
                {
                    _currentQuickMeasure = _renderer.QuickMeasure.MeasureAt(_document, _lastRawCursorWorld);
                    SkiaCanvas.InvalidateVisual();
                }
                e.Handled = true;
                return;
            }

            // Shift basıldığında TÜM aktif araçlarda (Rotate, Scale, Mirror, Move, Line, Trim vb.) eksen kilidi önizlemesini anında tazele!
            if (effectiveKey == Key.LeftShift || effectiveKey == Key.RightShift)
            {
                RefreshDynamicLockedPreview();
            }

            // F1 - F12 Yardımcı ve Mod Kısayolları (Aktif araç veya komut penceresi açıkken bile çakışmasız çalışır!)
            if (!ctrl && !alt)
            {
                if (effectiveKey == Key.F1) { ShowShortcutHelp(); e.Handled = true; return; }
                if (effectiveKey == Key.F2) { CommandLine.ToggleExpand(); CanvasHost.Focus(); e.Handled = true; return; }
                if (effectiveKey == Key.F3) { ToggleMode(() => StatusBar.IsSnapEnabled = !StatusBar.IsSnapEnabled, "OSNAP", StatusBar.IsSnapEnabled); e.Handled = true; return; }
                if (effectiveKey == Key.F7) { ToggleMode(() => StatusBar.IsGridEnabled = !StatusBar.IsGridEnabled, "GRID", StatusBar.IsGridEnabled); e.Handled = true; return; }
                if (effectiveKey == Key.F8)
                {
                    ToggleMode(() =>
                    {
                        bool next = !StatusBar.IsOrthoEnabled;
                        StatusBar.IsOrthoEnabled = next;
                        if (next && StatusBar.IsPolarEnabled)
                            StatusBar.IsPolarEnabled = false;
                    }, "EKSEN (ORTHO)", StatusBar.IsOrthoEnabled);
                    e.Handled = true;
                    return;
                }
                if (effectiveKey == Key.F9) { ToggleMode(() => StatusBar.IsGridSnapEnabled = !StatusBar.IsGridSnapEnabled, "GRID SNAP", StatusBar.IsGridSnapEnabled); e.Handled = true; return; }
                if (effectiveKey == Key.F10)
                {
                    ToggleMode(() =>
                    {
                        bool next = !StatusBar.IsPolarEnabled;
                        StatusBar.IsPolarEnabled = next;
                        if (next && StatusBar.IsOrthoEnabled)
                            StatusBar.IsOrthoEnabled = false;
                    }, "POLAR TRACKING", StatusBar.IsPolarEnabled);
                    e.Handled = true;
                    return;
                }
                if (effectiveKey == Key.F11) { ToggleMode(() => StatusBar.IsOsnapTrackEnabled = !StatusBar.IsOsnapTrackEnabled, "OSNAP TRACKING", StatusBar.IsOsnapTrackEnabled); e.Handled = true; return; }
                if (effectiveKey == Key.F12) { ToggleMode(() => StatusBar.IsDynamicInputEnabled = !StatusBar.IsDynamicInputEnabled, "DYNAMIC INPUT", StatusBar.IsDynamicInputEnabled); e.Handled = true; return; }

                // Boşta kalan F4, F5, F6 tuşlarının WPF odağını kaydırmasını engelle
                if (effectiveKey == Key.F4 || effectiveKey == Key.F5 || effectiveKey == Key.F6)
                {
                    e.Handled = true;
                    return;
                }
            }

            // Alt + diğer tuş kombinasyonlarının Win32 menü döngüsüne girip çizimi dondurmasını engelle
            if (e.Key == Key.System)
            {
                e.Handled = true;
                return;
            }

            // 1. İmleç Üzerinde Komut Autocomplete Açıkken (Yukarı/Aşağı ok, Backspace, Enter/Space, ESC)
            if (_renderer.DynamicInput.IsCommandPopupOpen)
            {
                if (effectiveKey == Key.Down)
                {
                    _renderer.DynamicInput.MoveSuggestionSelection(+1);
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }
                if (effectiveKey == Key.Up)
                {
                    _renderer.DynamicInput.MoveSuggestionSelection(-1);
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }
                if (effectiveKey == Key.Back)
                {
                    _renderer.DynamicInput.BackspaceCommandPopup();
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }
                if (effectiveKey == Key.Enter || effectiveKey == Key.Space)
                {
                    string chosenCmd = _renderer.DynamicInput.AcceptCommandPopup();
                    SkiaCanvas.InvalidateVisual();
                    if (!string.IsNullOrEmpty(chosenCmd))
                        ExecuteCommandByAlias(chosenCmd);
                    e.Handled = true;
                    return;
                }
                if (effectiveKey == Key.Escape)
                {
                    _renderer.DynamicInput.ClearCommandPopup();
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }

            if (effectiveKey == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
                return;
            }

            // Global Ctrl ve Ctrl+Shift Kısayolları
            if (ctrl)
            {
                if (e.Key == Key.Z) { PerformUndo(); e.Handled = true; return; }
                if (e.Key == Key.Y) { PerformRedo(); e.Handled = true; return; }
                if (e.Key == Key.S) { SaveQuickOrAs(forceSaveAs: shift); e.Handled = true; return; }
                if (e.Key == Key.P) { CaptureAutoFitScreenshotDialog(); e.Handled = true; return; }
                if (e.Key == Key.O) { OpenDxfDialog(); e.Handled = true; return; }
                if (e.Key == Key.I) { OpenImportDialog(); e.Handled = true; return; }
                if (e.Key == Key.E) { OpenExportDialog(); e.Handled = true; return; }
                if (e.Key == Key.N || e.Key == Key.T) { NewDrawing(); e.Handled = true; return; }
                if (e.Key == Key.W) { CloseWorkspaceTab(_activeTab); e.Handled = true; return; }
                if (e.Key == Key.Tab) { CycleWorkspaceTab(shift ? -1 : +1); e.Handled = true; return; }
                if (e.Key == Key.A) { SelectAllEntities(); e.Handled = true; return; }

                if (e.Key == Key.C)
                {
                    if (shift)
                        ExecuteCommandByAlias("COPYBASE");
                    else
                        CopySelectedToClipboard();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.X)
                {
                    CutSelectedToClipboard();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.V)
                {
                    if (shift)
                        PasteToOriginalCoordinates();
                    else
                        HandleSmartPaste();
                    e.Handled = true;
                    return;
                }
            }

            // Shift + Space: Çakışan (üst üste binmiş) nesneler arasında sırayla geçiş
            if (shift && e.Key == Key.Space && _activeTool == _selectionTool)
            {
                _selectionTool.CycleOverlappingEntity(_lastRawCursorWorld);
                e.Handled = true;
                return;
            }

            // 2. Aktif Araçta İmleç Üzerinde Yazılan Değer / Seçenek / Metin Tamponu (ToolScalarBuffer)
            bool isToolActive = _activeTool != null && (_activeTool != _selectionTool || !_selectionTool.IsIdleForContextMenu);
            if (isToolActive && _renderer.DynamicInput.IsEnabled && _renderer.DynamicInput.HasToolScalarInput)
            {
                if (e.Key == Key.Back)
                {
                    _renderer.DynamicInput.BackspaceToolScalar();
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.Space && CommandLine.AllowSpaceInInput)
                {
                    _renderer.DynamicInput.AppendToolScalarChar(' ');
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.Enter || (e.Key == Key.Space && !CommandLine.AllowSpaceInInput))
                {
                    string scalarInput = _renderer.DynamicInput.ConsumeToolScalar();
                    CommandLine_CommandSubmitted(this, scalarInput);
                    e.Handled = true;
                    return;
                }
            }

            // 3. Aktif Araçta Baz Nokta Varken İmleç Üstü [ Uzunluk ] ve [ Açı ° ] Kutuları (Tab ile Geçiş)
            Point2D? dynBase = _activeTool?.GetDynamicBasePoint();
            bool dynVectorActive = _renderer.DynamicInput.IsEnabled &&
                                   dynBase.HasValue &&
                                   !_renderer.DynamicInput.HasToolScalarInput &&
                                   !CommandLine.AllowSpaceInInput;

            if (dynVectorActive && !ctrl && !alt)
            {
                string activeToolName = _activeTool?.Name ?? "SELECT";
                bool isRectTool = string.Equals(activeToolName, "RECTANG", StringComparison.OrdinalIgnoreCase);

                // Virgül (,), Noktalı Virgül (;) veya Dikdörtgende 'x' / '*' tuşu:
                // 1. kutudan (En X / ΔX) doğrudan 2. kutuya (Boy Y / ΔY) geçer!
                if (e.Key == Key.OemComma ||
                    e.Key == Key.OemSemicolon ||
                    (isRectTool && !shift && (e.Key == Key.X || e.Key == Key.Multiply)))
                {
                    if (_renderer.DynamicInput.TrySwitchToSecondCoordinateBox(activeToolName))
                    {
                        RefreshDynamicLockedPreview();
                        e.Handled = true;
                        return;
                    }
                }

                if (TryKeyToNumericChar(e.Key, shift, out char numCh))
                {
                    if (_renderer.DynamicInput.TryAppendChar(numCh))
                    {
                        RefreshDynamicLockedPreview();
                        e.Handled = true;
                        return;
                    }
                }

                if (e.Key == Key.Tab)
                {
                    _renderer.DynamicInput.ToggleTabBox();
                    SkiaCanvas.InvalidateVisual();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.Back && _renderer.DynamicInput.HasAnyTypedValue)
                {
                    _renderer.DynamicInput.TryBackspace();
                    RefreshDynamicLockedPreview();
                    e.Handled = true;
                    return;
                }

                if ((e.Key == Key.Enter || e.Key == Key.Space) && _renderer.DynamicInput.HasAnyTypedValue)
                {
                    // Dikdörtgen (REC) aracında yalnızca En (X) girilip Enter'a basıldıysa Boy (Y) kutusuna geç!
                    if (isRectTool &&
                        _renderer.DynamicInput.CurrentBox == DynamicInputState.ActiveBox.Length &&
                        _renderer.DynamicInput.HasTypedLength &&
                        !_renderer.DynamicInput.HasTypedAngle)
                    {
                        _renderer.DynamicInput.ToggleTabBox();
                        RefreshDynamicLockedPreview();
                        e.Handled = true;
                        return;
                    }

                    string built = _renderer.DynamicInput.BuildCommandSubmission(dynBase, _lastRawCursorWorld, activeToolName);
                    if (!string.IsNullOrEmpty(built))
                    {
                        CommandLine_CommandSubmitted(this, built);
                    }
                    e.Handled = true;
                    return;
                }
            }

            if (e.Key == Key.Tab)
            {
                if (_activeTool is MhaTrimmerTool activeMha && !_renderer.DynamicInput.HasToolScalarInput)
                {
                    ToggleMhaOrientation();
                    activeMha.RefreshLivePreview();
                }
                else
                {
                    // Boşta Tab tuşuna basıldığında WPF'nin odağı sağ paneldeki kutulara kaçırmasını engelle
                    CanvasHost.Focus();
                }
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Delete)
            {
                DeleteSelectedEntities();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter || (e.Key == Key.Space && !CommandLine.AllowSpaceInInput))
            {
                CommandLine_CommandSubmitted(this, string.Empty);
                e.Handled = true;
            }
        }

        private void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox)
                return;

            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]))
                return;

            if (e.Text == " ")
            {
                if (!CommandLine.AllowSpaceInInput)
                    return;
                if (_renderer.DynamicInput.IsEnabled)
                    return;
            }

            // Dynamic Input (F12) açıkken tüm komut ve parametre yazımı doğrudan imleç yanında gerçekleşir!
            if (_renderer.DynamicInput.IsEnabled)
            {
                bool isIdleSelect = _activeTool == _selectionTool && _selectionTool.IsIdleForContextMenu;
                if (isIdleSelect)
                {
                    foreach (char ch in e.Text)
                    {
                        if (!char.IsWhiteSpace(ch))
                            _renderer.DynamicInput.AppendCommandChar(ch);
                    }
                }
                else
                {
                    foreach (char ch in e.Text)
                        _renderer.DynamicInput.AppendToolScalarChar(ch);
                }

                SkiaCanvas.InvalidateVisual();
                e.Handled = true;
                return;
            }

            // Dynamic Input kapalıysa (F12 pasif) alt komut satırına yaz
            CommandLine.FocusAndAppendChar(e.Text);
            e.Handled = true;
        }

        private void RefreshDynamicLockedPreview()
        {
            if (_currentCursorScreen.HasValue)
            {
                Point2D eff = ComputeEffectiveWorld(_lastRawCursorWorld, out bool locked);
                _lastHudCursorWorld = eff;
                _activeTool?.OnMouseMove(eff, _lastRawCursorWorld, _currentCursorScreen.Value, locked);
                StatusBar.UpdateCoordinates(eff, _camera.ZoomScale, _camera.GetDecadeGridStep());
            }
            SkiaCanvas.InvalidateVisual();
        }

        private static bool TryKeyToNumericChar(Key key, bool shift, out char ch)
        {
            ch = '\0';
            if (shift) return false;

            if (key >= Key.D0 && key <= Key.D9) { ch = (char)('0' + (key - Key.D0)); return true; }
            if (key >= Key.NumPad0 && key <= Key.NumPad9) { ch = (char)('0' + (key - Key.NumPad0)); return true; }
            if (key == Key.Decimal || key == Key.OemPeriod) { ch = '.'; return true; }
            if (key == Key.Subtract || key == Key.OemMinus) { ch = '-'; return true; }
            return false;
        }

        private void ToggleMode(Action toggleAction, string label, bool _)
        {
            toggleAction();
            SyncModesFromStatusBar();
            bool newState = label == "OSNAP" ? StatusBar.IsSnapEnabled
                : label == "GRID" ? StatusBar.IsGridEnabled
                : label == "EKSEN (ORTHO)" ? StatusBar.IsOrthoEnabled
                : label == "GRID SNAP" ? StatusBar.IsGridSnapEnabled
                : label == "POLAR TRACKING" ? StatusBar.IsPolarEnabled
                : label == "OSNAP TRACKING" ? StatusBar.IsOsnapTrackEnabled
                : StatusBar.IsDynamicInputEnabled;

            CommandLine.AppendLog(label + ": " + (newState ? "AÇIK" : "KAPALI"));
            SaveCurrentStateToActiveProfile();
            RefreshDynamicLockedPreview();
            CanvasHost.Focus();
        }

        private void SyncModesFromStatusBar()
        {
            _renderer.ShowGrid = StatusBar.IsGridEnabled;
            _editorContext.IsGridSnapEnabled = StatusBar.IsGridSnapEnabled;
            _snapEngine.IsEnabled = StatusBar.IsSnapEnabled;
            _snapEngine.ActiveModes = StatusBar.ActiveSnapModes;
            _editorContext.IsOrthoEnabled = StatusBar.IsOrthoEnabled;
            _renderer.Tracking.IsPolarEnabled = StatusBar.IsPolarEnabled;
            _renderer.Tracking.IsOsnapTrackEnabled = StatusBar.IsOsnapTrackEnabled;
            _editorContext.IsDynamicInputEnabled = StatusBar.IsDynamicInputEnabled;
            _renderer.DynamicInput.IsEnabled = StatusBar.IsDynamicInputEnabled;

            if (!StatusBar.IsDynamicInputEnabled)
                _renderer.DynamicInput.ClearCommandPopup();

            RefreshDynamicLockedPreview();
        }

        #endregion

        #region Pano (Clipboard), Seçim & Dosya Eylemleri

        private void CopySelectedToClipboard()
        {
            var selected = _document.GetSelectedEntities();
            if (selected.Count == 0)
            {
                CommandLine.AppendLog("Kopyalanacak seçili nesne yok.");
                return;
            }
            int count = CadClipboard.Copy(selected);
            CommandLine.AppendLog(count + " nesne panoya kopyalandı (Ctrl+V: İmleçle Yapıştır | Ctrl+Shift+V: Orijinal Konuma Yapıştır).");
        }

        private void CutSelectedToClipboard()
        {
            var selected = _document.GetSelectedEntities();
            if (selected.Count == 0)
            {
                CommandLine.AppendLog("Kesilecek seçili nesne yok.");
                return;
            }
            int count = CadClipboard.Copy(selected);
            _document.DeleteSelectedWithUndo();
            CommandLine.AppendLog(count + " nesne kesildi ve panoya alındı.");
        }

        private void PasteToOriginalCoordinates()
        {
            if (!CadClipboard.HasItems)
            {
                CommandLine.AppendLog("Pano boş.");
                return;
            }
            var clones = CadClipboard.GetClonesAtOriginalCoordinates();
            _document.ClearSelection();
            foreach (var c in clones) c.IsSelected = true;
            _document.AddEntitiesWithUndo(clones, "Orijinal Koordinata Yapıştır", applyActiveLayerColor: false);
            _document.NotifySelectionChanged();
            CommandLine.AppendLog(clones.Count + " nesne orijinal X,Y koordinatlarına yapıştırıldı.");
        }

        private void SelectAllEntities()
        {
            ActivateTool(_selectionTool);
            int count = _document.SelectAll();
            _selectionTool.RefreshGrips();
            CommandLine.AppendLog("Tüm nesneler seçildi: " + count + " nesne.");
            SkiaCanvas.InvalidateVisual();
        }

        private void ExecuteSelectSimilar()
        {
            int count = _document.SelectSimilar();
            if (count > 0)
            {
                _selectionTool.RefreshGrips();
                CommandLine.AppendLog("Benzer nesneler seçildi (aynı tür ve renk): toplam " + count + " nesne.");
            }
            else
            {
                CommandLine.AppendLog("Benzerlerini seçmek için önce örnek bir nesne seçin.");
            }
            SkiaCanvas.InvalidateVisual();
        }

        private void ShowShortcutHelp()
        {
            var dlg = new ShortcutHelpDialog { Owner = this };
            dlg.ShowDialog();
            CanvasHost.Focus();
        }

        private void CanvasContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            MenuRepeatLast.Header = string.Format("↻ Son Komutu Tekrarla ({0})", _lastCommandAlias ?? "L");
            var selected = _document.GetSelectedEntities();
            MenuEditText.Visibility = (selected.Count == 1 && selected[0] is CadText)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void MenuRepeatLast_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias(_lastCommandAlias);
        private void MenuEditText_Click(object sender, RoutedEventArgs e)
        {
            var selText = _document.GetSelectedEntities().OfType<CadText>().FirstOrDefault();
            if (selText != null)
                OpenTextInRightPanelEditor(selText);
        }
        private void MenuSelectSimilar_Click(object sender, RoutedEventArgs e) => ExecuteSelectSimilar();
        private void MenuClipboardCopy_Click(object sender, RoutedEventArgs e) => CopySelectedToClipboard();
        private void MenuClipboardPaste_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("PASTE");

        #endregion

        #region Ribbon Buton Olayları & DXF R2007 Kayıt / Uyarı Akışı

        private void MainRibbonTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source == MainRibbonTabs && IsLoaded)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => CanvasHost.Focus()));
            }
        }

        private void BtnLine_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("L");
        private void BtnPolyline_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("PL");
        private void BtnRectangle_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("REC");
        private void BtnArc_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("A");
        private void BtnCircle_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("C");
        private void BtnText_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("T");
        private void BtnShapes_Click(object sender, RoutedEventArgs e) => OpenShapeLibraryAndActivateStamp();

        private void OpenShapeLibraryAndActivateStamp()
        {
            var dlg = new ShapeLibraryDialog { Owner = this };
            if (dlg.ShowDialog() == true && dlg.SelectedPreset != null)
            {
                _lastCommandAlias = "SEKIL";
                ShapeStampTool stamp = null;
                stamp = new ShapeStampTool(dlg.SelectedPreset, dlg.SelectedWidthMm, dlg.SelectedHeightMm, dlg.SelectedRotationDeg)
                {
                    OnRequestReopenDialog = () =>
                    {
                        var dlg2 = new ShapeLibraryDialog { Owner = this };
                        if (dlg2.ShowDialog() == true && dlg2.SelectedPreset != null)
                        {
                            stamp.Configure(dlg2.SelectedPreset, dlg2.SelectedWidthMm, dlg2.SelectedHeightMm, dlg2.SelectedRotationDeg);
                        }
                        CanvasHost.Focus();
                    }
                };
                ActivateTool(stamp);
            }
            CanvasHost.Focus();
        }
        private void BtnCopy_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("CO");
        private void BtnDimension_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("DLI");

        private void BtnMove_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("M");
        private void BtnRotate_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("RO");
        private void BtnTrim_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("TR");
        private void BtnExtend_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("EX");
        private void BtnMirror_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("MI");
        private void BtnFillet_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("F");
        private void BtnArray_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("AR");
        private void BtnOffset_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("O");
        private void BtnScale_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("SC");
        private void BtnSingleAxisScale_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("SCX");
        private void BtnMatchProp_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("MA");
        private void BtnBreakAtPoint_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("BR");
        private void BtnMha_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("MHA");
        private void BtnExplode_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("X");
        private void BtnPeditJoin_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("PE");
        private void BtnTextExplode_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("TXTEXP");
        private void BtnOverkill_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("OVERKILL");
        private void BtnContourCheck_Click(object sender, RoutedEventArgs e) => RunContourCheck();
        private void BtnNest_Click(object sender, RoutedEventArgs e) => ExecuteCommandByAlias("NEST");
        private void BtnScreenshot_Click(object sender, RoutedEventArgs e) => CaptureAutoFitScreenshotDialog();

        private void TxtMhaLen_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isUiInitialized || _suppressMhaEvents || TxtMhaLen == null) return;
            ApplyMhaLengthFromText(TxtMhaLen.Text);
        }

        private void TxtMhaGap_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isUiInitialized || _suppressMhaEvents || TxtMhaGap == null) return;
            ApplyMhaGapFromText(TxtMhaGap.Text);
        }

        private void ApplyMhaLengthFromText(string raw)
        {
            if (CommandInputParser.TryParseLengthMm(raw, out double len) && len >= 0.05 && len <= 500000.0)
            {
                MhaTrimmerTool.CurrentLength = len;
                SaveCurrentStateToActiveProfile();
                if (_activeTool is MhaTrimmerTool mha)
                    mha.RefreshLivePreview();
            }
        }

        private void ApplyMhaGapFromText(string raw)
        {
            if (CommandInputParser.TryParseDouble(raw, out double gap) && gap >= 0.0001 && gap <= 5000.0)
            {
                MhaTrimmerTool.CurrentGap = gap;
                SaveCurrentStateToActiveProfile();
                if (_activeTool is MhaTrimmerTool mha)
                    mha.RefreshLivePreview();
            }
        }

        private void BtnMhaDirectionToggle_Click(object sender, RoutedEventArgs e)
        {
            ToggleMhaOrientation();
            SaveCurrentStateToActiveProfile();
            if (_activeTool is MhaTrimmerTool mha)
                mha.RefreshLivePreview();
            CanvasHost.Focus();
        }

        private void ToggleMhaOrientation()
        {
            MhaTrimmerTool.CurrentOrientation = MhaTrimmerTool.CurrentOrientation == MhaOrientation.Vertical
                ? MhaOrientation.Horizontal
                : MhaOrientation.Vertical;
            SyncMhaRibbonControlsFromTool();
        }

        private void SyncMhaRibbonControlsFromTool()
        {
            _suppressMhaEvents = true;
            if (LblMhaBarLen != null)
                LblMhaBarLen.Text = "Köprü Boyu (" + WorkspaceUnitSystem.UnitSuffix + "):";
            string lenStr = WorkspaceUnitSystem.FormatCompact(MhaTrimmerTool.CurrentLength);
            string gapStr = MhaTrimmerTool.CurrentGap.ToString("0.####", CultureInfo.InvariantCulture);
            if (TxtMhaLen != null && !TxtMhaLen.IsKeyboardFocused) TxtMhaLen.Text = lenStr;
            if (TxtMhaGap != null && !TxtMhaGap.IsKeyboardFocused) TxtMhaGap.Text = gapStr;

            bool isVert = MhaTrimmerTool.CurrentOrientation == MhaOrientation.Vertical;
            if (BtnMhaDir != null) BtnMhaDir.Content = isVert ? "↕ Yön: Dikey" : "↔ Yön: Yatay";
            _suppressMhaEvents = false;
        }

        private void MhaRibbonBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter || e.Key == Key.Escape)
            {
                SyncMhaRibbonControlsFromTool();
                CanvasHost.Focus();
                e.Handled = true;
            }
        }

        private void RefreshLayerCombosPreservingSelection()
        {
            string activeLayer = _document.ActiveLayerName;
            _suppressPropertyEvents = true;
            ActiveLayerCombo.Items.Clear();
            PropLayerCombo.Items.Clear();
            foreach (var layer in _document.Layers)
            {
                ActiveLayerCombo.Items.Add(CreateLayerComboItem(layer));
                PropLayerCombo.Items.Add(CreateLayerComboItem(layer));
            }
            SelectComboTag(ActiveLayerCombo, activeLayer);
            _suppressPropertyEvents = false;
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e) => PerformUndo();
        private void BtnRedo_Click(object sender, RoutedEventArgs e) => PerformRedo();
        private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelectedEntities();
        private void BtnZoomExtents_Click(object sender, RoutedEventArgs e) => ZoomExtents();
        private void BtnZoomSelection_Click(object sender, RoutedEventArgs e) => ZoomToSelection();
        private void BtnNew_Click(object sender, RoutedEventArgs e) => NewDrawing();
        private void BtnOpen_Click(object sender, RoutedEventArgs e) => OpenDxfDialog();
        private void BtnImport_Click(object sender, RoutedEventArgs e) => OpenImportDialog();
        private void BtnExport_Click(object sender, RoutedEventArgs e) => OpenExportDialog();
        private void BtnConvertImage_Click(object sender, RoutedEventArgs e) => ConvertSelectedOrPickedImageToVectors();
        private void BtnSave_Click(object sender, RoutedEventArgs e) => SaveQuickOrAs(forceSaveAs: false);
        private void BtnSaveAs_Click(object sender, RoutedEventArgs e) => SaveQuickOrAs(forceSaveAs: true);
        private void BtnHelp_Click(object sender, RoutedEventArgs e) => ShowShortcutHelp();
        private void BtnNewTab_Click(object sender, RoutedEventArgs e) => NewDrawing();
        private void BtnSetDefaultDxf_Click(object sender, RoutedEventArgs e) => RegisterDefaultDxfWithFeedback();
        private void BtnAppUpdate_Click(object sender, RoutedEventArgs e) => _ = TriggerInteractiveAppUpdateAsync();

        private void SetRightPanelCollapsed(bool collapsed)
        {
            _isRightPanelCollapsed = collapsed;
            if (_isRightPanelCollapsed)
            {
                RightPanelColumn.Width = new GridLength(36);
                RightPanelContent.Visibility = Visibility.Collapsed;
                RightPanelHeaderText.Visibility = Visibility.Collapsed;
                BtnToggleRightPanel.Content = "◀";
            }
            else
            {
                RightPanelColumn.Width = new GridLength(284);
                RightPanelContent.Visibility = Visibility.Visible;
                RightPanelHeaderText.Visibility = Visibility.Visible;
                BtnToggleRightPanel.Content = "▶";
            }
        }

        private void BtnToggleRightPanel_Click(object sender, RoutedEventArgs e)
        {
            SetRightPanelCollapsed(!_isRightPanelCollapsed);
            SaveCurrentStateToActiveProfile();
            CanvasHost.Focus();
        }

        private void PopulateActiveProfileCombo()
        {
            if (ActiveProfileCombo == null) return;
            _suppressProfileEvents = true;
            ActiveProfileCombo.Items.Clear();
            int selIdx = 0;
            for (int i = 0; i < _profileService.Profiles.Count; i++)
            {
                var p = _profileService.Profiles[i];
                ActiveProfileCombo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
                if (ReferenceEquals(p, _profileService.ActiveProfile) ||
                    string.Equals(p.Name, _profileService.ActiveProfile?.Name, StringComparison.OrdinalIgnoreCase))
                {
                    selIdx = i;
                }
            }
            if (ActiveProfileCombo.Items.Count > 0)
                ActiveProfileCombo.SelectedIndex = selIdx;
            _suppressProfileEvents = false;
        }

        private void ApplyActiveProfileToUiAndModes()
        {
            var p = _profileService.ActiveProfile;
            if (p == null) return;

            UserProfileService.ApplyProfileToStaticTools(p);
            UpdateWorkspaceUnitBadgeUi();
            SyncMhaRibbonControlsFromTool();
            if (_activeRectTool != null) SyncRectBarFromTool();
            if (_activeFilletTool != null) SyncFilletBarFromTool();
            if (_activeNestingTool != null) SyncNestingBarFromTool();
            if (_activeArrayTool != null) SyncArrayBarControlsFromTool();

            StatusBar.IsGridEnabled = p.GridEnabled;
            StatusBar.IsGridSnapEnabled = p.GridSnapEnabled;
            StatusBar.IsSnapEnabled = p.OsnapEnabled;
            StatusBar.IsOrthoEnabled = p.OrthoEnabled;
            StatusBar.IsPolarEnabled = p.PolarEnabled && !p.OrthoEnabled;
            StatusBar.IsOsnapTrackEnabled = p.OtrackEnabled;
            StatusBar.IsDynamicInputEnabled = p.DynInputEnabled;
            StatusBar.IsSnapEndEnabled = p.SnapEnd;
            StatusBar.IsSnapMidEnabled = p.SnapMid;
            StatusBar.IsSnapCenEnabled = p.SnapCen;
            StatusBar.IsSnapIntEnabled = p.SnapInt;
            StatusBar.ActiveSnapModes = (SnapMode)p.SnapModesMask;

            SetRightPanelCollapsed(p.RightPanelCollapsed);
            SyncModesFromStatusBar();
            UpdateSelectionStatusSummary();
            RefreshPropertiesPanel(preserveTypeFilter: true);
        }

        private void UpdateWorkspaceUnitBadgeUi()
        {
            if (BtnWorkspaceUnitBadge == null) return;
            bool isCm = WorkspaceUnitSystem.IsCentimeter;
            BtnWorkspaceUnitBadge.Content = isCm ? "Birim: cm" : "Birim: mm";
            BtnWorkspaceUnitBadge.Foreground = isCm
                ? new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15))
                : new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
            BtnWorkspaceUnitBadge.BorderBrush = isCm
                ? new SolidColorBrush(Color.FromRgb(0xCA, 0x8A, 0x04))
                : new SolidColorBrush(Color.FromRgb(0x3E, 0x3E, 0x42));
        }

        private void BtnWorkspaceUnitBadge_Click(object sender, RoutedEventArgs e)
        {
            bool switchToCm = !WorkspaceUnitSystem.IsCentimeter;
            var p = _profileService.ActiveProfile;
            if (p != null)
            {
                p.WorkspaceUnit = switchToCm ? "cm" : "mm";
                p.ScalePreferCm = switchToCm;
                if (switchToCm)
                {
                    p.DimLinearScale = 0.1;
                    if (string.IsNullOrEmpty(p.DimSuffix) || p.DimSuffix == " mm")
                        p.DimSuffix = " cm";
                }
                else
                {
                    p.DimLinearScale = 1.0;
                    if (p.DimSuffix == " cm")
                        p.DimSuffix = string.Empty;
                }
                UserProfileService.ApplyProfileToStaticTools(p);
                _profileService.Save();
            }
            else
            {
                WorkspaceUnitSystem.ActiveUnit = switchToCm ? WorkspaceUnit.Centimeter : WorkspaceUnit.Millimeter;
            }

            UpdateWorkspaceUnitBadgeUi();
            SyncMhaRibbonControlsFromTool();
            if (_activeRectTool != null) SyncRectBarFromTool();
            if (_activeFilletTool != null) SyncFilletBarFromTool();
            if (_activeNestingTool != null) SyncNestingBarFromTool();
            if (_activeArrayTool != null) SyncArrayBarControlsFromTool();
            StatusBar.UpdateCoordinates(_lastHudCursorWorld, _camera.ZoomScale, _camera.GetDecadeGridStep());
            UpdateSelectionStatusSummary();
            RefreshPropertiesPanel(preserveTypeFilter: true);
            SkiaCanvas.InvalidateVisual();

            CommandLine.AppendLog(switchToCm
                ? "Çalışma alanı birimi 'Santimetre (cm)' olarak değiştirildi — Ekranda girdiğiniz tüm değerler cm olarak çalışır."
                : "Çalışma alanı birimi 'Milimetre (mm)' olarak değiştirildi — Ekranda girdiğiniz tüm değerler mm olarak çalışır.");
            CanvasHost.Focus();
        }

        private void SaveCurrentStateToActiveProfile()
        {
            if (!_isUiInitialized || StatusBar == null) return;
            var p = _profileService?.ActiveProfile;
            if (p == null) return;

            _profileService.SyncCurrentToolValuesIntoActiveProfile();
            p.GridEnabled = StatusBar.IsGridEnabled;
            p.GridSnapEnabled = StatusBar.IsGridSnapEnabled;
            p.OsnapEnabled = StatusBar.IsSnapEnabled;
            p.OrthoEnabled = StatusBar.IsOrthoEnabled;
            p.PolarEnabled = StatusBar.IsPolarEnabled;
            p.OtrackEnabled = StatusBar.IsOsnapTrackEnabled;
            p.DynInputEnabled = StatusBar.IsDynamicInputEnabled;
            p.SnapEnd = StatusBar.IsSnapEndEnabled;
            p.SnapMid = StatusBar.IsSnapMidEnabled;
            p.SnapCen = StatusBar.IsSnapCenEnabled;
            p.SnapInt = StatusBar.IsSnapIntEnabled;
            p.SnapModesMask = (int)StatusBar.ActiveSnapModes;
            p.RightPanelCollapsed = _isRightPanelCollapsed;
            _profileService.Save();
        }

        private void ActiveProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressProfileEvents) return;
            if (ActiveProfileCombo.SelectedItem is ComboBoxItem item && item.Tag is string profileName)
            {
                if (_profileService.SwitchActiveProfile(profileName))
                {
                    ApplyActiveProfileToUiAndModes();
                    CommandLine.AppendLog(string.Format(
                        CultureInfo.InvariantCulture,
                        "Aktif profil yüklendi: {0} (Ölçü Yazı={1:0.##} mm, Ok={2:0.##} mm, Basamak={3})",
                        profileName,
                        DimensionTool.DefaultTextHeight,
                        DimensionTool.DefaultArrowSize,
                        DimensionTool.DefaultPrecision));
                    SkiaCanvas.InvalidateVisual();
                }
            }
            CanvasHost.Focus();
        }

        private void BtnProfileSettings_Click(object sender, RoutedEventArgs e)
        {
            OpenProfileSettingsDialog();
        }

        private void OpenProfileSettingsDialog()
        {
            SaveCurrentStateToActiveProfile();
            var dlg = new ProfileSettingsDialog(_profileService, GetSystemFontNames()) { Owner = this };
            bool? ok = dlg.ShowDialog();
            PopulateActiveProfileCombo();
            ApplyActiveProfileToUiAndModes();

            if (ok == true)
            {
                var p = _profileService.ActiveProfile;
                if (dlg.ApplyToExistingDimensions && p != null)
                {
                    var allDims = _document.Entities.OfType<CadDimension>().ToList();
                    if (allDims.Count > 0)
                    {
                        var beforeList = allDims.Select(d => (CadDimension)d.Clone()).ToList();
                        double th = p.DimTextHeight;
                        double ar = p.DimArrowSize;
                        int pr = p.DimPrecision;
                        double ls = p.DimLinearScale;
                        string sf = p.DimSuffix ?? string.Empty;

                        _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                            "Profil Ölçü Stilini Tümüne Uygula",
                            () =>
                            {
                                for (int i = 0; i < allDims.Count; i++)
                                {
                                    allDims[i].TextHeight = th;
                                    allDims[i].ArrowSize = ar;
                                    allDims[i].Precision = pr;
                                    allDims[i].LinearScale = ls;
                                    allDims[i].Suffix = sf;
                                }
                            },
                            () =>
                            {
                                for (int i = 0; i < allDims.Count; i++)
                                    CopyEntityStateInPlace(allDims[i], beforeList[i]);
                            }));

                        CommandLine.AppendLog(allDims.Count + " adet mevcut Dimension nesnesine profil ölçü stili uygulandı.");
                    }
                }

                RefreshPropertiesPanel();
                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
                CommandLine.AppendLog("Profil ayarları kaydedildi ve sabitlendi: " + (_profileService.ActiveProfile?.Name ?? ""));
            }

            CanvasHost.Focus();
        }

        private void RunContourCheck()
        {
            _renderer.OpenContourMarkers.Clear();
            _renderer.BranchContourMarkers.Clear();

            var report = ContourValidator.Analyze(_document, ContourValidator.DefaultTolerance, checkUncutCrossings: true);
            _renderer.OpenContourMarkers.AddRange(report.OpenEndpoints);
            _renderer.BranchContourMarkers.AddRange(report.BranchJunctions);
            _renderer.InvalidateSceneCache();

            string dupSuffix = report.DuplicateSegmentCount > 0
                ? string.Format(CultureInfo.InvariantCulture, " [Not: {0} adet üst üste çakışık çizgi var — OVERKILL ile temizlenebilir]", report.DuplicateSegmentCount)
                : string.Empty;

            if (report.IsClean)
            {
                CommandLine.AppendLog("Kontur Kontrolü: Açık uç bulunmadı (0 açık uç, hassasiyet: 0.00005 mm). Tüm konturlar kapalı." + dupSuffix);
            }
            else
            {
                var parts = new List<string>();
                if (report.OpenEndpoints.Count > 0)
                    parts.Add(report.OpenEndpoints.Count + " açık uç (kırmızı halka)");
                if (report.BranchJunctions.Count > 0)
                    parts.Add(report.BranchJunctions.Count + " budanmamış kesişim/kavşak (turuncu elmas)");

                string gapHint = (report.SmallestOpenGapMm.HasValue && report.SmallestOpenGapMm.Value <= 25.0)
                    ? string.Format(CultureInfo.InvariantCulture, " — En küçük açık aralık: {0:0.####} mm", report.SmallestOpenGapMm.Value)
                    : string.Empty;

                CommandLine.AppendLog(string.Format(
                    CultureInfo.InvariantCulture,
                    "Kontur Kontrolü: UYARI — {0} işaretlendi{1} (Kapatıldıkça canlı güncellenir, Esc ile gizlenir).{2}",
                    string.Join(" ve ", parts),
                    gapHint,
                    dupSuffix));
            }

            SkiaCanvas.InvalidateVisual();
        }

        private void DeleteSelectedEntities()
        {
            int count = _document.DeleteSelectedWithUndo();
            if (count > 0)
                CommandLine.AppendLog(count + " nesne silindi.");
            else
                CommandLine.AppendLog("Silinecek seçili nesne yok.");
        }

        private void PerformUndo()
        {
            CommitPendingLiveTextEdit();
            string desc = _document.UndoRedo.Undo();
            if (desc != null)
                CommandLine.AppendLog("Geri alındı: " + desc);
            else
                CommandLine.AppendLog("Geri alınacak işlem yok.");
        }

        private void PerformRedo()
        {
            CommitPendingLiveTextEdit();
            string desc = _document.UndoRedo.Redo();
            if (desc != null)
                CommandLine.AppendLog("İleri alındı: " + desc);
            else
                CommandLine.AppendLog("İleri alınacak işlem yok.");
        }

        private void ZoomExtents()
        {
            var extents = _document.GetExtents();
            _camera.ZoomExtents(extents);
            StatusBar.UpdateCoordinates(_camera.ScreenToWorld(new SKPoint((float)(_camera.ViewportWidth * 0.5), (float)(_camera.ViewportHeight * 0.5))), _camera.ZoomScale, _camera.GetDecadeGridStep());
            SkiaCanvas.InvalidateVisual();
        }

        private void ZoomToSelection()
        {
            var selExtents = _document.GetSelectedExtents();
            if (selExtents.IsEmpty)
            {
                CommandLine.AppendLog("Seçime odaklanmak için önce en az bir nesne seçin.");
                return;
            }
            _camera.ZoomExtents(selExtents, paddingPixels: 80.0);
            StatusBar.UpdateCoordinates(selExtents.Center, _camera.ZoomScale, _camera.GetDecadeGridStep());
            SkiaCanvas.InvalidateVisual();
        }

        private bool PromptSaveTabIfModified(WorkspaceTabSession tab)
        {
            if (tab == null) return true;
            if (tab == _activeTab)
                CommitPendingLiveTextEdit();

            if (!tab.Document.IsModified || tab.Document.Entities.Count == 0)
                return true;

            if (tab != _activeTab)
                SwitchToTab(tab);

            var res = MessageBox.Show(
                this,
                string.Format("'{0}' sekmesindeki değişiklikler kaydedilsin mi?", tab.ShortName),
                "NMDRAW — Kaydedilmemiş Değişiklikler",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Cancel)
                return false;

            if (res == MessageBoxResult.Yes)
                return SaveQuickOrAs(forceSaveAs: false);

            return true;
        }

        private bool PromptSaveAllTabsBeforeClose()
        {
            CommitPendingLiveTextEdit();
            foreach (var tab in _tabs.ToList())
            {
                if (!PromptSaveTabIfModified(tab))
                    return false;
            }
            return true;
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            SaveCurrentStateToActiveProfile();

            if (_isUpdatingApp)
                return;

            if (!PromptSaveAllTabsBeforeClose())
                e.Cancel = true;
        }

        private void SwitchToTab(WorkspaceTabSession target)
        {
            if (target == null || !_tabs.Contains(target))
                return;

            if (_activeTab == target)
            {
                RebuildWorkspaceTabStrip();
                CanvasHost.Focus();
                return;
            }

            CommitPendingLiveTextEdit();
            HideGripMiniMenu();

            if (_activeTab != null)
            {
                _activeTab.OpenContourMarkers.Clear();
                _activeTab.OpenContourMarkers.AddRange(_renderer.OpenContourMarkers);
                _activeTab.BranchContourMarkers.Clear();
                _activeTab.BranchContourMarkers.AddRange(_renderer.BranchContourMarkers);
            }

            if (_activeTool != null && _activeTool != _selectionTool)
            {
                _activeTool.OnCancel();
            }

            _activeTab = target;
            _editorContext.Document = _document;
            _editorContext.Camera = _camera;

            _renderer.OpenContourMarkers.Clear();
            _renderer.OpenContourMarkers.AddRange(_activeTab.OpenContourMarkers);
            _renderer.BranchContourMarkers.Clear();
            _renderer.BranchContourMarkers.AddRange(_activeTab.BranchContourMarkers);
            _renderer.InvalidateSceneCache();

            PopulateRibbonAndPropertySelectors();
            _suppressPropertyEvents = true;
            SelectComboTag(ActiveLayerCombo, _document.ActiveLayerName);
            SelectComboColor(ActiveColorCombo, _document.ActiveColor);
            SelectComboTag(ActiveLineTypeCombo, _document.ActiveLineType ?? "Continuous");
            _suppressPropertyEvents = false;

            ActivateTool(_selectionTool);
            UpdateUndoRedoButtons();
            UpdateDocumentSummary();
            UpdateSelectionStatusSummary();
            RefreshPropertiesPanel();
            RebuildWorkspaceTabStrip();
            UpdateWindowTitle();

            StatusBar.UpdateCoordinates(_lastHudCursorWorld, _camera.ZoomScale, _camera.GetDecadeGridStep());
            SkiaCanvas.InvalidateVisual();
            CanvasHost.Focus();
        }

        private WorkspaceTabSession CreateNewWorkspaceTab(bool switchToNew = true)
        {
            var newTab = CreateSessionObject();
            _tabs.Add(newTab);
            if (switchToNew)
            {
                SwitchToTab(newTab);
            }
            else
            {
                RebuildWorkspaceTabStrip();
            }
            return newTab;
        }

        private void CloseWorkspaceTab(WorkspaceTabSession tab)
        {
            if (tab == null || !_tabs.Contains(tab))
                return;

            if (!PromptSaveTabIfModified(tab))
                return;

            int idx = _tabs.IndexOf(tab);
            bool closingActive = (tab == _activeTab);
            _tabs.Remove(tab);

            if (_tabs.Count == 0)
            {
                var fresh = CreateSessionObject();
                _tabs.Add(fresh);
                _activeTab = null;
                SwitchToTab(fresh);
                CommandLine.AppendLog("Yeni çalışma sekmesi hazır: " + fresh.ShortName);
                return;
            }

            if (closingActive)
            {
                int nextIdx = Math.Max(0, Math.Min(_tabs.Count - 1, idx));
                _activeTab = null;
                SwitchToTab(_tabs[nextIdx]);
            }
            else
            {
                RebuildWorkspaceTabStrip();
            }
        }

        private void CycleWorkspaceTab(int delta)
        {
            if (_tabs.Count <= 1) return;
            int cur = _tabs.IndexOf(_activeTab);
            if (cur < 0) cur = 0;
            int next = (cur + delta + _tabs.Count) % _tabs.Count;
            SwitchToTab(_tabs[next]);
        }

        private void RebuildWorkspaceTabStrip()
        {
            if (WorkspaceTabsPanel == null)
                return;

            WorkspaceTabsPanel.Children.Clear();

            foreach (var tab in _tabs)
            {
                bool isActive = (tab == _activeTab);

                var pillBorder = new Border
                {
                    Background = isActive
                        ? new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x12))
                        : new SolidColorBrush(Color.FromRgb(0x22, 0x25, 0x2E)),
                    BorderBrush = isActive
                        ? new SolidColorBrush(Color.FromRgb(0x00, 0xA8, 0xFF))
                        : new SolidColorBrush(Color.FromRgb(0x36, 0x3A, 0x45)),
                    BorderThickness = isActive ? new Thickness(1, 2, 1, 0) : new Thickness(1, 1, 1, 0),
                    CornerRadius = new CornerRadius(3, 3, 0, 0),
                    Padding = new Thickness(9, 2, 5, 2),
                    Margin = new Thickness(0, 0, 3, 0),
                    Height = 25,
                    Cursor = Cursors.Hand,
                    ToolTip = tab.ToolTipPath
                };

                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var titleTxt = new TextBlock
                {
                    Text = tab.DisplayTitle,
                    Foreground = isActive
                        ? Brushes.White
                        : new SolidColorBrush(Color.FromRgb(0xB8, 0xC0, 0xCC)),
                    FontWeight = isActive ? FontWeights.Bold : FontWeights.SemiBold,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                };

                var closeBtn = new Button
                {
                    Content = "✕",
                    Width = 17,
                    Height = 17,
                    MinHeight = 17,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0),
                    FontSize = 9.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Focusable = false,
                    Cursor = Cursors.Hand,
                    ToolTip = "Sekmeyi Kapat (Ctrl+W)"
                };

                var capturedTab = tab;
                closeBtn.Click += (s, ev) =>
                {
                    ev.Handled = true;
                    CloseWorkspaceTab(capturedTab);
                };

                pillBorder.MouseDown += (s, ev) =>
                {
                    if (ev.ChangedButton == MouseButton.Middle)
                    {
                        ev.Handled = true;
                        CloseWorkspaceTab(capturedTab);
                    }
                    else if (ev.ChangedButton == MouseButton.Left)
                    {
                        SwitchToTab(capturedTab);
                    }
                };

                row.Children.Add(titleTxt);
                row.Children.Add(closeBtn);
                pillBorder.Child = row;
                WorkspaceTabsPanel.Children.Add(pillBorder);
            }
        }

        private void NewDrawing()
        {
            var created = CreateNewWorkspaceTab(switchToNew: true);
            CommandLine.AppendLog("Yeni çalışma alanı sekmesi açıldı: " + created.ShortName);
        }

        private void OpenDxfDialog()
        {
            var dlg = new OpenFileDialog
            {
                Title = "CAD Çizim Dosyası Aç (DXF, DWG, SVG)",
                Filter = "Desteklenen Çizim Dosyaları (*.dxf;*.dwg;*.svg)|*.dxf;*.dwg;*.svg|AutoCAD DXF (*.dxf)|*.dxf|AutoCAD DWG (*.dwg)|*.dwg|Vektörel SVG (*.svg)|*.svg|Görsel Dosyaları (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Tüm Dosyalar (*.*)|*.*",
                DefaultExt = ".dxf",
                Multiselect = true
            };

            if (dlg.ShowDialog(this) != true)
                return;

            foreach (string file in dlg.FileNames)
            {
                OpenDxfFileIntoWorkspace(file);
            }
        }

        private static bool IsSupportedDropOrOpenFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = (Path.GetExtension(path) ?? string.Empty).ToLowerInvariant();
            return ext == ".dxf" || ext == ".dwg" || ext == ".svg" ||
                   ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp";
        }

        private static bool IsRasterImageExtension(string ext)
        {
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp";
        }

        public bool OpenDxfFileIntoWorkspace(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return false;

            string fullPath = Path.GetFullPath(filePath);
            string ext = (Path.GetExtension(fullPath) ?? string.Empty).ToLowerInvariant();

            if (IsRasterImageExtension(ext))
            {
                return ImportImageFileInteractive(fullPath, placeWithCursor: false, defaultVectorize: true);
            }

            // Zaten açık bir sekmede bu dosya varsa doğrudan o sekmeye geç!
            var alreadyOpen = _tabs.FirstOrDefault(t =>
                !string.IsNullOrWhiteSpace(t.Document.CurrentFilePath) &&
                string.Equals(Path.GetFullPath(t.Document.CurrentFilePath), fullPath, StringComparison.OrdinalIgnoreCase));

            if (alreadyOpen != null)
            {
                SwitchToTab(alreadyOpen);
                CommandLine.AppendLog("Zaten açık olan sekmeye geçildi: " + alreadyOpen.ShortName);
                return true;
            }

            // Aktif sekme boş ve değiştirilmemişse içine yükle; doluysa yeni sekmede aç!
            WorkspaceTabSession targetTab = (_activeTab != null && _activeTab.IsBlankUnmodified)
                ? _activeTab
                : CreateNewWorkspaceTab(switchToNew: true);

            if (targetTab != _activeTab)
                SwitchToTab(targetTab);

            try
            {
                if (ext == ".dwg")
                {
                    int cnt = _dwgService.LoadIntoDocument(fullPath, _document);
                    PopulateRibbonAndPropertySelectors();
                    ActivateTool(_selectionTool);
                    ZoomExtents();
                    RebuildWorkspaceTabStrip();
                    UpdateWindowTitle();
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "DWG yüklendi ({0}): {1} nesne.", Path.GetFileName(fullPath), cnt));
                    return true;
                }

                if (ext == ".svg")
                {
                    int cnt = _svgPdfService.LoadSvgIntoDocument(fullPath, _document);
                    PopulateRibbonAndPropertySelectors();
                    ActivateTool(_selectionTool);
                    ZoomExtents();
                    RebuildWorkspaceTabStrip();
                    UpdateWindowTitle();
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "SVG yüklendi ({0}): {1} nesne.", Path.GetFileName(fullPath), cnt));
                    return true;
                }

                var report = _dxfService.LoadWithReport(fullPath, _document);
                PopulateRibbonAndPropertySelectors();
                ActivateTool(_selectionTool);
                ZoomExtents();
                RebuildWorkspaceTabStrip();
                UpdateWindowTitle();
                CommandLine.AppendLog(report.FormatSummary(Path.GetFileName(fullPath)));
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Dosya okuma hatası:\n" + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void OpenImportDialog()
        {
            CommitPendingLiveTextEdit();
            var dlg = new OpenFileDialog
            {
                Title = "Mevcut Çizime İçe Aktar (DWG, DXF, SVG, PNG, JPG)",
                Filter = "Tüm Desteklenen Formatlar (*.dwg;*.dxf;*.svg;*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.dwg;*.dxf;*.svg;*.png;*.jpg;*.jpeg;*.bmp;*.webp|Görsel Dosyaları — Altlık veya DXF Convert (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|AutoCAD DWG (*.dwg)|*.dwg|AutoCAD DXF (*.dxf)|*.dxf|Vektörel SVG (*.svg)|*.svg",
                Multiselect = false
            };

            if (dlg.ShowDialog(this) != true)
                return;

            string fullPath = dlg.FileName;
            string ext = (Path.GetExtension(fullPath) ?? string.Empty).ToLowerInvariant();

            if (IsRasterImageExtension(ext))
            {
                ImportImageFileInteractive(fullPath, placeWithCursor: _document.Entities.Count > 0, defaultVectorize: true);
                return;
            }

            try
            {
                List<CadEntity> imported = null;
                if (ext == ".dwg")
                {
                    imported = _dwgService.ReadEntitiesFromDwg(fullPath, _document);
                }
                else if (ext == ".dxf")
                {
                    var tmpDoc = new CadDocument();
                    _dxfService.LoadWithReport(fullPath, tmpDoc);
                    foreach (var l in tmpDoc.Layers)
                        _document.AddOrGetLayer(l.Name, l.Color);
                    imported = tmpDoc.Entities.ToList();
                }
                else if (ext == ".svg")
                {
                    imported = _svgPdfService.LoadSvgEntities(fullPath);
                }

                if (imported == null || imported.Count == 0)
                {
                    CommandLine.AppendLog("İçe aktarılacak desteklenen 2D nesne bulunamadı.");
                    return;
                }

                PopulateRibbonAndPropertySelectors();
                if (_document.Entities.Count == 0)
                {
                    _document.AddEntitiesWithUndo(imported, "İçe Aktar (" + Path.GetFileName(fullPath) + ")", applyActiveLayerColor: false);
                    ZoomExtents();
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "{0} nesne içe aktarıldı ({1}).", imported.Count, Path.GetFileName(fullPath)));
                }
                else
                {
                    CadClipboard.StageExternalItemsForPaste(imported);
                    ActivateTool(new PasteTool());
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "{0} nesne hazır ({1}) — Yerleşim noktasını tıklayın.", imported.Count, Path.GetFileName(fullPath)));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "İçe aktarma hatası:\n" + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool ImportImageFileInteractive(string imagePath, bool placeWithCursor, bool defaultVectorize)
        {
            try
            {
                var resource = SharedImageResource.FromFile(imagePath);
                var dlg = new ImageImportDialog(resource, defaultVectorizeMode: defaultVectorize, initialWidthMm: 200.0)
                {
                    Owner = this
                };

                if (dlg.ShowDialog() != true)
                    return false;

                if (dlg.WasSavedDirectlyToDxf && !string.IsNullOrWhiteSpace(dlg.DirectSavedDxfPath))
                {
                    CommandLine.AppendLog("Görsel doğrudan DXF olarak kaydedildi: " + Path.GetFileName(dlg.DirectSavedDxfPath));
                }

                if (dlg.ProducedEntities.Count == 0)
                    return false;

                if (!placeWithCursor || _document.Entities.Count == 0)
                {
                    _document.ClearSelection();
                    foreach (var ent in dlg.ProducedEntities) ent.IsSelected = true;
                    _document.AddEntitiesWithUndo(dlg.ProducedEntities, "Görsel İçe Aktar", applyActiveLayerColor: false);
                    _document.NotifySelectionChanged();
                    ZoomExtents();
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "Görsel aktarıldı: {0} nesne eklendi.", dlg.ProducedEntities.Count));
                }
                else
                {
                    CadClipboard.StageExternalItemsForPaste(dlg.ProducedEntities);
                    ActivateTool(new PasteTool());
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "Görsel hazır ({0} nesne) — Yerleştirmek için tıklayın.", dlg.ProducedEntities.Count));
                }

                CanvasHost.Focus();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Görsel okuma/vektörleştirme hatası:\n" + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void ConvertSelectedOrPickedImageToVectors()
        {
            CommitPendingLiveTextEdit();
            var selectedImg = _document.GetSelectedEntities().OfType<CadRasterImage>().FirstOrDefault();
            if (selectedImg != null && selectedImg.Resource != null)
            {
                var dlg = new ImageImportDialog(selectedImg.Resource, defaultVectorizeMode: true, initialWidthMm: selectedImg.WidthMm)
                {
                    Owner = this
                };

                if (dlg.ShowDialog() == true && dlg.ProducedEntities.Count > 0)
                {
                    Point2D pos = selectedImg.Position;
                    double rot = selectedImg.RotationDegrees;
                    var positioned = new List<CadEntity>(dlg.ProducedEntities.Count);
                    foreach (var ent in dlg.ProducedEntities)
                    {
                        var moved = EntityTransformService.TranslateClone(ent, pos.X, pos.Y);
                        if (Math.Abs(rot) > 1e-4)
                            moved = EntityTransformService.RotateClone(moved, pos, rot);
                        moved.IsSelected = true;
                        positioned.Add(moved);
                    }

                    bool keepImg = positioned.Any(x => x is CadRasterImage);
                    if (keepImg)
                        positioned.RemoveAll(x => x is CadRasterImage);

                    var toRemove = keepImg ? Array.Empty<CadEntity>() : new CadEntity[] { selectedImg };
                    _document.ClearSelection();
                    _document.ApplyBatchEditWithUndo(toRemove, positioned, "Görseli DXF Vektöre Dönüştür");
                    _document.NotifySelectionChanged();
                    CommandLine.AppendLog(string.Format(CultureInfo.InvariantCulture, "Altlık görsel {0} adet CAD vektör konturuna dönüştürüldü.", positioned.Count));
                }
                CanvasHost.Focus();
                return;
            }

            var pickDlg = new OpenFileDialog
            {
                Title = "DXF Vektöre Dönüştürülecek veya Altlık Yapılacak Görseli Seçin",
                Filter = "Görsel Dosyaları (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Tüm Dosyalar (*.*)|*.*"
            };
            if (pickDlg.ShowDialog(this) == true)
            {
                ImportImageFileInteractive(pickDlg.FileName, placeWithCursor: _document.Entities.Count > 0, defaultVectorize: true);
            }
        }

        private void OpenExportDialog()
        {
            CommitPendingLiveTextEdit();
            if (_document.Entities.Count == 0)
            {
                CommandLine.AppendLog("Dışa aktarılacak çizim nesnesi bulunmuyor.");
                return;
            }

            string baseName = !string.IsNullOrWhiteSpace(_document.CurrentFilePath)
                ? Path.GetFileNameWithoutExtension(_document.CurrentFilePath)
                : "nmdraw_cizim";

            var dlg = new SaveFileDialog
            {
                Title = "Çizimi Dışa Aktar (DWG, DXF, SVG, PDF, 4K PNG)",
                Filter = "AutoCAD DWG Çizimi (*.dwg)|*.dwg|AutoCAD 2007 DXF (*.dxf)|*.dxf|Vektörel SVG (*.svg)|*.svg|Vektörel PDF (*.pdf)|*.pdf|4K Yüksek Çözünürlüklü PNG (*.png)|*.png|4K JPEG Görüntü (*.jpg)|*.jpg",
                DefaultExt = ".dwg",
                FileName = baseName + ".dwg"
            };

            if (dlg.ShowDialog(this) != true)
                return;

            ExportToFileByExtension(dlg.FileName, updateCurrentDocPathIfCad: false);
        }

        private bool ExportToFileByExtension(string targetPath, bool updateCurrentDocPathIfCad)
        {
            string ext = (Path.GetExtension(targetPath) ?? string.Empty).ToLowerInvariant();
            try
            {
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                {
                    _screenshotService.ExportAutoFitHighResImage(
                        targetPath,
                        _document,
                        CanvasScreenshotService.Default4KWidth,
                        CanvasScreenshotService.Default4KHeight,
                        showGrid: _renderer.ShowGrid,
                        copyToClipboard: true);
                    CommandLine.AppendLog("4K görüntü dışa aktarıldı ve panoya kopyalandı: " + Path.GetFileName(targetPath));
                    return true;
                }

                if (ext == ".svg")
                {
                    _svgPdfService.SaveSvg(targetPath, _document);
                    CommandLine.AppendLog("Vektörel SVG dışa aktarıldı (1:1 mm): " + Path.GetFileName(targetPath));
                    return true;
                }

                if (ext == ".pdf")
                {
                    _svgPdfService.SaveVectorPdf(targetPath, _document);
                    CommandLine.AppendLog("Vektörel PDF dışa aktarıldı: " + Path.GetFileName(targetPath));
                    return true;
                }

                if (ext == ".dwg")
                {
                    _dwgService.SaveDwg(targetPath, _document);
                    if (updateCurrentDocPathIfCad)
                    {
                        _document.CurrentFilePath = targetPath;
                        _document.IsModified = false;
                        RebuildWorkspaceTabStrip();
                        UpdateWindowTitle();
                    }
                    CommandLine.AppendLog("AutoCAD DWG kaydedildi: " + Path.GetFileName(targetPath));
                    return true;
                }

                // Varsayılan: Standart AutoCAD 2007 DXF
                var contourReport = ContourValidator.Analyze(_document, ContourValidator.DefaultTolerance);
                _renderer.OpenContourMarkers.Clear();
                _renderer.BranchContourMarkers.Clear();
                if (contourReport.OpenEndpoints.Count > 0)
                    _renderer.OpenContourMarkers.AddRange(contourReport.OpenEndpoints);
                if (contourReport.BranchJunctions.Count > 0)
                    _renderer.BranchContourMarkers.AddRange(contourReport.BranchJunctions);
                _renderer.InvalidateSceneCache();

                string prevPath = _document.CurrentFilePath;
                bool prevMod = _document.IsModified;
                _dxfService.SaveR2007(targetPath, _document);
                if (!updateCurrentDocPathIfCad)
                {
                    _document.CurrentFilePath = prevPath;
                    _document.IsModified = prevMod;
                }
                else
                {
                    RebuildWorkspaceTabStrip();
                    UpdateWindowTitle();
                }
                SkiaCanvas.InvalidateVisual();

                string openInfo = !contourReport.IsClean
                    ? string.Format(" (UYARI: {0} açık kontur/kavşak ucu işaretlendi!)", contourReport.TotalIssueCount)
                    : " (Tüm konturlar kapalı)";
                CommandLine.AppendLog("DXF kaydedildi: " + Path.GetFileName(targetPath) + openInfo);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Dosya kaydetme / dışa aktarma hatası:\n" + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void HandleSmartPaste()
        {
            CommitPendingLiveTextEdit();

            // 1. Son kopyalama NMDRAW içinden yapıldıysa doğrudan dahili CAD panosunu yapıştır
            if (CadClipboard.IsLatestFromInternalCopy() && CadClipboard.HasItems)
            {
                ActivateTool(new PasteTool());
                return;
            }

            // 2. Dış Pano Kontrolü: AutoCAD (DWG / EMF), Gezgin Dosyası, SVG veya Ekran Alıntısı / Pano Görseli
            var external = _externalClipboardService.TryExtractFromSystemClipboard();
            if (external != null)
            {
                if (external.Kind == ExternalClipboardKind.CadEntities && external.Entities.Count > 0)
                {
                    foreach (var ent in external.Entities)
                    {
                        if (!string.IsNullOrWhiteSpace(ent.Layer))
                            _document.AddOrGetLayer(ent.Layer, CadColor.White);
                    }
                    PopulateRibbonAndPropertySelectors();
                    CadClipboard.StageExternalItemsForPaste(external.Entities);
                    ActivateTool(new PasteTool());
                    CommandLine.AppendLog(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} üzerinden {1} şekil alındı — Yerleştirmek için tıklayın.",
                        external.SourceDescription ?? "Pano",
                        external.Entities.Count));
                    return;
                }

                if (external.Kind == ExternalClipboardKind.RasterImage && external.ImageResource != null)
                {
                    var dlg = new ImageImportDialog(external.ImageResource, defaultVectorizeMode: false, initialWidthMm: 200.0)
                    {
                        Owner = this
                    };

                    if (dlg.ShowDialog() == true && dlg.ProducedEntities.Count > 0)
                    {
                        CadClipboard.StageExternalItemsForPaste(dlg.ProducedEntities);
                        ActivateTool(new PasteTool());
                        CommandLine.AppendLog(string.Format(
                            CultureInfo.InvariantCulture,
                            "Pano görseli hazır ({0} nesne) — Yerleştirmek için tıklayın.",
                            dlg.ProducedEntities.Count));
                    }
                    CanvasHost.Focus();
                    return;
                }
            }

            // 3. Yedek: Dahili panoda önceki öğeler varsa onları yapıştır
            ActivateTool(new PasteTool());
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Any(IsSupportedDropOrOpenFile))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                    return;
                }
            }
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;

            foreach (string f in files.Where(IsSupportedDropOrOpenFile))
            {
                OpenDxfFileIntoWorkspace(f);
            }
        }

        private bool SaveQuickOrAs(bool forceSaveAs)
        {
            CommitPendingLiveTextEdit();
            string targetPath = _document.CurrentFilePath;

            if (forceSaveAs || string.IsNullOrWhiteSpace(targetPath))
            {
                var dlg = new SaveFileDialog
                {
                    Title = "Çizim Dosyasını Kaydet (DXF, DWG, SVG, PDF)",
                    Filter = "AutoCAD 2007 DXF (*.dxf)|*.dxf|AutoCAD DWG (*.dwg)|*.dwg|Vektörel SVG (*.svg)|*.svg|Vektörel PDF (*.pdf)|*.pdf",
                    DefaultExt = ".dxf",
                    FileName = !string.IsNullOrEmpty(_document.CurrentFilePath)
                        ? Path.GetFileName(_document.CurrentFilePath)
                        : "cizim.dxf"
                };

                if (dlg.ShowDialog(this) != true)
                    return false;

                targetPath = dlg.FileName;
            }

            return ExportToFileByExtension(targetPath, updateCurrentDocPathIfCad: true);
        }

        private void CaptureAutoFitScreenshotDialog()
        {
            CommitPendingLiveTextEdit();
            if (_document.Entities.Count == 0)
            {
                CommandLine.AppendLog("Ekran görüntüsü alınacak çizim nesnesi yok.");
                MessageBox.Show(
                    this,
                    "Çizim alanında henüz nesne bulunmuyor.",
                    "NMDRAW — Ekran Görüntüsü",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string defaultBase = !string.IsNullOrWhiteSpace(_document.CurrentFilePath)
                ? Path.GetFileNameWithoutExtension(_document.CurrentFilePath)
                : "nmdraw_cizim";

            var dlg = new SaveFileDialog
            {
                Title = "Tam Ekrana Sığdırılmış 4K Yüksek Çözünürlüklü Ekran Görüntüsü Kaydet (3840x2160)",
                Filter = "Yüksek Çözünürlüklü PNG (*.png)|*.png|JPEG Görüntü (*.jpg)|*.jpg",
                DefaultExt = ".png",
                FileName = defaultBase + "_4K.png"
            };

            if (dlg.ShowDialog(this) != true)
            {
                CanvasHost.Focus();
                return;
            }

            try
            {
                BoundingBox2D ext = _screenshotService.ExportAutoFitHighResImage(
                    dlg.FileName,
                    _document,
                    CanvasScreenshotService.Default4KWidth,
                    CanvasScreenshotService.Default4KHeight,
                    showGrid: _renderer.ShowGrid,
                    copyToClipboard: true);

                CommandLine.AppendLog(string.Format(
                    CultureInfo.InvariantCulture,
                    "4K Ekran Görüntüsü kaydedildi ve Panoya (Ctrl+V) kopyalandı: {0} (3840x2160 px | Sığdırılan Alan: {1:0.##} x {2:0.##} mm)",
                    Path.GetFileName(dlg.FileName),
                    ext.Width,
                    ext.Height));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Ekran görüntüsü kaydetme hatası:\n" + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                CanvasHost.Focus();
            }
        }

        private void UpdateUndoRedoButtons()
        {
            BtnUndo.IsEnabled = _document.UndoRedo.CanUndo;
            BtnRedo.IsEnabled = _document.UndoRedo.CanRedo;
        }

        private void UpdateWindowTitle()
        {
            string tabName = _activeTab != null ? _activeTab.DisplayTitle : "Çizim 1";
            Title = string.Format("NMDRAW 2D — {0} ({1})", tabName, AppUpdateService.GetCurrentVersionDisplay());
        }

        private void UpdateDefaultDxfUiState()
        {
            bool isReg = DxfFileAssociationService.IsRegisteredForCurrentExe();
            var color = isReg
                ? new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80))
                : new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15));

            if (TxtDefaultDxfIcon != null)
            {
                TxtDefaultDxfIcon.Text = isReg ? "✓" : "📌";
                TxtDefaultDxfIcon.Foreground = color;
            }
            if (TxtDefaultDxfLabel != null)
            {
                TxtDefaultDxfLabel.Text = isReg ? ".DXF Aktif" : ".DXF Ata";
                TxtDefaultDxfLabel.Foreground = color;
            }
        }

        private void RegisterDefaultDxfWithFeedback()
        {
            try
            {
                var res = DxfFileAssociationService.RegisterCurrentExeAsDxfHandler(openWindowsSettingsIfLocked: true);
                UpdateDefaultDxfUiState();
                CommandLine.AppendLog(res.Message + " (" + res.ExecutablePath + ")");
                MessageBox.Show(
                    this,
                    res.Message,
                    "NMDRAW — Varsayılan DXF Programı",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "DXF dosya ilişkilendirme hatası:\n" + ex.Message, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                CanvasHost.Focus();
            }
        }

        private async Task CheckForAppUpdateSilentAsync()
        {
            try
            {
                var info = await _updateService.CheckForUpdatesAsync();
                _latestUpdateInfo = info;
                if (info != null && info.IsUpdateAvailable)
                {
                    BtnAppUpdate.Content = "⬇ Güncelle: " + info.RemoteVersionText;
                    BtnAppUpdate.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
                    BtnAppUpdate.BorderBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
                    CommandLine.AppendLog(string.Format(
                        "YENİ SÜRÜM BULUNDU: {0} (Mevcut: {1}) — Sağ üstteki '{2}' butonuna tıklayarak otomatik güncelleyebilirsiniz.",
                        info.RemoteVersionText,
                        AppUpdateService.GetCurrentVersionDisplay(),
                        BtnAppUpdate.Content));
                }
            }
            catch
            {
                // Çevrimdışı çalışma ortamında sessizce devam et
            }
        }

        private async Task TriggerInteractiveAppUpdateAsync()
        {
            if (_isUpdatingApp) return;

            BtnAppUpdate.IsEnabled = false;
            string prevLabel = BtnAppUpdate.Content as string;
            BtnAppUpdate.Content = "⏳ Kontrol...";

            try
            {
                var info = await _updateService.CheckForUpdatesAsync();
                _latestUpdateInfo = info;

                if (info == null || (!info.IsUpdateAvailable && !string.IsNullOrWhiteSpace(info.ErrorMessage)))
                {
                    CommandLine.AppendLog("Güncelleme kontrolü: Henüz yayınlanmış yeni sürüm yok veya bağlantı kurulamadı (" + AppUpdateService.GetCurrentVersionDisplay() + ").");
                    MessageBox.Show(
                        this,
                        string.Format("Mevcut sürümünüz: {0}\n\nSunucu durumu: Yeni güncelleme bulunamadı.", AppUpdateService.GetCurrentVersionDisplay()),
                        "NMDRAW — Sürüm Kontrolü",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    BtnAppUpdate.Content = "🔄 " + AppUpdateService.GetCurrentVersionDisplay();
                    return;
                }

                if (!info.IsUpdateAvailable)
                {
                    CommandLine.AppendLog("NMDRAW en güncel sürümde çalışıyor (" + AppUpdateService.GetCurrentVersionDisplay() + ").");
                    MessageBox.Show(
                        this,
                        string.Format("NMDRAW en güncel sürümde çalışıyor ({0}).", AppUpdateService.GetCurrentVersionDisplay()),
                        "NMDRAW — Güncel",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    BtnAppUpdate.Content = "🔄 " + AppUpdateService.GetCurrentVersionDisplay();
                    return;
                }

                BtnAppUpdate.Content = "⬇ Güncelle: " + info.RemoteVersionText;
                string notesPart = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                    ? string.Empty
                    : ("\n\nYenilikler:\n" + info.ReleaseNotes.Trim());

                var confirm = MessageBox.Show(
                    this,
                    string.Format(
                        "Yeni NMDRAW sürümü bulundu!\n\nMevcut Sürüm : {0}\nYeni Sürüm   : {1}{2}\n\nŞimdi otomatik indirilip güncellensin ve yeniden başlatılsın mı?",
                        AppUpdateService.GetCurrentVersionDisplay(),
                        info.RemoteVersionText,
                        notesPart),
                    "NMDRAW — Otomatik Güncelleme",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm != MessageBoxResult.Yes)
                    return;

                if (!PromptSaveAllTabsBeforeClose())
                    return;

                _isUpdatingApp = true;
                var openDxfFiles = _tabs
                    .Select(t => t.Document.CurrentFilePath)
                    .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                    .ToList();

                string cmdScript = await _updateService.DownloadAndPrepareSelfUpdateAsync(
                    info,
                    openDxfFiles,
                    status => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        BtnAppUpdate.Content = "⏳ İndiriliyor...";
                        CommandLine.AppendLog(status);
                    })));

                App.ReleaseSingleInstance();
                AppUpdateService.LaunchPreparedUpdater(cmdScript);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                _isUpdatingApp = false;
                BtnAppUpdate.Content = prevLabel ?? ("🔄 " + AppUpdateService.GetCurrentVersionDisplay());
                MessageBox.Show(this, "Güncelleme hatası:\n" + ex.Message, "NMDRAW — Güncelleme Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (!_isUpdatingApp)
                {
                    BtnAppUpdate.IsEnabled = true;
                    CanvasHost.Focus();
                }
            }
        }

        private void UpdateSelectionStatusSummary()
        {
            _document.ComputeSelectionSummary(out int selCount, out BoundingBox2D bounds, out double totalLen);
            StatusBar.UpdateSelectionSummary(selCount, bounds, totalLen);
        }

        private void UpdateDocumentSummary()
        {
            int lines = 0, polys = 0, circles = 0, arcs = 0, dims = 0, texts = 0, imgs = 0;
            var entities = _document.Entities;
            int total = entities.Count;

            for (int i = 0; i < total; i++)
            {
                switch (entities[i])
                {
                    case CadLine _: lines++; break;
                    case CadPolyline _: polys++; break;
                    case CadCircle _: circles++; break;
                    case CadArc _: arcs++; break;
                    case CadDimension _: dims++; break;
                    case CadText _: texts++; break;
                    case CadRasterImage _: imgs++; break;
                }
            }

            DocSummaryText.Text = imgs > 0
                ? string.Format(
                    "Toplam Nesne : {0}\nLine         : {1}\nPolyline     : {2}\nCircle       : {3}\nArc          : {4}\nDimension    : {5}\nText         : {6}\nGörsel       : {7}",
                    total, lines, polys, circles, arcs, dims, texts, imgs)
                : string.Format(
                    "Toplam Nesne : {0}\nLine         : {1}\nPolyline     : {2}\nCircle       : {3}\nArc          : {4}\nDimension    : {5}\nText         : {6}",
                    total, lines, polys, circles, arcs, dims, texts);
        }

        #endregion

        #region Tam Etkileşimli Sağ Özellikler Paneli (Canlı Metin & Geometrik Düzenleme)

        private void OpenTextInRightPanelEditor(CadText txt)
        {
            if (txt == null) return;
            if (_isRightPanelCollapsed)
                SetRightPanelCollapsed(false);

            if (_panelBoundEntity != txt)
                RefreshPropertiesPanel();

            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (_propInputs.TryGetValue("Text", out TextBox tb))
                {
                    tb.Focus();
                    Keyboard.Focus(tb);
                    tb.SelectAll();
                }
            }));
        }

        private static void GetFriendlyEntityGroupDisplay(string entityTypeName, out string icon, out string label)
        {
            switch ((entityTypeName ?? string.Empty).ToUpperInvariant())
            {
                case "LINE": icon = "╱"; label = "Line"; break;
                case "LWPOLYLINE": icon = "⏢"; label = "Polyline"; break;
                case "CIRCLE": icon = "◯"; label = "Circle"; break;
                case "ARC": icon = "⌒"; label = "Arc"; break;
                case "DIMENSION": icon = "↔"; label = "Dimension"; break;
                case "TEXT": icon = "A"; label = "Text"; break;
                case "IMAGE": icon = "🖼"; label = "Görsel"; break;
                default: icon = "•"; label = entityTypeName ?? "Nesne"; break;
            }
        }

        private void PruneSelectionGroupSnapshotAfterDocChange()
        {
            if (_selectionGroupSnapshot.Count == 0) return;

            var existingSet = new HashSet<CadEntity>(_document.Entities);
            int before = _selectionGroupSnapshot.Count;
            _selectionGroupSnapshot.RemoveAll(e => e == null || !existingSet.Contains(e));

            if (_selectionGroupSnapshot.Count == 0)
            {
                _activePropertyTypeFilter = "ALL";
                RefreshPropertiesPanel(preserveTypeFilter: false);
            }
            else if (_selectionGroupSnapshot.Count != before)
            {
                RefreshPropertiesPanel(preserveTypeFilter: true);
            }
        }

        private List<CadEntity> GetFilteredSelectedEntities(IReadOnlyList<CadEntity> allSelected = null)
        {
            var src = allSelected ?? _document.GetSelectedEntities();
            return src is List<CadEntity> asList ? asList : src.ToList();
        }

        public void ApplySelectionGroupByTag(string filterTag)
        {
            if (string.IsNullOrWhiteSpace(filterTag) || _selectionGroupSnapshot.Count == 0)
                return;

            _activePropertyTypeFilter = filterTag;
            bool selectAll = string.Equals(filterTag, "ALL", StringComparison.OrdinalIgnoreCase);

            var desiredSet = new HashSet<CadEntity>();
            for (int i = 0; i < _selectionGroupSnapshot.Count; i++)
            {
                var ent = _selectionGroupSnapshot[i];
                if (ent == null) continue;
                if (selectAll || string.Equals(ent.EntityTypeName, filterTag, StringComparison.OrdinalIgnoreCase))
                    desiredSet.Add(ent);
            }

            if (desiredSet.Count == 0)
                return;

            _isApplyingSelectionGroupClick = true;
            try
            {
                var docEntities = _document.Entities;
                for (int i = 0; i < docEntities.Count; i++)
                {
                    var ent = docEntities[i];
                    ent.IsSelected = desiredSet.Contains(ent);
                }
                _document.NotifySelectionChanged();
            }
            finally
            {
                _isApplyingSelectionGroupClick = false;
            }

            RefreshPropertiesPanel(preserveTypeFilter: true);
            SkiaCanvas.InvalidateVisual();
        }

        private void SelectionGroupListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (SelectionGroupListBox.SelectedItem is ListBoxItem item && item.Tag is string filterTag)
            {
                ApplySelectionGroupByTag(filterTag);
                CanvasHost.Focus();
            }
        }

        private void RefreshPropertiesPanel(bool preserveTypeFilter = false)
        {
            CommitPendingLiveTextEdit();

            _suppressPropertyEvents = true;
            PropEditableFieldsPanel.Children.Clear();
            _propInputs.Clear();
            _propReadOnlyLabels.Clear();
            _propFontCombo = null;
            _propBoldToggle = null;
            _propItalicToggle = null;
            _propDimPrecisionCombo = null;
            _propDimDisplayUnitCombo = null;
            _panelBoundEntity = null;
            _liveEditTarget = null;
            BtnApplyNumericProps.Visibility = Visibility.Collapsed;
            PropPolylineClosedCheck.Visibility = Visibility.Collapsed;

            var allSelected = _document.GetSelectedEntities();

            if (!preserveTypeFilter)
            {
                _selectionGroupSnapshot.Clear();
                _selectionGroupSnapshot.AddRange(allSelected);
                _activePropertyTypeFilter = "ALL";
            }
            else if (_selectionGroupSnapshot.Count > 0)
            {
                var existingSet = new HashSet<CadEntity>(_document.Entities);
                _selectionGroupSnapshot.RemoveAll(e => e == null || !existingSet.Contains(e));
            }

            if (allSelected.Count == 0 && _selectionGroupSnapshot.Count == 0)
            {
                _activePropertyTypeFilter = "ALL";
                SelectionGroupBorder.Visibility = Visibility.Collapsed;
                SelectionGroupListBox.Items.Clear();
                PropSelectionTitle.Text = "Seçili Nesne Yok";
                PropCommonPanel.Visibility = Visibility.Collapsed;
                _suppressPropertyEvents = false;
                return;
            }

            if (allSelected.Count == 0)
            {
                _selectionGroupSnapshot.Clear();
                _activePropertyTypeFilter = "ALL";
                SelectionGroupBorder.Visibility = Visibility.Collapsed;
                SelectionGroupListBox.Items.Clear();
                PropSelectionTitle.Text = "Seçili Nesne Yok";
                PropCommonPanel.Visibility = Visibility.Collapsed;
                _suppressPropertyEvents = false;
                return;
            }

            // Seçim anlık görüntüsündeki tüm nesneleri türe göre grupla (Örn: 47 Seçili • 13 Line • 4 Circle • 3 Arc)
            var snapshotGroups = _selectionGroupSnapshot
                .GroupBy(e => e.EntityTypeName, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            SelectionGroupBorder.Visibility = Visibility.Visible;
            SelectionGroupListBox.Items.Clear();

            int selectedListIdx = 0;
            if (snapshotGroups.Count > 1)
            {
                SelectionGroupListBox.Items.Add(new ListBoxItem
                {
                    Content = string.Format(CultureInfo.InvariantCulture, "✦  {0} Seçili (Tümü)", _selectionGroupSnapshot.Count),
                    Tag = "ALL",
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15))
                });
            }

            for (int i = 0; i < snapshotGroups.Count; i++)
            {
                var grp = snapshotGroups[i];
                GetFriendlyEntityGroupDisplay(grp.Key, out string icon, out string niceName);
                SelectionGroupListBox.Items.Add(new ListBoxItem
                {
                    Content = string.Format(CultureInfo.InvariantCulture, "{0}  {1} {2}", icon, grp.Count(), niceName),
                    Tag = grp.Key
                });

                if (snapshotGroups.Count > 1 && string.Equals(grp.Key, _activePropertyTypeFilter, StringComparison.OrdinalIgnoreCase))
                    selectedListIdx = i + 1;
            }

            if (SelectionGroupListBox.Items.Count > 0)
                SelectionGroupListBox.SelectedIndex = selectedListIdx;

            var targetList = allSelected;
            PropCommonPanel.Visibility = Visibility.Visible;

            bool sameLayer = targetList.All(x => string.Equals(x.Layer, targetList[0].Layer, StringComparison.OrdinalIgnoreCase));
            bool sameColor = targetList.All(x => x.Color.Equals(targetList[0].Color));
            bool sameLt = targetList.All(x => string.Equals(x.LineType ?? "Continuous", targetList[0].LineType ?? "Continuous", StringComparison.OrdinalIgnoreCase));

            if (sameLayer) SelectComboTag(PropLayerCombo, targetList[0].Layer);
            else PropLayerCombo.SelectedIndex = -1;

            if (sameColor) SelectComboColor(PropColorCombo, targetList[0].Color);
            else PropColorCombo.SelectedIndex = -1;

            if (sameLt) SelectComboTag(PropLineTypeCombo, targetList[0].LineType ?? "Continuous");
            else PropLineTypeCombo.SelectedIndex = -1;

            string uniformType = targetList[0].EntityTypeName;
            bool isHomogeneous = targetList.All(x => string.Equals(x.EntityTypeName, uniformType, StringComparison.OrdinalIgnoreCase));

            if (!isHomogeneous)
            {
                PropSelectionTitle.Text = string.Format(CultureInfo.InvariantCulture, "{0} Seçili", targetList.Count);
                AddReadOnlyRow("SelectedCount", "Toplam Seçili", targetList.Count.ToString(CultureInfo.InvariantCulture) + " nesne");
                foreach (var g in snapshotGroups)
                {
                    GetFriendlyEntityGroupDisplay(g.Key, out _, out string niceLabel);
                    AddReadOnlyRow("Cnt_" + g.Key, niceLabel, g.Count().ToString(CultureInfo.InvariantCulture) + " adet");
                }
                _suppressPropertyEvents = false;
                return;
            }

            GetFriendlyEntityGroupDisplay(uniformType, out _, out string singleNiceLabel);

            string u = WorkspaceUnitSystem.UnitSuffix;

            // === TEKLİ SEÇİM (veya Grup ListBox'tan seçilen 1 adetlik grup) ===
            if (targetList.Count == 1)
            {
                var entity = targetList[0];
                _panelBoundEntity = entity;
                PropSelectionTitle.Text = _selectionGroupSnapshot.Count > 1
                    ? string.Format(CultureInfo.InvariantCulture, "1 {0} Seçili (Toplam {1})", singleNiceLabel, _selectionGroupSnapshot.Count)
                    : string.Format(CultureInfo.InvariantCulture, "1 {0} Seçili", singleNiceLabel);

                switch (entity)
                {
                    case CadText text:
                        _liveEditTarget = text;
                        _liveEditOriginalText = text.Text ?? string.Empty;
                        _hasUncommittedLiveTextChange = false;

                        AddLiveTextContentRow(text);
                        AddBatchOrSingleTextFontRow(new List<CadText> { text });
                        AddBatchOrSingleTextStyleRow(new List<CadText> { text });
                        AddEditableRow("Height", "Yükseklik (" + u + ")", FmtUnit(text.Height, 3, 2));
                        AddEditableRow("LetterSpacing", "Harf Aralığı", Fmt2(text.LetterSpacing));
                        AddEditableRow("Rotation", "Dönüş Açısı (°)", Fmt2(text.Rotation));
                        AddEditableRow("PosX", "Konum X (" + u + ")", FmtUnit(text.Position.X, 3, 2));
                        AddEditableRow("PosY", "Konum Y (" + u + ")", FmtUnit(text.Position.Y, 3, 2));
                        BtnApplyNumericProps.Visibility = Visibility.Visible;
                        break;

                    case CadLine line:
                        AddEditableRow("StartX", "Başlangıç X (" + u + ")", FmtUnit(line.Start.X, 3, 2));
                        AddEditableRow("StartY", "Başlangıç Y (" + u + ")", FmtUnit(line.Start.Y, 3, 2));
                        AddEditableRow("EndX", "Bitiş X (" + u + ")", FmtUnit(line.End.X, 3, 2));
                        AddEditableRow("EndY", "Bitiş Y (" + u + ")", FmtUnit(line.End.Y, 3, 2));
                        AddEditableRow("Length", "Uzunluk (" + u + ")", FmtUnit(line.Length, 3, 2));
                        AddEditableRow("Angle", "Açı (°)", Fmt2(line.AngleDegrees));
                        BtnApplyNumericProps.Visibility = Visibility.Visible;
                        break;

                    case CadCircle circle:
                        AddEditableRow("CenterX", "Merkez X (" + u + ")", FmtUnit(circle.Center.X, 3, 2));
                        AddEditableRow("CenterY", "Merkez Y (" + u + ")", FmtUnit(circle.Center.Y, 3, 2));
                        AddEditableRow("Radius", "Yarıçap R (" + u + ")", FmtUnit(circle.Radius, 3, 2));
                        AddEditableRow("Diameter", "Çap D (" + u + ")", FmtUnit(circle.Diameter, 3, 2));
                        AddReadOnlyRow("Circumference", "Çevre", FmtUnitWithSuffix(circle.Circumference, 3, 2));
                        BtnApplyNumericProps.Visibility = Visibility.Visible;
                        break;

                    case CadArc arc:
                        AddEditableRow("CenterX", "Merkez X (" + u + ")", FmtUnit(arc.Center.X, 3, 2));
                        AddEditableRow("CenterY", "Merkez Y (" + u + ")", FmtUnit(arc.Center.Y, 3, 2));
                        AddEditableRow("Radius", "Yarıçap R (" + u + ")", FmtUnit(arc.Radius, 3, 2));
                        AddEditableRow("StartAngle", "Başlangıç ∠", Fmt2(arc.StartAngle));
                        AddEditableRow("EndAngle", "Bitiş ∠", Fmt2(arc.EndAngle));
                        AddReadOnlyRow("ArcLength", "Yay Boyu", FmtUnitWithSuffix(arc.ArcLength, 3, 2));
                        BtnApplyNumericProps.Visibility = Visibility.Visible;
                        break;

                    case CadPolyline poly:
                        AddReadOnlyRow("VertexCount", "Köşe Sayısı", poly.Vertices.Count.ToString(CultureInfo.InvariantCulture));
                        AddReadOnlyRow("TotalLength", "Toplam Uzunluk", FmtUnitWithSuffix(poly.TotalLength, 3, 2));
                        if (poly.Vertices.Count > 0)
                        {
                            AddEditableRow("Vertex0X", "1. Köşe X (" + u + ")", FmtUnit(poly.Vertices[0].Position.X, 3, 2));
                            AddEditableRow("Vertex0Y", "1. Köşe Y (" + u + ")", FmtUnit(poly.Vertices[0].Position.Y, 3, 2));
                            BtnApplyNumericProps.Visibility = Visibility.Visible;
                        }
                        PropPolylineClosedCheck.IsChecked = poly.IsClosed;
                        PropPolylineClosedCheck.Visibility = Visibility.Visible;
                        break;

                    case CadRasterImage img:
                        AddReadOnlyRow("ImgPx", "Piksel Boyut", string.Format(CultureInfo.InvariantCulture, "{0} × {1} px", img.Resource?.PixelWidth ?? 0, img.Resource?.PixelHeight ?? 0));
                        AddEditableRow("ImgWidth", "Genişlik (" + u + ")", FmtUnit(img.WidthMm, 3, 2));
                        AddEditableRow("ImgHeight", "Yükseklik (" + u + ")", FmtUnit(img.HeightMm, 3, 2));
                        AddEditableRow("ImgOpacity", "Saydamlık (%)", Math.Round(img.Opacity * 100.0).ToString(CultureInfo.InvariantCulture));
                        AddEditableRow("ImgRotation", "Dönüş Açısı (°)", Fmt2(img.RotationDegrees));
                        AddEditableRow("ImgPosX", "Konum X (" + u + ")", FmtUnit(img.Position.X, 3, 2));
                        AddEditableRow("ImgPosY", "Konum Y (" + u + ")", FmtUnit(img.Position.Y, 3, 2));
                        var convertBtn = new Button
                        {
                            Content = "⚡ Vektöre / DXF Çizgiye Dönüştür",
                            Style = (Style)FindResource("CadToolButtonStyle"),
                            Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80)),
                            FontWeight = FontWeights.SemiBold,
                            Margin = new Thickness(0, 6, 0, 2),
                            Height = 28
                        };
                        convertBtn.Click += (s, ev) => ConvertSelectedOrPickedImageToVectors();
                        PropEditableFieldsPanel.Children.Add(convertBtn);
                        BtnApplyNumericProps.Visibility = Visibility.Visible;
                        break;

                    case CadDimension dim:
                        AddReadOnlyRow("MeasuredLen", "Gerçek Ölçü", FmtUnitWithSuffix(dim.MeasuredLength, 3, 2));
                        AddReadOnlyRow("ShownText", "Görünüm", dim.FormatDisplayText());
                        AddReadOnlyRow("Alignment", "Hizalama", dim.IsVertical ? "Dikey (90°)" : "Yatay (0°)");
                        AddDimensionDisplayUnitRow(new List<CadDimension> { dim });
                        AddDimensionPrecisionRow(new List<CadDimension> { dim });
                        AddEditableRow("DimTextHeight", "Yazı Boyu (" + u + ")", FmtUnit(dim.TextHeight, 2, 2));
                        AddEditableRow("DimArrowSize", "Ok Boyu (" + u + ")", FmtUnit(dim.ArrowSize, 2, 2));
                        AddEditableRow("DimLinearScale", "Birim Çarpanı", dim.LinearScale.ToString("0.####", CultureInfo.InvariantCulture));
                        AddEditableTextRow("DimSuffix", "Birim Soneki", dim.Suffix ?? string.Empty, "Örn: boş veya ' mm' / ' cm'");
                        AddEditableTextRow("DimTextOverride", "Özel Metin", dim.TextOverride ?? string.Empty, "Boş bırakılırsa otomatik hesaplanan ölçü yazar");
                        BtnApplyNumericProps.Visibility = Visibility.Visible;
                        break;
                }

                _suppressPropertyEvents = false;
                return;
            }

            // === AYNI TÜR ÇOKLU SEÇİM (veya Grup ListBox'tan seçilen alt grup) ===
            PropSelectionTitle.Text = _selectionGroupSnapshot.Count > targetList.Count
                ? string.Format(CultureInfo.InvariantCulture, "{0} {1} Seçili (Toplam {2})", targetList.Count, singleNiceLabel, _selectionGroupSnapshot.Count)
                : string.Format(CultureInfo.InvariantCulture, "{0} {1} Seçili", targetList.Count, singleNiceLabel);
            AddReadOnlyRow("SelectedCount", "Düzenlenen", targetList.Count.ToString(CultureInfo.InvariantCulture) + " adet");

            switch (targetList[0])
            {
                case CadDimension _:
                {
                    var dims = targetList.OfType<CadDimension>().ToList();
                    AddDimensionDisplayUnitRow(dims);
                    AddDimensionPrecisionRow(dims);
                    AddEditableRow("DimTextHeight", "Yazı Boyu (" + u + ")", SharedUnitText(dims, d => d.TextHeight, 2, 2));
                    AddEditableRow("DimArrowSize", "Ok Boyu (" + u + ")", SharedUnitText(dims, d => d.ArrowSize, 2, 2));
                    AddEditableRow("DimLinearScale", "Birim Çarpanı", SharedDoubleText(dims, d => d.LinearScale, "0.####"));
                    AddEditableTextRow("DimSuffix", "Birim Soneki", SharedStringText(dims, d => d.Suffix ?? string.Empty), "Tüm seçili ölçülere eklenecek sonek (örn: ' cm')");
                    AddEditableTextRow("DimTextOverride", "Özel Metin", SharedStringText(dims, d => d.TextOverride ?? string.Empty), "Boş bırakılırsa değiştirilmez; otomatik ölçüye dönmek için AUTO yazın");
                    BtnApplyNumericProps.Visibility = Visibility.Visible;
                    break;
                }

                case CadLine _:
                {
                    var lines = targetList.OfType<CadLine>().ToList();
                    double sumLen = lines.Sum(l => l.Length);
                    AddReadOnlyRow("BatchTotalLen", "Toplam Boy", FmtUnitWithSuffix(sumLen, 3, 2));
                    AddEditableRow("Length", "Ortak Boy (" + u + ")", SharedUnitText(lines, l => l.Length, 3, 2));
                    AddEditableRow("Angle", "Ortak Açı (°)", SharedDoubleText(lines, l => l.AngleDegrees, "F2"));
                    BtnApplyNumericProps.Visibility = Visibility.Visible;
                    break;
                }

                case CadCircle _:
                {
                    var circles = targetList.OfType<CadCircle>().ToList();
                    AddEditableRow("Radius", "Ortak R (" + u + ")", SharedUnitText(circles, c => c.Radius, 3, 2));
                    AddEditableRow("Diameter", "Ortak Çap (" + u + ")", SharedUnitText(circles, c => c.Diameter, 3, 2));
                    BtnApplyNumericProps.Visibility = Visibility.Visible;
                    break;
                }

                case CadArc _:
                {
                    var arcs = targetList.OfType<CadArc>().ToList();
                    AddEditableRow("Radius", "Ortak R (" + u + ")", SharedUnitText(arcs, a => a.Radius, 3, 2));
                    AddEditableRow("StartAngle", "Başlangıç ∠", SharedDoubleText(arcs, a => a.StartAngle, "F2"));
                    AddEditableRow("EndAngle", "Bitiş ∠", SharedDoubleText(arcs, a => a.EndAngle, "F2"));
                    BtnApplyNumericProps.Visibility = Visibility.Visible;
                    break;
                }

                case CadText _:
                {
                    var texts = targetList.OfType<CadText>().ToList();
                    AddBatchOrSingleTextFontRow(texts);
                    AddBatchOrSingleTextStyleRow(texts);
                    AddEditableTextRow("BatchTextContent", "Ortak Metin", SharedStringText(texts, t => t.Text ?? string.Empty), "Doldurulursa seçili tüm yazıların metnini değiştirir");
                    AddEditableRow("Height", "Yükseklik (" + u + ")", SharedUnitText(texts, t => t.Height, 3, 2));
                    AddEditableRow("LetterSpacing", "Harf Aralığı", SharedDoubleText(texts, t => t.LetterSpacing, "F2"));
                    AddEditableRow("Rotation", "Dönüş Açısı (°)", SharedDoubleText(texts, t => t.Rotation, "F2"));
                    BtnApplyNumericProps.Visibility = Visibility.Visible;
                    break;
                }

                case CadPolyline _:
                {
                    var polys = targetList.OfType<CadPolyline>().ToList();
                    double totalPolyLen = polys.Sum(p => p.TotalLength);
                    AddReadOnlyRow("TotalLength", "Toplam Uzunluk", FmtUnitWithSuffix(totalPolyLen, 3, 2));
                    bool allClosed = polys.All(p => p.IsClosed);
                    bool allOpen = polys.All(p => !p.IsClosed);
                    PropPolylineClosedCheck.IsThreeState = !(allClosed || allOpen);
                    PropPolylineClosedCheck.IsChecked = allClosed ? true : (allOpen ? (bool?)false : null);
                    PropPolylineClosedCheck.Visibility = Visibility.Visible;
                    break;
                }
            }

            _suppressPropertyEvents = false;
        }

        private static string SharedUnitText<T>(IReadOnlyList<T> items, Func<T, double> mmSelector, int mmDecimals = 3, int cmDecimals = 2)
        {
            if (items == null || items.Count == 0) return string.Empty;
            double first = mmSelector(items[0]);
            for (int i = 1; i < items.Count; i++)
            {
                if (Math.Abs(mmSelector(items[i]) - first) > 1e-4)
                    return string.Empty;
            }
            return WorkspaceUnitSystem.FormatFixed(first, mmDecimals, cmDecimals);
        }

        private static string SharedDoubleText<T>(IReadOnlyList<T> items, Func<T, double> selector, string format)
        {
            if (items == null || items.Count == 0) return string.Empty;
            double first = selector(items[0]);
            for (int i = 1; i < items.Count; i++)
            {
                if (Math.Abs(selector(items[i]) - first) > 1e-4)
                    return string.Empty;
            }
            return first.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string SharedStringText<T>(IReadOnlyList<T> items, Func<T, string> selector)
        {
            if (items == null || items.Count == 0) return string.Empty;
            string first = selector(items[0]) ?? string.Empty;
            for (int i = 1; i < items.Count; i++)
            {
                if (!string.Equals(selector(items[i]) ?? string.Empty, first, StringComparison.Ordinal))
                    return string.Empty;
            }
            return first;
        }

        private static int DetectDimensionUnitPresetIndex(CadDimension dim)
        {
            if (dim == null) return 4;
            string suf = (dim.Suffix ?? string.Empty).Trim();
            if (Math.Abs(dim.LinearScale - 1.0) <= 1e-4)
            {
                if (string.IsNullOrEmpty(suf)) return 0;
                if (string.Equals(suf, "mm", StringComparison.OrdinalIgnoreCase)) return 1;
            }
            else if (Math.Abs(dim.LinearScale - 0.1) <= 1e-4)
            {
                if (string.IsNullOrEmpty(suf)) return 2;
                if (string.Equals(suf, "cm", StringComparison.OrdinalIgnoreCase)) return 3;
            }
            return 4;
        }

        public void ApplySelectedDimensionsUnitMode(bool useCentimeter, bool includeUnitSuffix)
        {
            var activeDims = GetFilteredSelectedEntities().OfType<CadDimension>().ToList();
            if (activeDims.Count == 0) return;

            double targetScale = useCentimeter ? 0.1 : 1.0;
            string targetSuffix = includeUnitSuffix ? (useCentimeter ? " cm" : " mm") : string.Empty;

            var oldScales = activeDims.Select(d => d.LinearScale).ToList();
            var oldSuffixes = activeDims.Select(d => d.Suffix ?? string.Empty).ToList();

            DimensionTool.DefaultLinearScale = targetScale;
            DimensionTool.DefaultSuffix = targetSuffix;
            SaveCurrentStateToActiveProfile();

            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    useCentimeter ? "Ölçü Gösterimini cm Yap" : "Ölçü Gösterimini mm Yap",
                    () =>
                    {
                        for (int i = 0; i < activeDims.Count; i++)
                        {
                            activeDims[i].LinearScale = targetScale;
                            activeDims[i].Suffix = targetSuffix;
                        }
                    },
                    () =>
                    {
                        for (int i = 0; i < activeDims.Count; i++)
                        {
                            activeDims[i].LinearScale = oldScales[i];
                            activeDims[i].Suffix = oldSuffixes[i];
                        }
                    }));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }

            _suppressPropertyEvents = true;
            if (_propInputs.TryGetValue("DimLinearScale", out TextBox tbLs))
                tbLs.Text = targetScale.ToString("0.####", CultureInfo.InvariantCulture);
            if (_propInputs.TryGetValue("DimSuffix", out TextBox tbSf))
                tbSf.Text = targetSuffix;
            if (_panelBoundEntity is CadDimension singleDim)
                SetReadOnlyLabel("ShownText", singleDim.FormatDisplayText());
            if (_propDimDisplayUnitCombo != null)
            {
                int idx = useCentimeter ? (includeUnitSuffix ? 3 : 2) : (includeUnitSuffix ? 1 : 0);
                _propDimDisplayUnitCombo.SelectedIndex = idx;
            }
            _suppressPropertyEvents = false;

            _renderer.InvalidateSceneCache();
            SkiaCanvas.InvalidateVisual();
        }

        private void AddDimensionDisplayUnitRow(IReadOnlyList<CadDimension> dims)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Gösterim Birimi",
                Foreground = new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.2,
                VerticalAlignment = VerticalAlignment.Center
            };

            var combo = new ComboBox
            {
                Height = 25,
                Focusable = false,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Seçili ölçülerin (Dimension) üzerinde milimetre (mm) mi yoksa santimetre (cm) mi görüneceğini ayarlar"
            };
            combo.Items.Add(new ComboBoxItem { Content = "mm (Örn: 1400)", Tag = "mm_num" });
            combo.Items.Add(new ComboBoxItem { Content = "mm + Birim (1400 mm)", Tag = "mm_suf" });
            combo.Items.Add(new ComboBoxItem { Content = "cm (Örn: 140)", Tag = "cm_num" });
            combo.Items.Add(new ComboBoxItem { Content = "cm + Birim (140 cm)", Tag = "cm_suf" });
            combo.Items.Add(new ComboBoxItem { Content = "Özel Çarpan", Tag = "custom" });

            int firstPreset = DetectDimensionUnitPresetIndex(dims[0]);
            bool allSame = dims.All(d => DetectDimensionUnitPresetIndex(d) == firstPreset);
            combo.SelectedIndex = allSame ? firstPreset : -1;

            combo.SelectionChanged += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                string tag = (combo.SelectedItem as ComboBoxItem)?.Tag as string;
                if (string.IsNullOrEmpty(tag) || tag == "custom")
                    return;

                bool useCm = tag.StartsWith("cm_", StringComparison.Ordinal);
                bool withSuf = tag.EndsWith("_suf", StringComparison.Ordinal);
                ApplySelectedDimensionsUnitMode(useCm, withSuf);
                CanvasHost.Focus();
            };

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(combo);
            PropEditableFieldsPanel.Children.Add(grid);
            _propDimDisplayUnitCombo = combo;
        }

        private void AddDimensionPrecisionRow(IReadOnlyList<CadDimension> dims)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Basamak",
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var combo = new ComboBox
            {
                Height = 25,
                Focusable = false,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            combo.Items.Add(new ComboBoxItem { Content = "0 (Tam Sayı)", Tag = 0 });
            combo.Items.Add(new ComboBoxItem { Content = "0.0 (1 Basamak)", Tag = 1 });
            combo.Items.Add(new ComboBoxItem { Content = "0.00 (2 Basamak)", Tag = 2 });
            combo.Items.Add(new ComboBoxItem { Content = "0.000 (3 Basamak)", Tag = 3 });

            bool samePrec = dims.All(d => d.Precision == dims[0].Precision);
            combo.SelectedIndex = samePrec ? Math.Max(0, Math.Min(3, dims[0].Precision)) : -1;

            combo.SelectionChanged += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                if (!(combo.SelectedItem is ComboBoxItem ci) || !(ci.Tag is int targetPrec))
                    return;

                var activeDims = GetFilteredSelectedEntities().OfType<CadDimension>().ToList();
                if (activeDims.Count == 0) return;

                var oldPrecs = activeDims.Select(d => d.Precision).ToList();
                DimensionTool.DefaultPrecision = targetPrec;
                SaveCurrentStateToActiveProfile();

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "Ölçü Basamak Sayısı Değiştir",
                        () => { for (int i = 0; i < activeDims.Count; i++) activeDims[i].Precision = targetPrec; },
                        () => { for (int i = 0; i < activeDims.Count; i++) activeDims[i].Precision = oldPrecs[i]; }));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }

                if (_panelBoundEntity is CadDimension singleDim)
                    SetReadOnlyLabel("ShownText", singleDim.FormatDisplayText());

                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
                CanvasHost.Focus();
            };

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(combo);
            PropEditableFieldsPanel.Children.Add(grid);
            _propDimPrecisionCombo = combo;
        }

        private void AddEditableTextRow(string key, string label, string initialValue, string tooltip = null)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var tb = new TextBox
            {
                Text = initialValue ?? string.Empty,
                Style = (Style)Application.Current.FindResource("DarkInputBoxStyle"),
                FontFamily = new FontFamily("Segoe UI"),
                ToolTip = tooltip,
                Tag = key + "|HAS_TYPED:0"
            };

            tb.TextChanged += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                tb.Tag = key + "|HAS_TYPED:1";
            };
            tb.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ApplyNumericProperties(key);
                    CanvasHost.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    RefreshPropertiesPanel(preserveTypeFilter: true);
                    CanvasHost.Focus();
                    e.Handled = true;
                }
            };
            tb.LostFocus += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                if ((tb.Tag as string)?.EndsWith("|HAS_TYPED:1", StringComparison.Ordinal) == true)
                    ApplyNumericProperties(key);
            };

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(tb, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(tb);
            PropEditableFieldsPanel.Children.Add(grid);
            _propInputs[key] = tb;
        }

        private void AddBatchOrSingleTextFontRow(IReadOnlyList<CadText> texts)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Yazı Tipi",
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            bool sameFont = texts.All(t => string.Equals(t.FontFamily ?? "Arial", texts[0].FontFamily ?? "Arial", StringComparison.OrdinalIgnoreCase));
            var combo = new ComboBox
            {
                Height = 25,
                Focusable = false,
                VerticalContentAlignment = VerticalAlignment.Center,
                ItemsSource = GetSystemFontNames(),
                SelectedItem = sameFont ? FindMatchingFontItem(texts[0].FontFamily) : null
            };

            combo.SelectionChanged += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                string newFont = combo.SelectedItem as string;
                if (string.IsNullOrWhiteSpace(newFont)) return;

                CommitPendingLiveTextEdit();
                var targetTexts = GetFilteredSelectedEntities().OfType<CadText>().ToList();
                if (targetTexts.Count == 0) return;

                var oldFonts = targetTexts.Select(t => t.FontFamily).ToList();
                TextTool.DefaultFontFamily = newFont;
                SaveCurrentStateToActiveProfile();

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "Yazı Tipi Değiştir",
                        () => { for (int i = 0; i < targetTexts.Count; i++) targetTexts[i].FontFamily = newFont; },
                        () => { for (int i = 0; i < targetTexts.Count; i++) targetTexts[i].FontFamily = oldFonts[i]; }));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }
                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
                CanvasHost.Focus();
            };

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(combo);
            PropEditableFieldsPanel.Children.Add(grid);
            _propFontCombo = combo;
        }

        private void AddBatchOrSingleTextStyleRow(IReadOnlyList<CadText> texts)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Yazı Stili",
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
            bool allBold = texts.All(t => t.IsBold);
            bool allItalic = texts.All(t => t.IsItalic);

            var btnBold = new ToggleButton
            {
                Content = "B",
                FontWeight = FontWeights.Bold,
                ToolTip = "Kalın (Bold)",
                IsChecked = allBold,
                Style = (Style)Application.Current.FindResource("MiniStyleToggleStyle")
            };

            var btnItalic = new ToggleButton
            {
                Content = "I",
                FontStyle = FontStyles.Italic,
                FontFamily = new FontFamily("Georgia"),
                FontWeight = FontWeights.Bold,
                ToolTip = "İtalik (Italic)",
                IsChecked = allItalic,
                Style = (Style)Application.Current.FindResource("MiniStyleToggleStyle")
            };

            btnBold.Click += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                CommitPendingLiveTextEdit();
                var targetTexts = GetFilteredSelectedEntities().OfType<CadText>().ToList();
                if (targetTexts.Count == 0) return;

                bool targetBold = btnBold.IsChecked == true;
                var oldVals = targetTexts.Select(t => t.IsBold).ToList();

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "Kalın (Bold) Değiştir",
                        () => { for (int i = 0; i < targetTexts.Count; i++) targetTexts[i].IsBold = targetBold; },
                        () => { for (int i = 0; i < targetTexts.Count; i++) targetTexts[i].IsBold = oldVals[i]; }));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }
                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
                CanvasHost.Focus();
            };

            btnItalic.Click += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                CommitPendingLiveTextEdit();
                var targetTexts = GetFilteredSelectedEntities().OfType<CadText>().ToList();
                if (targetTexts.Count == 0) return;

                bool targetItalic = btnItalic.IsChecked == true;
                var oldVals = targetTexts.Select(t => t.IsItalic).ToList();

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "İtalik (Italic) Değiştir",
                        () => { for (int i = 0; i < targetTexts.Count; i++) targetTexts[i].IsItalic = targetItalic; },
                        () => { for (int i = 0; i < targetTexts.Count; i++) targetTexts[i].IsItalic = oldVals[i]; }));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }
                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
                CanvasHost.Focus();
            };

            btnRow.Children.Add(btnBold);
            btnRow.Children.Add(btnItalic);

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(btnRow, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(btnRow);
            PropEditableFieldsPanel.Children.Add(grid);

            _propBoldToggle = btnBold;
            _propItalicToggle = btnItalic;
        }

        private void SyncPropertyControlsFromEntity(CadEntity entity)
        {
            if (entity == null) return;
            _suppressPropertyEvents = true;

            SelectComboTag(PropLayerCombo, entity.Layer);
            SelectComboColor(PropColorCombo, entity.Color);
            SelectComboTag(PropLineTypeCombo, entity.LineType ?? "Continuous");

            switch (entity)
            {
                case CadText txt:
                    SetTextBoxIfUnfocused("Text", txt.Text ?? string.Empty);
                    SetTextBoxIfUnfocused("Height", FmtUnit(txt.Height, 3, 2));
                    SetTextBoxIfUnfocused("LetterSpacing", Fmt2(txt.LetterSpacing));
                    SetTextBoxIfUnfocused("Rotation", Fmt2(txt.Rotation));
                    SetTextBoxIfUnfocused("PosX", FmtUnit(txt.Position.X, 3, 2));
                    SetTextBoxIfUnfocused("PosY", FmtUnit(txt.Position.Y, 3, 2));
                    if (_propFontCombo != null)
                        _propFontCombo.SelectedItem = FindMatchingFontItem(txt.FontFamily);
                    if (_propBoldToggle != null)
                        _propBoldToggle.IsChecked = txt.IsBold;
                    if (_propItalicToggle != null)
                        _propItalicToggle.IsChecked = txt.IsItalic;
                    break;

                case CadLine line:
                    SetTextBoxIfUnfocused("StartX", FmtUnit(line.Start.X, 3, 2));
                    SetTextBoxIfUnfocused("StartY", FmtUnit(line.Start.Y, 3, 2));
                    SetTextBoxIfUnfocused("EndX", FmtUnit(line.End.X, 3, 2));
                    SetTextBoxIfUnfocused("EndY", FmtUnit(line.End.Y, 3, 2));
                    SetTextBoxIfUnfocused("Length", FmtUnit(line.Length, 3, 2));
                    SetTextBoxIfUnfocused("Angle", Fmt2(line.AngleDegrees));
                    break;

                case CadCircle circle:
                    SetTextBoxIfUnfocused("CenterX", FmtUnit(circle.Center.X, 3, 2));
                    SetTextBoxIfUnfocused("CenterY", FmtUnit(circle.Center.Y, 3, 2));
                    SetTextBoxIfUnfocused("Radius", FmtUnit(circle.Radius, 3, 2));
                    SetTextBoxIfUnfocused("Diameter", FmtUnit(circle.Diameter, 3, 2));
                    SetReadOnlyLabel("Circumference", FmtUnitWithSuffix(circle.Circumference, 3, 2));
                    break;

                case CadArc arc:
                    SetTextBoxIfUnfocused("CenterX", FmtUnit(arc.Center.X, 3, 2));
                    SetTextBoxIfUnfocused("CenterY", FmtUnit(arc.Center.Y, 3, 2));
                    SetTextBoxIfUnfocused("Radius", FmtUnit(arc.Radius, 3, 2));
                    SetTextBoxIfUnfocused("StartAngle", Fmt2(arc.StartAngle));
                    SetTextBoxIfUnfocused("EndAngle", Fmt2(arc.EndAngle));
                    SetReadOnlyLabel("ArcLength", FmtUnitWithSuffix(arc.ArcLength, 3, 2));
                    break;

                case CadPolyline poly:
                    SetReadOnlyLabel("VertexCount", poly.Vertices.Count.ToString(CultureInfo.InvariantCulture));
                    SetReadOnlyLabel("TotalLength", FmtUnitWithSuffix(poly.TotalLength, 3, 2));
                    if (poly.Vertices.Count > 0)
                    {
                        SetTextBoxIfUnfocused("Vertex0X", FmtUnit(poly.Vertices[0].Position.X, 3, 2));
                        SetTextBoxIfUnfocused("Vertex0Y", FmtUnit(poly.Vertices[0].Position.Y, 3, 2));
                    }
                    PropPolylineClosedCheck.IsChecked = poly.IsClosed;
                    break;

                case CadDimension dim:
                    SetReadOnlyLabel("MeasuredLen", FmtUnitWithSuffix(dim.MeasuredLength, 3, 2));
                    SetReadOnlyLabel("ShownText", dim.FormatDisplayText());
                    SetTextBoxIfUnfocused("DimTextHeight", FmtUnit(dim.TextHeight, 2, 2));
                    SetTextBoxIfUnfocused("DimArrowSize", FmtUnit(dim.ArrowSize, 2, 2));
                    SetTextBoxIfUnfocused("DimLinearScale", dim.LinearScale.ToString("0.####", CultureInfo.InvariantCulture));
                    SetTextBoxIfUnfocused("DimSuffix", dim.Suffix ?? string.Empty);
                    SetTextBoxIfUnfocused("DimTextOverride", dim.TextOverride ?? string.Empty);
                    if (_propDimPrecisionCombo != null)
                        _propDimPrecisionCombo.SelectedIndex = Math.Max(0, Math.Min(3, dim.Precision));
                    if (_propDimDisplayUnitCombo != null)
                        _propDimDisplayUnitCombo.SelectedIndex = DetectDimensionUnitPresetIndex(dim);
                    break;

                case CadRasterImage img:
                    SetTextBoxIfUnfocused("ImgWidth", FmtUnit(img.WidthMm, 3, 2));
                    SetTextBoxIfUnfocused("ImgHeight", FmtUnit(img.HeightMm, 3, 2));
                    SetTextBoxIfUnfocused("ImgOpacity", Math.Round(img.Opacity * 100.0).ToString(CultureInfo.InvariantCulture));
                    SetTextBoxIfUnfocused("ImgRotation", Fmt2(img.RotationDegrees));
                    SetTextBoxIfUnfocused("ImgPosX", FmtUnit(img.Position.X, 3, 2));
                    SetTextBoxIfUnfocused("ImgPosY", FmtUnit(img.Position.Y, 3, 2));
                    break;
            }

            _suppressPropertyEvents = false;
        }

        private void SetTextBoxIfUnfocused(string key, string text)
        {
            if (_propInputs.TryGetValue(key, out TextBox tb) && !tb.IsKeyboardFocused)
                tb.Text = text;
        }

        private void SetReadOnlyLabel(string key, string text)
        {
            if (_propReadOnlyLabels.TryGetValue(key, out TextBlock lbl))
                lbl.Text = text;
        }

        private void AddLiveTextContentRow(CadText textEntity)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Metin İçeriği",
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0xCC, 0xFF)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var tb = new TextBox
            {
                Text = textEntity.Text ?? string.Empty,
                Style = (Style)Application.Current.FindResource("DarkInputBoxStyle"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Tag = "Text"
            };

            tb.GotKeyboardFocus += (s, e) =>
            {
                if (_liveEditTarget == textEntity && !_hasUncommittedLiveTextChange)
                    _liveEditOriginalText = textEntity.Text ?? string.Empty;
            };

            tb.TextChanged += (s, e) =>
            {
                if (_suppressPropertyEvents || _liveEditTarget != textEntity) return;
                textEntity.Text = tb.Text;
                _hasUncommittedLiveTextChange = true;
                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
            };

            tb.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitPendingLiveTextEdit();
                    CanvasHost.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    RevertPendingLiveTextEdit();
                    CanvasHost.Focus();
                    e.Handled = true;
                }
            };

            tb.LostFocus += (s, e) => CommitPendingLiveTextEdit();

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(tb, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(tb);

            PropEditableFieldsPanel.Children.Add(grid);
            _propInputs["Text"] = tb;
        }

        private void CommitPendingLiveTextEdit()
        {
            if (!_hasUncommittedLiveTextChange || _liveEditTarget == null)
                return;

            var target = _liveEditTarget;
            string oldVal = _liveEditOriginalText ?? string.Empty;
            string newVal = target.Text ?? string.Empty;

            if (string.IsNullOrWhiteSpace(newVal))
            {
                newVal = string.IsNullOrWhiteSpace(oldVal) ? "METIN" : oldVal;
                target.Text = newVal;
                if (_propInputs.TryGetValue("Text", out TextBox tb))
                {
                    _suppressPropertyEvents = true;
                    tb.Text = newVal;
                    _suppressPropertyEvents = false;
                }
            }

            _hasUncommittedLiveTextChange = false;
            _liveEditOriginalText = newVal;

            if (string.Equals(oldVal, newVal, StringComparison.Ordinal))
            {
                SkiaCanvas.InvalidateVisual();
                return;
            }

            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    "Metin Düzenle",
                    () => target.Text = newVal,
                    () => target.Text = oldVal));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }
        }

        private void RevertPendingLiveTextEdit()
        {
            if (!_hasUncommittedLiveTextChange || _liveEditTarget == null)
                return;

            string orig = _liveEditOriginalText ?? string.Empty;
            _liveEditTarget.Text = orig;
            _hasUncommittedLiveTextChange = false;

            if (_propInputs.TryGetValue("Text", out TextBox tb))
            {
                _suppressPropertyEvents = true;
                tb.Text = orig;
                _suppressPropertyEvents = false;
            }
            _renderer.InvalidateSceneCache();
            SkiaCanvas.InvalidateVisual();
        }

        private static string FindMatchingFontItem(string fontName)
        {
            var fonts = GetSystemFontNames();
            string match = fonts.FirstOrDefault(f => string.Equals(f, fontName, StringComparison.OrdinalIgnoreCase));
            return match ?? (fonts.FirstOrDefault(f => string.Equals(f, "Arial", StringComparison.OrdinalIgnoreCase)) ?? fonts.FirstOrDefault());
        }

        private void AddTextFontFamilyRow(CadText textEntity)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Yazı Tipi",
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var combo = new ComboBox
            {
                Height = 25,
                Focusable = false,
                VerticalContentAlignment = VerticalAlignment.Center,
                ItemsSource = GetSystemFontNames(),
                SelectedItem = FindMatchingFontItem(textEntity.FontFamily)
            };

            combo.SelectionChanged += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                string newFont = combo.SelectedItem as string;
                if (string.IsNullOrWhiteSpace(newFont) || string.Equals(newFont, textEntity.FontFamily, StringComparison.OrdinalIgnoreCase))
                    return;

                CommitPendingLiveTextEdit();
                string oldFont = textEntity.FontFamily;
                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "Yazı Tipi Değiştir",
                        () => textEntity.FontFamily = newFont,
                        () => textEntity.FontFamily = oldFont));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }
                CanvasHost.Focus();
            };

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(combo);
            PropEditableFieldsPanel.Children.Add(grid);
            _propFontCombo = combo;
        }

        private void AddTextStyleButtonsRow(CadText textEntity)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = "Yazı Stili",
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };

            var btnBold = new ToggleButton
            {
                Content = "B",
                FontWeight = FontWeights.Bold,
                ToolTip = "Kalın (Bold)",
                IsChecked = textEntity.IsBold,
                Style = (Style)Application.Current.FindResource("MiniStyleToggleStyle")
            };

            var btnItalic = new ToggleButton
            {
                Content = "I",
                FontStyle = FontStyles.Italic,
                FontFamily = new FontFamily("Georgia"),
                FontWeight = FontWeights.Bold,
                ToolTip = "İtalik (Italic)",
                IsChecked = textEntity.IsItalic,
                Style = (Style)Application.Current.FindResource("MiniStyleToggleStyle")
            };

            btnBold.Click += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                CommitPendingLiveTextEdit();
                bool targetBold = btnBold.IsChecked == true;
                bool oldBold = textEntity.IsBold;
                if (targetBold == oldBold) return;

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "Kalın (Bold) Değiştir",
                        () => textEntity.IsBold = targetBold,
                        () => textEntity.IsBold = oldBold));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }
                CanvasHost.Focus();
            };

            btnItalic.Click += (s, e) =>
            {
                if (_suppressPropertyEvents) return;
                CommitPendingLiveTextEdit();
                bool targetItalic = btnItalic.IsChecked == true;
                bool oldItalic = textEntity.IsItalic;
                if (targetItalic == oldItalic) return;

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "İtalik (Italic) Değiştir",
                        () => textEntity.IsItalic = targetItalic,
                        () => textEntity.IsItalic = oldItalic));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }
                CanvasHost.Focus();
            };

            btnRow.Children.Add(btnBold);
            btnRow.Children.Add(btnItalic);

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(btnRow, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(btnRow);
            PropEditableFieldsPanel.Children.Add(grid);

            _propBoldToggle = btnBold;
            _propItalicToggle = btnItalic;
        }

        private void AddReadOnlyRow(string key, string label, string value)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            var val = new TextBlock
            {
                Text = value,
                Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(val, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(val);
            PropEditableFieldsPanel.Children.Add(grid);
            _propReadOnlyLabels[key] = val;
        }

        private void AddEditableRow(string key, string label, string initialValue)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var tb = new TextBox
            {
                Text = initialValue,
                Style = (Style)Application.Current.FindResource("DarkInputBoxStyle"),
                Tag = key
            };
            tb.PreviewKeyDown += EditablePropertyBox_PreviewKeyDown;
            tb.LostFocus += EditablePropertyBox_LostFocus;

            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(tb, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(tb);

            PropEditableFieldsPanel.Children.Add(grid);
            _propInputs[key] = tb;
        }

        private void EditablePropertyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyNumericProperties((sender as TextBox)?.Tag as string);
                CanvasHost.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (_panelBoundEntity != null)
                    SyncPropertyControlsFromEntity(_panelBoundEntity);
                CanvasHost.Focus();
                e.Handled = true;
            }
        }

        private void EditablePropertyBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            ApplyNumericProperties((sender as TextBox)?.Tag as string);
        }

        private void BtnApplyNumericProps_Click(object sender, RoutedEventArgs e)
        {
            CommitPendingLiveTextEdit();
            ApplyNumericProperties(null);
            CanvasHost.Focus();
        }

        private bool TryGetInputDouble(string key, out double val)
        {
            val = 0.0;
            return _propInputs.TryGetValue(key, out TextBox tb) && CommandInputParser.TryParseDouble(tb.Text, out val);
        }

        private bool TryGetInputLengthMm(string key, out double valMm)
        {
            valMm = 0.0;
            return _propInputs.TryGetValue(key, out TextBox tb) && CommandInputParser.TryParseLengthMm(tb.Text, out valMm);
        }

        private static void CopyEntityStateInPlace(CadEntity target, CadEntity source)
        {
            switch (target)
            {
                case CadLine tl when source is CadLine sl:
                    tl.Start = sl.Start;
                    tl.End = sl.End;
                    break;

                case CadCircle tc when source is CadCircle sc:
                    tc.Center = sc.Center;
                    tc.Radius = sc.Radius;
                    break;

                case CadArc ta when source is CadArc sa:
                    ta.Center = sa.Center;
                    ta.Radius = sa.Radius;
                    ta.StartAngle = sa.StartAngle;
                    ta.EndAngle = sa.EndAngle;
                    break;

                case CadPolyline tp when source is CadPolyline sp:
                    tp.IsClosed = sp.IsClosed;
                    tp.Vertices.Clear();
                    tp.Vertices.AddRange(sp.Vertices);
                    tp.InvalidateCache();
                    break;

                case CadText tt when source is CadText st:
                    tt.Position = st.Position;
                    tt.Text = st.Text;
                    tt.FontFamily = st.FontFamily;
                    tt.Height = st.Height;
                    tt.IsBold = st.IsBold;
                    tt.IsItalic = st.IsItalic;
                    tt.Rotation = st.Rotation;
                    tt.LetterSpacing = st.LetterSpacing;
                    break;

                case CadDimension td when source is CadDimension sd:
                    td.FirstPoint = sd.FirstPoint;
                    td.SecondPoint = sd.SecondPoint;
                    td.DimensionLinePoint = sd.DimensionLinePoint;
                    td.IsVertical = sd.IsVertical;
                    td.TextHeight = sd.TextHeight;
                    td.ArrowSize = sd.ArrowSize;
                    td.Precision = sd.Precision;
                    td.LinearScale = sd.LinearScale;
                    td.Suffix = sd.Suffix;
                    td.TextOverride = sd.TextOverride;
                    break;

                case CadRasterImage ti when source is CadRasterImage si:
                    ti.Position = si.Position;
                    ti.WidthMm = si.WidthMm;
                    ti.HeightMm = si.HeightMm;
                    ti.Opacity = si.Opacity;
                    ti.RotationDegrees = si.RotationDegrees;
                    ti.FlipHorizontal = si.FlipHorizontal;
                    ti.FlipVertical = si.FlipVertical;
                    break;
            }
        }

        private bool HasTypedTextInput(string key, out string rawVal)
        {
            rawVal = string.Empty;
            if (!_propInputs.TryGetValue(key, out TextBox tb))
                return false;
            rawVal = tb.Text ?? string.Empty;
            string tag = tb.Tag as string;
            if (tag != null && tag.EndsWith("|HAS_TYPED:1", StringComparison.Ordinal))
                return true;
            return false;
        }

        private void ResetTypedTextFlag(string key)
        {
            if (_propInputs.TryGetValue(key, out TextBox tb))
                tb.Tag = key + "|HAS_TYPED:0";
        }

        private void ApplyBatchProperties(IReadOnlyList<CadEntity> targets, string editedFieldKey)
        {
            if (targets == null || targets.Count == 0) return;

            var beforeList = targets.Select(e => e.Clone()).ToList();
            var afterList = targets.Select(e => e.Clone()).ToList();
            bool anyChange = false;

            bool hasDth = TryGetInputLengthMm("DimTextHeight", out double dth) && dth > 0.1;
            bool hasDas = TryGetInputLengthMm("DimArrowSize", out double das) && das > 0.1;
            bool hasDls = TryGetInputDouble("DimLinearScale", out double dls) && dls > 1e-6;
            bool typedSuffix = HasTypedTextInput("DimSuffix", out string newSuffix);
            bool typedOverride = HasTypedTextInput("DimTextOverride", out string newOverride);

            bool hasLen = TryGetInputLengthMm("Length", out double batchLen) && batchLen > 1e-7;
            bool hasAng = TryGetInputDouble("Angle", out double batchAng);
            bool hasRad = TryGetInputLengthMm("Radius", out double batchRad) && batchRad > 1e-7;
            bool hasDia = TryGetInputLengthMm("Diameter", out double batchDia) && batchDia > 1e-7;
            bool hasSa = TryGetInputDouble("StartAngle", out double batchSa);
            bool hasEa = TryGetInputDouble("EndAngle", out double batchEa);

            bool typedBatchTxt = HasTypedTextInput("BatchTextContent", out string batchTxtContent) && !string.IsNullOrWhiteSpace(batchTxtContent);
            bool hasTxtH = TryGetInputLengthMm("Height", out double batchTxtH) && batchTxtH > 0.05;
            bool hasTxtLs = TryGetInputDouble("LetterSpacing", out double batchTxtLs) && batchTxtLs >= 0.2 && batchTxtLs <= 5.0;
            bool hasTxtRot = TryGetInputDouble("Rotation", out double batchTxtRot);

            for (int i = 0; i < afterList.Count; i++)
            {
                switch (afterList[i])
                {
                    case CadDimension dim:
                        if (hasDth && Math.Abs(dim.TextHeight - dth) > 1e-4) { dim.TextHeight = dth; anyChange = true; }
                        if (hasDas && Math.Abs(dim.ArrowSize - das) > 1e-4) { dim.ArrowSize = das; anyChange = true; }
                        if (hasDls && Math.Abs(dim.LinearScale - dls) > 1e-6) { dim.LinearScale = dls; anyChange = true; }
                        if (typedSuffix && !string.Equals(dim.Suffix ?? string.Empty, newSuffix, StringComparison.Ordinal))
                        {
                            dim.Suffix = newSuffix;
                            anyChange = true;
                        }
                        if (typedOverride)
                        {
                            string targetOvr = string.Equals(newOverride.Trim(), "AUTO", StringComparison.OrdinalIgnoreCase)
                                ? string.Empty
                                : newOverride;
                            if (!string.Equals(dim.TextOverride ?? string.Empty, targetOvr, StringComparison.Ordinal))
                            {
                                dim.TextOverride = targetOvr;
                                anyChange = true;
                            }
                        }
                        break;

                    case CadLine line:
                        if (hasLen && (!string.Equals(editedFieldKey, "Angle", StringComparison.OrdinalIgnoreCase)) &&
                            Math.Abs(line.Length - batchLen) > 1e-5)
                        {
                            line.End = Point2D.Polar(line.Start, batchLen, line.AngleDegrees);
                            anyChange = true;
                        }
                        if (hasAng && (!string.Equals(editedFieldKey, "Length", StringComparison.OrdinalIgnoreCase)) &&
                            Math.Abs(line.AngleDegrees - batchAng) > 1e-3)
                        {
                            line.End = Point2D.Polar(line.Start, line.Length, batchAng);
                            anyChange = true;
                        }
                        break;

                    case CadCircle circle:
                        double targetCircleR = circle.Radius;
                        if (string.Equals(editedFieldKey, "Diameter", StringComparison.OrdinalIgnoreCase) && hasDia)
                            targetCircleR = batchDia * 0.5;
                        else if (string.Equals(editedFieldKey, "Radius", StringComparison.OrdinalIgnoreCase) && hasRad)
                            targetCircleR = batchRad;
                        else if (hasDia && (!hasRad || Math.Abs(batchDia * 0.5 - circle.Radius) > 1e-5))
                            targetCircleR = batchDia * 0.5;
                        else if (hasRad)
                            targetCircleR = batchRad;

                        if (targetCircleR > 1e-7 && Math.Abs(targetCircleR - circle.Radius) > 1e-6)
                        {
                            circle.Radius = targetCircleR;
                            anyChange = true;
                        }
                        break;

                    case CadArc arc:
                        if (hasRad && Math.Abs(arc.Radius - batchRad) > 1e-6) { arc.Radius = batchRad; anyChange = true; }
                        if (hasSa)
                        {
                            double nSa = GeometryMath.NormalizeAngleDegrees(batchSa);
                            if (Math.Abs(arc.StartAngle - nSa) > 1e-4) { arc.StartAngle = nSa; anyChange = true; }
                        }
                        if (hasEa)
                        {
                            double nEa = GeometryMath.NormalizeAngleDegrees(batchEa);
                            if (Math.Abs(arc.EndAngle - nEa) > 1e-4) { arc.EndAngle = nEa; anyChange = true; }
                        }
                        break;

                    case CadText txt:
                        if (typedBatchTxt && !string.Equals(txt.Text, batchTxtContent, StringComparison.Ordinal)) { txt.Text = batchTxtContent; anyChange = true; }
                        if (hasTxtH && Math.Abs(txt.Height - batchTxtH) > 1e-5) { txt.Height = batchTxtH; anyChange = true; }
                        if (hasTxtLs && Math.Abs(txt.LetterSpacing - batchTxtLs) > 1e-4) { txt.LetterSpacing = batchTxtLs; anyChange = true; }
                        if (hasTxtRot && Math.Abs(txt.Rotation - batchTxtRot) > 1e-4) { txt.Rotation = batchTxtRot; anyChange = true; }
                        break;
                }
            }

            ResetTypedTextFlag("DimSuffix");
            ResetTypedTextFlag("DimTextOverride");
            ResetTypedTextFlag("BatchTextContent");

            if (!anyChange)
                return;

            // Ölçü veya yazı varsayılanlarını aktif profile de kaydet
            if (hasDth) DimensionTool.DefaultTextHeight = dth;
            if (hasDas) DimensionTool.DefaultArrowSize = das;
            if (hasDls) DimensionTool.DefaultLinearScale = dls;
            if (typedSuffix) DimensionTool.DefaultSuffix = newSuffix;
            if (hasTxtH) TextTool.DefaultHeight = batchTxtH;
            SaveCurrentStateToActiveProfile();

            var capturedTargets = targets.ToList();
            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    string.Format(CultureInfo.InvariantCulture, "Toplu Özellik Düzenle ({0} nesne)", capturedTargets.Count),
                    () =>
                    {
                        for (int i = 0; i < capturedTargets.Count; i++)
                            CopyEntityStateInPlace(capturedTargets[i], afterList[i]);
                    },
                    () =>
                    {
                        for (int i = 0; i < capturedTargets.Count; i++)
                            CopyEntityStateInPlace(capturedTargets[i], beforeList[i]);
                    }));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }

            RefreshPropertiesPanel(preserveTypeFilter: true);
            _renderer.InvalidateSceneCache();
            SkiaCanvas.InvalidateVisual();
        }

        private void ApplyNumericProperties(string editedFieldKey)
        {
            if (_isApplyingInlinePropertyEdit) return;
            var targets = GetFilteredSelectedEntities();
            if (targets.Count == 0) return;

            if (targets.Count > 1 || _panelBoundEntity == null)
            {
                ApplyBatchProperties(targets, editedFieldKey);
                return;
            }

            CadEntity orig = targets[0];
            if (_panelBoundEntity != orig) return;

            CadEntity beforeState = orig.Clone();
            CadEntity afterState = orig.Clone();
            bool hasChange = false;

            switch (afterState)
            {
                case CadLine line:
                    if (TryGetInputLengthMm("StartX", out double sx) &&
                        TryGetInputLengthMm("StartY", out double sy) &&
                        TryGetInputLengthMm("EndX", out double ex) &&
                        TryGetInputLengthMm("EndY", out double ey))
                    {
                        Point2D newStart = new Point2D(sx, sy);
                        Point2D newEnd = new Point2D(ex, ey);

                        if (string.Equals(editedFieldKey, "Length", StringComparison.OrdinalIgnoreCase) &&
                            TryGetInputLengthMm("Length", out double fixedLen) && fixedLen > 1e-7)
                        {
                            newEnd = Point2D.Polar(line.Start, fixedLen, line.AngleDegrees);
                            newStart = line.Start;
                        }
                        else if (string.Equals(editedFieldKey, "Angle", StringComparison.OrdinalIgnoreCase) &&
                                 TryGetInputDouble("Angle", out double fixedAng))
                        {
                            newEnd = Point2D.Polar(line.Start, line.Length, fixedAng);
                            newStart = line.Start;
                        }
                        else if (editedFieldKey == null &&
                                 newStart.DistanceTo(line.Start) <= 1e-3 &&
                                 newEnd.DistanceTo(line.End) <= 1e-3 &&
                                 TryGetInputLengthMm("Length", out double altLen) && altLen > 1e-7 &&
                                 TryGetInputDouble("Angle", out double altAng) &&
                                 (Math.Abs(altLen - line.Length) > 1e-4 || Math.Abs(altAng - line.AngleDegrees) > 1e-3))
                        {
                            newEnd = Point2D.Polar(line.Start, altLen, altAng);
                            newStart = line.Start;
                        }

                        if (newStart.DistanceTo(newEnd) > 1e-7 &&
                            (newStart.DistanceTo(line.Start) > 1e-5 || newEnd.DistanceTo(line.End) > 1e-5))
                        {
                            line.Start = newStart;
                            line.End = newEnd;
                            hasChange = true;
                        }
                    }
                    break;

                case CadCircle circle:
                    if (TryGetInputLengthMm("CenterX", out double cx) &&
                        TryGetInputLengthMm("CenterY", out double cy))
                    {
                        Point2D newCenter = new Point2D(cx, cy);
                        double newRadius = circle.Radius;

                        if (string.Equals(editedFieldKey, "Diameter", StringComparison.OrdinalIgnoreCase))
                        {
                            if (TryGetInputLengthMm("Diameter", out double cd) && cd > 1e-7)
                                newRadius = cd * 0.5;
                        }
                        else if (string.Equals(editedFieldKey, "Radius", StringComparison.OrdinalIgnoreCase))
                        {
                            if (TryGetInputLengthMm("Radius", out double cr) && cr > 1e-7)
                                newRadius = cr;
                        }
                        else
                        {
                            if (TryGetInputLengthMm("Diameter", out double cd) && cd > 1e-7 && Math.Abs(cd - circle.Diameter) > 1e-3)
                                newRadius = cd * 0.5;
                            else if (TryGetInputLengthMm("Radius", out double cr) && cr > 1e-7)
                                newRadius = cr;
                        }

                        if (newRadius > 1e-7 &&
                            (newCenter.DistanceTo(circle.Center) > 1e-5 || Math.Abs(newRadius - circle.Radius) > 1e-5))
                        {
                            circle.Center = newCenter;
                            circle.Radius = newRadius;
                            hasChange = true;
                        }
                    }
                    break;

                case CadArc arc:
                    if (TryGetInputLengthMm("CenterX", out double acx) &&
                        TryGetInputLengthMm("CenterY", out double acy) &&
                        TryGetInputLengthMm("Radius", out double ar) && ar > 1e-7 &&
                        TryGetInputDouble("StartAngle", out double sa) &&
                        TryGetInputDouble("EndAngle", out double ea))
                    {
                        Point2D newCenter = new Point2D(acx, acy);
                        double normSa = GeometryMath.NormalizeAngleDegrees(sa);
                        double normEa = GeometryMath.NormalizeAngleDegrees(ea);

                        if (newCenter.DistanceTo(arc.Center) > 1e-5 ||
                            Math.Abs(ar - arc.Radius) > 1e-5 ||
                            Math.Abs(normSa - arc.StartAngle) > 1e-4 ||
                            Math.Abs(normEa - arc.EndAngle) > 1e-4)
                        {
                            arc.Center = newCenter;
                            arc.Radius = ar;
                            arc.StartAngle = normSa;
                            arc.EndAngle = normEa;
                            hasChange = true;
                        }
                    }
                    break;

                case CadPolyline poly:
                    if (poly.Vertices.Count > 0 &&
                        TryGetInputLengthMm("Vertex0X", out double v0x) &&
                        TryGetInputLengthMm("Vertex0Y", out double v0y))
                    {
                        Point2D oldV0 = poly.Vertices[0].Position;
                        double dx = v0x - oldV0.X;
                        double dy = v0y - oldV0.Y;
                        if (Math.Abs(dx) > 1e-5 || Math.Abs(dy) > 1e-5)
                        {
                            EntityTransformService.TranslateInPlace(poly, dx, dy);
                            hasChange = true;
                        }
                    }
                    break;

                case CadText txt:
                    if (TryGetInputLengthMm("PosX", out double tx) &&
                        TryGetInputLengthMm("PosY", out double ty) &&
                        TryGetInputLengthMm("Height", out double th) && th > 0.05 &&
                        TryGetInputDouble("LetterSpacing", out double ls) && ls >= 0.2 && ls <= 5.0 &&
                        TryGetInputDouble("Rotation", out double tr))
                    {
                        Point2D newPos = new Point2D(tx, ty);
                        if (newPos.DistanceTo(txt.Position) > 1e-5 ||
                            Math.Abs(th - txt.Height) > 1e-5 ||
                            Math.Abs(ls - txt.LetterSpacing) > 1e-4 ||
                            Math.Abs(tr - txt.Rotation) > 1e-4)
                        {
                            txt.Position = newPos;
                            txt.Height = th;
                            txt.LetterSpacing = ls;
                            txt.Rotation = tr;
                            hasChange = true;
                        }
                    }
                    break;

                case CadRasterImage img:
                    if (TryGetInputLengthMm("ImgWidth", out double iw) && iw > 0.1 &&
                        TryGetInputLengthMm("ImgHeight", out double ih) && ih > 0.1 &&
                        TryGetInputDouble("ImgOpacity", out double iop) &&
                        TryGetInputDouble("ImgRotation", out double irot) &&
                        TryGetInputLengthMm("ImgPosX", out double ipx) &&
                        TryGetInputLengthMm("ImgPosY", out double ipy))
                    {
                        double clampedOp = Math.Max(0.05, Math.Min(1.0, iop / 100.0));
                        Point2D newImgPos = new Point2D(ipx, ipy);
                        if (Math.Abs(iw - img.WidthMm) > 1e-3 ||
                            Math.Abs(ih - img.HeightMm) > 1e-3 ||
                            Math.Abs(clampedOp - img.Opacity) > 1e-4 ||
                            Math.Abs(irot - img.RotationDegrees) > 1e-4 ||
                            newImgPos.DistanceTo(img.Position) > 1e-4)
                        {
                            if (Math.Abs(iw - img.WidthMm) > 1e-3 && Math.Abs(ih - img.HeightMm) <= 1e-3 && img.WidthMm > 1e-4)
                            {
                                ih = img.HeightMm * (iw / img.WidthMm);
                            }
                            img.WidthMm = iw;
                            img.HeightMm = ih;
                            img.Opacity = clampedOp;
                            img.RotationDegrees = GeometryMath.NormalizeAngleDegrees(irot);
                            img.Position = newImgPos;
                            hasChange = true;
                        }
                    }
                    break;

                case CadDimension dim:
                    if (TryGetInputLengthMm("DimTextHeight", out double dth) && dth > 0.1 && Math.Abs(dth - dim.TextHeight) > 1e-4)
                    {
                        dim.TextHeight = dth;
                        DimensionTool.DefaultTextHeight = dth;
                        hasChange = true;
                    }
                    if (TryGetInputLengthMm("DimArrowSize", out double das) && das > 0.1 && Math.Abs(das - dim.ArrowSize) > 1e-4)
                    {
                        dim.ArrowSize = das;
                        DimensionTool.DefaultArrowSize = das;
                        hasChange = true;
                    }
                    if (TryGetInputDouble("DimLinearScale", out double dls) && dls > 1e-6 && Math.Abs(dls - dim.LinearScale) > 1e-6)
                    {
                        dim.LinearScale = dls;
                        DimensionTool.DefaultLinearScale = dls;
                        hasChange = true;
                    }
                    if (_propInputs.TryGetValue("DimSuffix", out TextBox tbSuf))
                    {
                        string suf = tbSuf.Text ?? string.Empty;
                        if (!string.Equals(suf, dim.Suffix ?? string.Empty, StringComparison.Ordinal))
                        {
                            dim.Suffix = suf;
                            DimensionTool.DefaultSuffix = suf;
                            hasChange = true;
                        }
                        ResetTypedTextFlag("DimSuffix");
                    }
                    if (_propInputs.TryGetValue("DimTextOverride", out TextBox tbOvr))
                    {
                        string ovr = tbOvr.Text ?? string.Empty;
                        if (string.Equals(ovr.Trim(), "AUTO", StringComparison.OrdinalIgnoreCase))
                            ovr = string.Empty;
                        if (!string.Equals(ovr, dim.TextOverride ?? string.Empty, StringComparison.Ordinal))
                        {
                            dim.TextOverride = ovr;
                            hasChange = true;
                        }
                        ResetTypedTextFlag("DimTextOverride");
                    }
                    if (hasChange)
                        SaveCurrentStateToActiveProfile();
                    break;
            }

            if (!hasChange)
            {
                SyncPropertyControlsFromEntity(orig);
                return;
            }

            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    "Özellik Düzenle",
                    () => CopyEntityStateInPlace(orig, afterState),
                    () => CopyEntityStateInPlace(orig, beforeState)));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }
            SyncPropertyControlsFromEntity(orig);
        }

        private static string Fmt3(double v) => v.ToString("F3", CultureInfo.InvariantCulture);
        private static string Fmt2(double v) => v.ToString("F2", CultureInfo.InvariantCulture);
        private static string FmtUnit(double mmVal, int mmDecimals = 3, int cmDecimals = 2)
            => WorkspaceUnitSystem.FormatFixed(mmVal, mmDecimals, cmDecimals);
        private static string FmtUnitWithSuffix(double mmVal, int mmDecimals = 3, int cmDecimals = 2)
            => WorkspaceUnitSystem.FormatWithUnit(mmVal, mmDecimals, cmDecimals);

        private static void SelectComboTag(ComboBox combo, string tagValue)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag as string, tagValue, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0)
                combo.SelectedIndex = 0;
        }

        private static void SelectComboColor(ComboBox combo, CadColor color)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is ComboBoxItem item && item.Tag is CadColor c && c.Equals(color))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0)
                combo.SelectedIndex = 0;
        }

        private void PropLayerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (!(PropLayerCombo.SelectedItem is ComboBoxItem item) || !(item.Tag is string newLayer))
                return;

            CommitPendingLiveTextEdit();
            var selected = GetFilteredSelectedEntities();
            if (selected.Count == 0) return;

            var oldLayers = selected.Select(s => s.Layer).ToList();
            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    "Katman Değiştir",
                    () => { foreach (var ent in selected) ent.Layer = newLayer; },
                    () => { for (int i = 0; i < selected.Count; i++) selected[i].Layer = oldLayers[i]; }));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }
            _renderer.InvalidateSceneCache();
            SkiaCanvas.InvalidateVisual();
            CanvasHost.Focus();
        }

        private void PropColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (!(PropColorCombo.SelectedItem is ComboBoxItem item) || !(item.Tag is CadColor newColor))
                return;

            CommitPendingLiveTextEdit();
            var selected = GetFilteredSelectedEntities();
            if (selected.Count == 0) return;

            var oldColors = selected.Select(s => s.Color).ToList();
            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    "Renk Değiştir",
                    () => { foreach (var ent in selected) ent.Color = newColor; },
                    () => { for (int i = 0; i < selected.Count; i++) selected[i].Color = oldColors[i]; }));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }
            _renderer.InvalidateSceneCache();
            SkiaCanvas.InvalidateVisual();
            CanvasHost.Focus();
        }

        private void PropLineTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            if (!(PropLineTypeCombo.SelectedItem is ComboBoxItem item) || !(item.Tag is string newLt))
                return;

            CommitPendingLiveTextEdit();
            var selected = GetFilteredSelectedEntities();
            if (selected.Count == 0) return;

            var oldLts = selected.Select(s => s.LineType).ToList();
            _isApplyingInlinePropertyEdit = true;
            try
            {
                _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                    "Çizgi Tipi Değiştir",
                    () => { foreach (var ent in selected) ent.LineType = newLt; },
                    () => { for (int i = 0; i < selected.Count; i++) selected[i].LineType = oldLts[i]; }));
            }
            finally
            {
                _isApplyingInlinePropertyEdit = false;
            }
            _renderer.InvalidateSceneCache();
            SkiaCanvas.InvalidateVisual();
            CanvasHost.Focus();
        }

        private void PropPolylineClosedCheck_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressPropertyEvents) return;
            var polys = GetFilteredSelectedEntities().OfType<CadPolyline>().ToList();
            if (polys.Count > 0)
            {
                bool targetClosed = PropPolylineClosedCheck.IsChecked == true;
                PropPolylineClosedCheck.IsThreeState = false;
                PropPolylineClosedCheck.IsChecked = targetClosed;

                var oldStates = polys.Select(p => p.IsClosed).ToList();
                if (polys.All(p => p.IsClosed == targetClosed))
                    return;

                _isApplyingInlinePropertyEdit = true;
                try
                {
                    _document.UndoRedo.ExecuteAction(new DelegateUndoAction(
                        "Polyline Kapat/Aç",
                        () =>
                        {
                            for (int i = 0; i < polys.Count; i++)
                            {
                                polys[i].IsClosed = targetClosed;
                                polys[i].InvalidateCache();
                            }
                        },
                        () =>
                        {
                            for (int i = 0; i < polys.Count; i++)
                            {
                                polys[i].IsClosed = oldStates[i];
                                polys[i].InvalidateCache();
                            }
                        }));
                }
                finally
                {
                    _isApplyingInlinePropertyEdit = false;
                }

                if (_panelBoundEntity is CadPolyline singlePoly)
                    SyncPropertyControlsFromEntity(singlePoly);
                else
                    RefreshPropertiesPanel(preserveTypeFilter: true);

                _renderer.InvalidateSceneCache();
                SkiaCanvas.InvalidateVisual();
                CanvasHost.Focus();
            }
        }

        #endregion
    }
}
