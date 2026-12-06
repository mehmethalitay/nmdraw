using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using NMDRAW.Core;
using NMDRAW.IO;
using NMDRAW.UI;

namespace NMDRAW
{
    public partial class App : Application
    {
        /// <summary>Açılış görselinin ekranda kalacağı net hedef süre (1.7 saniye = 1700 ms).</summary>
        public const int SplashDisplayDurationMs = 1700;

        public static List<string> StartupDxfPaths { get; } = new List<string>();
        private static SingleInstanceCoordinator _singleInstance;

        static App()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                try
                {
                    var asmName = new System.Reflection.AssemblyName(args.Name);
                    string baseDir = Path.GetDirectoryName(typeof(App).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
                    string candidate = Path.Combine(baseDir, asmName.Name + ".dll");
                    if (File.Exists(candidate))
                        return System.Reflection.Assembly.LoadFrom(candidate);
                }
                catch { }
                return null;
            };
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            StartupDxfPaths.Clear();
            string[] rawArgs = e?.Args ?? Array.Empty<string>();
            for (int i = 0; i < rawArgs.Length; i++)
            {
                string arg = rawArgs[i];
                if (!string.IsNullOrWhiteSpace(arg) &&
                    (arg.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) ||
                     arg.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) ||
                     arg.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) &&
                    File.Exists(arg))
                {
                    StartupDxfPaths.Add(Path.GetFullPath(arg));
                }
            }

            _singleInstance = new SingleInstanceCoordinator();
            if (!_singleInstance.TryAcquirePrimaryInstance())
            {
                if (_singleInstance.TryForwardToRunningInstance(rawArgs))
                {
                    _singleInstance.Dispose();
                    _singleInstance = null;
                    Shutdown(0);
                    return;
                }

                // Mevcut örnek tam kapanma anındaysa kısa bir bekleme sonrası birincil örnek olmayı dene
                Thread.Sleep(200);
                _singleInstance.Dispose();
                _singleInstance = new SingleInstanceCoordinator();
                if (!_singleInstance.TryAcquirePrimaryInstance())
                {
                    _singleInstance.TryForwardToRunningInstance(rawArgs);
                    _singleInstance.Dispose();
                    _singleInstance = null;
                    Shutdown(0);
                    return;
                }
            }

            // Düşük gecikmeli GC, ThreadPool iş parçacığı havuzu ve çok çekirdekli JIT önbelleğini hemen başlat
            AppStartupPreloader.InitializeRuntimeStability();

            base.OnStartup(e);

            SplashWindow splash = null;
            var sw = new Stopwatch();
            try
            {
                splash = new SplashWindow();
                splash.Show();
                splash.StartProgressAnimation(SplashDisplayDurationMs);
                Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                sw.Start();
            }
            catch
            {
                splash = null;
                sw.Start();
            }

            // Açılış görseli ekrandayken arka planda tüm grafik, şekil/emoji, font ve geometri motorlarını RAM'e hazırla
            Task warmupTask = AppStartupPreloader.WarmupAllSubsystemsAsync();

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;

            _singleInstance.StartListening(paths =>
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    mainWindow.HandleExternalInvocation(paths);
                }));
            });

            // Arka plan ön-yüklemesinin bitmesini bekle (güvenlik zaman aşımıyla açılışı asla kilitlemeden)
            int warmupWaitBudget = Math.Max(100, SplashDisplayDurationMs - (int)sw.ElapsedMilliseconds - 40);
            await Task.WhenAny(warmupTask, Task.Delay(warmupWaitBudget));

            // Görselin ekranda tam 1.7 saniye (1700 ms) kalmasını sağla
            int remainingMs = SplashDisplayDurationMs - (int)sw.ElapsedMilliseconds;
            if (remainingMs > 15)
            {
                await Task.Delay(remainingMs - 10);
            }
            while (sw.ElapsedMilliseconds < SplashDisplayDurationMs)
            {
                await Task.Yield();
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
            SingleInstanceCoordinator.BringWindowToFront(mainWindow);

            if (splash != null)
            {
                splash.CloseWithFadeOut(120);
            }
        }

        public static void ReleaseSingleInstance()
        {
            try
            {
                _singleInstance?.Dispose();
                _singleInstance = null;
            }
            catch
            {
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            ReleaseSingleInstance();
            base.OnExit(e);
        }
    }
}
