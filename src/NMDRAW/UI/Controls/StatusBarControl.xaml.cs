using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NMDRAW.Core;
using NMDRAW.Geometry;

namespace NMDRAW.UI.Controls
{
    public partial class StatusBarControl : UserControl
    {
        public event EventHandler ModesChanged;

        public StatusBarControl()
        {
            InitializeComponent();
            UpdateOsnapBadgeLabel();
        }

        public bool IsGridEnabled { get => BtnGrid.IsChecked == true; set => BtnGrid.IsChecked = value; }
        public bool IsGridSnapEnabled { get => BtnGridSnap.IsChecked == true; set => BtnGridSnap.IsChecked = value; }
        public bool IsSnapEnabled { get => BtnSnap.IsChecked == true; set => BtnSnap.IsChecked = value; }
        public bool IsOrthoEnabled { get => BtnOrtho.IsChecked == true; set => BtnOrtho.IsChecked = value; }
        public bool IsPolarEnabled { get => BtnPolar.IsChecked == true; set => BtnPolar.IsChecked = value; }
        public bool IsOsnapTrackEnabled { get => BtnOtrack.IsChecked == true; set => BtnOtrack.IsChecked = value; }
        public bool IsDynamicInputEnabled { get => BtnDyn.IsChecked == true; set => BtnDyn.IsChecked = value; }

        public bool IsSnapEndEnabled { get => ChkEnd.IsChecked == true; set { ChkEnd.IsChecked = value; UpdateOsnapBadgeLabel(); } }
        public bool IsSnapMidEnabled { get => ChkMid.IsChecked == true; set { ChkMid.IsChecked = value; UpdateOsnapBadgeLabel(); } }
        public bool IsSnapCenEnabled { get => ChkCen.IsChecked == true; set { ChkCen.IsChecked = value; UpdateOsnapBadgeLabel(); } }
        public bool IsSnapIntEnabled { get => ChkInt.IsChecked == true; set { ChkInt.IsChecked = value; UpdateOsnapBadgeLabel(); } }

        public SnapMode ActiveSnapModes
        {
            get
            {
                SnapMode mode = SnapMode.None;
                if (ChkEnd.IsChecked == true) mode |= SnapMode.Endpoint;
                if (ChkMid.IsChecked == true) mode |= SnapMode.Midpoint;
                if (ChkCen.IsChecked == true) mode |= SnapMode.Center;
                if (ChkGCen.IsChecked == true) mode |= SnapMode.GeometricCenter;
                if (ChkNode.IsChecked == true) mode |= SnapMode.Node;
                if (ChkQuad.IsChecked == true) mode |= SnapMode.Quadrant;
                if (ChkInt.IsChecked == true) mode |= SnapMode.Intersection;
                if (ChkExt.IsChecked == true) mode |= SnapMode.Extension;
                if (ChkIns.IsChecked == true) mode |= SnapMode.Insertion;
                if (ChkPerp.IsChecked == true) mode |= SnapMode.Perpendicular;
                if (ChkTan.IsChecked == true) mode |= SnapMode.Tangent;
                if (ChkNear.IsChecked == true) mode |= SnapMode.Nearest;
                return mode;
            }
            set
            {
                ChkEnd.IsChecked = (value & SnapMode.Endpoint) != 0;
                ChkMid.IsChecked = (value & SnapMode.Midpoint) != 0;
                ChkCen.IsChecked = (value & SnapMode.Center) != 0;
                ChkGCen.IsChecked = (value & SnapMode.GeometricCenter) != 0;
                ChkNode.IsChecked = (value & SnapMode.Node) != 0;
                ChkQuad.IsChecked = (value & SnapMode.Quadrant) != 0;
                ChkInt.IsChecked = (value & SnapMode.Intersection) != 0;
                ChkExt.IsChecked = (value & SnapMode.Extension) != 0;
                ChkIns.IsChecked = (value & SnapMode.Insertion) != 0;
                ChkPerp.IsChecked = (value & SnapMode.Perpendicular) != 0;
                ChkTan.IsChecked = (value & SnapMode.Tangent) != 0;
                ChkNear.IsChecked = (value & SnapMode.Nearest) != 0;
                UpdateOsnapBadgeLabel();
            }
        }

        private void UpdateOsnapBadgeLabel()
        {
            if (BtnOsnapPopupToggle == null) return;
            int count = 0;
            SnapMode m = ActiveSnapModes;
            for (int bit = 0; bit < 12; bit++)
            {
                if (((int)m & (1 << bit)) != 0)
                    count++;
            }
            BtnOsnapPopupToggle.Content = string.Format(CultureInfo.InvariantCulture, "▾ OSNAP ({0})", count);
        }

        public void UpdateCoordinates(Point2D worldPoint, double zoomScale, double gridStepMm)
        {
            string unit = WorkspaceUnitSystem.UnitSuffix;
            CoordsText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "X: {0,9}  Y: {1,9} {2}",
                WorkspaceUnitSystem.FormatFixed(worldPoint.X, 3, 2),
                WorkspaceUnitSystem.FormatFixed(worldPoint.Y, 3, 2),
                unit);

            double gridInUnit = WorkspaceUnitSystem.FromMm(gridStepMm);
            string gridStr = gridInUnit < 1.0
                ? gridInUnit.ToString("0.####", CultureInfo.InvariantCulture)
                : gridInUnit.ToString("0.##", CultureInfo.InvariantCulture);

            string zoomStr = (zoomScale * 100.0 >= 100000.0)
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0}x", zoomScale)
                : string.Format(CultureInfo.InvariantCulture, "{0:F0}%", zoomScale * 100.0);

            ZoomInfoText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Birim: {0} | Grid: {1} {0} | Zoom: {2}",
                unit,
                gridStr,
                zoomStr);
        }

        public void UpdateSelectionSummary(int selectedCount, BoundingBox2D bounds, double totalPathLength)
        {
            if (selectedCount <= 0 || bounds.IsEmpty)
            {
                SelectionSummaryText.Text = string.Empty;
                return;
            }

            string unit = WorkspaceUnitSystem.UnitSuffix;
            SelectionSummaryText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Seçim Alanı: {0} x {1} {3} | Toplam Yol: {2} {3} ({4} nesne)",
                WorkspaceUnitSystem.FormatFixed(bounds.Width, 2, 2),
                WorkspaceUnitSystem.FormatFixed(bounds.Height, 2, 2),
                WorkspaceUnitSystem.FormatFixed(totalPathLength, 2, 2),
                unit,
                selectedCount);
        }

        private void ModeButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender == BtnOrtho && BtnOrtho.IsChecked == true && BtnPolar.IsChecked == true)
                BtnPolar.IsChecked = false;
            else if (sender == BtnPolar && BtnPolar.IsChecked == true && BtnOrtho.IsChecked == true)
                BtnOrtho.IsChecked = false;

            ModesChanged?.Invoke(this, EventArgs.Empty);
        }

        private void SnapFilter_Click(object sender, RoutedEventArgs e)
        {
            UpdateOsnapBadgeLabel();
            ModesChanged?.Invoke(this, EventArgs.Empty);
        }

        private void BtnOsnapSelectAll_Click(object sender, RoutedEventArgs e)
        {
            ActiveSnapModes = SnapMode.All;
            ModesChanged?.Invoke(this, EventArgs.Empty);
        }

        private void BtnOsnapDefault_Click(object sender, RoutedEventArgs e)
        {
            ActiveSnapModes = SnapMode.DefaultActive;
            ModesChanged?.Invoke(this, EventArgs.Empty);
        }

        private void BtnOsnapClearAll_Click(object sender, RoutedEventArgs e)
        {
            ActiveSnapModes = SnapMode.None;
            ModesChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
