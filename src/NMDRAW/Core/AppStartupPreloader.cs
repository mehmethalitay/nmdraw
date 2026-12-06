using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;
using NMDRAW.Core.Entities;
using NMDRAW.Geometry;
using NMDRAW.IO;
using NMDRAW.Rendering;
using NMDRAW.UI;

namespace NMDRAW.Core
{
    /// <summary>
    /// Açılış ekranı (1.7 sn Splash) gösterilirken arka planda paralel olarak çalışan
    /// bellek, çok çekirdekli JIT, SkiaSharp grafik motoru, hazır şekil/emoji vektör kütüphanesi,
    /// sistem yazı tipleri, Clipper2/Nesting geometri çözücüleri ve DXF/DWG dosya motoru ön-hazırlayıcısı.
    /// </summary>
    public static class AppStartupPreloader
    {
        private static int _warmupStarted;
        public static bool IsWarmupCompleted { get; private set; }

        /// <summary>
        /// Uygulama başlar başlamaz (< 1 ms) düşük gecikmeli GC, ThreadPool hazır iş parçacığı havuzu
        /// ve .NET Multicore JIT önbelleğini devreye alır.
        /// </summary>
        public static void InitializeRuntimeStability()
        {
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string jitDir = Path.Combine(localAppData, "NMDRAW", "JitCache");
                if (!Directory.Exists(jitDir))
                    Directory.CreateDirectory(jitDir);

                ProfileOptimization.SetProfileRoot(jitDir);
                ProfileOptimization.StartProfile("nmdraw_startup.jit");
            }
            catch
            {
            }

            try
            {
                // Etkileşimli 60 FPS çizim ve yakınlaştırmada tam duraksamalı GC takılmalarını önle
                GCSettings.LatencyMode = GCLatencyMode.Interactive;
            }
            catch
            {
            }

            try
            {
                ThreadPool.GetMinThreads(out int minWorkers, out int minIo);
                int targetWorkers = Math.Max(minWorkers, Math.Min(32, Math.Max(8, Environment.ProcessorCount * 2)));
                int targetIo = Math.Max(minIo, 8);
                ThreadPool.SetMinThreads(targetWorkers, targetIo);
            }
            catch
            {
            }

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
            }
        }

        /// <summary>
        /// Açılış görseli ekrandayken tüm ağır alt sistemleri paralel görevlerle belleğe ve JIT önbelleğine hazırlar.
        /// Her alt görev kendi içinde yalıtılmıştır; hiçbir hata açılışı engelleyemez.
        /// </summary>
        public static async Task WarmupAllSubsystemsAsync()
        {
            if (Interlocked.Exchange(ref _warmupStarted, 1) != 0)
                return;

            var tasks = new[]
            {
                Task.Run(SafeWarmupSkiaAndFonts),
                Task.Run(SafeWarmupShapesAndEmojis),
                Task.Run(SafeWarmupGeometryAndNesting),
                Task.Run(SafeWarmupCadFileEnginesAndTempHygiene)
            };

            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);

                // Ön-yükleme sırasında oluşan kısa ömürlü geçici nesneleri bloklamadan süpür; kalıcı önbellekleri RAM'de tut
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
                IsWarmupCompleted = true;
            }
            catch
            {
                IsWarmupCompleted = true;
            }
        }

        private static void SafeWarmupSkiaAndFonts()
        {
            try
            {
                SkiaCanvasRenderer.WarmupEngine();
            }
            catch
            {
            }

            try
            {
                MainWindow.WarmupSystemFonts();
            }
            catch
            {
            }
        }

        private static void SafeWarmupShapesAndEmojis()
        {
            try
            {
                ShapeLibraryService.WarmupCatalog();
            }
            catch
            {
            }
        }

        private static void SafeWarmupGeometryAndNesting()
        {
            try
            {
                var rect = new CadPolyline(new[]
                {
                    new PolylineVertex(new Point2D(0, 0), 0.0),
                    new PolylineVertex(new Point2D(20, 0), 0.0),
                    new PolylineVertex(new Point2D(20, 15), 0.0),
                    new PolylineVertex(new Point2D(0, 15), 0.0)
                }, isClosed: true);

                var offsetSvc = new ClipperOffsetService();
                offsetSvc.OffsetEntity(rect, 2.0, new Point2D(30, 30));

                IntersectionSolver.IntersectLineLine(
                    new Point2D(0, 0), new Point2D(20, 20),
                    new Point2D(0, 20), new Point2D(20, 0));

                var nestEngine = new NestingEngine();
                nestEngine.ComputeBestNesting(
                    new List<CadEntity> { rect },
                    new NestingParameters
                    {
                        SheetWidth = 50.0,
                        SheetHeight = 40.0,
                        PartSpacing = 1.0,
                        EdgeMargin = 0.0,
                        LayoutMethod = NestLayoutMethod.AutoMax
                    });

                var doc = new CadDocument();
                doc.AddEntityWithUndo(rect);
                ContourValidator.Analyze(doc, ContourValidator.DefaultTolerance, checkUncutCrossings: true);

                var overkill = new OverkillEngine();
                overkill.Execute(new List<CadEntity>
                {
                    new CadLine(new Point2D(0, 0), new Point2D(10, 0)),
                    new CadLine(new Point2D(5, 0), new Point2D(15, 0))
                });

                var snap = new SnapEngine();
                snap.FindSnap(doc, new Point2D(0.1, 0.1), 2.0, null, null);
            }
            catch
            {
            }
        }

        private static void SafeWarmupCadFileEnginesAndTempHygiene()
        {
            try
            {
                // netDxf ve ACadSharp (DWG) meclislerini ve dahili kod sayfası tablolarını belleğe yükle
                var dxf = new netDxf.DxfDocument(netDxf.Header.DxfVersion.AutoCad2007);
                dxf.Entities.Add(new netDxf.Entities.Line(new netDxf.Vector2(0, 0), new netDxf.Vector2(10, 10)));

                var dwg = new ACadSharp.CadDocument();
                _ = dwg.Layers.Count;
            }
            catch
            {
            }

            try
            {
                // Önceki güncellemelerden kalmış eski geçici klasörleri güvenli şekilde temizle
                int currentPid = Process.GetCurrentProcess().Id;
                string tempRoot = Path.GetTempPath();
                foreach (string dir in Directory.GetDirectories(tempRoot, "NMDRAW_Update_*"))
                {
                    try
                    {
                        if (dir.EndsWith("_" + currentPid.ToString(), StringComparison.Ordinal))
                            continue;
                        var info = new DirectoryInfo(dir);
                        if ((DateTime.UtcNow - info.LastWriteTimeUtc).TotalMinutes > 10.0)
                            Directory.Delete(dir, recursive: true);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }
    }
}
