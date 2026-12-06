using System;
using System.Collections.Generic;
using System.Globalization;
using NMDRAW.Core;
using NMDRAW.Geometry;
using NMDRAW.Rendering;
using SkiaSharp;

namespace NMDRAW.Tools
{
    public class EditorContext
    {
        public CadDocument Document { get; set; }
        public ViewportCamera Camera { get; set; }
        public SnapEngine SnapEngine { get; set; }
        public bool IsOrthoEnabled { get; set; }
        public bool IsGridSnapEnabled { get; set; }
        public bool IsDynamicInputEnabled { get; set; } = true;
        public bool HasExplicitTypedAngle { get; set; }

        public bool IsShiftPressed => (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
        public bool IsEffectiveOrtho => IsOrthoEnabled ^ IsShiftPressed;

        public Action<string> SetPrompt { get; set; }
        public Action<string> LogMessage { get; set; }
        public Action RequestRedraw { get; set; }
        public Action ReturnToDefaultTool { get; set; }

        public Point2D ApplyConstraint(Point2D? basePoint, Point2D candidateWorld, bool hasActiveSnap, Point2D? rawCursorHint = null)
        {
            if (!hasActiveSnap && !HasExplicitTypedAngle && IsEffectiveOrtho && basePoint.HasValue)
            {
                Point2D bp = basePoint.Value;
                Point2D dirRef = rawCursorHint ?? candidateWorld;
                if (Math.Abs(dirRef.X - bp.X) >= Math.Abs(dirRef.Y - bp.Y))
                    return new Point2D(candidateWorld.X, bp.Y);
                return new Point2D(bp.X, candidateWorld.Y);
            }
            return candidateWorld;
        }
    }

    public interface IEditorTool
    {
        string Name { get; }
        bool ShowPickbox { get; }
        IEnumerable<Point2D> GetExtraSnapPoints();
        Point2D? GetDynamicBasePoint();

        void OnActivate(EditorContext context);
        void OnCancel();

        void OnMouseMove(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, bool hasSnap);
        void OnMouseDown(Point2D snappedOrConstrainedWorld, Point2D rawWorld, SKPoint screenPos, int mouseButton, bool isShiftDown, bool hasSnap);
        void OnMouseUp(Point2D snappedOrConstrainedWorld, SKPoint screenPos, int mouseButton);

        bool OnCommandInput(string input);
        void RenderPreview(SKCanvas canvas, ViewportCamera camera);
    }

    public static class CommandInputParser
    {
        public static bool TryParseDouble(string text, out double value)
        {
            value = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string normalized = text.Trim().Replace(',', '.');
            return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// Aktif çalışma alanı birimini (mm veya cm) varsayılan kabul eden, ayrıca açık "mm", "cm", "m" soneklerini destekleyen uzunluk çözümleyici.
        /// Örneğin çalışma birimi 'cm' iken "140" -> 1400.0 mm, "500mm" -> 500.0 mm olarak çözümlenir.
        /// </summary>
        public static bool TryParseLengthMm(string text, out double valueMm)
        {
            return TryParseLengthMm(text, out valueMm, WorkspaceUnitSystem.ToMmFactor);
        }

        public static bool TryParseLengthMm(string text, out double valueMm, double defaultUnitFactor)
        {
            valueMm = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string s = text.Trim();
            double mult = defaultUnitFactor > 0.0 ? defaultUnitFactor : WorkspaceUnitSystem.ToMmFactor;

            if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
            {
                mult = 1.0;
                s = s.Substring(0, s.Length - 2).Trim();
            }
            else if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase))
            {
                mult = 10.0;
                s = s.Substring(0, s.Length - 2).Trim();
            }
            else if (s.EndsWith("m", StringComparison.OrdinalIgnoreCase) && s.Length > 1)
            {
                mult = 1000.0;
                s = s.Substring(0, s.Length - 1).Trim();
            }

            if (TryParseDouble(s, out double raw))
            {
                valueMm = raw * mult;
                return true;
            }
            return false;
        }

        /// <summary>
        /// "200,100", "200;100", "200x100", "200*100", "200 100" veya "140cm,80cm" biçimindeki
        /// En × Boy çiftini milimetre cinsinden çözümler.
        /// </summary>
        public static bool TryParseDimensionsPair(string input, out double widthMm, out double heightMm)
        {
            widthMm = 0.0;
            heightMm = 0.0;
            if (string.IsNullOrWhiteSpace(input)) return false;

            string s = input.Trim();
            if (s.StartsWith("@", StringComparison.Ordinal))
                s = s.Substring(1).Trim();

            char[] seps = null;
            if (s.Contains(";")) seps = new[] { ';' };
            else if (s.Contains(",")) seps = new[] { ',' };
            else if (s.IndexOf('x') > 0 || s.IndexOf('X') > 0) seps = new[] { 'x', 'X' };
            else if (s.IndexOf('*') > 0) seps = new[] { '*' };
            else if (s.IndexOf(' ') > 0) seps = new[] { ' ' };

            if (seps == null) return false;

            string[] parts = s.Split(seps, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;

            if (TryParseLengthMm(parts[0].Trim(), out double w) &&
                TryParseLengthMm(parts[1].Trim(), out double h))
            {
                widthMm = w;
                heightMm = h;
                return true;
            }
            return false;
        }

        public static bool TryParsePointOrDistance(
            string input,
            Point2D? basePoint,
            Point2D currentCursorDirectionPoint,
            bool isOrtho,
            out Point2D result)
        {
            result = Point2D.Zero;
            if (string.IsNullOrWhiteSpace(input))
                return false;

            string s = input.Trim();
            bool isRelative = s.StartsWith("@", StringComparison.Ordinal);
            if (isRelative)
                s = s.Substring(1).Trim();

            // Kutupsal giriş: mesafe<açı  (örn. 140<45 veya @150.5<45)
            int angleIdx = s.IndexOf('<');
            if (angleIdx > 0)
            {
                string distPart = s.Substring(0, angleIdx);
                string angPart = s.Substring(angleIdx + 1);
                if (TryParseLengthMm(distPart, out double dist) && TryParseDouble(angPart, out double angDeg))
                {
                    Point2D origin = basePoint ?? Point2D.Zero;
                    result = Point2D.Polar(origin, dist, angDeg);
                    return true;
                }
                return false;
            }

            // Kartezyen giriş: X,Y  (veya X;Y veya @GenişlikxYükseklik)
            if (s.Contains(";") || (s.IndexOf(',') > 0 && s.Split(',').Length == 2) ||
                (isRelative && (s.IndexOf('x') > 0 || s.IndexOf('X') > 0 || s.IndexOf('*') > 0)))
            {
                char[] sep = s.Contains(";") ? new[] { ';' }
                    : s.Contains(",") ? new[] { ',' }
                    : (s.IndexOf('*') > 0 ? new[] { '*' } : new[] { 'x', 'X' });
                string[] parts = s.Split(sep);
                if (parts.Length == 2 &&
                    TryParseLengthMm(parts[0].Trim(), out double px) &&
                    TryParseLengthMm(parts[1].Trim(), out double py))
                {
                    if (isRelative && basePoint.HasValue)
                        result = new Point2D(basePoint.Value.X + px, basePoint.Value.Y + py);
                    else
                        result = new Point2D(px, py);
                    return true;
                }
            }

            // Doğrudan mesafe girişi (aktif çalışma biriminde veya mm/cm sonekiyle): imleç yönünde ilerle
            if (basePoint.HasValue && TryParseLengthMm(s, out double directDist))
            {
                Point2D target = isOrtho
                    ? GeometryMath.ApplyOrtho(basePoint.Value, currentCursorDirectionPoint)
                    : currentCursorDirectionPoint;

                double dx = target.X - basePoint.Value.X;
                double dy = target.Y - basePoint.Value.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-12)
                {
                    result = new Point2D(basePoint.Value.X + directDist, basePoint.Value.Y);
                }
                else
                {
                    result = new Point2D(
                        basePoint.Value.X + (dx / len) * directDist,
                        basePoint.Value.Y + (dy / len) * directDist);
                }
                return true;
            }

            return false;
        }
    }

    public static class ToolPreviewHelper
    {
        private static readonly SKPaint PreviewDashPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0f),
            IsAntialias = true
        };

        private static readonly SKPaint PreviewSolidPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            IsAntialias = true
        };

        private static readonly SKPaint BadgeBgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(0x1E, 0x22, 0x2A, 0xE0),
            IsAntialias = true
        };

        private static readonly SKPaint BadgeBorderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            Color = new SKColor(0x00, 0x78, 0xD7, 0xC8),
            IsAntialias = true
        };

        private static readonly SKPaint BadgeTextPaint = new SKPaint
        {
            Color = new SKColor(0xF3, 0xF4, 0xF6),
            TextSize = 11.5f,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
        };

        public static SKPaint GetDashedPaint(CadColor color)
        {
            PreviewDashPaint.Color = new SKColor(color.R, color.G, color.B, 0xDC);
            return PreviewDashPaint;
        }

        public static SKPaint GetSolidPaint(CadColor color)
        {
            PreviewSolidPaint.Color = new SKColor(color.R, color.G, color.B, 0xEE);
            return PreviewSolidPaint;
        }

        public static void DrawDimensionBadge(SKCanvas canvas, SKPoint nearScreen, string text, bool suppressIfDynamicHud = false)
        {
            if (suppressIfDynamicHud || string.IsNullOrEmpty(text)) return;

            float textWidth = BadgeTextPaint.MeasureText(text);
            float x = nearScreen.X + 16f;
            float y = nearScreen.Y + 22f;
            var rect = new SKRect(x - 6f, y - 14f, x + textWidth + 6f, y + 5f);

            canvas.DrawRoundRect(rect, 3f, 3f, BadgeBgPaint);
            canvas.DrawRoundRect(rect, 3f, 3f, BadgeBorderPaint);
            canvas.DrawText(text, x, y, BadgeTextPaint);
        }
    }
}
