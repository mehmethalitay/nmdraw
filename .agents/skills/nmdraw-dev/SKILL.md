---
name: nmdraw-dev
description: NMDRAW projesini yeni bir Windows cihazda kurma, kilitli EXE hatası almadan Debug/Release derleme ve otomatik doğrulama testlerini çalıştırma rehberi.
---

# NMDRAW Geliştirme ve Derleme Becerisi (Çoklu Cihaz)

Bu beceriyi `NMDRAW` projesini derlerken, yeni bir bilgisayarda ortam hazırlarken veya geometri/arayüz testleri yazarken kullan.

## 1. Taşınabilir Derleme (`scripts/build.ps1`)
Yeni bir bilgisayarda sistem genelinde `.NET SDK` kurulu olmayabilir. `.\scripts\build.ps1` betiği:
1. Önce sistemdeki `dotnet` SDK'sını, yoksa `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` yolunu kontrol eder.
2. Hiçbiri yoksa resmi `dotnet-install.ps1` ile kullanıcı dizinine (yönetici izni gerektirmeden) `.NET 8 SDK` kurar.
3. Arka planda açık kalan `NMDRAW.exe` süreci varsa NTFS yeniden adlandırma yöntemiyle kilitlenmeyi önler ve hem `bin\Debug\net48\NMDRAW.exe` hem `bin\Release\net48\NMDRAW.exe` dosyalarını sıfır hatayla günceller.

Çalıştırma:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

Yeni bir geliştirme tamamlandığında diğer tüm bilgisayarlarda açık olan NMDRAW uygulamalarına otomatik güncelleme yayınlamak için:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish-update.ps1 -BumpPatch -Notes "Yeni ozellikler eklendi"
```

## 2. Proje Klasör Yapısı
- `src/NMDRAW/Assets/` — Uygulama ikonu (`nmdraw.ico`) ve üst şerit logosu (`nmdraw_logo.png`).
- `src/NMDRAW/Core/` — `CadDocument`, `CadLayer`, `CadColor`, `UndoRedoManager` ve tüm `CadEntity` sınıfları (`CadLine`, `CadPolyline`, `CadCircle`, `CadArc`, `CadText`, `CadDimension`).
- `src/NMDRAW/Geometry/` — `IntersectionSolver`, `MhaGeometrySlicer`, `NestingEngine`, `ClipperOffsetService`, `PeditJoinService`, `OverkillEngine`, `TextExplodeService`, `ContourValidator`, `GripManager`, `SnapEngine`, `TrackingEngine`.
- `src/NMDRAW/IO/` — `DxfService` (2D DXF kayıt/okuma), `DxfImportSanitizer` (Elips, Spline, Blok, MText, Z=0 temizleyici), `DxfFileAssociationService`, `AppUpdateService` ve `CanvasScreenshotService` (4K Auto-Fit ekran görüntüsü).
- `src/NMDRAW/Rendering/` — `ViewportCamera` (64-bit mikro-zoom), `SkiaCanvasRenderer` (60 FPS Skia çizimi & AutoCAD 2026 kısa imleç), `DynamicInputState` (imleç üstü komut & ölçü HUD).
- `src/NMDRAW/Tools/` — Seçim (`SelectionTool`), Çizim (`Line`, `Polyline`, `Rectangle`, `Circle`, `Arc`, `Text`, `Dimension`) ve Düzenleme (`Move`, `Copy`, `Rotate`, `Mirror`, `Scale`, `Offset`, `Trim`, `Extend`, `Fillet`, `Array`, `Nesting`, `MhaTrimmer`, `BreakAtPoint`, `MatchProperties`, `Explode`, `PeditJoin`, `TextExplode`, `Overkill`, `TextEdit`) araçları.
- `src/NMDRAW/UI/` — `MainWindow.xaml` (3 sekmeli Ribbon + Sağ Özellikler Paneli), `CommandLineBox` (genişletilebilir komut paneli), `StatusBarControl`, `ShortcutHelpDialog`.
