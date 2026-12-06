using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NMDRAW.IO;
using NMDRAW.Tools;

namespace NMDRAW.UI
{
    public partial class ProfileSettingsDialog : Window
    {
        private readonly UserProfileService _profileService;
        private readonly IReadOnlyList<string> _fontNames;
        private bool _suppressUiEvents;
        private bool _currentDialogIsCm;

        public bool ApplyToExistingDimensions => ChkApplyToExistingDims.IsChecked == true;

        public ProfileSettingsDialog(UserProfileService profileService, IReadOnlyList<string> systemFonts)
        {
            InitializeComponent();
            _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
            _fontNames = systemFonts ?? new[] { "Arial", "Calibri", "Consolas", "Segoe UI", "Tahoma" };

            CmbDefaultFont.ItemsSource = _fontNames;
            RefreshProfileComboAndLoadActive();
        }

        private double DialogToMmFactor => _currentDialogIsCm ? 10.0 : 1.0;
        private double DialogFromMmFactor => _currentDialogIsCm ? 0.1 : 1.0;
        private string DialogUnitSuffix => _currentDialogIsCm ? "cm" : "mm";

        private void RefreshProfileComboAndLoadActive()
        {
            _suppressUiEvents = true;
            CmbProfiles.Items.Clear();
            int selIdx = 0;
            for (int i = 0; i < _profileService.Profiles.Count; i++)
            {
                var p = _profileService.Profiles[i];
                CmbProfiles.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
                if (ReferenceEquals(p, _profileService.ActiveProfile) ||
                    string.Equals(p.Name, _profileService.ActiveProfile?.Name, StringComparison.OrdinalIgnoreCase))
                {
                    selIdx = i;
                }
            }
            if (CmbProfiles.Items.Count > 0)
                CmbProfiles.SelectedIndex = selIdx;

            BtnDeleteProfile.IsEnabled = _profileService.Profiles.Count > 1;
            _suppressUiEvents = false;

            LoadFieldsFromProfile(_profileService.ActiveProfile);
        }

        private void UpdateDialogUnitLabels()
        {
            string u = DialogUnitSuffix;
            LblDimTextHeight.Text = "Yazı Boyutu (" + u + "):";
            LblDimArrowSize.Text = "Ok Boyutu (" + u + "):";
            LblFilletRadius.Text = "Fillet Yarıçapı R (" + u + "):";
            LblNestSize.Text = "Alan En × Boy (" + u + "):";
            LblNestSpacing.Text = "Parça Arası Boşluk (" + u + "):";
            LblNestSideMargin.Text = "Yan Pay Sol / Sağ (" + u + "):";
            LblNestVertMargin.Text = "Alt / Üst Pay (" + u + "):";
            LblDefaultTextHeight.Text = "Yazı Yüksekliği (" + u + "):";
            LblDefaultOffset.Text = "Offset Mesafesi (" + u + "):";
            LblDefaultMhaLen.Text = "MHA Köprü Boyu (" + u + "):";
        }

        private void LoadFieldsFromProfile(UserProfile p)
        {
            if (p == null) return;
            _suppressUiEvents = true;

            _currentDialogIsCm = string.Equals(p.WorkspaceUnit, "cm", StringComparison.OrdinalIgnoreCase);
            CmbWorkspaceUnit.SelectedIndex = _currentDialogIsCm ? 1 : 0;
            UpdateDialogUnitLabels();

            double f = DialogFromMmFactor;

            TxtProfileName.Text = p.Name;
            TxtDimTextHeight.Text = (p.DimTextHeight * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtDimArrowSize.Text = (p.DimArrowSize * f).ToString("0.####", CultureInfo.InvariantCulture);
            CmbDimPrecision.SelectedIndex = Math.Max(0, Math.Min(3, p.DimPrecision));

            TxtDimLinearScale.Text = p.DimLinearScale.ToString("0.####", CultureInfo.InvariantCulture);
            if (Math.Abs(p.DimLinearScale - 1.0) <= 1e-5) CmbDimUnitPreset.SelectedIndex = 0;
            else if (Math.Abs(p.DimLinearScale - 0.1) <= 1e-5) CmbDimUnitPreset.SelectedIndex = 1;
            else if (Math.Abs(p.DimLinearScale - 0.001) <= 1e-6) CmbDimUnitPreset.SelectedIndex = 2;
            else CmbDimUnitPreset.SelectedIndex = 3;

            TxtDimSuffix.Text = p.DimSuffix ?? string.Empty;

            TxtDefaultFillet.Text = (p.FilletRadius * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtNestWidth.Text = (p.NestSheetWidth * f).ToString("0.###", CultureInfo.InvariantCulture);
            TxtNestHeight.Text = (p.NestSheetHeight * f).ToString("0.###", CultureInfo.InvariantCulture);
            TxtNestSpacing.Text = (p.NestPartSpacing * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtNestMarginLeft.Text = (p.NestMarginLeft * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtNestMarginRight.Text = (p.NestMarginRight * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtNestMarginBottom.Text = (p.NestMarginBottom * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtNestMarginTop.Text = (p.NestMarginTop * f).ToString("0.####", CultureInfo.InvariantCulture);
            CmbNestMethod.SelectedIndex = Math.Max(0, Math.Min(8, p.NestLayoutMethod));
            CmbNestRotation.SelectedIndex = Math.Max(0, Math.Min(2, p.NestRotationMode));
            CmbNestAlign.SelectedIndex = Math.Max(0, Math.Min(2, p.NestAlignment));
            ChkNestFillGaps.IsChecked = p.NestFillResidualGaps;
            ChkNestBorder.IsChecked = p.NestCreateBorder;

            TxtDefaultTextHeight.Text = (p.TextHeight * f).ToString("0.####", CultureInfo.InvariantCulture);
            string matchedFont = _fontNames.FirstOrDefault(f => string.Equals(f, p.TextFontFamily, StringComparison.OrdinalIgnoreCase))
                                 ?? _fontNames.FirstOrDefault();
            CmbDefaultFont.SelectedItem = matchedFont;

            TxtDefaultOffset.Text = (p.OffsetDistance * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtDefaultMhaLen.Text = (p.MhaLength * f).ToString("0.####", CultureInfo.InvariantCulture);
            TxtDefaultMhaGap.Text = p.MhaGap.ToString("0.####", CultureInfo.InvariantCulture); // MHA kanal aralığı daima 0.001 mm standardındadır
            ChkScalePreferCm.IsChecked = p.ScalePreferCm;

            _suppressUiEvents = false;
            UpdateLiveSamplePreview();
        }

        private void CmbWorkspaceUnit_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            bool nextIsCm = CmbWorkspaceUnit.SelectedIndex == 1;
            if (nextIsCm == _currentDialogIsCm) return;

            // Mevcut alanlardaki değerleri önceki birimden mm'ye alıp yeni birime dönüştür
            double oldToMm = DialogToMmFactor;
            _currentDialogIsCm = nextIsCm;
            double newFromMm = DialogFromMmFactor;

            _suppressUiEvents = true;
            UpdateDialogUnitLabels();
            ConvertTextBoxUnit(TxtDimTextHeight, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtDimArrowSize, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtDefaultFillet, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestWidth, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestHeight, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestSpacing, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestMarginLeft, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestMarginRight, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestMarginBottom, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtNestMarginTop, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtDefaultTextHeight, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtDefaultOffset, oldToMm * newFromMm);
            ConvertTextBoxUnit(TxtDefaultMhaLen, oldToMm * newFromMm);

            // Dimension gösterimini ve SC/SCX varsayılanını da yeni çalışma birimiyle eşle
            if (nextIsCm)
            {
                CmbDimUnitPreset.SelectedIndex = 1;
                TxtDimLinearScale.Text = "0.1";
                if (string.IsNullOrEmpty(TxtDimSuffix.Text) || TxtDimSuffix.Text == " mm")
                    TxtDimSuffix.Text = " cm";
                ChkScalePreferCm.IsChecked = true;
            }
            else
            {
                CmbDimUnitPreset.SelectedIndex = 0;
                TxtDimLinearScale.Text = "1.0";
                if (TxtDimSuffix.Text == " cm")
                    TxtDimSuffix.Text = string.Empty;
                ChkScalePreferCm.IsChecked = false;
            }
            _suppressUiEvents = false;

            UpdateLiveSamplePreview();
            LblStatusHint.Text = nextIsCm
                ? "Çalışma alanı birimi 'Santimetre (cm)' seçildi — kaydettiğinizde tüm girişler cm olarak çalışır."
                : "Çalışma alanı birimi 'Milimetre (mm)' seçildi — kaydettiğinizde tüm girişler mm olarak çalışır.";
        }

        private static void ConvertTextBoxUnit(TextBox tb, double factor)
        {
            if (tb == null) return;
            if (CommandInputParser.TryParseDouble(tb.Text, out double v))
                tb.Text = (v * factor).ToString("0.####", CultureInfo.InvariantCulture);
        }

        private bool TryReadFieldsIntoProfile(UserProfile target)
        {
            if (target == null) return false;

            string newName = (TxtProfileName.Text ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(newName))
                target.Name = newName;

            target.WorkspaceUnit = _currentDialogIsCm ? "cm" : "mm";
            double toMm = DialogToMmFactor;

            if (CommandInputParser.TryParseDouble(TxtDimTextHeight.Text, out double dth) && dth * toMm >= 0.2 && dth * toMm <= 100000.0)
                target.DimTextHeight = dth * toMm;

            if (CommandInputParser.TryParseDouble(TxtDimArrowSize.Text, out double das) && das * toMm >= 0.2 && das * toMm <= 100000.0)
                target.DimArrowSize = das * toMm;

            target.DimPrecision = Math.Max(0, Math.Min(3, CmbDimPrecision.SelectedIndex));

            if (CommandInputParser.TryParseDouble(TxtDimLinearScale.Text, out double dls) && dls > 1e-6 && dls <= 1000.0)
                target.DimLinearScale = dls;

            target.DimSuffix = TxtDimSuffix.Text ?? string.Empty;

            if (CommandInputParser.TryParseDouble(TxtDefaultFillet.Text, out double fil) && fil >= 0.0 && fil * toMm <= 500000.0)
                target.FilletRadius = fil * toMm;

            if (CommandInputParser.TryParseDouble(TxtNestWidth.Text, out double nw) && nw * toMm >= 0.5 && nw * toMm <= 5000000.0)
                target.NestSheetWidth = nw * toMm;

            if (CommandInputParser.TryParseDouble(TxtNestHeight.Text, out double nh) && nh * toMm >= 0.5 && nh * toMm <= 5000000.0)
                target.NestSheetHeight = nh * toMm;

            if (CommandInputParser.TryParseDouble(TxtNestSpacing.Text, out double ns) && ns >= 0.0 && ns * toMm <= 100000.0)
                target.NestPartSpacing = ns * toMm;

            if (CommandInputParser.TryParseDouble(TxtNestMarginLeft.Text, out double nml) && nml >= 0.0 && nml * toMm <= 100000.0)
                target.NestMarginLeft = nml * toMm;
            if (CommandInputParser.TryParseDouble(TxtNestMarginRight.Text, out double nmr) && nmr >= 0.0 && nmr * toMm <= 100000.0)
                target.NestMarginRight = nmr * toMm;
            if (CommandInputParser.TryParseDouble(TxtNestMarginBottom.Text, out double nmb) && nmb >= 0.0 && nmb * toMm <= 100000.0)
                target.NestMarginBottom = nmb * toMm;
            if (CommandInputParser.TryParseDouble(TxtNestMarginTop.Text, out double nmt) && nmt >= 0.0 && nmt * toMm <= 100000.0)
                target.NestMarginTop = nmt * toMm;
            target.NestEdgeMargin = target.NestMarginLeft;

            target.NestLayoutMethod = Math.Max(0, Math.Min(8, CmbNestMethod.SelectedIndex));
            target.NestRotationMode = Math.Max(0, Math.Min(2, CmbNestRotation.SelectedIndex));
            target.NestAlignment = Math.Max(0, Math.Min(2, CmbNestAlign.SelectedIndex));
            target.NestFillResidualGaps = ChkNestFillGaps.IsChecked == true;
            target.NestCreateBorder = ChkNestBorder.IsChecked == true;

            if (CommandInputParser.TryParseDouble(TxtDefaultTextHeight.Text, out double th) && th * toMm >= 0.2 && th * toMm <= 100000.0)
                target.TextHeight = th * toMm;

            if (CmbDefaultFont.SelectedItem is string ff && !string.IsNullOrWhiteSpace(ff))
                target.TextFontFamily = ff;

            if (CommandInputParser.TryParseDouble(TxtDefaultOffset.Text, out double off) && off > 1e-5 && off * toMm <= 500000.0)
                target.OffsetDistance = off * toMm;

            if (CommandInputParser.TryParseDouble(TxtDefaultMhaLen.Text, out double mLen) && mLen * toMm >= 0.05 && mLen * toMm <= 500000.0)
                target.MhaLength = mLen * toMm;

            if (CommandInputParser.TryParseDouble(TxtDefaultMhaGap.Text, out double mGap) && mGap >= 0.0001 && mGap <= 5000.0)
                target.MhaGap = mGap;

            target.ScalePreferCm = ChkScalePreferCm.IsChecked == true;
            return true;
        }

        private void UpdateLiveSamplePreview()
        {
            if (LblDimLiveSample == null) return;

            double scale = CommandInputParser.TryParseDouble(TxtDimLinearScale?.Text, out double s) && s > 1e-6 ? s : 1.0;
            int prec = Math.Max(0, Math.Min(3, CmbDimPrecision?.SelectedIndex ?? 2));
            string suf = TxtDimSuffix?.Text ?? string.Empty;

            double sampleVal = 1400.0 * scale;
            string formatted = sampleVal.ToString("F" + prec.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + suf;
            LblDimLiveSample.Text = _currentDialogIsCm
                ? ("Örnek (140 cm çizgi) → " + formatted)
                : ("Örnek (1400 mm çizgi) → " + formatted);
        }

        private void CmbProfiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (CmbProfiles.SelectedItem is ComboBoxItem item && item.Tag is string name)
            {
                _profileService.SwitchActiveProfile(name);
                LoadFieldsFromProfile(_profileService.ActiveProfile);
                LblStatusHint.Text = "Aktif profil değiştirildi: " + name;
            }
        }

        private void CmbDimUnitPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (CmbDimUnitPreset.SelectedItem is ComboBoxItem item && item.Tag is string tag && tag != "custom")
            {
                _suppressUiEvents = true;
                TxtDimLinearScale.Text = tag;
                if (tag == "0.1" && (string.IsNullOrEmpty(TxtDimSuffix.Text) || TxtDimSuffix.Text == " mm"))
                    TxtDimSuffix.Text = " cm";
                else if (tag == "1.0" && TxtDimSuffix.Text == " cm")
                    TxtDimSuffix.Text = string.Empty;
                _suppressUiEvents = false;
                UpdateLiveSamplePreview();
            }
        }

        private void DimPreviewField_Changed(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            UpdateLiveSamplePreview();
        }

        private void DimPreviewCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            UpdateLiveSamplePreview();
        }

        private void BtnSaveAsNewProfile_Click(object sender, RoutedEventArgs e)
        {
            string targetName = (TxtProfileName.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(targetName))
                targetName = "Özel Profil " + (_profileService.Profiles.Count + 1).ToString(CultureInfo.InvariantCulture);

            var clone = (_profileService.ActiveProfile ?? UserProfile.CreateDefaultMillimeter()).Clone(targetName);
            TryReadFieldsIntoProfile(clone);
            clone.Name = targetName;
            _profileService.CreateOrUpdateProfile(targetName, clone);
            RefreshProfileComboAndLoadActive();
            LblStatusHint.Text = "Yeni profil kaydedildi ve aktif edildi: " + targetName;
        }

        private void BtnDeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            if (_profileService.Profiles.Count <= 1 || _profileService.ActiveProfile == null)
                return;

            string delName = _profileService.ActiveProfile.Name;
            if (_profileService.DeleteProfile(delName))
            {
                RefreshProfileComboAndLoadActive();
                LblStatusHint.Text = "Profil silindi: " + delName;
            }
        }

        private void BtnSaveAndApply_Click(object sender, RoutedEventArgs e)
        {
            var active = _profileService.ActiveProfile ?? UserProfile.CreateDefaultMillimeter();
            TryReadFieldsIntoProfile(active);
            UserProfileService.ApplyProfileToStaticTools(active);
            _profileService.Save();
            DialogResult = true;
            Close();
        }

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
        }
    }
}
