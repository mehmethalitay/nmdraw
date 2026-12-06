using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.Tools;
using WpfGeometry = System.Windows.Media.Geometry;

namespace NMDRAW.UI
{
    public partial class ShapeLibraryDialog : Window
    {
        private static readonly Dictionary<string, WpfGeometry> _previewCache =
            new Dictionary<string, WpfGeometry>(StringComparer.OrdinalIgnoreCase);

        private static readonly SolidColorBrush CardNormalBgBrush = CreateFrozenBrush(0x20, 0x23, 0x2B);
        private static readonly SolidColorBrush CardActiveBgBrush = CreateFrozenBrush(0x1E, 0x33, 0x4A);
        private static readonly SolidColorBrush CardNormalBorderBrush = CreateFrozenBrush(0x34, 0x39, 0x46);
        private static readonly SolidColorBrush CardActiveBorderBrush = CreateFrozenBrush(0xFA, 0xCC, 0x15);
        private static readonly SolidColorBrush CadIconStrokeBrush = CreateFrozenBrush(0x38, 0xBD, 0xF8);
        private static readonly SolidColorBrush EmojiIconStrokeBrush = CreateFrozenBrush(0xFA, 0xCC, 0x15);
        private static readonly SolidColorBrush EmojiIconFillBrush = CreateFrozenAlphaBrush(0x28, 0xFA, 0xCC, 0x15);
        private static readonly SolidColorBrush TitleTextBrush = CreateFrozenBrush(0xF3, 0xF4, 0xF6);

        private static string _lastPresetId = "heart_classic";
        private static string _lastCategory = "Tümü";
        private static double _lastWidthMm = 100.0;
        private static double _lastHeightMm = 92.0;
        private static double _lastRotationDeg = 0.0;
        private static bool _hasSavedSession;

        private readonly Dictionary<string, Border> _cardBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private Border _highlightedCard;
        private bool _suppressAspectSync;
        private bool _suppressFilterEvents;

        public ShapePresetDefinition SelectedPreset { get; private set; }
        public double SelectedWidthMm { get; private set; } = 100.0;
        public double SelectedHeightMm { get; private set; } = 100.0;
        public double SelectedRotationDeg { get; private set; }

        public ShapeLibraryDialog()
        {
            InitializeComponent();

            int total = ShapeLibraryService.AllPresets.Count;
            LblHeaderTitle.Text = string.Format(
                CultureInfo.InvariantCulture,
                "HAZIR ŞEKİL & EMOJİ KÜTÜPHANESİ ({0} KAPALI KONTUR ŞEKİL)",
                total);

            PopulateCategories();

            var initial = ShapeLibraryService.FindById(_lastPresetId);
            SelectPreset(initial, applyDefaultSize: !_hasSavedSession);

            if (_hasSavedSession)
            {
                _suppressAspectSync = true;
                TxtWidth.Text = _lastWidthMm.ToString("0.##", CultureInfo.InvariantCulture);
                TxtHeight.Text = _lastHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
                TxtRotation.Text = _lastRotationDeg.ToString("0.#", CultureInfo.InvariantCulture);
                _suppressAspectSync = false;
            }

            RebuildGallery();
            Loaded += (_, __) => TxtSearch.Focus();
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        private static SolidColorBrush CreateFrozenAlphaBrush(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        private void PopulateCategories()
        {
            _suppressFilterEvents = true;
            CmbCategory.Items.Clear();
            int selIdx = 0;
            var cats = ShapeLibraryService.Categories;
            for (int i = 0; i < cats.Count; i++)
            {
                string cat = cats[i];
                int count = string.Equals(cat, "Tümü", StringComparison.OrdinalIgnoreCase)
                    ? ShapeLibraryService.AllPresets.Count
                    : ShapeLibraryService.AllPresets.Count(p => string.Equals(p.Category, cat, StringComparison.OrdinalIgnoreCase));
                CmbCategory.Items.Add(new ComboBoxItem
                {
                    Content = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", cat, count),
                    Tag = cat
                });
                if (string.Equals(cat, _lastCategory, StringComparison.OrdinalIgnoreCase))
                    selIdx = i;
            }
            CmbCategory.SelectedIndex = selIdx;
            _suppressFilterEvents = false;
        }

        private void RebuildGallery()
        {
            if (GalleryWrapPanel == null) return;

            string cat = (CmbCategory.SelectedItem as ComboBoxItem)?.Tag as string ?? "Tümü";
            _lastCategory = cat;
            string query = TxtSearch?.Text ?? string.Empty;
            var filtered = ShapeLibraryService.Filter(cat, query);

            GalleryWrapPanel.Children.Clear();
            _cardBorders.Clear();
            _highlightedCard = null;

            for (int i = 0; i < filtered.Count; i++)
            {
                var preset = filtered[i];
                var card = CreateShapeCard(preset);
                _cardBorders[preset.Id] = card;
                GalleryWrapPanel.Children.Add(card);
            }

            if (LblCountBadge != null)
            {
                LblCountBadge.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} / {1} şekil gösteriliyor • Çift tıklayarak doğrudan yerleştirebilirsiniz",
                    filtered.Count,
                    ShapeLibraryService.AllPresets.Count);
            }

            if (SelectedPreset == null && filtered.Count > 0)
                SelectPreset(filtered[0], applyDefaultSize: true);
            else
                UpdateCardHighlight();
        }

        private Border CreateShapeCard(ShapePresetDefinition preset)
        {
            bool isEmoji = preset.EmojiCodepoint > 0;

            var border = new Border
            {
                Width = 114,
                Height = 98,
                Margin = new Thickness(3.5),
                Padding = new Thickness(5, 5, 5, 4),
                CornerRadius = new CornerRadius(4),
                Background = CardNormalBgBrush,
                BorderBrush = CardNormalBorderBrush,
                BorderThickness = new Thickness(1.2),
                Cursor = Cursors.Hand,
                ToolTip = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}\nKategori: {1}\nVarsayılan: {2:0.#} × {3:0.#} mm\n(Tek tık: Seç • Çift tık: Tuvale yerleştir)",
                    preset.Name,
                    preset.Category,
                    preset.DefaultWidthMm,
                    preset.DefaultHeightMm)
            };

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            var iconHost = new Grid
            {
                Width = 54,
                Height = 50,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 4)
            };

            var path = new Path
            {
                Data = GetOrCreatePreviewGeometry(preset, 46.0, 44.0),
                Stroke = isEmoji ? EmojiIconStrokeBrush : CadIconStrokeBrush,
                Fill = isEmoji ? EmojiIconFillBrush : null,
                StrokeThickness = isEmoji ? 1.25 : 1.55,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            iconHost.Children.Add(path);

            var title = new TextBlock
            {
                Text = preset.Name,
                Foreground = TitleTextBrush,
                FontSize = 10.0,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 28,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            stack.Children.Add(iconHost);
            stack.Children.Add(title);
            border.Child = stack;

            border.MouseLeftButtonDown += (s, e) =>
            {
                bool changed = SelectedPreset == null || !string.Equals(SelectedPreset.Id, preset.Id, StringComparison.OrdinalIgnoreCase);
                SelectPreset(preset, applyDefaultSize: changed);
                if (e.ClickCount >= 2)
                {
                    ConfirmAndClose();
                    e.Handled = true;
                }
            };

            return border;
        }

        private static WpfGeometry GetOrCreatePreviewGeometry(ShapePresetDefinition preset, double boxW, double boxH)
        {
            if (_previewCache.TryGetValue(preset.Id, out WpfGeometry cached))
                return cached;

            WpfGeometry created = preset.EmojiCodepoint > 0
                ? BuildFastEmojiPreviewGeometry(preset.EmojiCodepoint, boxW, boxH)
                : BuildCadEntityPreviewGeometry(preset, boxW, boxH);

            _previewCache[preset.Id] = created;
            return created;
        }

        private static WpfGeometry BuildFastEmojiPreviewGeometry(int codepoint, double boxW, double boxH)
        {
            if (!EmojiGlyphContourProvider.TryGetRawGlyphGeometry(codepoint, out WpfGeometry raw) || raw.Bounds.IsEmpty)
                return WpfGeometry.Empty;

            Rect b = raw.Bounds;
            if (b.Width < 1e-4 || b.Height < 1e-4)
                return WpfGeometry.Empty;

            double scale = Math.Min(boxW / b.Width, boxH / b.Height);
            double cx = b.Left + b.Width * 0.5;
            double cy = b.Top + b.Height * 0.5;

            var tg = new TransformGroup();
            tg.Children.Add(new TranslateTransform(-cx, -cy));
            tg.Children.Add(new ScaleTransform(scale, scale));
            tg.Children.Add(new TranslateTransform(boxW * 0.5, boxH * 0.5));
            tg.Freeze();

            WpfGeometry clone = raw.Clone();
            clone.Transform = tg;
            if (clone.CanFreeze) clone.Freeze();
            return clone;
        }

        private static WpfGeometry BuildCadEntityPreviewGeometry(ShapePresetDefinition preset, double boxW, double boxH)
        {
            var entities = preset.BuildEntities(Point2D.Zero, preset.DefaultWidthMm, preset.DefaultHeightMm, 0.0);
            var bounds = BoundingBox2D.Empty;
            foreach (var ent in entities)
                bounds.Include(ent.GetBounds());

            var sg = new StreamGeometry();
            if (bounds.IsEmpty || bounds.Width < 1e-6 || bounds.Height < 1e-6)
            {
                sg.Freeze();
                return sg;
            }

            double scale = Math.Min(boxW / bounds.Width, boxH / bounds.Height);
            Point2D c = bounds.Center;
            double ox = boxW * 0.5;
            double oy = boxH * 0.5;

            Point ToUi(Point2D p) => new Point(ox + (p.X - c.X) * scale, oy - (p.Y - c.Y) * scale);

            using (var ctx = sg.Open())
            {
                foreach (var ent in entities)
                {
                    if (ent is CadCircle cir)
                    {
                        const int steps = 36;
                        for (int i = 0; i < steps; i++)
                        {
                            double a = 2.0 * Math.PI * i / steps;
                            Point pt = ToUi(new Point2D(cir.Center.X + cir.Radius * Math.Cos(a), cir.Center.Y + cir.Radius * Math.Sin(a)));
                            if (i == 0) ctx.BeginFigure(pt, false, true);
                            else ctx.LineTo(pt, true, true);
                        }
                    }
                    else if (ent is CadPolyline pl && pl.Vertices.Count >= 2)
                    {
                        int segs = pl.SegmentCount;
                        bool started = false;
                        for (int i = 0; i < segs; i++)
                        {
                            pl.GetSegment(i, out Point2D p1, out Point2D p2, out double bulge);
                            if (!started)
                            {
                                ctx.BeginFigure(ToUi(p1), false, pl.IsClosed);
                                started = true;
                            }

                            if (Math.Abs(bulge) > 1e-6 &&
                                GeometryMath.TryBulgeToArc(p1, p2, bulge, out Point2D ac, out double ar, out double sDeg, out double eDeg))
                            {
                                double a1 = ac.AngleToDegrees(p1);
                                double sweepSigned = bulge > 0
                                    ? GeometryMath.GetSweepDegreesCCW(sDeg, eDeg)
                                    : -GeometryMath.GetSweepDegreesCCW(sDeg, eDeg);
                                int sub = Math.Max(4, (int)Math.Ceiling(Math.Abs(sweepSigned) / 14.0));
                                for (int k = 1; k <= sub; k++)
                                {
                                    Point2D mp = Point2D.Polar(ac, ar, a1 + sweepSigned * k / sub);
                                    ctx.LineTo(ToUi(mp), true, true);
                                }
                            }
                            else
                            {
                                ctx.LineTo(ToUi(p2), true, true);
                            }
                        }
                    }
                }
            }

            sg.Freeze();
            return sg;
        }

        private void SelectPreset(ShapePresetDefinition preset, bool applyDefaultSize)
        {
            if (preset == null) return;
            SelectedPreset = preset;

            if (LblSelectedShape != null)
                LblSelectedShape.Text = "Seçili: " + preset.Name;

            if (applyDefaultSize && TxtWidth != null && TxtHeight != null)
            {
                _suppressAspectSync = true;
                TxtWidth.Text = preset.DefaultWidthMm.ToString("0.##", CultureInfo.InvariantCulture);
                TxtHeight.Text = preset.DefaultHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
                _suppressAspectSync = false;
            }

            UpdateCardHighlight();
        }

        private void UpdateCardHighlight()
        {
            if (_highlightedCard != null)
            {
                _highlightedCard.Background = CardNormalBgBrush;
                _highlightedCard.BorderBrush = CardNormalBorderBrush;
                _highlightedCard.BorderThickness = new Thickness(1.2);
                _highlightedCard = null;
            }

            if (SelectedPreset != null && _cardBorders.TryGetValue(SelectedPreset.Id, out Border target))
            {
                target.Background = CardActiveBgBrush;
                target.BorderBrush = CardActiveBorderBrush;
                target.BorderThickness = new Thickness(2.0);
                _highlightedCard = target;
            }
        }

        private void CmbCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilterEvents) return;
            RebuildGallery();
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressFilterEvents) return;
            RebuildGallery();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            _suppressFilterEvents = true;
            TxtSearch.Text = string.Empty;
            CmbCategory.SelectedIndex = 0;
            _suppressFilterEvents = false;
            RebuildGallery();
        }

        private void BtnCustomEmoji_Click(object sender, RoutedEventArgs e)
        {
            string raw = (TxtCustomEmoji?.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(raw))
            {
                MessageBox.Show(this, "Lütfen önce kutuya bir emoji veya sembol yazın (Windows + Nokta [.] tuşuyla emoji klavyesini açabilirsiniz).", "Özel Emoji", MessageBoxButton.OK, MessageBoxImage.Information);
                TxtCustomEmoji?.Focus();
                return;
            }

            var custom = ShapeLibraryService.CreateCustomEmojiPreset(raw);
            if (custom == null)
            {
                MessageBox.Show(this, "Bu karakter için geçerli vektör kontur bulunamadı.", "Özel Emoji", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SelectPreset(custom, applyDefaultSize: true);
            ConfirmAndClose();
        }

        private void TxtWidth_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressAspectSync || ChkKeepAspect?.IsChecked != true || SelectedPreset == null)
                return;

            if (TryParseMmOrCm(TxtWidth.Text, out double w) && w > 0.1)
            {
                double h = w / Math.Max(0.05, SelectedPreset.DefaultAspectRatio);
                _suppressAspectSync = true;
                TxtHeight.Text = h.ToString("0.##", CultureInfo.InvariantCulture);
                _suppressAspectSync = false;
            }
        }

        private void TxtHeight_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressAspectSync || ChkKeepAspect?.IsChecked != true || SelectedPreset == null)
                return;

            if (TryParseMmOrCm(TxtHeight.Text, out double h) && h > 0.1)
            {
                double w = h * Math.Max(0.05, SelectedPreset.DefaultAspectRatio);
                _suppressAspectSync = true;
                TxtWidth.Text = w.ToString("0.##", CultureInfo.InvariantCulture);
                _suppressAspectSync = false;
            }
        }

        private static bool TryParseMmOrCm(string raw, out double valueMm)
        {
            valueMm = 0.0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            double mul = 1.0;
            if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase))
            {
                mul = 10.0;
                s = s.Substring(0, s.Length - 2).Trim();
            }
            else if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 2).Trim();
            }

            if (CommandInputParser.TryParseDouble(s, out double v) && v > 0.05 && v <= 500000.0)
            {
                valueMm = v * mul;
                return true;
            }
            return false;
        }

        private void ConfirmAndClose()
        {
            if (SelectedPreset == null)
                SelectedPreset = ShapeLibraryService.AllPresets[0];

            SelectedWidthMm = TryParseMmOrCm(TxtWidth.Text, out double w) ? w : SelectedPreset.DefaultWidthMm;
            SelectedHeightMm = TryParseMmOrCm(TxtHeight.Text, out double h) ? h : SelectedPreset.DefaultHeightMm;
            SelectedRotationDeg = CommandInputParser.TryParseDouble(TxtRotation.Text, out double rot) ? rot : 0.0;

            if (!SelectedPreset.Id.StartsWith("custom_emoji_", StringComparison.OrdinalIgnoreCase))
                _lastPresetId = SelectedPreset.Id;
            _lastWidthMm = SelectedWidthMm;
            _lastHeightMm = SelectedHeightMm;
            _lastRotationDeg = SelectedRotationDeg;
            _hasSavedSession = true;

            DialogResult = true;
            Close();
        }

        private void BtnConfirmPlace_Click(object sender, RoutedEventArgs e) => ConfirmAndClose();

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && ReferenceEquals(Keyboard.FocusedElement, TxtCustomEmoji))
            {
                BtnCustomEmoji_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is Button))
            {
                ConfirmAndClose();
                e.Handled = true;
            }
        }
    }
}
