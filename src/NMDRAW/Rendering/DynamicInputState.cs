using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NMDRAW.Core;
using NMDRAW.Geometry;
using NMDRAW.Tools;
using SkiaSharp;

namespace NMDRAW.Rendering
{
    public struct CommandCatalogEntry
    {
        public string Alias;
        public string FullName;
        public string Description;

        public CommandCatalogEntry(string alias, string fullName, string description)
        {
            Alias = alias;
            FullName = fullName;
            Description = description;
        }
    }

    /// <summary>
    /// Sıfır gecikmeli, imlece kilitli AutoCAD 2026 Dynamic Input (F12) sistemi:
    /// 1) Boşta harf yazıldığında imleç yanında canlı komut kutusu ve otomatik tamamlama (Autocomplete) listesi açar.
    /// 2) Komut aktifken adım açıklamasını (Prompt) ve [ Uzunluk / Değer ] + [ Açı ° ] kutularını gösterir.
    /// </summary>
    public class DynamicInputState
    {
        public enum ActiveBox
        {
            Length,
            Angle
        }

        public static readonly CommandCatalogEntry[] CommandCatalog =
        {
            new CommandCatalogEntry("L",        "LINE",        "Çizgi Çiz"),
            new CommandCatalogEntry("PL",       "POLYLINE",    "Birleşik Çizgi / Kapalı Kontur"),
            new CommandCatalogEntry("REC",      "RECTANG",     "Dikdörtgen Çiz (Kapalı Kontur)"),
            new CommandCatalogEntry("C",        "CIRCLE",      "Çember Çiz"),
            new CommandCatalogEntry("A",        "ARC",         "3 Nokta / Merkez Yay"),
            new CommandCatalogEntry("T",        "TEXT",        "Zengin Metin Ekle"),
            new CommandCatalogEntry("SEKIL",    "SHAPES",      "Hazır Şekil & Emoji Kütüphanesi (400+ Kapalı Kontur Şekil)"),
            new CommandCatalogEntry("EMOJI",    "EMOJI",       "Vektörel Emoji & Sembol Kütüphanesi"),
            new CommandCatalogEntry("ED",       "DDEDIT",      "Metin İçeriğini Düzenle"),
            new CommandCatalogEntry("DLI",      "DIMLINEAR",   "Doğrusal Ölçülendirme"),
            new CommandCatalogEntry("TR",       "TRIM",        "Hızlı Budama / Sürükle-Kes"),
            new CommandCatalogEntry("EX",       "EXTEND",      "En Yakın Sınıra Uzat"),
            new CommandCatalogEntry("M",        "MOVE",        "Seçili Nesneleri Taşı"),
            new CommandCatalogEntry("CO",       "COPY",        "Çoklu Kopyala"),
            new CommandCatalogEntry("RO",       "ROTATE",      "Merkez Etrafında Döndür"),
            new CommandCatalogEntry("MI",       "MIRROR",      "Eksene Göre Aynala"),
            new CommandCatalogEntry("O",        "OFFSET",      "Paralel Kontur Ötele"),
            new CommandCatalogEntry("F",        "FILLET",      "Köşe Kapat (R=0) / Yuvarlat"),
            new CommandCatalogEntry("SC",       "SCALE",       "Ölçekle / Hedef Boyut (X=140cm)"),
            new CommandCatalogEntry("SCX",      "TEKEKSEN",    "Tek Eksende Net Ölçekle (X / Y)"),
            new CommandCatalogEntry("AR",       "ARRAY",       "Canlı Dikdörtgen / Polar Array"),
            new CommandCatalogEntry("MA",       "MATCHPROP",   "Özellik Eşleştir (Fırça)"),
            new CommandCatalogEntry("BR",       "BREAK",       "Seçili Noktadan Böl"),
            new CommandCatalogEntry("MHA",      "MHA",         "Köprü / Kanal Aracı (0.001 mm)"),
            new CommandCatalogEntry("NEST",     "DIZILIM",     "En İyi Yerleştirme / Kaç Adet Çıkar"),
            new CommandCatalogEntry("PNG",      "GORUNTU",     "Tam Sığdırılmış 4K Ekran Görüntüsü"),
            new CommandCatalogEntry("IMPORT",   "ICEAKTAR",    "DWG, DXF, SVG veya Görsel İçe Aktar"),
            new CommandCatalogEntry("EXPORT",   "DISAAKTAR",   "DWG, DXF, SVG, PDF veya PNG Dışa Aktar"),
            new CommandCatalogEntry("IMG2DXF",  "CONVERT",     "PNG/JPG Görseli DXF Vektör Kontura Dönüştür"),
            new CommandCatalogEntry("OS",       "OSNAP",       "Object Snap Yakalama Modları Menüsü"),
            new CommandCatalogEntry("PROFIL",   "DIMSTYLE",    "Kullanıcı Profili & Sabit Ölçü Ayarları"),
            new CommandCatalogEntry("X",        "EXPLODE",     "Birleşik Nesneyi Patlat"),
            new CommandCatalogEntry("PE",       "PEDIT",       "Çizgi ve Yayları Birleştir"),
            new CommandCatalogEntry("TXTEXP",   "TEXTEXPLODE", "Yazıyı Vektör Kontura Patlat"),
            new CommandCatalogEntry("OVERKILL", "OVERKILL",    "Çakışan Çizgileri Temizle"),
            new CommandCatalogEntry("CHECK",    "KONTUR",      "Açık Kontur Uçlarını Denetle"),
            new CommandCatalogEntry("ZE",       "ZOOM",        "Tümünü Ekrana Sığdır"),
            new CommandCatalogEntry("ZS",       "ZOOMSEL",     "Seçili Nesneye Yaklaş")
        };

        private readonly SKPaint _bgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x25, 0x25, 0x26, 0xF0), // #F0252526
            IsAntialias = true
        };

        private readonly SKPaint _dropdownBgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x1E, 0x1E, 0x1E, 0xF4),
            IsAntialias = true
        };

        private readonly SKPaint _selectedRowFillPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x00, 0x78, 0xD7),
            IsAntialias = true
        };

        private readonly SKPaint _inactiveBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.1f,
            Color = new SKColor(0x4A, 0x4E, 0x58),
            IsAntialias = true
        };

        private readonly SKPaint _activeBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.8f,
            Color = new SKColor(0x00, 0xA8, 0xFF), // #00A8FF
            IsAntialias = true
        };

        private readonly SKPaint _lockedBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            Color = new SKColor(0x22, 0xC5, 0x5E),
            IsAntialias = true
        };

        private readonly SKPaint _prefixTextPaint = new SKPaint
        {
            Color = new SKColor(0xA1, 0xA7, 0xB3),
            TextSize = 11.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal)
        };

        private readonly SKPaint _aliasTextPaint = new SKPaint
        {
            Color = new SKColor(0x33, 0xCC, 0xFF),
            TextSize = 11.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        private readonly SKPaint _valueTextPaint = new SKPaint
        {
            Color = SKColors.White,
            TextSize = 12f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        private readonly SKPaint _caretPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            Color = new SKColor(0x00, 0xA8, 0xFF),
            IsAntialias = false
        };

        public bool IsEnabled { get; set; } = true;
        public ActiveBox CurrentBox { get; private set; } = ActiveBox.Length;
        public bool IsCartesianPairMode { get; private set; }
        public string TypedLength { get; private set; } = string.Empty;
        public string TypedAngle { get; private set; } = string.Empty;

        // Boşta imleç üstü komut yazma ve otomatik tamamlama durumu
        public string CommandBuffer { get; private set; } = string.Empty;
        public int SelectedSuggestionIndex { get; private set; }
        public List<CommandCatalogEntry> FilteredSuggestions { get; } = new List<CommandCatalogEntry>();

        // Aktif araçta baz nokta yokken girilen değer/koordinat/seçenek tamponu + adım prompt'u
        public string ToolScalarBuffer { get; private set; } = string.Empty;
        public string CurrentStepPrompt { get; set; } = string.Empty;

        private bool _hadBasePoint;

        public bool HasTypedLength => !string.IsNullOrEmpty(TypedLength);
        public bool HasTypedAngle => !string.IsNullOrEmpty(TypedAngle);
        public bool HasAnyTypedValue => HasTypedLength || HasTypedAngle;
        public bool IsCommandPopupOpen => IsEnabled && !string.IsNullOrEmpty(CommandBuffer);
        public bool HasToolScalarInput => !string.IsNullOrEmpty(ToolScalarBuffer);

        public void ResetBuffer()
        {
            CurrentBox = ActiveBox.Length;
            IsCartesianPairMode = false;
            TypedLength = string.Empty;
            TypedAngle = string.Empty;
            ToolScalarBuffer = string.Empty;
        }

        public void ResetAll()
        {
            ResetBuffer();
            ClearCommandPopup();
        }

        public void ClearCommandPopup()
        {
            CommandBuffer = string.Empty;
            FilteredSuggestions.Clear();
            SelectedSuggestionIndex = 0;
        }

        public void AppendCommandChar(char ch)
        {
            CommandBuffer += char.ToUpperInvariant(ch);
            RebuildSuggestions();
        }

        public bool BackspaceCommandPopup()
        {
            if (string.IsNullOrEmpty(CommandBuffer)) return false;
            CommandBuffer = CommandBuffer.Substring(0, CommandBuffer.Length - 1);
            RebuildSuggestions();
            return true;
        }

        public void MoveSuggestionSelection(int delta)
        {
            if (FilteredSuggestions.Count == 0) return;
            SelectedSuggestionIndex = (SelectedSuggestionIndex + delta + FilteredSuggestions.Count) % FilteredSuggestions.Count;
        }

        public string AcceptCommandPopup()
        {
            if (string.IsNullOrEmpty(CommandBuffer))
                return null;

            string chosen = (FilteredSuggestions.Count > 0 && SelectedSuggestionIndex >= 0 && SelectedSuggestionIndex < FilteredSuggestions.Count)
                ? FilteredSuggestions[SelectedSuggestionIndex].Alias
                : CommandBuffer.Trim();

            ClearCommandPopup();
            return chosen;
        }

        private void RebuildSuggestions()
        {
            FilteredSuggestions.Clear();
            SelectedSuggestionIndex = 0;
            if (string.IsNullOrWhiteSpace(CommandBuffer))
                return;

            string q = CommandBuffer.Trim().ToUpperInvariant();

            // Öncelik sırası: 1) Birebir kısayol, 2) Kısayol ön-eki, 3) Tam komut adı ön-eki, 4) İçerenler
            var matches = CommandCatalog
                .Select(entry =>
                {
                    int rank = 99;
                    if (string.Equals(entry.Alias, q, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(entry.FullName, q, StringComparison.OrdinalIgnoreCase))
                        rank = 0;
                    else if (entry.Alias.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                        rank = 1;
                    else if (entry.FullName.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                        rank = 2;
                    else if (entry.FullName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                             entry.Description.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        rank = 3;
                    return (Entry: entry, Rank: rank);
                })
                .Where(x => x.Rank < 99)
                .OrderBy(x => x.Rank)
                .ThenBy(x => x.Entry.Alias.Length)
                .Take(7)
                .Select(x => x.Entry);

            FilteredSuggestions.AddRange(matches);
        }

        public void AppendToolScalarChar(char ch)
        {
            ToolScalarBuffer += ch;
        }

        public bool BackspaceToolScalar()
        {
            if (string.IsNullOrEmpty(ToolScalarBuffer)) return false;
            ToolScalarBuffer = ToolScalarBuffer.Substring(0, ToolScalarBuffer.Length - 1);
            return true;
        }

        public string ConsumeToolScalar()
        {
            string val = ToolScalarBuffer;
            ToolScalarBuffer = string.Empty;
            return val;
        }

        public void SyncBasePointPresence(bool hasBasePoint)
        {
            if (_hadBasePoint != hasBasePoint)
            {
                TypedLength = string.Empty;
                TypedAngle = string.Empty;
                IsCartesianPairMode = false;
                CurrentBox = ActiveBox.Length;
                _hadBasePoint = hasBasePoint;
            }
        }

        public void ToggleTabBox()
        {
            CurrentBox = (CurrentBox == ActiveBox.Length) ? ActiveBox.Angle : ActiveBox.Length;
        }

        /// <summary>
        /// Virgül (,), noktalı virgül (;) veya 'x' tuşuna basıldığında (örn. 200,100 dikdörtgen veya ΔX,ΔY girişi)
        /// doğrudan 2. kutuya (Boy Y / ΔY) geçer!
        /// </summary>
        public bool TrySwitchToSecondCoordinateBox(string activeToolName)
        {
            if (!IsEnabled) return false;
            bool isRect = string.Equals(activeToolName, "RECTANG", StringComparison.OrdinalIgnoreCase);
            if (!isRect && !HasTypedLength)
                return false;

            if (!isRect)
                IsCartesianPairMode = true;

            CurrentBox = ActiveBox.Angle;
            return true;
        }

        public bool TryAppendChar(char ch)
        {
            if (!IsEnabled) return false;
            if (!(char.IsDigit(ch) || ch == '.' || ch == '-'))
                return false;

            if (CurrentBox == ActiveBox.Length)
            {
                if (ch == '-' && TypedLength.Length > 0) return true;
                if (ch == '.' && TypedLength.Contains(".")) return true;
                TypedLength += ch;
            }
            else
            {
                if (ch == '-' && TypedAngle.Length > 0) return true;
                if (ch == '.' && TypedAngle.Contains(".")) return true;
                TypedAngle += ch;
            }
            return true;
        }

        public bool TryBackspace()
        {
            if (!IsEnabled || !HasAnyTypedValue) return false;

            if (CurrentBox == ActiveBox.Length && TypedLength.Length > 0)
            {
                TypedLength = TypedLength.Substring(0, TypedLength.Length - 1);
                return true;
            }
            if (CurrentBox == ActiveBox.Angle)
            {
                if (TypedAngle.Length > 0)
                {
                    TypedAngle = TypedAngle.Substring(0, TypedAngle.Length - 1);
                    return true;
                }
                // İkinci kutu boşken Backspace'e basılırsa birinci kutuya geri dön!
                CurrentBox = ActiveBox.Length;
                IsCartesianPairMode = false;
                return true;
            }
            return false;
        }

        public Point2D ApplyAxisLocks(Point2D? basePoint, Point2D candidateWorld, string activeToolName)
        {
            if (!IsEnabled || !basePoint.HasValue || !HasAnyTypedValue)
                return candidateWorld;

            if (string.Equals(activeToolName, "ROTATE", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activeToolName, "MIRROR", StringComparison.OrdinalIgnoreCase))
            {
                string angText = HasTypedAngle ? TypedAngle : TypedLength;
                if (CommandInputParser.TryParseDouble(angText, out double rotDeg))
                {
                    double r = Math.Max(10.0, basePoint.Value.DistanceTo(candidateWorld));
                    return Point2D.Polar(basePoint.Value, r, rotDeg);
                }
                return candidateWorld;
            }

            Point2D bp = basePoint.Value;

            // RECTANG veya Virgüllü Kartezyen (ΔX, ΔY) Modu:
            if (string.Equals(activeToolName, "RECTANG", StringComparison.OrdinalIgnoreCase))
            {
                double signX = (candidateWorld.X >= bp.X - 1e-6) ? 1.0 : -1.0;
                double signY = (candidateWorld.Y >= bp.Y - 1e-6) ? 1.0 : -1.0;

                double targetX = candidateWorld.X;
                if (HasTypedLength && CommandInputParser.TryParseLengthMm(TypedLength, out double wMm) && Math.Abs(wMm) > 1e-6)
                {
                    targetX = wMm < 0 ? (bp.X + wMm) : (bp.X + signX * wMm);
                }

                double targetY = candidateWorld.Y;
                if (HasTypedAngle && CommandInputParser.TryParseLengthMm(TypedAngle, out double hMm) && Math.Abs(hMm) > 1e-6)
                {
                    targetY = hMm < 0 ? (bp.Y + hMm) : (bp.Y + signY * hMm);
                }

                return new Point2D(targetX, targetY);
            }

            if (IsCartesianPairMode)
            {
                double dx = HasTypedLength && CommandInputParser.TryParseLengthMm(TypedLength, out double vx)
                    ? vx
                    : (candidateWorld.X - bp.X);
                double dy = HasTypedAngle && CommandInputParser.TryParseLengthMm(TypedAngle, out double vy)
                    ? vy
                    : (candidateWorld.Y - bp.Y);
                return new Point2D(bp.X + dx, bp.Y + dy);
            }

            double liveDist = bp.DistanceTo(candidateWorld);
            double liveAng = liveDist > 1e-9 ? bp.AngleToDegrees(candidateWorld) : 0.0;

            double lockedLen = 0.0;
            bool okLen = HasTypedLength && CommandInputParser.TryParseLengthMm(TypedLength, out lockedLen);
            double finalLen = okLen ? Math.Abs(lockedLen) : liveDist;
            if (okLen && lockedLen < 0.0)
                liveAng = GeometryMath.NormalizeAngleDegrees(liveAng + 180.0);

            double lockedAng = 0.0;
            bool okAng = HasTypedAngle && CommandInputParser.TryParseDouble(TypedAngle, out lockedAng);
            double finalAng = okAng ? lockedAng : liveAng;

            if (okLen || okAng)
                return Point2D.Polar(bp, finalLen, finalAng);

            return candidateWorld;
        }

        public string BuildCommandSubmission(Point2D? basePoint, Point2D cursorWorld, string activeToolName)
        {
            if (!HasAnyTypedValue || !basePoint.HasValue)
                return null;

            string lenPart = TypedLength.Trim();
            string angPart = TypedAngle.Trim();
            bool wasCartesian = IsCartesianPairMode;
            ResetBuffer();

            if (string.Equals(activeToolName, "ROTATE", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(activeToolName, "MIRROR", StringComparison.OrdinalIgnoreCase))
                return !string.IsNullOrEmpty(angPart) ? angPart : lenPart;

            if (string.Equals(activeToolName, "CIRCLE", StringComparison.OrdinalIgnoreCase))
                return lenPart;

            if (string.Equals(activeToolName, "RECTANG", StringComparison.OrdinalIgnoreCase))
            {
                double signX = (cursorWorld.X >= basePoint.Value.X - 1e-6) ? 1.0 : -1.0;
                double signY = (cursorWorld.Y >= basePoint.Value.Y - 1e-6) ? 1.0 : -1.0;

                double w = CommandInputParser.TryParseLengthMm(lenPart, out double pw)
                    ? (pw < 0 ? pw : signX * pw)
                    : (cursorWorld.X - basePoint.Value.X);

                double h = CommandInputParser.TryParseLengthMm(angPart, out double ph)
                    ? (ph < 0 ? ph : signY * ph)
                    : (cursorWorld.Y - basePoint.Value.Y);

                return string.Format(CultureInfo.InvariantCulture, "@{0:0.######}mm,{1:0.######}mm", w, h);
            }

            if (wasCartesian)
            {
                string xStr = !string.IsNullOrEmpty(lenPart) ? lenPart : "0";
                string yStr = !string.IsNullOrEmpty(angPart) ? angPart : "0";
                return "@" + xStr + "," + yStr;
            }

            if (!string.IsNullOrEmpty(lenPart) && !string.IsNullOrEmpty(angPart))
                return "@" + lenPart + "<" + angPart;

            if (!string.IsNullOrEmpty(lenPart))
                return lenPart;

            double liveDist = Math.Max(1e-4, basePoint.Value.DistanceTo(cursorWorld));
            return string.Format(CultureInfo.InvariantCulture, "@{0:F6}mm<{1}", liveDist, angPart);
        }

        public void Render(
            SKCanvas canvas,
            float viewportWidth,
            float viewportHeight,
            SKPoint cursorScreen,
            Point2D cursorWorld,
            Point2D? basePoint,
            string activeToolName)
        {
            if (!IsEnabled) return;
            if (cursorScreen.X < 0 || cursorScreen.Y < 0 || cursorScreen.X > viewportWidth || cursorScreen.Y > viewportHeight)
                return;

            SyncBasePointPresence(basePoint.HasValue);

            const float offsetPx = 18f;
            const float boxHeight = 23f;
            const float gapPx = 5f;
            const float padX = 7f;
            bool showCaret = ((Environment.TickCount / 450) % 2) == 0;
            bool isIdleSelect = string.Equals(activeToolName, "SELECT", StringComparison.OrdinalIgnoreCase) && !basePoint.HasValue;

            // 1. BOŞTA İMLEÇ YANINDA KOMUT YAZMA VE OTOMATİK TAMAMLAMA LİSTESİ
            if (isIdleSelect && IsCommandPopupOpen)
            {
                RenderCommandAutocompletePopup(canvas, viewportWidth, viewportHeight, cursorScreen, offsetPx, showCaret);
                return;
            }

            // 2. BOŞTA KOORDİNAT GÖSTERGESİ (Aktif çalışma birimi: mm veya cm)
            string uTag = WorkspaceUnitSystem.UnitSuffix;
            bool isCm = WorkspaceUnitSystem.IsCentimeter;

            if (isIdleSelect)
            {
                string xPrefix = "X: ";
                string xVal = WorkspaceUnitSystem.FormatFixed(cursorWorld.X, 3, 2);
                string yPrefix = "Y: ";
                string yVal = WorkspaceUnitSystem.FormatFixed(cursorWorld.Y, 3, 2) + (isCm ? " cm" : string.Empty);

                float w1 = padX * 2f + _prefixTextPaint.MeasureText(xPrefix) + _valueTextPaint.MeasureText(xVal);
                float w2 = padX * 2f + _prefixTextPaint.MeasureText(yPrefix) + _valueTextPaint.MeasureText(yVal);
                float totalW = w1 + gapPx + w2;

                ComputeClampedOrigin(cursorScreen, offsetPx, totalW, boxHeight, viewportWidth, viewportHeight, out float startX, out float startY);

                DrawSingleBox(canvas, startX, startY, w1, boxHeight, xPrefix, xVal, _inactiveBorderPaint, drawCaret: false);
                DrawSingleBox(canvas, startX + w1 + gapPx, startY, w2, boxHeight, yPrefix, yVal, _inactiveBorderPaint, drawCaret: false);
                return;
            }

            // 3. AKTİF KOMUT MODU: ADIM AÇIKLAMASI (PROMPT) + ÖLÇÜ / AÇI VEYA DEĞER KUTULARI
            string shortPrompt = FormatCompactPrompt(CurrentStepPrompt, activeToolName);
            float promptW = string.IsNullOrEmpty(shortPrompt) ? 0f : (padX * 2f + _prefixTextPaint.MeasureText(shortPrompt));

            if (basePoint.HasValue && !HasToolScalarInput)
            {
                bool isRect = string.Equals(activeToolName, "RECTANG", StringComparison.OrdinalIgnoreCase);
                string lenPrefix;
                string lenVal;
                string angPrefix;
                string angVal;
                bool hasDegSuffix = false;

                if (isRect)
                {
                    double liveW = Math.Abs(cursorWorld.X - basePoint.Value.X);
                    double liveH = Math.Abs(cursorWorld.Y - basePoint.Value.Y);
                    lenPrefix = "En (" + uTag + "): ";
                    lenVal = HasTypedLength ? TypedLength : WorkspaceUnitSystem.FormatFixed(liveW, 2, 2);
                    angPrefix = "Boy (" + uTag + "): ";
                    angVal = HasTypedAngle ? TypedAngle : WorkspaceUnitSystem.FormatFixed(liveH, 2, 2);
                }
                else if (IsCartesianPairMode)
                {
                    double liveDx = cursorWorld.X - basePoint.Value.X;
                    double liveDy = cursorWorld.Y - basePoint.Value.Y;
                    lenPrefix = "ΔX (" + uTag + "): ";
                    lenVal = HasTypedLength ? TypedLength : WorkspaceUnitSystem.FormatFixed(liveDx, 3, 2);
                    angPrefix = "ΔY (" + uTag + "): ";
                    angVal = HasTypedAngle ? TypedAngle : WorkspaceUnitSystem.FormatFixed(liveDy, 3, 2);
                }
                else
                {
                    double liveLen = basePoint.Value.DistanceTo(cursorWorld);
                    double liveAng = liveLen > 1e-9 ? basePoint.Value.AngleToDegrees(cursorWorld) : 0.0;
                    string basePref = string.Equals(activeToolName, "CIRCLE", StringComparison.OrdinalIgnoreCase) ? "R" : "L";
                    lenPrefix = isCm ? (basePref + " (cm): ") : (basePref + ": ");
                    lenVal = HasTypedLength ? TypedLength : WorkspaceUnitSystem.FormatFixed(liveLen, 3, 2);
                    angPrefix = "∠ ";
                    angVal = HasTypedAngle ? (TypedAngle + "°") : (liveAng.ToString("F2", CultureInfo.InvariantCulture) + "°");
                    hasDegSuffix = HasTypedAngle;
                }

                float wLen = Math.Max(82f, padX * 2f + _prefixTextPaint.MeasureText(lenPrefix) + _valueTextPaint.MeasureText(lenVal) + 6f);
                float wAng = Math.Max(74f, padX * 2f + _prefixTextPaint.MeasureText(angPrefix) + _valueTextPaint.MeasureText(angVal) + 6f);
                float row2W = wLen + gapPx + wAng;
                float totalW = Math.Max(promptW, row2W);
                float totalH = promptW > 0f ? (boxHeight * 2f + 4f) : boxHeight;

                ComputeClampedOrigin(cursorScreen, offsetPx, totalW, totalH, viewportWidth, viewportHeight, out float startX, out float startY);

                float rowY = startY;
                if (promptW > 0f)
                {
                    DrawSingleBox(canvas, startX, rowY, promptW, 21f, shortPrompt, string.Empty, _inactiveBorderPaint, drawCaret: false);
                    rowY += 25f;
                }

                SKPaint border1 = CurrentBox == ActiveBox.Length
                    ? _activeBorderPaint
                    : (HasTypedLength ? _lockedBorderPaint : _inactiveBorderPaint);

                SKPaint border2 = CurrentBox == ActiveBox.Angle
                    ? _activeBorderPaint
                    : (HasTypedAngle ? _lockedBorderPaint : _inactiveBorderPaint);

                DrawSingleBox(canvas, startX, rowY, wLen, boxHeight, lenPrefix, lenVal, border1, drawCaret: showCaret && CurrentBox == ActiveBox.Length);
                DrawSingleBox(canvas, startX + wLen + gapPx, rowY, wAng, boxHeight, angPrefix, angVal, border2, drawCaret: showCaret && CurrentBox == ActiveBox.Angle, caretBeforeLastDegreeChar: hasDegSuffix);
            }
            else
            {
                // Baz nokta henüz seçilmemiş aktif komut adımı (İlk nokta, Yarıçap, Offset mesafesi vb.)
                string valLabel = HasToolScalarInput
                    ? ToolScalarBuffer
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}, {1}{2}",
                        WorkspaceUnitSystem.FormatFixed(cursorWorld.X, 3, 2),
                        WorkspaceUnitSystem.FormatFixed(cursorWorld.Y, 3, 2),
                        isCm ? " cm" : string.Empty);
                string valPrefix = HasToolScalarInput ? "Değer: " : "";

                float valBoxW = padX * 2f + _prefixTextPaint.MeasureText(valPrefix) + _valueTextPaint.MeasureText(valLabel) + 6f;
                float totalW = Math.Max(promptW, valBoxW);
                float totalH = promptW > 0f ? (boxHeight * 2f + 4f) : boxHeight;

                ComputeClampedOrigin(cursorScreen, offsetPx, totalW, totalH, viewportWidth, viewportHeight, out float startX, out float startY);

                float rowY = startY;
                if (promptW > 0f)
                {
                    DrawSingleBox(canvas, startX, rowY, promptW, 21f, shortPrompt, string.Empty, _inactiveBorderPaint, drawCaret: false);
                    rowY += 25f;
                }

                DrawSingleBox(
                    canvas,
                    startX,
                    rowY,
                    valBoxW,
                    boxHeight,
                    valPrefix,
                    valLabel,
                    HasToolScalarInput ? _activeBorderPaint : _inactiveBorderPaint,
                    drawCaret: showCaret && HasToolScalarInput);
            }
        }

        private void RenderCommandAutocompletePopup(
            SKCanvas canvas,
            float viewportWidth,
            float viewportHeight,
            SKPoint cursorScreen,
            float offsetPx,
            bool showCaret)
        {
            const float inputH = 25f;
            const float rowH = 22f;
            int count = FilteredSuggestions.Count;

            float popupW = 285f;
            float totalH = inputH + (count > 0 ? (count * rowH + 6f) : 0f);

            ComputeClampedOrigin(cursorScreen, offsetPx, popupW, totalH, viewportWidth, viewportHeight, out float x, out float y);

            // Üst Komut Giriş Kutusu (#F0252526 + #00A8FF çerçeve)
            DrawSingleBox(canvas, x, y, popupW, inputH, "Komut: ", CommandBuffer, _activeBorderPaint, drawCaret: showCaret);

            if (count == 0) return;

            // Otomatik Tamamlama Listesi
            float listTop = y + inputH + 3f;
            var listRect = new SKRect(x, listTop, x + popupW, listTop + count * rowH + 4f);
            canvas.DrawRoundRect(listRect, 3f, 3f, _dropdownBgPaint);
            canvas.DrawRoundRect(listRect, 3f, 3f, _inactiveBorderPaint);

            for (int i = 0; i < count; i++)
            {
                var item = FilteredSuggestions[i];
                float ry = listTop + 2f + i * rowH;
                var rowRect = new SKRect(x + 2f, ry, x + popupW - 2f, ry + rowH);

                bool isSelected = (i == SelectedSuggestionIndex);
                if (isSelected)
                    canvas.DrawRoundRect(rowRect, 2f, 2f, _selectedRowFillPaint);

                float textBaseline = ry + 15f;
                string title = string.Equals(item.FullName, item.Alias, StringComparison.OrdinalIgnoreCase)
                    ? item.Alias
                    : string.Format("{0} ({1})", item.FullName, item.Alias);
                canvas.DrawText(title, x + 8f, textBaseline, isSelected ? _valueTextPaint : _aliasTextPaint);

                float descX = x + 132f;
                canvas.DrawText(item.Description, descX, textBaseline, _prefixTextPaint);
            }
        }

        private static string FormatCompactPrompt(string fullPrompt, string toolName)
        {
            if (string.IsNullOrWhiteSpace(fullPrompt))
                return toolName;

            string s = fullPrompt.Trim();
            int dashIdx = s.IndexOf('—');
            if (dashIdx >= 0 && dashIdx + 1 < s.Length)
                s = s.Substring(dashIdx + 1).Trim();

            int bracketIdx = s.IndexOf('[');
            if (bracketIdx > 8)
                s = s.Substring(0, bracketIdx).Trim() + ":";

            if (s.Length > 42)
                s = s.Substring(0, 40) + "…";
            return s;
        }

        private void DrawSingleBox(
            SKCanvas canvas,
            float x,
            float y,
            float w,
            float h,
            string prefix,
            string valueText,
            SKPaint borderPaint,
            bool drawCaret,
            bool caretBeforeLastDegreeChar = false)
        {
            var rect = new SKRect(x, y, x + w, y + h);
            canvas.DrawRoundRect(rect, 3f, 3f, _bgPaint);
            canvas.DrawRoundRect(rect, 3f, 3f, borderPaint);

            float textY = y + h * 0.5f + 4.2f;
            float px = x + 7f;
            if (!string.IsNullOrEmpty(prefix))
                canvas.DrawText(prefix, px, textY, _prefixTextPaint);

            float vx = px + _prefixTextPaint.MeasureText(prefix ?? string.Empty);
            if (!string.IsNullOrEmpty(valueText))
                canvas.DrawText(valueText, vx, textY, _valueTextPaint);

            if (drawCaret)
            {
                string measuredPart = (caretBeforeLastDegreeChar && valueText.EndsWith("°", StringComparison.Ordinal))
                    ? valueText.Substring(0, valueText.Length - 1)
                    : (valueText ?? string.Empty);
                float caretX = vx + _valueTextPaint.MeasureText(measuredPart) + 1.5f;
                canvas.DrawLine(caretX, y + 4.5f, caretX, y + h - 4.5f, _caretPaint);
            }
        }

        private static void ComputeClampedOrigin(
            SKPoint cursor,
            float offset,
            float boxW,
            float boxH,
            float viewW,
            float viewH,
            out float outX,
            out float outY)
        {
            outX = cursor.X + offset;
            outY = cursor.Y + offset;

            if (outX + boxW > viewW - 8f)
                outX = Math.Max(6f, cursor.X - boxW - offset);

            if (outY + boxH > viewH - 8f)
                outY = Math.Max(6f, cursor.Y - boxH - offset);
        }
    }
}
