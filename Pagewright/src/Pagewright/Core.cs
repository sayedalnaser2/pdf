using System;
using System.Globalization;

namespace Pagewright
{
    /// <summary>Measurement units. Everything inside the library is stored in points (1/72 inch).</summary>
    public enum Unit { Point, Millimetre, Centimetre, Inch, Metre, Mil }

    public static class UnitConversion
    {
        public static float ToPoints(this float value, Unit unit)
        {
            switch (unit)
            {
                case Unit.Millimetre: return value * 72f / 25.4f;
                case Unit.Centimetre: return value * 72f / 2.54f;
                case Unit.Inch: return value * 72f;
                case Unit.Metre: return value * 72f / 0.0254f;
                case Unit.Mil: return value * 72f / 1000f;
                default: return value;
            }
        }
        public static float FromPoints(this float points, Unit unit) => points / 1f.ToPoints(unit);
    }

    public readonly struct Size
    {
        public readonly float Width, Height;
        public Size(float width, float height) { Width = width; Height = height; }
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0} x {1}", Width, Height);
    }

    /// <summary>Width and height of a page in points.</summary>
    public readonly struct PageSize
    {
        public readonly float Width, Height;
        public PageSize(float width, float height) { Width = width; Height = height; }
        public PageSize(float width, float height, Unit unit) { Width = width.ToPoints(unit); Height = height.ToPoints(unit); }
        public PageSize Portrait() => Width <= Height ? this : new PageSize(Height, Width);
        public PageSize Landscape() => Width >= Height ? this : new PageSize(Height, Width);
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0} x {1} pt", Width, Height);
    }

    public static class PageSizes
    {
        static PageSize Mm(float w, float h) => new PageSize(w, h, Unit.Millimetre);
        public static readonly PageSize A0 = Mm(841, 1189), A1 = Mm(594, 841), A2 = Mm(420, 594), A3 = Mm(297, 420), A4 = Mm(210, 297),
            A5 = Mm(148, 210), A6 = Mm(105, 148), A7 = Mm(74, 105), A8 = Mm(52, 74), A9 = Mm(37, 52), A10 = Mm(26, 37),
            B4 = Mm(250, 353), B5 = Mm(176, 250);
        public static readonly PageSize Letter = new PageSize(612, 792), Legal = new PageSize(612, 1008), Tabloid = new PageSize(792, 1224),
            Executive = new PageSize(522, 756), Ledger = new PageSize(1224, 792);
    }

    /// <summary>An RGBA colour.</summary>
    public readonly struct Color : IEquatable<Color>
    {
        public readonly byte R, G, B, A;
        public Color(byte r, byte g, byte b, byte a = 255) { R = r; G = g; B = b; A = a; }
        public static Color FromRgb(byte r, byte g, byte b) => new Color(r, g, b);
        public static Color FromArgb(byte a, byte r, byte g, byte b) => new Color(r, g, b, a);

        /// <summary>Parses "#RGB", "#RRGGBB" or "#AARRGGBB" (the # is optional).</summary>
        public static Color FromHex(string hex)
        {
            if (hex == null) throw new ArgumentNullException(nameof(hex));
            var h = hex.Trim().TrimStart('#');
            if (h.Length == 3) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
            if (h.Length == 6) h = "FF" + h;
            if (h.Length != 8) throw new FormatException("Colour must look like #RGB, #RRGGBB or #AARRGGBB: " + hex);
            uint v = uint.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new Color((byte)(v >> 16), (byte)(v >> 8), (byte)v, (byte)(v >> 24));
        }
        public static implicit operator Color(string hex) => FromHex(hex);

        public Color WithAlpha(byte alpha) => new Color(R, G, B, alpha);
        public Color WithOpacity(float opacity) => new Color(R, G, B, (byte)Math.Round(Math.Max(0f, Math.Min(1f, opacity)) * 255));
        /// <summary>Mixes towards white. amount 0..1</summary>
        public Color Lighten(float amount) => Mix(this, new Color(255, 255, 255, A), amount);
        /// <summary>Mixes towards black. amount 0..1</summary>
        public Color Darken(float amount) => Mix(this, new Color(0, 0, 0, A), amount);
        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return new Color((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t), (byte)Math.Round(a.A + (b.A - a.A) * t));
        }
        public bool Equals(Color o) => R == o.R && G == o.G && B == o.B && A == o.A;
        public override bool Equals(object? obj) => obj is Color c && Equals(c);
        public override int GetHashCode() => (R << 24) ^ (G << 16) ^ (B << 8) ^ A;
        public static bool operator ==(Color a, Color b) => a.Equals(b);
        public static bool operator !=(Color a, Color b) => !a.Equals(b);
        public override string ToString() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
    }

    /// <summary>A base colour plus lighter and darker shades.</summary>
    public readonly struct ColorFamily
    {
        public readonly Color Medium;
        public ColorFamily(Color medium) { Medium = medium; }
        public Color Lighten1 => Medium.Lighten(.2f); public Color Lighten2 => Medium.Lighten(.4f); public Color Lighten3 => Medium.Lighten(.6f);
        public Color Lighten4 => Medium.Lighten(.8f); public Color Lighten5 => Medium.Lighten(.92f);
        public Color Darken1 => Medium.Darken(.15f); public Color Darken2 => Medium.Darken(.3f); public Color Darken3 => Medium.Darken(.45f);
        public Color Darken4 => Medium.Darken(.6f);
        public static implicit operator Color(ColorFamily f) => f.Medium;
        public Color WithAlpha(byte alpha) => Medium.WithAlpha(alpha);
        public Color WithOpacity(float opacity) => Medium.WithOpacity(opacity);
        public Color Lighten(float amount) => Medium.Lighten(amount);
        public Color Darken(float amount) => Medium.Darken(amount);
    }

    public static class Colors
    {
        public static readonly Color Transparent = new Color(0, 0, 0, 0), Black = new Color(0, 0, 0), White = new Color(255, 255, 255);
        public static readonly ColorFamily Grey = new ColorFamily(Color.FromHex("#9E9E9E")), Red = new ColorFamily(Color.FromHex("#E53935")),
            Orange = new ColorFamily(Color.FromHex("#FB8C00")), Yellow = new ColorFamily(Color.FromHex("#FDD835")), Green = new ColorFamily(Color.FromHex("#43A047")),
            Teal = new ColorFamily(Color.FromHex("#00897B")), Blue = new ColorFamily(Color.FromHex("#1E88E5")), Indigo = new ColorFamily(Color.FromHex("#3949AB")),
            Purple = new ColorFamily(Color.FromHex("#8E24AA")), Pink = new ColorFamily(Color.FromHex("#D81B60")), Brown = new ColorFamily(Color.FromHex("#6D4C41"));
    }

    /// <summary>Thrown when a document cannot be laid out, e.g. an element is too large for any page.</summary>
    public class LayoutException : Exception
    {
        public LayoutException(string message) : base(message) { }
    }

    internal static class MathF2
    {
        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        public const float Eps = 0.001f;
    }
}
