<p align="center">
  <img src="docs/nmdraw-banner.png" alt="NMDRAW Logo" width="280"/>
</p>

<h1 align="center">NMDRAW — Strafor CNC 2D CAD</h1>

<p align="center">
  Endüstriyel sıcak tel / strafor CNC kesim makineleri (<b>DXF R2007 → SheetCAM → Mach3</b>) için geliştirilmiş, <b>0.001 mm</b> mikro-hassasiyetli, 60 FPS SkiaSharp tabanlı masaüstü 2D CAD yazılımı.
</p>

---

## Öne Çıkan Özellikler

- **60 FPS Mikro-Hassasiyetli Çizim Motoru:** 64-bit `double` kamera matematiği ile `0.001 mm` (1 mikron) boşluklarda sıfır titreme ve sabit ekran pikselli çizgiler.
- **Evrensel `MHA` Köprü / Kanal Kesici (`MHAY_KESIM`):** Kapalı iç konturlara tek tıklamayla `0.001 mm` tel giriş-çıkış kanalı açar; köprü çizgilerinin boşluğa taşan uçlarını temas noktalarından **otomatik traşlayıp kısaltır**.
- **Net Hedef Boyutlu `SCALE (SC)` ve Tek Eksen Ölçekleme (`SCX`):** Bir çizimi örneğin X ekseninde net **`140 cm` (`1400 mm`)** yapmak için üst çubuktan `mm`/`cm` seçerek veya `X=140cm` yazarak hem orantılı (`SC`) hem de diğer ekseni bozmadan **yalnızca tek eksende (`SCX`)** ölçekler.
- **Sekmeli Çoklu Çizim Çalışma Alanı (`Ctrl+T` / `Ctrl+W` / `Ctrl+Tab`):** Birden fazla `.dxf` dosyasını ve çizimi aynı pencerede ayrı sekmelerde bağımsız kamera ve geri alma (`Ctrl+Z`) geçmişiyle yönetir.
- **Tüm Araçlarda Anlık Eksen Yönü Kilidi (`F8` / `Shift`):** `Rotate`, `Scale`, `SCX`, `Mirror`, `Move`, `Copy`, `Line`, `Polyline` ve tutamaç (`Grip`) düzenleme sırasında `F8` veya `Shift` ile eksen kilidi anlık açılıp kapatılır.
- **Windows Varsayılan `.DXF` İlişkilendirme & GitHub Otomatik Güncelleme:** Tek tıkla Windows'ta `.dxf` dosyaları için varsayılan program olur; yeni bir geliştirme yayınlandığında (`publish-update.ps1`) diğer bilgisayarlarda kurulu NMDRAW uygulamaları yeni sürümü algılayıp tek tıkla otomatik güncellenir.
- **Akıllı İç İçe Kenetlemeli Otomatik Dizilim (`NEST` — Kaç Adet Çıkar?):** Seçilen söve/kartonpiyer veya özel kesim profilini `Clipper2` gerçek-şekil çarpışma motoruyla `0° + 180°` karşılıklı iç içe kenetleyerek girilen plaka ölçüsünden (veya çizimdeki mevcut dikdörtgen çerçeveden) maksimum kaç adet çıkacağını ve verim yüzdesini anlık hesaplar.
- **Tam Ekrana Sığdırılmış 4K Ekran Görüntüsü (`Ctrl+P` / `PNG`):** Canlı çizim kamerasını bozmadan tüm çizim alanını otomatik kadraja sığdırır (`Auto-Fit Extents`), yüksek çözünürlüklü `3840 × 2160` (4K) PNG/JPG olarak kaydeder ve anında yapıştırmak üzere panoya kopyalar.
- **Kayıpsız Harici DXF İçe Aktarma (`DxfImportSanitizer`):** CorelDRAW, Illustrator, AutoCAD ve SolidWorks kaynaklı `Ellipse` (G1 teğet Biarc `Bulge`, `< 0.005 mm` sapma), `Spline` (`0.01 mm` adaptif), iç içe `Block/Insert`, `MText` ve `Solid/Trace` nesnelerini `Z = 0` düzleminde kayıpsız içeri alır.
- **CNC Kontur Hazırlama Araçları:** `Overkill` (çakışan çizgi temizliği), `Pedit Join` (`G02/G03` bulge koruyarak kontur birleştirme), `Modify Text Explode` (`TXTEXP` — sistem fontu, kalın/italik ve harf aralığı destekli vektör yazı patlatma), `Break at Point` (`BR`) ve `Açık Kontur Kontrolü`.
- **AutoCAD 2026 Kullanım Deneyimi:** Kaydırmasız 3 sekmeli koyu Ribbon üst şerit, kısa çubuklu Crosshair imleç, imleç üzerinde canlı komut otomatik tamamlama (`F12`), 360° sonsuz serbest `Rotate` / `Mirror`, iki tıklamalı ve sürüklemeli dikdörtgen seçim, genişletilebilir komut geçmişi paneli.

---

## Başka Bir Bilgisayarda Geliştirmeye Devam Etme (Google Antigravity IDE)

Proje içinde **`AGENTS.md`** ve **`.agents/skills/nmdraw-dev/SKILL.md`** dosyaları yer alır. Bu sayede başka bir bilgisayarda aynı Google hesabınızla **Antigravity IDE**'yi açıp bu depoyu klonladığınızda AI asistan tüm proje mimarisini, kuralları ve geçmiş fazları otomatik olarak tanır.

### Yeni Cihazda Kurulum ve Derleme

Visual Studio kurmanıza gerek yoktur; `build.ps1` betiği cihazda `.NET SDK` yoksa kullanıcı klasörüne otomatik indirip hem `Debug` hem `Release` çıktılarını üretir:

```powershell
git clone https://github.com/mehmethalitay/nmdraw.git
cd nmdraw
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

Çalıştırılabilir uygulama:
- `src\NMDRAW\bin\Release\net48\NMDRAW.exe`

---

## Teknik Altyapı
- **Platform:** C# / WPF — `.NET Framework 4.8` (Windows 7 SP1 / Windows 10 / Windows 11 uyumlu)
- **Grafik Motoru:** `SkiaSharp 2.88.8`
- **DXF Motoru:** `netDxf 3.0.1` (`AutoCAD 2007 / AC1021`)
- **Poligon Ofset Motoru:** `Clipper2 1.4.0`
