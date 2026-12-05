using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using NMDRAW.IO;
using NMDRAW.UI;

namespace NMDRAW
{
    public partial class App : Application
    {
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

            base.OnStartup(e);

            var sw = Stopwatch.StartNew();
            SplashWindow splash = null;
            try
            {
                splash = new SplashWindow();
                splash.Show();
                Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            }
            catch
            {
                splash = null;
            }

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;

            _singleInstance.StartListening(paths =>
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    mainWindow.HandleExternalInvocation(paths);
                }));
            });

            int elapsedMs = (int)sw.ElapsedMilliseconds;
            int remainingMs = 650 - elapsedMs;
            if (remainingMs > 0)
            {
                await Task.Delay(remainingMs);
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
            SingleInstanceCoordinator.BringWindowToFront(mainWindow);

            if (splash != null)
            {
                splash.CloseWithFadeOut(140);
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
