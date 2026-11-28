using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Pagewright
{
    /// <summary>What a reader of a password-protected PDF may do without the owner password.</summary>
    [Flags]
    public enum PdfPermissions
    {
        None = 0, Print = 4, Modify = 8, Copy = 16, Annotate = 32, FillForms = 256, Accessibility = 512, Assemble = 1024, PrintHighQuality = 2048,
        All = Print | Modify | Copy | Annotate | FillForms | Accessibility | Assemble | PrintHighQuality
    }
}

namespace Pagewright.Infrastructure
{
    /// <summary>PDF standard security handler, revision 4: AES-128 (CBC) for strings and streams.</summary>
    internal sealed class PdfSecurity
    {
        static readonly byte[] Pad =
        {
            0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
            0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
        };
        readonly string _user, _owner; readonly int _p;
        public PdfSecurity(string user, string owner, PdfPermissions allow)
        {
            _user = user ?? ""; _owner = owner ?? "";
            _p = unchecked((int)(0xFFFFF0C0u | (uint)(int)allow));
        }

        static byte[] Padded(string password)
        {
            var b = Encoding.GetEncoding("ISO-8859-1").GetBytes(password); var r = new byte[32];
            int n = Math.Min(32, b.Length); Buffer.BlockCopy(b, 0, r, 0, n); Buffer.BlockCopy(Pad, 0, r, n, 32 - n); return r;
        }
        static byte[] Md5(params byte[][] parts)
        {
            using (var m = MD5.Create()) { var all = parts.SelectMany(x => x).ToArray(); return m.ComputeHash(all); }
        }
        static byte[] Rc4(byte[] key, byte[] data)
        {
            var s = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(); int j = 0;
            for (int i = 0; i < 256; i++) { j = (j + s[i] + key[i % key.Length]) & 255; var t = s[i]; s[i] = s[j]; s[j] = t; }
            var o = new byte[data.Length]; int a = 0, b = 0;
            for (int k = 0; k < data.Length; k++) { a = (a + 1) & 255; b = (b + s[a]) & 255; var t = s[a]; s[a] = s[b]; s[b] = t; o[k] = (byte)(data[k] ^ s[(s[a] + s[b]) & 255]); }
            return o;
        }
        static byte[] XorKey(byte[] key, int v) => key.Select(x => (byte)(x ^ v)).ToArray();

        public (PdfDict Dict, IPdfEncryptor Encryptor) Build(byte[] fileId)
        {
            // Algorithm 3: owner entry (O)
            var h = Md5(Padded(_owner)); for (int i = 0; i < 50; i++) h = Md5(h);
            var ownerKey = h.Take(16).ToArray();
            var o = Rc4(ownerKey, Padded(_user)); for (int i = 1; i <= 19; i++) o = Rc4(XorKey(ownerKey, i), o);

            // Algorithm 2: file encryption key
            var pBytes = BitConverter.GetBytes(_p); if (!BitConverter.IsLittleEndian) Array.Reverse(pBytes);
            var k = Md5(Padded(_user), o, pBytes, fileId); for (int i = 0; i < 50; i++) k = Md5(k.Take(16).ToArray());
            var key = k.Take(16).ToArray();

            // Algorithm 5: user entry (U)
            var u = Rc4(key, Md5(Pad, fileId)); for (int i = 1; i <= 19; i++) u = Rc4(XorKey(key, i), u);
            var u32 = new byte[32]; Buffer.BlockCopy(u, 0, u32, 0, 16);

            var cf = new PdfDict().Set("StdCF", new PdfDict().Name("CFM", "AESV2").Name("AuthEvent", "DocOpen").Int("Length", 16));
            var dict = new PdfDict().Name("Filter", "Standard").Int("V", 4).Int("R", 4).Int("Length", 128).Set("CF", cf).Name("StmF", "StdCF").Name("StrF", "StdCF")
                .Set("O", new PdfString(o, true, false)).Set("U", new PdfString(u32, true, false)).Int("P", _p);
            return (dict, new AesEncryptor(key));
        }

        sealed class AesEncryptor : IPdfEncryptor
        {
            readonly byte[] _key; readonly RandomNumberGenerator _rng = RandomNumberGenerator.Create();
            public AesEncryptor(byte[] key) { _key = key; }
            public byte[] Encrypt(byte[] data, int objectNumber)
            {
                var salt = new byte[] { (byte)objectNumber, (byte)(objectNumber >> 8), (byte)(objectNumber >> 16), 0, 0, (byte)'s', (byte)'A', (byte)'l', (byte)'T' };
                var objKey = Md5(_key, salt);   // 16 bytes
                var iv = new byte[16]; lock (_rng) _rng.GetBytes(iv);
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; aes.Key = objKey; aes.IV = iv;
                    byte[] enc; using (var t = aes.CreateEncryptor()) enc = t.TransformFinalBlock(data, 0, data.Length);
                    var r = new byte[16 + enc.Length]; Buffer.BlockCopy(iv, 0, r, 0, 16); Buffer.BlockCopy(enc, 0, r, 16, enc.Length); return r;
                }
            }
        }
    }
}
