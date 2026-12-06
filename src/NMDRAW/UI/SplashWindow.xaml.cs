using System;
using System.Windows;
using System.Windows.Media.Animation;
using NMDRAW.IO;

namespace NMDRAW.UI
{
    public partial class SplashWindow : Window
    {
        public SplashWindow()
        {
            InitializeComponent();
            TxtSplashVersion.Text = AppUpdateService.GetCurrentVersionDisplay();
        }

        public string DisplayedVersionText => TxtSplashVersion?.Text ?? string.Empty;

        public void StartProgressAnimation(int durationMs = 1700)
        {
            try
            {
                var barAnim = new DoubleAnimation(0.0, 342.0, TimeSpan.FromMilliseconds(Math.Max(200, durationMs)))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                SplashProgressBar.BeginAnimation(WidthProperty, barAnim);
            }
            catch
            {
            }
        }

        public void CloseWithFadeOut(int durationMs = 130)
        {
            try
            {
                var anim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(Math.Max(60, durationMs)))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                anim.Completed += (s, e) =>
                {
                    try { Close(); } catch { }
                };
                BeginAnimation(OpacityProperty, anim);
            }
            catch
            {
                try { Close(); } catch { }
            }
        }
    }
}
