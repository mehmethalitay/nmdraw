---
description: NMDRAW (Strafor CNC 2D CAD) mimari kuralları, Faz 1-7 proje hafızası ve çoklu cihaz geliştirme standartları.
---

# NMDRAW — Antigravity AI Proje Hafızası ve Mimari Kurallar

Bu dosya **Google Antigravity IDE** tarafından her cihazda otomatik olarak yüklenir. Kullanıcı farklı bir bilgisayardan geliştirmeye devam ettiğinde aşağıdaki mimari kurallara %100 sadık kal.

## 1. İletişim ve Dil Kuralı
- Kullanıcıyla her zaman **Türkçe**, net ve özlü iletişim kur.
- Yanıtlarda referans verilen tüm dosyalar tıklanabilir `file://` bağlantısı olarak verilmelidir.

## 2. Kesin Platform ve Paket Sınırları (Değiştirilemez)
- **Hedef Çerçeve:** `<TargetFramework>net48</TargetFramework>` (Windows 7 SP1, Windows 10 ve Windows 11 tam uyumlu), `<LangVersion>8.0</LangVersion>`, `<UseWPF>true</UseWPF>`, yerleşik `System.Drawing` referansı.
- **Sabit NuGet Paket Sürümleri:**
  - `SkiaSharp` `v2.88.8` & `SkiaSharp.Views.WPF` `v2.88.8`
  - `netDxf` `v3.0.1` (Not: `Polyline2D` koleksiyon adı `.Vertexes`'dir; `AcDbRotatedDimension` okuma yaması `DxfService.cs` içindedir.)
  - `Clipper2` `v1.4.0` (64-bit tamsayı ölçeği `10000.0` = `0.0001 mm` hassasiyet.)
  - `Microsoft.NETFramework.ReferenceAssemblies` `v1.0.3` (Visual Studio kurulu olmayan cihazlarda dahi tek başına .NET SDK ile derlenebilmesi için zorunludur.)
- **Çıktı Formatı:** Daima saf **AutoCAD 2007 DXF (`AC1021` / R2007)** (`SheetCAM -> Mach3` sıcak tel / strafor CNC iş akışı).

## 3. Kritik Mühendislik ve Arayüz Kuralları
1. **0.001 mm Mikro-Zoom & SkiaSharp Çizimi (`Rendering/`):**
   - `SKCanvas.Scale()` / `Translate()` matrislerini büyük dünya koordinatlarıyla asla kullanma (32-bit `float` titremesi yapar). Tüm dönüşümleri CPU üzerinde 64-bit `double` matematikle `ViewportCamera.WorldToScreen(...)` üzerinden hesapla.
   - Çizgi kalınlıkları sabit ekran pikseli (`1.5f px`) olmalıdır.
   - **İmleç (`DrawCrosshair`):** Boydan boya ekran çizgisi KULLANMA. AutoCAD 2026 tarzı **kısa çubuklu (`28 px` kol uzunluğu)** artı imleç ve seçim modunda merkezde **`8x8 px` Pickbox** kullan.
2. **Üst Şerit (Ribbon) & Karanlık Tema (`App.xaml`, `UI/MainWindow.xaml`):**
   - Yatay `ScrollViewer` kullanma; tüm 3 sekme (`Giriş (Home)`, `CNC & Kontur`, `Görünüm & Yardımcılar`) `1250 px` genişliğin altında kaydırmasız sığmalıdır.
   - `TabItem` stilinde asla `Focusable="False"` kullanma (WPF `TabItem` fare tıklamasını engeller); bunun yerine `FocusVisualStyle="{x:Null}"` kullan.
   - Tüm `ComboBox` ve `ComboBoxItem` kontrolleri `App.xaml` içindeki karanlık şablonu (`#16181D` arka plan, `#F3F4F6` parlak yazı) kullanmalıdır.
3. **Seçim, Klavye Odak ve Serbest Dönüş (`Tools/`):**
   - **Seçim:** Hem boş alana basılı tutmadan **iki tıklamalı dikdörtgen seçim** hem de basılı sürüklemeli **dikdörtgen seçim** çalışmalıdır (`DragThreshold = 5.0 px`, `PickboxRadius = 8.0 px`; serbest Lasso kapalıdır).
   - **Serbest Sonsuz Dönüş:** `RotateTool` (`RO`) ve `MirrorTool` (`MI`) açı/eksen belirleme adımlarında `Ortho`, `Polar`, `Otrack` ve `OSNAP` açı kilitlerini devre dışı bırakarak 360° her açıda takılmadan akıcı dönmelidir (yalnızca `Shift` basılıysa 90° kilitlenir).
   - **Odak Koruması:** `MainWindow.PreviewKeyDown` içinde `if (Keyboard.FocusedElement is TextBox) return;` kuralını koru.
4. **CNC Özel Araçları (`MHA` & `Trim` & `DxfImportSanitizer`):**
   - **`MHA` (`MhaGeometrySlicer.cs`, `MhaTrimmerTool.cs`):** `"MHAY_KESIM"` katmanında (Kırmızı / ACI 1) `0.001 mm` kanal açar; kesici köprü çizgilerinin boşlukta kalan uçları kontur temas noktalarından **otomatik traşlanıp kısaltılır** (boşluğa taşan uç bırakılmaz).
   - **`Trim` (`TrimTool.cs`):** Tek tıklama, sürükleme (*Fence*) ve dikdörtgen kutu seçiminde kesişen alt parçaların yanı sıra iç kesişimi kalmamış tekil çizgileri ve `Polyline` kenarlarını da eksiksiz budar/siler.
   - **`DxfImportSanitizer.cs`:** Harici DXF dosyalarındaki `Ellipse` (G1 teğet Biarc `Bulge`, sapma `< 0.005 mm`), `Spline` (`0.01 mm` adaptif), iç içe `Insert/Block`, `MText`, `Polyline2D/3D` ve `Solid/Trace` nesnelerini `Z = 0` düzleminde kayıpsız içeri alır.
   - **`NEST` (`NestingEngine.cs`, `NestingTool.cs`):** Seçilen şeklin gerçek katı siluetini `Clipper2` ile çıkarır; söve/kartonpiyer gibi içbükey profilleri `0° + 180°` (ve `90° + 270°`) karşılıklı iç içe kenetleyerek ve kalan kenar boşluklarını doldurarak belirtilen plaka/çerçeve alanında çıkabilecek maksimum parça adedini canlı önizlemeyle hesaplayıp yerleştirir.
   - **4K Otomatik Sığdırmalı Ekran Görüntüsü (`CanvasScreenshotService.cs`):** Kullanıcının canlı kamera zoom/pan konumunu bozmadan tüm görünür çizimi `3840 × 2160` (4K) çerçeveye otomatik sığdırır, imleç/HUD/seçim parlaması olmadan `.png`/`.jpg` kaydeder ve Windows panosuna (`Ctrl+V`) kopyalar (`Ctrl+P` / `PNG`).

## 4. Derleme Komutu (Her Cihazda Tek Komut)
Projeyi derlemek ve hem `Debug` hem `Release` EXE çıktılarını (arka planda uygulama açık olsa bile kilitlenmeden) güncellemek için:
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
```
