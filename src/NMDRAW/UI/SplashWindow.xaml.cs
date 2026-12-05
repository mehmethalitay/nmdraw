using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace NMDRAW.UI
{
    public partial class SplashWindow : Window
    {
        public SplashWindow()
        {
            InitializeComponent();
        }

        public void CloseWithFadeOut(int durationMs = 140)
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
