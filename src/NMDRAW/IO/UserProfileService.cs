using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NMDRAW.Core;
using NMDRAW.Geometry;
using NMDRAW.Tools.Draw;
using NMDRAW.Tools.Modify;

namespace NMDRAW.IO
{
    public sealed class UserProfile
    {
        public string Name { get; set; } = "Standart (mm)";

        // Çalışma Alanı Birimi ("mm" veya "cm") — ekrandaki tüm veri giriş ve gösterimlerini belirler
        public string WorkspaceUnit { get; set; } = "mm";

        // Dimension (Ölçülendirme) Varsayılan Stili
        public double DimTextHeight { get; set; } = 6.0;
        public double DimArrowSize { get; set; } = 3.5;
        public int DimPrecision { get; set; } = 2;
        public double DimLinearScale { get; set; } = 1.0;
        public string DimSuffix { get; set; } = string.Empty;

        // Yazı ve Çizim Araçları Varsayılanları
        public double TextHeight { get; set; } = 12.0;
        public string TextFontFamily { get; set; } = "Arial";
        public double OffsetDistance { get; set; } = 10.0;
        public double FilletRadius { get; set; } = 0.0;
        public double MhaLength { get; set; } = 45.0;
        public double MhaGap { get; set; } = 0.001;
        public bool MhaVertical { get; set; } = true;
        public bool ScalePreferCm { get; set; } = false;

        // Dizilim (NEST) Varsayılan Ayarları
        public double NestSheetWidth { get; set; } = 1000.0;
        public double NestSheetHeight { get; set; } = 500.0;
        public double NestPartSpacing { get; set; } = 2.0;
        public double NestEdgeMargin { get; set; } = 5.0;
        public double NestMarginLeft { get; set; } = 5.0;
        public double NestMarginRight { get; set; } = 5.0;
        public double NestMarginBottom { get; set; } = 5.0;
        public double NestMarginTop { get; set; } = 5.0;
        public int NestLayoutMethod { get; set; } = 0; // 0: AutoMax .. 8: MultiAngleOptimal
        public int NestRotationMode { get; set; } = 0; // 0: AllAnglesInterlock, 1: ZeroAnd180Only, 2: FixedZeroOnly
        public int NestAlignment { get; set; } = 0;    // 0: BottomLeft, 1: Center, 2: DistributeEvenly
        public bool NestFillResidualGaps { get; set; } = true;
        public bool NestCreateBorder { get; set; } = true;

        // Çizim Yardımcıları ve Arayüz Durumu (F3 - F12)
        public bool GridEnabled { get; set; } = true;
        public bool GridSnapEnabled { get; set; } = false;
        public bool OsnapEnabled { get; set; } = true;
        public bool OrthoEnabled { get; set; } = false;
        public bool PolarEnabled { get; set; } = false;
        public bool OtrackEnabled { get; set; } = true;
        public bool DynInputEnabled { get; set; } = true;
        public bool SnapEnd { get; set; } = true;
        public bool SnapMid { get; set; } = true;
        public bool SnapCen { get; set; } = true;
        public bool SnapInt { get; set; } = true;
        public int SnapModesMask { get; set; } = (int)SnapMode.DefaultActive;
        public bool RightPanelCollapsed { get; set; } = false;

        public UserProfile Clone(string overrideName = null)
        {
            return new UserProfile
            {
                Name = string.IsNullOrWhiteSpace(overrideName) ? Name : overrideName.Trim(),
                WorkspaceUnit = string.Equals(WorkspaceUnit, "cm", StringComparison.OrdinalIgnoreCase) ? "cm" : "mm",
                DimTextHeight = DimTextHeight,
                DimArrowSize = DimArrowSize,
                DimPrecision = DimPrecision,
                DimLinearScale = DimLinearScale,
                DimSuffix = DimSuffix ?? string.Empty,
                TextHeight = TextHeight,
                TextFontFamily = string.IsNullOrWhiteSpace(TextFontFamily) ? "Arial" : TextFontFamily,
                OffsetDistance = OffsetDistance,
                FilletRadius = FilletRadius,
                MhaLength = MhaLength,
                MhaGap = MhaGap,
                MhaVertical = MhaVertical,
                ScalePreferCm = ScalePreferCm,
                NestSheetWidth = NestSheetWidth,
                NestSheetHeight = NestSheetHeight,
                NestPartSpacing = NestPartSpacing,
                NestEdgeMargin = NestEdgeMargin,
                NestMarginLeft = NestMarginLeft,
                NestMarginRight = NestMarginRight,
                NestMarginBottom = NestMarginBottom,
                NestMarginTop = NestMarginTop,
                NestLayoutMethod = NestLayoutMethod,
                NestRotationMode = NestRotationMode,
                NestAlignment = NestAlignment,
                NestFillResidualGaps = NestFillResidualGaps,
                NestCreateBorder = NestCreateBorder,
                GridEnabled = GridEnabled,
                GridSnapEnabled = GridSnapEnabled,
                OsnapEnabled = OsnapEnabled,
                OrthoEnabled = OrthoEnabled,
                PolarEnabled = PolarEnabled,
                OtrackEnabled = OtrackEnabled,
                DynInputEnabled = DynInputEnabled,
                SnapEnd = SnapEnd,
                SnapMid = SnapMid,
                SnapCen = SnapCen,
                SnapInt = SnapInt,
                SnapModesMask = SnapModesMask,
                RightPanelCollapsed = RightPanelCollapsed
            };
        }

        public static UserProfile CreateDefaultMillimeter()
        {
            return new UserProfile
            {
                Name = "Standart (mm)",
                WorkspaceUnit = "mm",
                DimTextHeight = 6.0,
                DimArrowSize = 3.5,
                DimPrecision = 2,
                DimLinearScale = 1.0,
                DimSuffix = string.Empty,
                ScalePreferCm = false
            };
        }

        public static UserProfile CreateDefaultCentimeter()
        {
            return new UserProfile
            {
                Name = "Santimetre (cm)",
                WorkspaceUnit = "cm",
                DimTextHeight = 14.0,
                DimArrowSize = 7.0,
                DimPrecision = 1,
                DimLinearScale = 0.1,
                DimSuffix = " cm",
                TextHeight = 20.0,
                ScalePreferCm = true
            };
        }
    }

    /// <summary>
    /// Kullanıcının tüm ölçü (Dimension), yazı, araç ve arayüz tercihlerini %LOCALAPPDATA%\NMDRAW\profiles.json
    /// altında çoklu profil olarak kalıcı saklar; uygulama güncellense veya kapatılıp açılsa dahi ayarlar bozulmaz.
    /// </summary>
    public sealed class UserProfileService
    {
        private readonly string _storagePath;

        public List<UserProfile> Profiles { get; } = new List<UserProfile>();
        public UserProfile ActiveProfile { get; private set; }

        public UserProfileService()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(appData, "NMDRAW");
            _storagePath = Path.Combine(dir, "profiles.json");
            LoadOrInitialize();
        }

        public void LoadOrInitialize()
        {
            Profiles.Clear();
            string activeName = null;

            try
            {
                if (File.Exists(_storagePath))
                {
                    string json = File.ReadAllText(_storagePath, Encoding.UTF8);
                    activeName = ExtractJsonString(json, "activeProfile");
                    var parsedProfiles = ParseProfilesArray(json);
                    if (parsedProfiles.Count > 0)
                        Profiles.AddRange(parsedProfiles);
                }
            }
            catch
            {
            }

            if (Profiles.Count == 0)
            {
                Profiles.Add(UserProfile.CreateDefaultMillimeter());
                Profiles.Add(UserProfile.CreateDefaultCentimeter());
            }

            ActiveProfile = Profiles.FirstOrDefault(p => string.Equals(p.Name, activeName, StringComparison.OrdinalIgnoreCase))
                            ?? Profiles[0];

            ApplyProfileToStaticTools(ActiveProfile);
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(_storagePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = SerializeToJson();
                string tmpPath = _storagePath + ".tmp";
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
                if (File.Exists(_storagePath))
                    File.Delete(_storagePath);
                File.Move(tmpPath, _storagePath);
            }
            catch
            {
            }
        }

        public bool SwitchActiveProfile(string name)
        {
            var found = Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (found == null)
                return false;

            ActiveProfile = found;
            ApplyProfileToStaticTools(ActiveProfile);
            Save();
            return true;
        }

        public UserProfile CreateOrUpdateProfile(string name, UserProfile sourceSettings = null)
        {
            string cleanName = string.IsNullOrWhiteSpace(name) ? "Özel Profil" : name.Trim();
            var existing = Profiles.FirstOrDefault(p => string.Equals(p.Name, cleanName, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                if (sourceSettings != null && !ReferenceEquals(existing, sourceSettings))
                {
                    int idx = Profiles.IndexOf(existing);
                    var copy = sourceSettings.Clone(cleanName);
                    Profiles[idx] = copy;
                    existing = copy;
                }
                ActiveProfile = existing;
            }
            else
            {
                var created = (sourceSettings ?? ActiveProfile ?? UserProfile.CreateDefaultMillimeter()).Clone(cleanName);
                Profiles.Add(created);
                ActiveProfile = created;
            }

            ApplyProfileToStaticTools(ActiveProfile);
            Save();
            return ActiveProfile;
        }

        public bool DeleteProfile(string name)
        {
            if (Profiles.Count <= 1)
                return false;

            var target = Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (target == null)
                return false;

            Profiles.Remove(target);
            if (ReferenceEquals(ActiveProfile, target))
            {
                ActiveProfile = Profiles[0];
                ApplyProfileToStaticTools(ActiveProfile);
            }
            Save();
            return true;
        }

        public static void ApplyProfileToStaticTools(UserProfile p)
        {
            if (p == null) return;

            bool isCm = string.Equals(p.WorkspaceUnit, "cm", StringComparison.OrdinalIgnoreCase);
            WorkspaceUnitSystem.ActiveUnit = isCm ? Core.WorkspaceUnit.Centimeter : Core.WorkspaceUnit.Millimeter;

            DimensionTool.DefaultTextHeight = Math.Max(0.2, p.DimTextHeight);
            DimensionTool.DefaultArrowSize = Math.Max(0.2, p.DimArrowSize);
            DimensionTool.DefaultPrecision = Math.Max(0, Math.Min(4, p.DimPrecision));
            DimensionTool.DefaultLinearScale = p.DimLinearScale > 1e-6 ? p.DimLinearScale : 1.0;
            DimensionTool.DefaultSuffix = p.DimSuffix ?? string.Empty;

            TextTool.DefaultHeight = Math.Max(0.2, p.TextHeight);
            TextTool.DefaultFontFamily = string.IsNullOrWhiteSpace(p.TextFontFamily) ? "Arial" : p.TextFontFamily;
            OffsetTool.DefaultDistance = Math.Max(0.001, p.OffsetDistance);
            FilletTool.DefaultRadius = Math.Max(0.0, p.FilletRadius);

            MhaTrimmerTool.CurrentLength = Math.Max(0.05, p.MhaLength);
            MhaTrimmerTool.CurrentGap = Math.Max(0.0001, p.MhaGap);
            MhaTrimmerTool.CurrentOrientation = p.MhaVertical ? MhaOrientation.Vertical : MhaOrientation.Horizontal;

            NestingTool.DefaultSheetWidth = Math.Max(0.5, p.NestSheetWidth);
            NestingTool.DefaultSheetHeight = Math.Max(0.5, p.NestSheetHeight);
            NestingTool.DefaultPartSpacing = Math.Max(0.0, p.NestPartSpacing);
            NestingTool.DefaultMarginLeft = Math.Max(0.0, p.NestMarginLeft);
            NestingTool.DefaultMarginRight = Math.Max(0.0, p.NestMarginRight);
            NestingTool.DefaultMarginBottom = Math.Max(0.0, p.NestMarginBottom);
            NestingTool.DefaultMarginTop = Math.Max(0.0, p.NestMarginTop);
            int methodIdx = Math.Max(0, Math.Min(8, p.NestLayoutMethod));
            NestingTool.DefaultLayoutMethod = (NestLayoutMethod)methodIdx;
            int rotIdx = Math.Max(0, Math.Min(2, p.NestRotationMode));
            NestingTool.DefaultRotationMode = (NestRotationMode)rotIdx;
            int alignIdx = Math.Max(0, Math.Min(2, p.NestAlignment));
            NestingTool.DefaultAlignment = (NestAlignmentMode)alignIdx;
            NestingTool.DefaultFillResidualGaps = p.NestFillResidualGaps;
            NestingTool.DefaultCreateSheetBorder = p.NestCreateBorder;
        }

        public void SyncCurrentToolValuesIntoActiveProfile()
        {
            if (ActiveProfile == null) return;

            ActiveProfile.WorkspaceUnit = WorkspaceUnitSystem.IsCentimeter ? "cm" : "mm";
            ActiveProfile.DimTextHeight = DimensionTool.DefaultTextHeight;
            ActiveProfile.DimArrowSize = DimensionTool.DefaultArrowSize;
            ActiveProfile.DimPrecision = DimensionTool.DefaultPrecision;
            ActiveProfile.DimLinearScale = DimensionTool.DefaultLinearScale;
            ActiveProfile.DimSuffix = DimensionTool.DefaultSuffix ?? string.Empty;

            ActiveProfile.TextHeight = TextTool.DefaultHeight;
            ActiveProfile.TextFontFamily = TextTool.DefaultFontFamily ?? "Arial";
            ActiveProfile.OffsetDistance = OffsetTool.DefaultDistance;
            ActiveProfile.FilletRadius = FilletTool.DefaultRadius;

            ActiveProfile.MhaLength = MhaTrimmerTool.CurrentLength;
            ActiveProfile.MhaGap = MhaTrimmerTool.CurrentGap;
            ActiveProfile.MhaVertical = MhaTrimmerTool.CurrentOrientation == MhaOrientation.Vertical;

            ActiveProfile.NestSheetWidth = NestingTool.DefaultSheetWidth;
            ActiveProfile.NestSheetHeight = NestingTool.DefaultSheetHeight;
            ActiveProfile.NestPartSpacing = NestingTool.DefaultPartSpacing;
            ActiveProfile.NestEdgeMargin = NestingTool.DefaultMarginLeft;
            ActiveProfile.NestMarginLeft = NestingTool.DefaultMarginLeft;
            ActiveProfile.NestMarginRight = NestingTool.DefaultMarginRight;
            ActiveProfile.NestMarginBottom = NestingTool.DefaultMarginBottom;
            ActiveProfile.NestMarginTop = NestingTool.DefaultMarginTop;
            ActiveProfile.NestLayoutMethod = (int)NestingTool.DefaultLayoutMethod;
            ActiveProfile.NestRotationMode = (int)NestingTool.DefaultRotationMode;
            ActiveProfile.NestAlignment = (int)NestingTool.DefaultAlignment;
            ActiveProfile.NestFillResidualGaps = NestingTool.DefaultFillResidualGaps;
            ActiveProfile.NestCreateBorder = NestingTool.DefaultCreateSheetBorder;
        }

        private string SerializeToJson()
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("{");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"activeProfile\": \"{0}\",\n", EscapeJson(ActiveProfile?.Name ?? "Standart (mm)"));
            sb.AppendLine("  \"profiles\": [");

            for (int i = 0; i < Profiles.Count; i++)
            {
                var p = Profiles[i];
                sb.AppendLine("    {");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"name\": \"{0}\",\n", EscapeJson(p.Name));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"workspaceUnit\": \"{0}\",\n", string.Equals(p.WorkspaceUnit, "cm", StringComparison.OrdinalIgnoreCase) ? "cm" : "mm");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"dimTextHeight\": {0},\n", p.DimTextHeight.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"dimArrowSize\": {0},\n", p.DimArrowSize.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"dimPrecision\": {0},\n", p.DimPrecision);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"dimLinearScale\": {0},\n", p.DimLinearScale.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"dimSuffix\": \"{0}\",\n", EscapeJson(p.DimSuffix));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"textHeight\": {0},\n", p.TextHeight.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"textFontFamily\": \"{0}\",\n", EscapeJson(p.TextFontFamily));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"offsetDistance\": {0},\n", p.OffsetDistance.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"filletRadius\": {0},\n", p.FilletRadius.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"mhaLength\": {0},\n", p.MhaLength.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"mhaGap\": {0},\n", p.MhaGap.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"mhaVertical\": {0},\n", p.MhaVertical ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"scalePreferCm\": {0},\n", p.ScalePreferCm ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestSheetWidth\": {0},\n", p.NestSheetWidth.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestSheetHeight\": {0},\n", p.NestSheetHeight.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestPartSpacing\": {0},\n", p.NestPartSpacing.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestEdgeMargin\": {0},\n", p.NestEdgeMargin.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestMarginLeft\": {0},\n", p.NestMarginLeft.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestMarginRight\": {0},\n", p.NestMarginRight.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestMarginBottom\": {0},\n", p.NestMarginBottom.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestMarginTop\": {0},\n", p.NestMarginTop.ToString("G", CultureInfo.InvariantCulture));
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestLayoutMethod\": {0},\n", p.NestLayoutMethod);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestRotationMode\": {0},\n", p.NestRotationMode);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestAlignment\": {0},\n", p.NestAlignment);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestFillResidualGaps\": {0},\n", p.NestFillResidualGaps ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"nestCreateBorder\": {0},\n", p.NestCreateBorder ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"gridEnabled\": {0},\n", p.GridEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"gridSnapEnabled\": {0},\n", p.GridSnapEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"osnapEnabled\": {0},\n", p.OsnapEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"orthoEnabled\": {0},\n", p.OrthoEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"polarEnabled\": {0},\n", p.PolarEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"otrackEnabled\": {0},\n", p.OtrackEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"dynInputEnabled\": {0},\n", p.DynInputEnabled ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"snapEnd\": {0},\n", p.SnapEnd ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"snapMid\": {0},\n", p.SnapMid ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"snapCen\": {0},\n", p.SnapCen ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"snapInt\": {0},\n", p.SnapInt ? "true" : "false");
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"snapModesMask\": {0},\n", p.SnapModesMask);
                sb.AppendFormat(CultureInfo.InvariantCulture, "      \"rightPanelCollapsed\": {0}\n", p.RightPanelCollapsed ? "true" : "false");
                sb.Append(i < Profiles.Count - 1 ? "    },\n" : "    }\n");
            }

            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static List<UserProfile> ParseProfilesArray(string json)
        {
            var list = new List<UserProfile>();
            if (string.IsNullOrWhiteSpace(json))
                return list;

            int arrIdx = json.IndexOf("\"profiles\"", StringComparison.OrdinalIgnoreCase);
            if (arrIdx < 0) return list;

            int bracketStart = json.IndexOf('[', arrIdx);
            int bracketEnd = json.LastIndexOf(']');
            if (bracketStart < 0 || bracketEnd <= bracketStart)
                return list;

            string body = json.Substring(bracketStart + 1, bracketEnd - bracketStart - 1);
            var objMatches = Regex.Matches(body, @"\{[^{}]*\}");
            foreach (Match m in objMatches)
            {
                string block = m.Value;
                var p = new UserProfile();
                p.Name = ExtractJsonString(block, "name") ?? "Standart (mm)";
                p.DimTextHeight = ExtractJsonDouble(block, "dimTextHeight", 6.0);
                p.DimArrowSize = ExtractJsonDouble(block, "dimArrowSize", 3.5);
                p.DimPrecision = (int)Math.Round(ExtractJsonDouble(block, "dimPrecision", 2.0));
                p.DimLinearScale = ExtractJsonDouble(block, "dimLinearScale", 1.0);
                p.DimSuffix = ExtractJsonString(block, "dimSuffix") ?? string.Empty;
                p.TextHeight = ExtractJsonDouble(block, "textHeight", 12.0);
                p.TextFontFamily = ExtractJsonString(block, "textFontFamily") ?? "Arial";
                p.OffsetDistance = ExtractJsonDouble(block, "offsetDistance", 10.0);
                p.FilletRadius = ExtractJsonDouble(block, "filletRadius", 0.0);
                p.MhaLength = ExtractJsonDouble(block, "mhaLength", 45.0);
                p.MhaGap = ExtractJsonDouble(block, "mhaGap", 0.001);
                p.MhaVertical = ExtractJsonBool(block, "mhaVertical", true);
                p.ScalePreferCm = ExtractJsonBool(block, "scalePreferCm", false);
                string parsedWu = ExtractJsonString(block, "workspaceUnit");
                if (string.IsNullOrWhiteSpace(parsedWu))
                    parsedWu = (p.ScalePreferCm || Math.Abs(p.DimLinearScale - 0.1) <= 1e-4) ? "cm" : "mm";
                p.WorkspaceUnit = string.Equals(parsedWu, "cm", StringComparison.OrdinalIgnoreCase) ? "cm" : "mm";
                p.NestSheetWidth = ExtractJsonDouble(block, "nestSheetWidth", 1000.0);
                p.NestSheetHeight = ExtractJsonDouble(block, "nestSheetHeight", 500.0);
                p.NestPartSpacing = ExtractJsonDouble(block, "nestPartSpacing", 2.0);
                p.NestEdgeMargin = ExtractJsonDouble(block, "nestEdgeMargin", 5.0);
                p.NestMarginLeft = ExtractJsonDouble(block, "nestMarginLeft", p.NestEdgeMargin);
                p.NestMarginRight = ExtractJsonDouble(block, "nestMarginRight", p.NestEdgeMargin);
                p.NestMarginBottom = ExtractJsonDouble(block, "nestMarginBottom", p.NestEdgeMargin);
                p.NestMarginTop = ExtractJsonDouble(block, "nestMarginTop", p.NestEdgeMargin);
                p.NestLayoutMethod = (int)Math.Round(ExtractJsonDouble(block, "nestLayoutMethod", 0.0));
                p.NestRotationMode = (int)Math.Round(ExtractJsonDouble(block, "nestRotationMode", 0.0));
                p.NestAlignment = (int)Math.Round(ExtractJsonDouble(block, "nestAlignment", 0.0));
                p.NestFillResidualGaps = ExtractJsonBool(block, "nestFillResidualGaps", true);
                p.NestCreateBorder = ExtractJsonBool(block, "nestCreateBorder", true);
                p.GridEnabled = ExtractJsonBool(block, "gridEnabled", true);
                p.GridSnapEnabled = ExtractJsonBool(block, "gridSnapEnabled", false);
                p.OsnapEnabled = ExtractJsonBool(block, "osnapEnabled", true);
                p.OrthoEnabled = ExtractJsonBool(block, "orthoEnabled", false);
                p.PolarEnabled = ExtractJsonBool(block, "polarEnabled", false);
                p.OtrackEnabled = ExtractJsonBool(block, "otrackEnabled", true);
                p.DynInputEnabled = ExtractJsonBool(block, "dynInputEnabled", true);
                p.SnapEnd = ExtractJsonBool(block, "snapEnd", true);
                p.SnapMid = ExtractJsonBool(block, "snapMid", true);
                p.SnapCen = ExtractJsonBool(block, "snapCen", true);
                p.SnapInt = ExtractJsonBool(block, "snapInt", true);
                p.SnapModesMask = (int)Math.Round(ExtractJsonDouble(block, "snapModesMask", (int)SnapMode.DefaultActive));
                p.RightPanelCollapsed = ExtractJsonBool(block, "rightPanelCollapsed", false);
                list.Add(p);
            }

            return list;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");
        }

        private static string ExtractJsonString(string json, string key)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            return m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n");
        }

        private static double ExtractJsonDouble(string json, string key, double fallback)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*([-+]?[0-9]*\\.?[0-9]+(?:[eE][-+]?[0-9]+)?)", RegexOptions.IgnoreCase);
            if (!m.Success) return fallback;
            return double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ? val : fallback;
        }

        private static bool ExtractJsonBool(string json, string key, bool fallback)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            if (!m.Success) return fallback;
            return string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
