using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Pagewright.Infrastructure
{
    /// <summary>Encrypts strings and streams of one indirect object (see Encryption.cs).</summary>
    internal interface IPdfEncryptor
    {
        byte[] Encrypt(byte[] data, int objectNumber);
    }

    internal static class Num
    {
        /// <summary>Formats a number for PDF output: invariant culture, at most 4 decimals, no trailing zeros.</summary>
        public static string F(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
            if (Math.Abs(v) < 0.00005) return "0";
            var s = v.ToString("0.####", CultureInfo.InvariantCulture);
            return s == "-0" ? "0" : s;
        }
    }

    internal abstract class PdfObj
    {
        internal abstract void Write(PdfWriter w);
    }

    internal sealed class PdfNull : PdfObj { internal override void Write(PdfWriter w) => w.Ascii("null"); }
    internal sealed class PdfBool : PdfObj
    {
        readonly bool _v; public PdfBool(bool v) { _v = v; }
        internal override void Write(PdfWriter w) => w.Ascii(_v ? "true" : "false");
    }
    internal sealed class PdfNum : PdfObj
    {
        readonly double _v; public PdfNum(double v) { _v = v; }
        public static implicit operator PdfNum(double v) => new PdfNum(v);
        internal override void Write(PdfWriter w) => w.Ascii(Num.F(_v));
    }
    internal sealed class PdfInt : PdfObj
    {
        readonly long _v; public PdfInt(long v) { _v = v; }
        internal override void Write(PdfWriter w) => w.Ascii(_v.ToString(CultureInfo.InvariantCulture));
    }
    internal sealed class PdfName : PdfObj
    {
        public readonly string Value; public PdfName(string v) { Value = v; }
        internal override void Write(PdfWriter w)
        {
            var sb = new StringBuilder("/");
            foreach (var b in Encoding.UTF8.GetBytes(Value))
            {
                if (b > 32 && b < 127 && "()<>[]{}/%#".IndexOf((char)b) < 0) sb.Append((char)b);
                else sb.Append('#').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
            w.Ascii(sb.ToString());
        }
    }
    internal sealed class PdfString : PdfObj
    {
        public readonly byte[] Bytes; public readonly bool Hex; public readonly bool Encrypt;
        public PdfString(byte[] bytes, bool hex = false, bool encrypt = true) { Bytes = bytes; Hex = hex; Encrypt = encrypt; }
        /// <summary>A PDF "text string": plain ASCII when possible, otherwise UTF-16BE with a byte order mark.</summary>
        public static PdfString FromText(string s)
        {
            bool ascii = true; foreach (var c in s) if (c > 126 || c < 32) { ascii = false; break; }
            if (ascii) return new PdfString(Encoding.ASCII.GetBytes(s));
            var u = Encoding.BigEndianUnicode.GetBytes(s); var b = new byte[u.Length + 2]; b[0] = 0xFE; b[1] = 0xFF; Buffer.BlockCopy(u, 0, b, 2, u.Length);
            return new PdfString(b);
        }
        internal override void Write(PdfWriter w)
        {
            var data = Encrypt ? w.EncryptCurrent(Bytes) : Bytes;
            if (Hex) { w.Ascii("<"); w.Ascii(BitConverter.ToString(data).Replace("-", "")); w.Ascii(">"); return; }
            var o = new List<byte> { (byte)'(' };
            foreach (var b in data)
            {
                if (b == '(' || b == ')' || b == '\\') { o.Add((byte)'\\'); o.Add(b); }
                else if (b == '\r') { o.Add((byte)'\\'); o.Add((byte)'r'); }
                else if (b == '\n') { o.Add((byte)'\\'); o.Add((byte)'n'); }
                else o.Add(b);
            }
            o.Add((byte)')'); w.Raw(o.ToArray());
        }
    }
    internal sealed class PdfRef : PdfObj
    {
        public readonly int Number; public PdfRef(int n) { Number = n; }
        internal override void Write(PdfWriter w) => w.Ascii(Number.ToString(CultureInfo.InvariantCulture) + " 0 R");
    }
    internal sealed class PdfArr : PdfObj
    {
        public readonly List<PdfObj> Items = new List<PdfObj>();
        public PdfArr() { }
        public PdfArr(params PdfObj[] items) { Items.AddRange(items); }
        public PdfArr Add(PdfObj o) { Items.Add(o); return this; }
        public static PdfArr Of(params double[] v) { var a = new PdfArr(); foreach (var d in v) a.Items.Add(new PdfNum(d)); return a; }
        internal override void Write(PdfWriter w)
        {
            w.Ascii("[");
            for (int i = 0; i < Items.Count; i++) { if (i > 0) w.Ascii(" "); Items[i].Write(w); }
            w.Ascii("]");
        }
    }
    internal sealed class PdfDict : PdfObj
    {
        readonly List<KeyValuePair<string, PdfObj>> _items = new List<KeyValuePair<string, PdfObj>>();
        internal List<KeyValuePair<string, PdfObj>> Items => _items;
        public PdfObj? this[string key]
        {
            get { foreach (var kv in _items) if (kv.Key == key) return kv.Value; return null; }
            set
            {
                for (int i = 0; i < _items.Count; i++) if (_items[i].Key == key) { if (value == null) _items.RemoveAt(i); else _items[i] = new KeyValuePair<string, PdfObj>(key, value); return; }
                if (value != null) _items.Add(new KeyValuePair<string, PdfObj>(key, value));
            }
        }
        public PdfDict Set(string key, PdfObj v) { this[key] = v; return this; }
        public PdfDict Name(string key, string v) => Set(key, new PdfName(v));
        public PdfDict Int(string key, long v) => Set(key, new PdfInt(v));
        public PdfDict Num(string key, double v) => Set(key, new PdfNum(v));
        public bool Has(string key) => this[key] != null;
        internal override void Write(PdfWriter w)
        {
            w.Ascii("<<");
            foreach (var kv in _items) { w.Ascii(" "); new PdfName(kv.Key).Write(w); w.Ascii(" "); kv.Value.Write(w); }
            w.Ascii(" >>");
        }
    }
    internal sealed class PdfStream : PdfObj
    {
        public readonly PdfDict Dict = new PdfDict();
        public byte[] Data; public bool Compress; public bool Encrypt = true;
        public PdfStream(byte[] data, bool compress = true) { Data = data; Compress = compress; }
        internal override void Write(PdfWriter w)
        {
            var data = Data; var dict = Dict;
            if (Compress && !dict.Has("Filter") && data.Length > 32)
            {
                var z = Zlib.Compress(data);
                if (z.Length < data.Length) { data = z; dict = CloneWith(dict, "Filter", new PdfName("FlateDecode")); }
            }
            if (Encrypt) data = w.EncryptCurrent(data);
            dict = CloneWith(dict, "Length", new PdfInt(data.Length));
            dict.Write(w); w.Ascii("\nstream\n"); w.Raw(data); w.Ascii("\nendstream");
        }
        static PdfDict CloneWith(PdfDict d, string key, PdfObj value)
        {
            var c = new PdfDict();
            foreach (var kv in d.Items) c[kv.Key] = kv.Value;
            c[key] = value; return c;
        }
    }

    internal static class Zlib
    {
        public static byte[] Compress(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78); ms.WriteByte(0x9C);
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true)) ds.Write(data, 0, data.Length);
                uint a = Adler32(data);
                ms.WriteByte((byte)(a >> 24)); ms.WriteByte((byte)(a >> 16)); ms.WriteByte((byte)(a >> 8)); ms.WriteByte((byte)a);
                return ms.ToArray();
            }
        }
        /// <summary>Inflates a zlib stream (2-byte header + deflate data + checksum).</summary>
        public static byte[] Decompress(byte[] data, int offset, int count)
        {
            using (var input = new MemoryStream(data, offset + 2, count - 2))
            using (var ds = new DeflateStream(input, CompressionMode.Decompress))
            using (var o = new MemoryStream()) { ds.CopyTo(o); return o.ToArray(); }
        }
        public static uint Adler32(byte[] d)
        {
            uint a = 1, b = 0;
            for (int i = 0; i < d.Length; i++) { a = (a + d[i]) % 65521; b = (b + a) % 65521; }
            return (b << 16) | a;
        }
    }

    internal sealed class PdfWriter
    {
        readonly MemoryStream _ms;
        public IPdfEncryptor? Encryptor; public int CurrentObject; public bool SkipEncryption;
        public PdfWriter(MemoryStream ms) { _ms = ms; }
        public long Position => _ms.Position;
        public void Ascii(string s) { foreach (var c in s) _ms.WriteByte((byte)c); }
        public void Raw(byte[] b) { _ms.Write(b, 0, b.Length); }
        public byte[] EncryptCurrent(byte[] data) => (Encryptor == null || SkipEncryption) ? data : Encryptor.Encrypt(data, CurrentObject);
    }

    /// <summary>The set of indirect objects that make up one PDF file.</summary>
    internal sealed class PdfFile
    {
        readonly List<PdfObj?> _objects = new List<PdfObj?>();
        readonly HashSet<int> _noEncrypt = new HashSet<int>();
        public PdfRef Reserve() { _objects.Add(null); return new PdfRef(_objects.Count); }
        public PdfRef Add(PdfObj o) { _objects.Add(o); return new PdfRef(_objects.Count); }
        public void Set(PdfRef r, PdfObj o) { _objects[r.Number - 1] = o; }
        public void MarkUnencrypted(PdfRef r) { _noEncrypt.Add(r.Number); }
        public int Count => _objects.Count;

        public byte[] Save(PdfRef root, PdfRef? info, PdfRef? encrypt, byte[] fileId, IPdfEncryptor? enc, string version = "1.7")
        {
            var ms = new MemoryStream(); var w = new PdfWriter(ms) { Encryptor = enc };
            w.Ascii("%PDF-" + version + "\n%"); w.Raw(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3 }); w.Ascii("\n");
            var offsets = new long[_objects.Count];
            for (int i = 0; i < _objects.Count; i++)
            {
                offsets[i] = w.Position; w.CurrentObject = i + 1; w.SkipEncryption = _noEncrypt.Contains(i + 1);
                w.Ascii((i + 1).ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
                (_objects[i] ?? new PdfNull()).Write(w);
                w.Ascii("\nendobj\n");
            }
            w.SkipEncryption = true;
            long xref = w.Position;
            w.Ascii("xref\n0 " + (_objects.Count + 1).ToString(CultureInfo.InvariantCulture) + "\n0000000000 65535 f \n");
            foreach (var o in offsets) w.Ascii(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            var trailer = new PdfDict().Int("Size", _objects.Count + 1).Set("Root", root);
            if (info != null) trailer.Set("Info", info);
            if (encrypt != null) trailer.Set("Encrypt", encrypt);
            trailer.Set("ID", new PdfArr(new PdfString(fileId, true, false), new PdfString(fileId, true, false)));
            w.Ascii("trailer\n"); trailer.Write(w);
            w.Ascii("\nstartxref\n" + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
            return ms.ToArray();
        }
    }
}
