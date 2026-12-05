using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace NMDRAW.IO
{
    /// <summary>
    /// Uygulama halihazırda açıkken masaüstünden veya Dosya Gezgini'nden açılan yeni .dxf çizimlerini
    /// ikinci bir uygulama penceresi açmak yerine mevcut açık pencereye iletip sekme olarak açtırır.
    /// </summary>
    public sealed class SingleInstanceCoordinator : IDisposable
    {
        private const string ActivateToken = "__ACTIVATE__";

        private readonly string _mutexName;
        private readonly string _pipeName;
        private Mutex _mutex;
        private bool _ownsMutex;
        private CancellationTokenSource _cts;
        private bool _disposed;

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        private const int SW_RESTORE = 9;

        public SingleInstanceCoordinator()
        {
            string safeUser = SanitizeToken(Environment.UserName);
            _mutexName = "Local\\NMDRAW_SingleInstance_Mutex_v1_" + safeUser;
            _pipeName = "NMDRAW_SingleInstance_Pipe_v1_" + safeUser;
        }

        public bool TryAcquirePrimaryInstance()
        {
            try
            {
                _mutex = new Mutex(true, _mutexName, out bool createdNew);
                _ownsMutex = createdNew;
                return createdNew;
            }
            catch (AbandonedMutexException)
            {
                _ownsMutex = true;
                return true;
            }
            catch
            {
                // Beklenmedik ortam kısıtında uygulamanın açılmasını engelleme
                return true;
            }
        }

        public bool TryForwardToRunningInstance(string[] args)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out))
                {
                    client.Connect(700);
                    using (var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        bool wroteAnyPath = false;
                        if (args != null)
                        {
                            for (int i = 0; i < args.Length; i++)
                            {
                                string raw = args[i];
                                if (!string.IsNullOrWhiteSpace(raw) &&
                                    (raw.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) ||
                                     raw.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) ||
                                     raw.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) &&
                                    File.Exists(raw))
                                {
                                    writer.WriteLine(Path.GetFullPath(raw));
                                    wroteAnyPath = true;
                                }
                            }
                        }

                        if (!wroteAnyPath)
                        {
                            writer.WriteLine(ActivateToken);
                        }
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void StartListening(Action<List<string>> onFilesOrActivateReceived)
        {
            if (_cts != null)
                return;

            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(
                            _pipeName,
                            PipeDirection.In,
                            1,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous))
                        {
                            await Task.Factory.FromAsync(server.BeginWaitForConnection, server.EndWaitForConnection, null).ConfigureAwait(false);
                            if (token.IsCancellationRequested)
                                break;

                            var paths = new List<string>();
                            using (var reader = new StreamReader(server, Encoding.UTF8))
                            {
                                string line;
                                while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                                {
                                    string trimmed = line.Trim();
                                    if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, ActivateToken, StringComparison.Ordinal))
                                        continue;

                                    if ((trimmed.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) ||
                                         trimmed.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) ||
                                         trimmed.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) &&
                                        File.Exists(trimmed))
                                        paths.Add(trimmed);
                                }
                            }

                            onFilesOrActivateReceived?.Invoke(paths);
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        try { await Task.Delay(150, token).ConfigureAwait(false); } catch { break; }
                    }
                }
            }, token);
        }

        public static void BringWindowToFront(Window window)
        {
            if (window == null)
                return;

            try
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;

                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    if (IsIconic(hwnd))
                        ShowWindowAsync(hwnd, SW_RESTORE);
                    SetForegroundWindow(hwnd);
                }

                bool prevTopmost = window.Topmost;
                window.Topmost = true;
                window.Activate();
                window.Topmost = prevTopmost;
                window.Focus();
            }
            catch
            {
            }
        }

        private static string SanitizeToken(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return "DefaultUser";

            var sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            return sb.ToString();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
            }
            catch
            {
            }

            if (_mutex != null)
            {
                try
                {
                    if (_ownsMutex)
                        _mutex.ReleaseMutex();
                }
                catch
                {
                }

                try
                {
                    _mutex.Dispose();
                }
                catch
                {
                }
                _mutex = null;
                _ownsMutex = false;
            }
        }
    }
}
