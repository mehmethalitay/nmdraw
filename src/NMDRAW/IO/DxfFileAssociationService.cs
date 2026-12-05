using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NMDRAW.IO
{
    public class DxfAssociationResult
    {
        public bool RegistryUpdated { get; set; }
        public bool NeedsWindowsDefaultAppsConfirmation { get; set; }
        public string ExecutablePath { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// Yönetici (UAC) izni gerektirmeden mevcut Windows kullanıcısı (HKCU\Software\Classes) üzerinde
    /// .dxf dosyalarını NMDRAW.exe ve özel ikonuyla ilişkilendirir.
    /// </summary>
    public static class DxfFileAssociationService
    {
        public const string ProgId = "NMDRAW.DXF";

        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private const uint SHCNE_ASSOCCHANGED = 0x08000000;
        private const uint SHCNF_IDLIST = 0x0000;

        public static string GetCurrentExecutablePath()
        {
            string loc = Assembly.GetEntryAssembly()?.Location ?? Assembly.GetExecutingAssembly().Location;
            return Path.GetFullPath(loc);
        }

        public static bool IsRegisteredForCurrentExe()
        {
            try
            {
                string exePath = GetCurrentExecutablePath();
                string expectedCmd = string.Format("\"{0}\" \"%1\"", exePath);

                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command"))
                {
                    if (key == null) return false;
                    string val = key.GetValue(null) as string;
                    return string.Equals(val, expectedCmd, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }

        public static DxfAssociationResult RegisterCurrentExeAsDxfHandler(bool openWindowsSettingsIfLocked = false)
        {
            string exePath = GetCurrentExecutablePath();
            string iconSpec = string.Format("\"{0}\",0", exePath);
            string openCommand = string.Format("\"{0}\" \"%1\"", exePath);

            // 1. ProgID kaydı: HKCU\Software\Classes\NMDRAW.DXF
            using (var progKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
            {
                progKey.SetValue(null, "NMDRAW AutoCAD DXF Çizimi");
                progKey.SetValue("FriendlyTypeName", "NMDRAW AutoCAD DXF Çizimi");

                using (var iconKey = progKey.CreateSubKey("DefaultIcon"))
                    iconKey.SetValue(null, iconSpec);

                using (var openKey = progKey.CreateSubKey(@"shell\open"))
                {
                    openKey.SetValue("FriendlyAppName", "NMDRAW");
                    using (var cmdKey = openKey.CreateSubKey("command"))
                        cmdKey.SetValue(null, openCommand);
                }
            }

            // 2. Uygulama kaydı: HKCU\Software\Classes\Applications\NMDRAW.exe
            using (var appKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\NMDRAW.exe"))
            {
                appKey.SetValue("FriendlyAppName", "NMDRAW — Strafor CNC 2D CAD");
                using (var iconKey = appKey.CreateSubKey("DefaultIcon"))
                    iconKey.SetValue(null, iconSpec);
                using (var supKey = appKey.CreateSubKey("SupportedTypes"))
                    supKey.SetValue(".dxf", string.Empty);
                using (var cmdKey = appKey.CreateSubKey(@"shell\open\command"))
                    cmdKey.SetValue(null, openCommand);
            }

            // 3. Windows Varsayılan Uygulamalar (RegisteredApplications & Capabilities)
            using (var capKey = Registry.CurrentUser.CreateSubKey(@"Software\NMDRAW\Capabilities"))
            {
                capKey.SetValue("ApplicationName", "NMDRAW");
                capKey.SetValue("ApplicationDescription", "NMDRAW — Strafor CNC 2D CAD (DXF R2007)");
                using (var faKey = capKey.CreateSubKey("FileAssociations"))
                    faKey.SetValue(".dxf", ProgId);
            }

            using (var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            {
                regApps.SetValue("NMDRAW", @"Software\NMDRAW\Capabilities");
            }

            // 4. .dxf uzantı kaydı ve OpenWithProgids listesi
            using (var extKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\.dxf"))
            {
                extKey.SetValue(null, ProgId);
                using (var owKey = extKey.CreateSubKey("OpenWithProgids"))
                {
                    owKey.SetValue(ProgId, new byte[0], RegistryValueKind.None);
                }
            }

            try
            {
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
                // Kabuk bildirimi başarısız olsa dahi kayıtlar yazıldı
            }

            // Windows 10/11 UserChoice kilidi başka bir programa mı ait kontrol et
            bool lockedByOtherProgId = false;
            try
            {
                using (var ucKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.dxf\UserChoice"))
                {
                    if (ucKey != null)
                    {
                        string currentProgId = ucKey.GetValue("ProgId") as string;
                        if (!string.IsNullOrWhiteSpace(currentProgId) &&
                            !string.Equals(currentProgId, ProgId, StringComparison.OrdinalIgnoreCase) &&
                            currentProgId.IndexOf("NMDRAW", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            lockedByOtherProgId = true;
                        }
                    }
                }
            }
            catch
            {
                lockedByOtherProgId = false;
            }

            if (lockedByOtherProgId && openWindowsSettingsIfLocked)
            {
                OpenWindowsDefaultAppSelectorForDxf();
            }

            return new DxfAssociationResult
            {
                RegistryUpdated = true,
                NeedsWindowsDefaultAppsConfirmation = lockedByOtherProgId,
                ExecutablePath = exePath,
                Message = lockedByOtherProgId
                    ? "NMDRAW Windows '.dxf' program listesine kaydedildi. Windows 10/11 güvenlik onayı için açılan pencereden 'NMDRAW' -> 'Her Zaman' seçeneğini işaretleyin."
                    : "NMDRAW '.dxf' dosyaları için varsayılan program olarak başarıyla ayarlandı!"
            };
        }

        public static void OpenWindowsDefaultAppSelectorForDxf()
        {
            try
            {
                // Geçici örnek bir .dxf dosyası üzerinden Windows'un resmi "Birlikte Aç / Varsayılan Seç" penceresini aç
                string sampleDxf = Path.Combine(Path.GetTempPath(), "nmdraw_varsayilan_sec.dxf");
                if (!File.Exists(sampleDxf))
                    File.WriteAllText(sampleDxf, "0\r\nSECTION\r\n2\r\nEOF\r\n");

                Process.Start(new ProcessStartInfo
                {
                    FileName = "rundll32.exe",
                    Arguments = "shell32.dll,OpenAs_RunDLL \"" + sampleDxf + "\"",
                    UseShellExecute = false
                });
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                }
                catch
                {
                }
            }
        }
    }
}
