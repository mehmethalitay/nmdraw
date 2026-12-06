using System;
using System.Globalization;

namespace NMDRAW.Core
{
    public enum WorkspaceUnit
    {
        Millimeter = 0,
        Centimeter = 1
    }

    /// <summary>
    /// Aktif kullanıcı profilinin çalışma alanı birimini (mm veya cm) merkezi olarak yönetir.
    /// Dahili CAD/DXF geometrisi 1:1 gerçek milimetre standardında kalırken,
    /// ekrandaki tüm veri girişleri, koordinatlar, araç önizlemeleri ve özellik kutuları seçili birimde çalışır.
    /// </summary>
    public static class WorkspaceUnitSystem
    {
        public static WorkspaceUnit ActiveUnit { get; set; } = WorkspaceUnit.Millimeter;

        public static bool IsCentimeter => ActiveUnit == WorkspaceUnit.Centimeter;

        /// <summary>Kullanıcının girdiği birim değerini dahili milimetreye çeviren çarpan (mm -> 1.0, cm -> 10.0).</summary>
        public static double ToMmFactor => ActiveUnit == WorkspaceUnit.Centimeter ? 10.0 : 1.0;

        /// <summary>Dahili milimetreyi ekranda gösterilecek birime çeviren çarpan (mm -> 1.0, cm -> 0.1).</summary>
        public static double FromMmFactor => ActiveUnit == WorkspaceUnit.Centimeter ? 0.1 : 1.0;

        /// <summary>Kısa birim etiketi ("mm" veya "cm").</summary>
        public static string UnitSuffix => ActiveUnit == WorkspaceUnit.Centimeter ? "cm" : "mm";

        public static double ToMm(double userValue) => userValue * ToMmFactor;

        public static double FromMm(double mmValue) => mmValue * FromMmFactor;

        public static string FormatFixed(double mmValue, int mmDecimals = 3, int cmDecimals = 2)
        {
            int dec = ActiveUnit == WorkspaceUnit.Centimeter ? cmDecimals : mmDecimals;
            return FromMm(mmValue).ToString("F" + dec.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        public static string FormatWithUnit(double mmValue, int mmDecimals = 3, int cmDecimals = 2)
        {
            return FormatFixed(mmValue, mmDecimals, cmDecimals) + " " + UnitSuffix;
        }

        public static string FormatCompact(double mmValue)
        {
            return FromMm(mmValue).ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
