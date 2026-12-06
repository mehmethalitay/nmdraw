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

        public bool ApplyToExistingDimensions => ChkApplyToExistingDims.IsChecked == true;

        public ProfileSettingsDialog(UserProfileService profileService, IReadOnlyList<string> systemFonts)
        {
            InitializeComponent();
            _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
            _fontNames = systemFonts ?? new[] { "Arial", "Calibri", "Consolas", "Segoe UI", "Tahoma" };

            CmbDefaultFont.ItemsSource = _fontNames;
            RefreshProfileComboAndLoadActive();
        }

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

        private void LoadFieldsFromProfile(UserProfile p)
        {
            if (p == null) return;
            _suppressUiEvents = true;

            TxtProfileName.Text = p.Name;
            TxtDimTextHeight.Text = p.DimTextHeight.ToString("0.###", CultureInfo.InvariantCulture);
            TxtDimArrowSize.Text = p.DimArrowSize.ToString("0.###", CultureInfo.InvariantCulture);
            CmbDimPrecision.SelectedIndex = Math.Max(0, Math.Min(3, p.DimPrecision));

            TxtDimLinearScale.Text = p.DimLinearScale.ToString("0.####", CultureInfo.InvariantCulture);
            if (Math.Abs(p.DimLinearScale - 1.0) <= 1e-5) CmbDimUnitPreset.SelectedIndex = 0;
            else if (Math.Abs(p.DimLinearScale - 0.1) <= 1e-5) CmbDimUnitPreset.SelectedIndex = 1;
            else if (Math.Abs(p.DimLinearScale - 0.001) <= 1e-6) CmbDimUnitPreset.SelectedIndex = 2;
            else CmbDimUnitPreset.SelectedIndex = 3;

            TxtDimSuffix.Text = p.DimSuffix ?? string.Empty;

            // Fillet & Dizilim (NEST) varsayılanları
            TxtDefaultFillet.Text = p.FilletRadius.ToString("0.###", CultureInfo.InvariantCulture);
            TxtNestWidth.Text = p.NestSheetWidth.ToString("0.##", CultureInfo.InvariantCulture);
            TxtNestHeight.Text = p.NestSheetHeight.ToString("0.##", CultureInfo.InvariantCulture);
            TxtNestSpacing.Text = p.NestPartSpacing.ToString("0.###", CultureInfo.InvariantCulture);
            TxtNestMargin.Text = p.NestEdgeMargin.ToString("0.###", CultureInfo.InvariantCulture);
            CmbNestRotation.SelectedIndex = Math.Max(0, Math.Min(2, p.NestRotationMode));
            ChkNestBorder.IsChecked = p.NestCreateBorder;

            // Yazı ve Diğer Araçlar
            TxtDefaultTextHeight.Text = p.TextHeight.ToString("0.###", CultureInfo.InvariantCulture);
            string matchedFont = _fontNames.FirstOrDefault(f => string.Equals(f, p.TextFontFamily, StringComparison.OrdinalIgnoreCase))
                                 ?? _fontNames.FirstOrDefault();
            CmbDefaultFont.SelectedItem = matchedFont;

            TxtDefaultOffset.Text = p.OffsetDistance.ToString("0.###", CultureInfo.InvariantCulture);
            TxtDefaultMhaLen.Text = p.MhaLength.ToString("0.###", CultureInfo.InvariantCulture);
            TxtDefaultMhaGap.Text = p.MhaGap.ToString("0.####", CultureInfo.InvariantCulture);
            ChkScalePreferCm.IsChecked = p.ScalePreferCm;

            _suppressUiEvents = false;
            UpdateLiveSamplePreview();
        }

        private bool TryReadFieldsIntoProfile(UserProfile target)
        {
            if (target == null) return false;

            string newName = (TxtProfileName.Text ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(newName))
                target.Name = newName;

            if (CommandInputParser.TryParseDouble(TxtDimTextHeight.Text, out double dth) && dth >= 0.2 && dth <= 10000.0)
                target.DimTextHeight = dth;

            if (CommandInputParser.TryParseDouble(TxtDimArrowSize.Text, out double das) && das >= 0.2 && das <= 10000.0)
                target.DimArrowSize = das;

            target.DimPrecision = Math.Max(0, Math.Min(3, CmbDimPrecision.SelectedIndex));

            if (CommandInputParser.TryParseDouble(TxtDimLinearScale.Text, out double dls) && dls > 1e-6 && dls <= 1000.0)
                target.DimLinearScale = dls;

            target.DimSuffix = TxtDimSuffix.Text ?? string.Empty;

            if (CommandInputParser.TryParseDouble(TxtDefaultFillet.Text, out double fil) && fil >= 0.0 && fil <= 100000.0)
                target.FilletRadius = fil;

            if (CommandInputParser.TryParseDouble(TxtNestWidth.Text, out double nw) && nw >= 1.0 && nw <= 500000.0)
                target.NestSheetWidth = nw;

            if (CommandInputParser.TryParseDouble(TxtNestHeight.Text, out double nh) && nh >= 1.0 && nh <= 500000.0)
                target.NestSheetHeight = nh;

            if (CommandInputParser.TryParseDouble(TxtNestSpacing.Text, out double ns) && ns >= 0.0 && ns <= 10000.0)
                target.NestPartSpacing = ns;

            if (CommandInputParser.TryParseDouble(TxtNestMargin.Text, out double nm) && nm >= 0.0 && nm <= 10000.0)
                target.NestEdgeMargin = nm;

            target.NestRotationMode = Math.Max(0, Math.Min(2, CmbNestRotation.SelectedIndex));
            target.NestCreateBorder = ChkNestBorder.IsChecked == true;

            if (CommandInputParser.TryParseDouble(TxtDefaultTextHeight.Text, out double th) && th >= 0.2 && th <= 10000.0)
                target.TextHeight = th;

            if (CmbDefaultFont.SelectedItem is string ff && !string.IsNullOrWhiteSpace(ff))
                target.TextFontFamily = ff;

            if (CommandInputParser.TryParseDouble(TxtDefaultOffset.Text, out double off) && off > 1e-5 && off <= 100000.0)
                target.OffsetDistance = off;

            if (CommandInputParser.TryParseDouble(TxtDefaultMhaLen.Text, out double mLen) && mLen >= 0.05 && mLen <= 100000.0)
                target.MhaLength = mLen;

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
            LblDimLiveSample.Text = "Örnek (1400 mm çizgi) → " + formatted;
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
                if (tag == "0.1" && string.IsNullOrEmpty(TxtDimSuffix.Text))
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
