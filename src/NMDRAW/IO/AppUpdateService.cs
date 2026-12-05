using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NMDRAW.IO
{
    public class UpdateCheckInfo
    {
        public bool IsUpdateAvailable { get; set; }
        public Version CurrentVersion { get; set; }
        public Version RemoteVersion { get; set; }
        public string RemoteVersionText { get; set; }
        public string DownloadUrl { get; set; }
        public string ExpectedSha256 { get; set; }
        public string ReleaseNotes { get; set; }
        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// GitHub (mehmethalitay/nmdraw) üzerinden çalışan otomatik sürüm kontrolü ve kendi kendini güncelleme servisi:
    /// 1) Geliştirici yeni bir özellik eklediğinde 'scripts/publish-update.ps1' ile GitHub Release + version.json yayınlar.
    /// 2) Diğer tüm bilgisayarlarda açık olan NMDRAW uygulamaları açılışta (veya 'Güncelle' butonuyla) son sürümü algılar,
    ///    ZIP paketini indirir, doğrular ve uygulamayı saniyeler içinde yeni sürüme yükseltip yeniden başlatır.
    /// </summary>
    public class AppUpdateService
    {
        public const string GithubRepoOwner = "mehmethalitay";
        public const string GithubRepoName = "nmdraw";
        public const string ReleaseAssetName = "NMDRAW-Release.zip";

        private static readonly string LatestReleaseApiUrl =
            string.Format("https://api.github.com/repos/{0}/{1}/releases/latest", GithubRepoOwner, GithubRepoName);

        private static readonly string RawManifestUrl =
            string.Format("https://raw.githubusercontent.com/{0}/{1}/main/version.json", GithubRepoOwner, GithubRepoName);

        static AppUpdateService()
        {
            try
            {
                // Windows 7 SP1 / 10 / 11 üzerinde GitHub TLS 1.2 bağlantısını garantile
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
            }
        }

        public static Version GetCurrentVersion()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);
        }

        public static string GetCurrentVersionDisplay()
        {
            var v = GetCurrentVersion();
            return string.Format(CultureInfo.InvariantCulture, "v{0}.{1}.{2}", v.Major, v.Minor, v.Build);
        }

        public Task<UpdateCheckInfo> CheckForUpdatesAsync()
        {
            return Task.Run(() => CheckForUpdatesSync());
        }

        public UpdateCheckInfo CheckForUpdatesSync()
        {
            Version current = GetCurrentVersion();
            var candidates = new List<UpdateCheckInfo>();
            string lastErr = null;

            // 1. Kaynak: GitHub Releases API (CDN gecikmesiz anlık son sürüm)
            try
            {
                string json = DownloadStringWithHeaders(LatestReleaseApiUrl);
                var fromApi = ParseGithubReleaseJson(json, current);
                if (fromApi != null && fromApi.RemoteVersion != null && !string.IsNullOrWhiteSpace(fromApi.DownloadUrl))
                    candidates.Add(fromApi);
            }
            catch (Exception ex)
            {
                lastErr = ex.Message;
            }

            // 2. Kaynak: Repo içindeki version.json manifesti (API limitine karşı yedek + SHA256 doğrulama)
            try
            {
                string bustUrl = RawManifestUrl + "?t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
                string json = DownloadStringWithHeaders(bustUrl);
                var fromManifest = ParseManifestJson(json, current);
                if (fromManifest != null && fromManifest.RemoteVersion != null && !string.IsNullOrWhiteSpace(fromManifest.DownloadUrl))
                    candidates.Add(fromManifest);
            }
            catch (Exception ex)
            {
                if (lastErr == null) lastErr = ex.Message;
            }

            if (candidates.Count == 0)
            {
                return new UpdateCheckInfo
                {
                    IsUpdateAvailable = false,
                    CurrentVersion = current,
                    RemoteVersion = current,
                    RemoteVersionText = GetCurrentVersionDisplay(),
                    ErrorMessage = lastErr
                };
            }

            var best = candidates.OrderByDescending(c => c.RemoteVersion).First();
            // SHA256 manifestte varsa birleştir
            if (string.IsNullOrWhiteSpace(best.ExpectedSha256))
            {
                var withHash = candidates.FirstOrDefault(c => c.RemoteVersion == best.RemoteVersion && !string.IsNullOrWhiteSpace(c.ExpectedSha256));
                if (withHash != null)
                    best.ExpectedSha256 = withHash.ExpectedSha256;
            }

            best.IsUpdateAvailable = best.RemoteVersion > current;
            return best;
        }

        public Task<string> DownloadAndPrepareSelfUpdateAsync(
            UpdateCheckInfo updateInfo,
            IEnumerable<string> reopenDxfFiles,
            Action<string> statusCallback = null)
        {
            return Task.Run(() => DownloadAndPrepareSelfUpdateSync(updateInfo, reopenDxfFiles, statusCallback));
        }

        private string DownloadAndPrepareSelfUpdateSync(
            UpdateCheckInfo updateInfo,
            IEnumerable<string> reopenDxfFiles,
            Action<string> statusCallback)
        {
            if (updateInfo == null || string.IsNullOrWhiteSpace(updateInfo.DownloadUrl))
                throw new InvalidOperationException("Geçerli bir güncelleme indirme adresi bulunamadı.");

            string verTag = (updateInfo.RemoteVersionText ?? "latest").TrimStart('v', 'V');
            string stagingRoot = Path.Combine(Path.GetTempPath(), "NMDRAW_Update_" + verTag + "_" + Process.GetCurrentProcess().Id);
            if (Directory.Exists(stagingRoot))
                Directory.Delete(stagingRoot, recursive: true);
            Directory.CreateDirectory(stagingRoot);

            string zipPath = Path.Combine(stagingRoot, ReleaseAssetName);
            statusCallback?.Invoke("Yeni sürüm indiriliyor (" + updateInfo.RemoteVersionText + ")...");
            DownloadFileWithHeaders(updateInfo.DownloadUrl, zipPath);

            var fi = new FileInfo(zipPath);
            if (!fi.Exists || fi.Length < 10240)
                throw new InvalidDataException("İndirilen güncelleme paketi eksik veya bozuk.");

            if (!string.IsNullOrWhiteSpace(updateInfo.ExpectedSha256))
            {
                statusCallback?.Invoke("Paket bütünlüğü (SHA-256) doğrulanıyor...");
                string actualHash = ComputeFileSha256(zipPath);
                if (!string.Equals(actualHash, updateInfo.ExpectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("İndirilen güncelleme paketinin SHA-256 özeti uyuşmuyor.");
            }

            string extractDir = Path.Combine(stagingRoot, "extracted");
            statusCallback?.Invoke("Güncelleme dosyaları çıkartılıyor...");
            ZipFile.ExtractToDirectory(zipPath, extractDir);

            // ZIP kökünde veya tek alt klasörde NMDRAW.exe'yi bul
            string sourceDir = extractDir;
            if (!File.Exists(Path.Combine(sourceDir, "NMDRAW.exe")))
            {
                string foundExe = Directory.GetFiles(extractDir, "NMDRAW.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (string.IsNullOrEmpty(foundExe))
                    throw new FileNotFoundException("Güncelleme paketinin içinde NMDRAW.exe bulunamadı.");
                sourceDir = Path.GetDirectoryName(foundExe);
            }

            string targetAppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            string targetExe = DxfFileAssociationService.GetCurrentExecutablePath();
            int currentPid = Process.GetCurrentProcess().Id;

            var argBuilder = new StringBuilder();
            if (reopenDxfFiles != null)
            {
                foreach (string dxf in reopenDxfFiles.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (argBuilder.Length > 0) argBuilder.Append(' ');
                    argBuilder.Append('"').Append(dxf).Append('"');
                }
            }

            // Mevcut süreç kapandıktan hemen sonra dosyaları kopyalayıp yeni sürümü başlatan yardımcı betik
            string cmdPath = Path.Combine(stagingRoot, "apply_update.cmd");
            var script = new StringBuilder();
            script.AppendLine("@echo off");
            script.AppendLine("chcp 65001 >nul");
            script.AppendLine("set /aTRIES=0");
            script.AppendLine(":WAITLOOP");
            script.AppendLine(string.Format(CultureInfo.InvariantCulture, "tasklist /FI \"PID eq {0}\" 2>NUL | find /I \"{0}\" >NUL", currentPid));
            script.AppendLine("if \"%ERRORLEVEL%\"==\"0\" (");
            script.AppendLine("  set /a TRIES+=1");
            script.AppendLine("  if %TRIES% LSS 25 (");
            script.AppendLine("    ping 127.0.0.1 -n 2 >NUL");
            script.AppendLine("    goto WAITLOOP");
            script.AppendLine("  )");
            script.AppendLine(")");
            script.AppendLine(string.Format("xcopy /E /Y /I /Q \"{0}\\*\" \"{1}\\\" >NUL", sourceDir, targetAppDir));
            if (argBuilder.Length > 0)
                script.AppendLine(string.Format("start \"\" \"{0}\" {1}", targetExe, argBuilder.ToString()));
            else
                script.AppendLine(string.Format("start \"\" \"{0}\"", targetExe));
            script.AppendLine("ping 127.0.0.1 -n 3 >NUL");
            script.AppendLine(string.Format("rmdir /S /Q \"{0}\" 2>NUL", stagingRoot));

            File.WriteAllText(cmdPath, script.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return cmdPath;
        }

        public static void LaunchPreparedUpdater(string cmdPath)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/C \"" + cmdPath + "\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        private static string DownloadStringWithHeaders(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "NMDRAW-AutoUpdater/" + GetCurrentVersionDisplay();
            req.Accept = "application/vnd.github+json, application/json, */*";
            req.Timeout = 12000;
            req.ReadWriteTimeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static void DownloadFileWithHeaders(string url, string destinationPath)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "NMDRAW-AutoUpdater/" + GetCurrentVersionDisplay();
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var inStream = resp.GetResponseStream())
            using (var outStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                inStream.CopyTo(outStream);
            }
        }

        private static UpdateCheckInfo ParseGithubReleaseJson(string json, Version current)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            string tag = ExtractJsonStringField(json, "tag_name");
            if (!TryParseVersionTag(tag, out Version remoteVer))
                return null;

            string notes = ExtractJsonStringField(json, "body");
            string assetUrl = null;

            // browser_download_url alanlarından .zip olanı seç
            var matches = Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"");
            foreach (Match m in matches)
            {
                string u = UnescapeJsonString(m.Groups[1].Value);
                if (u.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    assetUrl = u;
                    if (u.IndexOf(ReleaseAssetName, StringComparison.OrdinalIgnoreCase) >= 0)
                        break;
                }
            }

            return new UpdateCheckInfo
            {
                CurrentVersion = current,
                RemoteVersion = remoteVer,
                RemoteVersionText = "v" + remoteVer.ToString(3),
                DownloadUrl = assetUrl,
                ReleaseNotes = notes ?? string.Empty
            };
        }

        private static UpdateCheckInfo ParseManifestJson(string json, Version current)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            string verStr = ExtractJsonStringField(json, "version");
            if (!TryParseVersionTag(verStr, out Version remoteVer))
                return null;

            return new UpdateCheckInfo
            {
                CurrentVersion = current,
                RemoteVersion = remoteVer,
                RemoteVersionText = "v" + remoteVer.ToString(3),
                DownloadUrl = ExtractJsonStringField(json, "downloadUrl"),
                ExpectedSha256 = ExtractJsonStringField(json, "sha256"),
                ReleaseNotes = ExtractJsonStringField(json, "notes") ?? string.Empty
            };
        }

        public static bool TryParseVersionTag(string raw, out Version parsed)
        {
            parsed = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string clean = raw.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            if (dash > 0) clean = clean.Substring(0, dash);

            if (Version.TryParse(clean, out Version v))
            {
                parsed = new Version(v.Major, v.Minor, Math.Max(0, v.Build));
                return true;
            }
            return false;
        }

        private static string ExtractJsonStringField(string json, string fieldName)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(fieldName) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            return m.Success ? UnescapeJsonString(m.Groups[1].Value) : null;
        }

        private static string UnescapeJsonString(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s
                .Replace("\\/", "/")
                .Replace("\\r\\n", "\n")
                .Replace("\\n", "\n")
                .Replace("\\t", "\t")
                .Replace("\\\"", "\"")
                .Replace("\\\\", "\\");
        }

        private static string ComputeFileSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
