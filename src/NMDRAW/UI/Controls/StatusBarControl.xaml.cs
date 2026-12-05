using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NMDRAW.Geometry;

namespace NMDRAW.UI.Controls
{
    public partial class StatusBarControl : UserControl
    {
        public event EventHandler ModesChanged;

        public StatusBarControl()
        {
            InitializeComponent();
        }

        public bool IsGridEnabled { get => BtnGrid.IsChecked == true; set => BtnGrid.IsChecked = value; }
        public bool IsGridSnapEnabled { get => BtnGridSnap.IsChecked == true; set => BtnGridSnap.IsChecked = value; }
        public bool IsSnapEnabled { get => BtnSnap.IsChecked == true; set => BtnSnap.IsChecked = value; }
        public bool IsOrthoEnabled { get => BtnOrtho.IsChecked == true; set => BtnOrtho.IsChecked = value; }
        public bool IsPolarEnabled { get => BtnPolar.IsChecked == true; set => BtnPolar.IsChecked = value; }
        public bool IsOsnapTrackEnabled { get => BtnOtrack.IsChecked == true; set => BtnOtrack.IsChecked = value; }
        public bool IsDynamicInputEnabled { get => BtnDyn.IsChecked == true; set => BtnDyn.IsChecked = value; }
        public bool IsSnapEndEnabled { get => ChkEnd.IsChecked == true; set => ChkEnd.IsChecked = value; }
        public bool IsSnapMidEnabled { get => ChkMid.IsChecked == true; set => ChkMid.IsChecked = value; }
        public bool IsSnapCenEnabled { get => ChkCen.IsChecked == true; set => ChkCen.IsChecked = value; }
        public bool IsSnapIntEnabled { get => ChkInt.IsChecked == true; set => ChkInt.IsChecked = value; }

        public SnapMode ActiveSnapModes
        {
            get
            {
                SnapMode mode = SnapMode.None;
                if (ChkEnd.IsChecked == true) mode |= SnapMode.Endpoint;
                if (ChkMid.IsChecked == true) mode |= SnapMode.Midpoint;
                if (ChkCen.IsChecked == true) mode |= SnapMode.Center;
                if (ChkInt.IsChecked == true) mode |= SnapMode.Intersection;
                return mode;
            }
        }

        public void UpdateCoordinates(Point2D worldPoint, double zoomScale, double gridStepMm)
        {
            CoordsText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "X: {0,9:F3}  Y: {1,9:F3}",
                worldPoint.X,
                worldPoint.Y);

            string gridStr = gridStepMm < 1.0
                ? gridStepMm.ToString("0.###", CultureInfo.InvariantCulture)
                : gridStepMm.ToString("0", CultureInfo.InvariantCulture);

            string zoomStr = (zoomScale * 100.0 >= 100000.0)
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0}x", zoomScale)
                : string.Format(CultureInfo.InvariantCulture, "{0:F0}%", zoomScale * 100.0);

            ZoomInfoText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Grid: {0} mm | Zoom: {1}",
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

            SelectionSummaryText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Seçim Alanı: {0:F2} x {1:F2} mm | Toplam Yol: {2:F2} mm ({3} nesne)",
                bounds.Width,
                bounds.Height,
                totalPathLength,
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
        private void SnapFilter_Click(object sender, RoutedEventArgs e) => ModesChanged?.Invoke(this, EventArgs.Empty);
    }
}
