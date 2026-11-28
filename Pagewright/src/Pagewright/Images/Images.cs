using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Pagewright.Infrastructure;

namespace Pagewright.Images
{
    /// <summary>A decoded image, ready to be written into a PDF as an XObject.</summary>
    internal sealed class ImageResource
    {
        public string ResourceName = "";
        public int Width, Height;
        internal PdfStream Main = null!; internal PdfStream? Alpha;

        public PdfRef Write(PdfFile file)
        {
            if (Alpha != null) Main.Dict.Set("SMask", file.Add(Alpha));
            return file.Add(Main);
        }
        public bool HasAlpha => Alpha != null;
    }

    /// <summary>Per-document cache so an image used many times is stored once.</summary>
    internal sealed class ImageCatalog
    {
        readonly Dictionary<string, ImageResource> _byHash = new Dictionary<string, ImageResource>();
        public IEnumerable<ImageResource> All => _byHash.Values;

        public ImageResource Get(byte[] data)
        {
            string key;
            using (var sha = SHA1.Create()) key = BitConverter.ToString(sha.ComputeHash(data));
            if (_byHash.TryGetValue(key, out var r)) return r;
            if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8) r = ImageDecoders.Jpeg(data);
            else if (data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) r = ImageDecoders.Png(data);
            else throw new NotSupportedException("Unsupported image format. Pagewright reads JPEG and PNG images.");
            r.ResourceName = "Im" + (_byHash.Count + 1); _byHash[key] = r; return r;
        }
    }

    internal static class ImageDecoders
    {
        static PdfStream Base(int w, int h, string colorSpace, int bpc)
        {
            var s = new PdfStream(new byte[0]);
            s.Dict.Name("Type", "XObject").Name("Subtype", "Image").Int("Width", w).Int("Height", h).Name("ColorSpace", colorSpace).Int("BitsPerComponent", bpc);
            return s;
        }

        // ------------------------------------------------------------------------------------------ JPEG (passed through untouched)
        public static ImageResource Jpeg(byte[] d)
        {
            int p = 2, w = 0, h = 0, comps = 0, precision = 8; bool adobe = false;
            while (p + 4 < d.Length)
            {
                if (d[p] != 0xFF) { p++; continue; }
                int m = d[p + 1];
                if (m == 0xFF) { p++; continue; }
                if (m == 0xD8 || (m >= 0xD0 && m <= 0xD7) || m == 0x01) { p += 2; continue; }
                int len = (d[p + 2] << 8) | d[p + 3];
                if (m == 0xEE && len >= 14 && d[p + 4] == 'A' && d[p + 5] == 'd' && d[p + 6] == 'o' && d[p + 7] == 'b' && d[p + 8] == 'e') adobe = true;
                if ((m >= 0xC0 && m <= 0xCF) && m != 0xC4 && m != 0xC8 && m != 0xCC)
                {
                    if (m == 0xC3 || m >= 0xC5) throw new NotSupportedException("Lossless / arithmetic-coded JPEG files are not supported.");
                    precision = d[p + 4]; h = (d[p + 5] << 8) | d[p + 6]; w = (d[p + 7] << 8) | d[p + 8]; comps = d[p + 9]; break;
                }
                p += 2 + len;
            }
            if (w == 0 || h == 0) throw new InvalidDataException("Could not read the JPEG size.");
            if (precision != 8) throw new NotSupportedException("Only 8-bit JPEG images are supported.");
            string cs = comps == 1 ? "DeviceGray" : comps == 3 ? "DeviceRGB" : comps == 4 ? "DeviceCMYK" : throw new NotSupportedException("Unsupported JPEG colour model.");
            var s = Base(w, h, cs, 8); s.Data = d; s.Compress = false; s.Dict.Name("Filter", "DCTDecode");
            if (comps == 4 && adobe) s.Dict.Set("Decode", PdfArr.Of(1, 0, 1, 0, 1, 0, 1, 0)); // Adobe CMYK JPEGs store inverted values
            return new ImageResource { Width = w, Height = h, Main = s };
        }

        // ------------------------------------------------------------------------------------------ PNG
        public static ImageResource Png(byte[] d)
        {
            int p = 8, w = 0, h = 0, depth = 0, ctype = 0, interlace = 0;
            byte[]? plte = null, trns = null; var idat = new MemoryStream();
            while (p + 8 <= d.Length)
            {
                int len = (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3];
                string type = Encoding.ASCII.GetString(d, p + 4, 4); int o = p + 8;
                if (len < 0 || o + len > d.Length) throw new InvalidDataException("Damaged PNG file.");
                if (type == "IHDR") { w = (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]; h = (d[o + 4] << 24) | (d[o + 5] << 16) | (d[o + 6] << 8) | d[o + 7]; depth = d[o + 8]; ctype = d[o + 9]; interlace = d[o + 12]; }
                else if (type == "PLTE") { plte = new byte[len]; Buffer.BlockCopy(d, o, plte, 0, len); }
                else if (type == "tRNS") { trns = new byte[len]; Buffer.BlockCopy(d, o, trns, 0, len); }
                else if (type == "IDAT") idat.Write(d, o, len);
                else if (type == "IEND") break;
                p = o + len + 4;
            }
            if (w <= 0 || h <= 0 || depth == 0) throw new InvalidDataException("PNG header not found.");
            int channels = ctype == 0 ? 1 : ctype == 2 ? 3 : ctype == 3 ? 1 : ctype == 4 ? 2 : ctype == 6 ? 4 : throw new InvalidDataException("Bad PNG colour type.");
            var z = idat.ToArray();

            bool simple = interlace == 0 && (ctype == 0 || ctype == 2 || (ctype == 3 && trns == null));
            if (simple) // the PNG's own compressed data is a valid PDF stream when a PNG predictor is declared: no decoding needed
            {
                string cs = ctype == 0 ? "DeviceGray" : "DeviceRGB";
                var s = Base(w, h, cs, depth); s.Data = z; s.Compress = false;
                if (ctype == 3)
                {
                    if (plte == null) throw new InvalidDataException("PNG palette missing.");
                    var pal = new PdfArr(new PdfName("Indexed"), new PdfName("DeviceRGB"), new PdfInt(plte.Length / 3 - 1), new PdfString(plte, true));
                    s.Dict.Set("ColorSpace", pal);
                }
                s.Dict.Name("Filter", "FlateDecode").Set("DecodeParms", new PdfDict().Int("Predictor", 15).Int("Colors", channels).Int("BitsPerComponent", depth).Int("Columns", w));
                if (trns != null && ctype == 0 && trns.Length >= 2) { int v = (trns[0] << 8) | trns[1]; s.Dict.Set("Mask", PdfArr.Of(v, v)); }
                else if (trns != null && ctype == 2 && trns.Length >= 6) { int r = (trns[0] << 8) | trns[1], g = (trns[2] << 8) | trns[3], b = (trns[4] << 8) | trns[5]; s.Dict.Set("Mask", PdfArr.Of(r, r, g, g, b, b)); }
                return new ImageResource { Width = w, Height = h, Main = s };
            }

            // general path: decode to 8-bit colour (+ alpha plane)
            var raw = Zlib.Decompress(z, 0, z.Length);
            bool hasAlphaChannel = ctype == 4 || ctype == 6, hasTrns = trns != null;
            bool gray = ctype == 0 || ctype == 4; int outCh = gray ? 1 : 3;
            var color = new byte[w * h * outCh]; byte[]? alpha = (hasAlphaChannel || hasTrns) ? new byte[w * h] : null;
            if (alpha != null) for (int i = 0; i < alpha.Length; i++) alpha[i] = 255;
            int bitsPerPixel = depth * channels, bpp = Math.Max(1, bitsPerPixel / 8);
            int[][] passes = interlace == 1 ? new[] { new[] { 0, 0, 8, 8 }, new[] { 4, 0, 8, 8 }, new[] { 0, 4, 4, 8 }, new[] { 2, 0, 4, 4 }, new[] { 0, 2, 2, 4 }, new[] { 1, 0, 2, 2 }, new[] { 0, 1, 1, 2 } } : new[] { new[] { 0, 0, 1, 1 } };
            int pos = 0; int maxv = (1 << Math.Min(depth, 8)) - 1;
            int ReadSample(byte[] row, int x, int c)
            {
                int idx = x * channels + c;
                if (depth == 8) return row[idx];
                if (depth == 16) return (row[idx * 2] << 8) | row[idx * 2 + 1];
                int bit = idx * depth; return (row[bit >> 3] >> (8 - depth - (bit & 7))) & maxv;
            }
            foreach (var ps in passes)
            {
                int pw = (w - ps[0] + ps[2] - 1) / ps[2], ph = (h - ps[1] + ps[3] - 1) / ps[3];
                if (pw <= 0 || ph <= 0) continue;
                int stride = (pw * bitsPerPixel + 7) / 8; var prev = new byte[stride]; var cur = new byte[stride];
                for (int y = 0; y < ph; y++)
                {
                    if (pos + 1 + stride > raw.Length) throw new InvalidDataException("PNG data is truncated.");
                    int ft = raw[pos++]; Buffer.BlockCopy(raw, pos, cur, 0, stride); pos += stride;
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0, v = cur[i];
                        switch (ft)
                        {
                            case 1: v += a; break;
                            case 2: v += b; break;
                            case 3: v += (a + b) / 2; break;
                            case 4: { int pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - 2 * c); v += (pa <= pb && pa <= pc) ? a : (pb <= pc ? b : c); break; }
                        }
                        cur[i] = (byte)v;
                    }
                    int oy = ps[1] + y * ps[3];
                    for (int x = 0; x < pw; x++)
                    {
                        int ox = ps[0] + x * ps[2], o = oy * w + ox;
                        if (ctype == 3)
                        {
                            int idx = ReadSample(cur, x, 0);
                            if (plte == null || idx * 3 + 2 >= plte.Length) { color[o * 3] = color[o * 3 + 1] = color[o * 3 + 2] = 0; }
                            else { color[o * 3] = plte[idx * 3]; color[o * 3 + 1] = plte[idx * 3 + 1]; color[o * 3 + 2] = plte[idx * 3 + 2]; }
                            if (alpha != null) alpha[o] = trns != null && idx < trns.Length ? trns[idx] : (byte)255;
                        }
                        else if (gray)
                        {
                            int g = ReadSample(cur, x, 0); byte g8 = depth == 16 ? (byte)(g >> 8) : depth == 8 ? (byte)g : (byte)(g * 255 / maxv);
                            color[o] = g8;
                            if (ctype == 4) { int a2 = ReadSample(cur, x, 1); alpha![o] = depth == 16 ? (byte)(a2 >> 8) : (byte)a2; }
                            else if (trns != null && trns.Length >= 2 && g == ((trns[0] << 8) | trns[1])) alpha![o] = 0;
                        }
                        else
                        {
                            int r = ReadSample(cur, x, 0), g = ReadSample(cur, x, 1), b = ReadSample(cur, x, 2);
                            color[o * 3] = depth == 16 ? (byte)(r >> 8) : (byte)r; color[o * 3 + 1] = depth == 16 ? (byte)(g >> 8) : (byte)g; color[o * 3 + 2] = depth == 16 ? (byte)(b >> 8) : (byte)b;
                            if (ctype == 6) { int a2 = ReadSample(cur, x, 3); alpha![o] = depth == 16 ? (byte)(a2 >> 8) : (byte)a2; }
                            else if (trns != null && trns.Length >= 6 && r == ((trns[0] << 8) | trns[1]) && g == ((trns[2] << 8) | trns[3]) && b == ((trns[4] << 8) | trns[5])) alpha![o] = 0;
                        }
                    }
                    var t = prev; prev = cur; cur = t;
                }
            }
            var main = Base(w, h, gray ? "DeviceGray" : "DeviceRGB", 8); main.Data = color;
            var res = new ImageResource { Width = w, Height = h, Main = main };
            if (alpha != null) { var a = Base(w, h, "DeviceGray", 8); a.Data = alpha; res.Alpha = a; }
            return res;
        }
    }
}
