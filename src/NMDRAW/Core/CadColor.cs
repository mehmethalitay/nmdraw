using System;

namespace NMDRAW.Core
{
    public readonly struct CadColor : IEquatable<CadColor>
    {
        public string Name { get; }
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }
        public short AciIndex { get; }
        public bool IsByLayer { get; }

        public CadColor(string name, byte r, byte g, byte b, short aciIndex, bool isByLayer = false)
        {
            Name = name ?? "Custom";
            R = r;
            G = g;
            B = b;
            AciIndex = aciIndex;
            IsByLayer = isByLayer;
        }

        public static readonly CadColor ByLayer = new CadColor("ByLayer", 255, 255, 255, 256, true);
        public static readonly CadColor White   = new CadColor("Beyaz (7)", 255, 255, 255, 7);
        public static readonly CadColor Red     = new CadColor("Kırmızı (1)", 255, 69, 58, 1);
        public static readonly CadColor Yellow  = new CadColor("Sarı (2)", 255, 214, 10, 2);
        public static readonly CadColor Green   = new CadColor("Yeşil (3)", 50, 215, 75, 3);
        public static readonly CadColor Cyan    = new CadColor("Camgöbeği (4)", 90, 200, 250, 4);
        public static readonly CadColor Blue    = new CadColor("Mavi (5)", 10, 132, 255, 5);
        public static readonly CadColor Magenta = new CadColor("Macenta (6)", 255, 55, 95, 6);
        public static readonly CadColor Gray    = new CadColor("Gri (8)", 152, 152, 157, 8);
        public static readonly CadColor Orange  = new CadColor("Turuncu (30)", 255, 159, 10, 30);

        public static readonly CadColor[] Palette = new[]
        {
            ByLayer, White, Green, Red, Yellow, Cyan, Blue, Magenta, Orange, Gray
        };

        public static CadColor FromRgb(byte r, byte g, byte b, short aci = 7, string name = null)
        {
            // Karanlık arka planda siyah (0,0,0) çizgilerin görünür kalması için AutoCAD beyazına (7) eşle
            if (r < 15 && g < 15 && b < 15)
                return White;

            return new CadColor(name ?? string.Format("#{0:X2}{1:X2}{2:X2}", r, g, b), r, g, b, aci);
        }

        public bool Equals(CadColor other)
        {
            if (IsByLayer && other.IsByLayer) return true;
            return IsByLayer == other.IsByLayer && R == other.R && G == other.G && B == other.B;
        }

        public override bool Equals(object obj) => obj is CadColor other && Equals(other);
        public override int GetHashCode() => unchecked((IsByLayer.GetHashCode() * 397) ^ (R << 16) ^ (G << 8) ^ B);
        public override string ToString() => Name;
    }

    public class CadLayer
    {
        public string Name { get; set; }
        public CadColor Color { get; set; }
        public bool IsVisible { get; set; } = true;
        public bool IsLocked { get; set; } = false;

        public CadLayer(string name, CadColor color)
        {
            Name = name;
            Color = color.IsByLayer ? CadColor.White : color;
        }

        public override string ToString() => Name;
    }
}
