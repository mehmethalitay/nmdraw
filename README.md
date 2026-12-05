<p align="center">
  <img src="docs/nmdraw-banner.png" alt="NMDRAW Logo" width="280"/>
</p>

<h1 align="center">NMDRAW — 2D CAD</h1>

<p align="center">
  <b>0.001 mm</b> mikro-hassasiyetli, 60 FPS SkiaSharp tabanlı masaüstü <b>2D CAD</b> çizim yazılımı.
</p>

---

## Öne Çıkan Özellikler

- **60 FPS Mikro-Hassasiyetli 2D Çizim Motoru:** 64-bit `double` kamera matematiği ile `0.001 mm` (1 mikron) boşluklarda sıfır titreme ve sabit ekran pikselli çizgiler.
- **Sekmeli Çoklu Çizim Çalışma Alanı (`Ctrl+T` / `Ctrl+W` / `Ctrl+Tab`):** Birden fazla `.dxf` dosyasını ve çizimi aynı pencerede ayrı sekmelerde bağımsız kamera ve geri alma (`Ctrl+Z`) geçmişiyle yönetir.
- **Net Hedef Boyutlu `SCALE (SC)` ve Tek Eksen Ölçekleme (`SCX`):** Bir çizimi örneğin X ekseninde net **`140 cm` (`1400 mm`)** yapmak için üst çubuktan `mm`/`cm` seçerek veya `X=140cm` yazarak hem orantılı (`SC`) hem de diğer ekseni bozmadan **yalnızca tek eksende (`SCX`)** ölçekler.
- **Tüm Araçlarda Anlık Eksen Yönü Kilidi (`F8` / `Shift`):** `Rotate`, `Scale`, `SCX`, `Mirror`, `Move`, `Copy`, `Line`, `Polyline` ve tutamaç (`Grip`) düzenleme sırasında `F8` veya `Shift` ile eksen kilidi anlık açılıp kapatılır.
- **Akıllı İç İçe Kenetlemeli Otomatik Dizilim (`NEST` — Kaç Adet Çıkar?):** Seçilen şekli `Clipper2` gerçek-şekil çarpışma motoruyla `0° + 180°` karşılıklı iç içe kenetleyerek girilen alan ölçüsünden (veya çizimdeki mevcut dikdörtgen çerçeveden) maksimum kaç adet çıkacağını ve verim yüzdesini anlık hesaplar.
- **Tam Ekrana Sığdırılmış 4K Ekran Görüntüsü (`Ctrl+P` / `PNG`):** Canlı çizim kamerasını bozmadan tüm çizim alanını otomatik kadraja sığdırır, `3840 × 2160` (4K) PNG/JPG olarak kaydeder ve panoya kopyalar.
- **Evrensel `MHA` Kanal Aracı:** Kapalı iç konturlara tek tıklamayla `0.001 mm` köprü kanalı açar; çizgilerin boşluğa taşan uçlarını temas noktalarından otomatik traşlayıp kısaltır.
- **Kayıpsız Harici DXF İçe Aktarma & Kontur Araçları:** `Ellipse`, `Spline`, `Block/Insert`, `MText` nesnelerini kayıpsız içeri alır; `Overkill`, `Pedit Join` (`PE`), `Modify Text Explode` (`TXTEXP`), `Break at Point` (`BR`) ve `Kontur Kontrolü` araçlarını içerir.
- **Windows Varsayılan `.DXF` İlişkilendirme & Otomatik Güncelleme:** Tek tıkla Windows'ta `.dxf` dosyaları için varsayılan program olur; yeni sürüm yayınlandığında diğer cihazlardaki uygulamalar tek tıkla kendini günceller.

---

## Başka Bir Bilgisayarda Geliştirmeye Devam Etme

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
- **DXF Motoru:** `netDxf 3.0.1`
- **Geometri & Ofset Motoru:** `Clipper2 1.4.0`
