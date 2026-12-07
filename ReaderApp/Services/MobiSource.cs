using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;

namespace ReaderApp.Services
{
    // 自写 MOBI / AZW3(KF8) 解析：按公开格式文档与开源参考算法独立实现
    public sealed class MobiSource
    {
        private byte[] _data;
        private int[] _off;
        private List<string> _chapters = new List<string>();
        private Dictionary<int, byte[]> _images = new Dictionary<int, byte[]>();
        private Dictionary<int, string> _imageUris = new Dictionary<int, string>();

        public string Title { get; private set; }
        public List<EpubChapter> Chapters { get; private set; }
        public List<byte[]> OrderedImages = new List<byte[]>();

        // 纯图片书判定：图片多且正文文字极少
        public bool IsImageBook()
        {
            if (OrderedImages.Count < 5) return false;
            int textLen = 0;
            foreach (var c in _chapters)
                textLen += Regex.Replace(c, "<[^>]+>", "").Trim().Length;
            return textLen < OrderedImages.Count * 40;
        }

        private static int U16(byte[] d, int o) { return (d[o] << 8) | d[o + 1]; }
        private static uint U32(byte[] d, int o) { return (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]); }
        private static ulong U64(byte[] d, int o)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | d[o + i];
            return v;
        }

        public static async Task<MobiSource> OpenAsync(StorageFile file)
        {
            var src = new MobiSource();
            using (var s = await LibraryService.OpenReadAsync(file))
            using (var ms = new MemoryStream())
            {
                await s.CopyToAsync(ms);
                src._data = ms.ToArray();
            }
            var d = src._data;
            if (d.Length < 78) throw new InvalidDataException("文件过小，不是 MOBI/AZW3");
            int numRec = U16(d, 76);
            src._off = new int[numRec + 1];
            for (int i = 0; i < numRec; i++) src._off[i] = (int)U32(d, 78 + i * 8);
            src._off[numRec] = d.Length;

            int base0 = src.FindKf8Base();
            src.ParseAt(base0, file);
            return src;
        }

        // 组合文件：record0 为 MOBI6 且 EXTH 121 指向 KF8 段时，优先读 KF8
        private int FindKf8Base()
        {
            var d = _data;
            int r0 = _off[0];
            if (d.Length <= r0 + 0x28) return 0;
            if (!(d[r0 + 16] == 'M' && d[r0 + 17] == 'O' && d[r0 + 18] == 'B' && d[r0 + 19] == 'I')) return 0;
            uint ver = U32(d, r0 + 0x24);
            if (ver >= 8) return 0;
            uint exthFlags = U32(d, r0 + 0x80);
            if ((exthFlags & 0x40) == 0) return 0;
            int headerLen = (int)U32(d, r0 + 0x14);
            int exth = r0 + 16 + headerLen;
            if (exth + 12 > d.Length) return 0;
            if (!(d[exth] == 'E' && d[exth + 1] == 'X' && d[exth + 2] == 'T' && d[exth + 3] == 'H')) return 0;
            int count = (int)U32(d, exth + 8);
            int p = exth + 12;
            for (int i = 0; i < count && p + 8 <= d.Length; i++)
            {
                int type = (int)U32(d, p);
                int len = (int)U32(d, p + 4);
                if (len < 8 || p + len > d.Length) break;
                if (type == 121 && len >= 12)
                {
                    int boundary = (int)U32(d, p + 8);
                    if (boundary > 0 && boundary < _off.Length - 1) return boundary;
                }
                p += len;
            }
            return 0;
        }

        private void ParseAt(int start, StorageFile file)
        {
            var d = _data;
            int r0 = _off[start];
            int compression = U16(d, r0);
            int recCount = U16(d, r0 + 8);
            int encryption = U16(d, r0 + 12);
            if (encryption != 0) throw new NotSupportedException("该文件带 DRM 加密，无法解析");
            if (compression != 1 && compression != 2 && compression != 17480)
                throw new NotSupportedException("未知压缩类型：" + compression);

            int headerLen = (int)U32(d, r0 + 0x14);
            uint version = U32(d, r0 + 0x24);
            int encoding = (int)U32(d, r0 + 0x1C);
            int firstNonBook = (int)U32(d, r0 + 0x50);
            int firstImage = (int)U32(d, r0 + 0x6C);
            if (firstNonBook < 0 || firstNonBook > _off.Length - 1) firstNonBook = _off.Length - 1;
            if (firstImage < 0 || firstImage > _off.Length - 1) firstImage = firstNonBook;

            // 参考实现 getRawML：BOOKMOBI 无条件按 traildata_flags 裁剪尾部 extra data
            // （Huffman 记录若残留 extra bytes 会使位流解码错位）
            int trailers = 0, multibyte = 0;
            bool isMobi = d.Length > r0 + 20 && d[r0 + 16] == 'M' && d[r0 + 17] == 'O' && d[r0 + 18] == 'B' && d[r0 + 19] == 'I';
            if (isMobi && headerLen >= 0xE4)
            {
                int flags = U16(d, r0 + 0xF2);
                multibyte = flags & 1;
                int f = flags >> 1;
                while (f != 0) { if ((f & 1) != 0) trailers++; f >>= 1; }
            }

            // EXTH 元数据
            int exth = r0 + 16 + headerLen;
            if ((U32(d, r0 + 0x80) & 0x40) != 0 && exth + 12 < d.Length &&
                d[exth] == 'E' && d[exth + 1] == 'X' && d[exth + 2] == 'T' && d[exth + 3] == 'H')
            {
                int count = (int)U32(d, exth + 8);
                int p = exth + 12;
                for (int i = 0; i < count && p + 8 <= d.Length; i++)
                {
                    int type = (int)U32(d, p);
                    int len = (int)U32(d, p + 4);
                    if (len < 8 || p + len > d.Length) break;
                    if (type == 503) Title = CleanTitle(Encoding.UTF8.GetString(d, p + 8, len - 8));
                    p += len;
                }
            }
            if (string.IsNullOrEmpty(Title))
            {
                int toff = (int)U32(d, r0 + 0x54), tlen = (int)U32(d, r0 + 0x58);
                if (toff > 0 && tlen > 0 && tlen < 512 && toff + tlen <= d.Length)
                    Title = CleanTitle(Encoding.UTF8.GetString(d, toff, tlen));
            }
            if (string.IsNullOrEmpty(Title)) Title = Path.GetFileNameWithoutExtension(file.Name);

            // Huffman 表
            HuffReader huff = null;
            if (compression == 17480)
            {
                int huffOff = (int)U32(d, r0 + 0x70) + start;
                int huffNum = (int)U32(d, r0 + 0x74);
                if (huffOff <= 0 || huffOff >= _off.Length - 1 || huffNum < 1)
                    throw new NotSupportedException("AZW3 缺少 Huffman 表");
                huff = new HuffReader();
                huff.LoadHuff(Record(huffOff));
                for (int i = 1; i < huffNum && huffOff + i < _off.Length - 1; i++)
                    huff.LoadCdic(Record(huffOff + i));
            }

            // 文本记录解包
            var text = new List<byte>();
            for (int i = 1; i <= recCount && start + i < _off.Length - 1; i++)
            {
                byte[] rec = Record(start + i);
                rec = TrimTrailing(rec, trailers, multibyte);
                byte[] outBytes;
                if (compression == 17480) outBytes = huff.Unpack(rec);
                else if (compression == 2) outBytes = PalmDoc(rec);
                else outBytes = rec;
                text.AddRange(outBytes);
            }
            Encoding enc;
            if (encoding == 65001) enc = Encoding.UTF8;
            else
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                enc = Encoding.GetEncoding(1252);
            }
            string html = enc.GetString(text.ToArray());

            // 资源表（移植 KindleUnpack process_all_mobi_headers 扫描逻辑）：
            // 从本段 firstresource 扫到文件尾（MOBI6 段止于 KF8 边界）；
            // 非图片记录保留占位（rscnames.append(None)），保证引用索引不压缩错位
            int boundary = -1;
            for (int i = 1; i < _off.Length - 1; i++)
            {
                var r = Record(i);
                if (r.Length == 8 && r[0] == 'B' && r[1] == 'O' && r[2] == 'U' && r[3] == 'N') { boundary = i; break; }
            }
            int endRec = (start == 0 && boundary > 0) ? boundary : _off.Length - 1;
            int begRec = firstImage == -1 ? endRec : firstImage + start;
            var resBuf = new Dictionary<int, byte[]>();   // 0基资源序号 → 图片字节
            var resMime = new Dictionary<int, string>();
            for (int i = begRec; i < endRec; i++)
            {
                byte[] rec = Record(i);
                int skip = 0;
                string mime = SniffMime(rec);
                if (mime == null && rec.Length > 12 && rec[0] == 'C' && rec[1] == 'R' && rec[2] == 'E' && rec[3] == 'S')
                {
                    // CRES：12字节头 + 图片（HD 图，占一个资源槽）
                    var sub = new byte[rec.Length - 12];
                    Array.Copy(rec, 12, sub, 0, sub.Length);
                    mime = SniffMime(sub);
                    if (mime != null) { skip = 12; }
                }
                int slot = i - begRec;
                if (mime == null) continue;   // 占位：不存入但槽位保留
                var buf = new byte[rec.Length - skip];
                Array.Copy(rec, skip, buf, 0, buf.Length);
                resBuf[slot] = buf;
                resMime[slot] = mime;
            }
            // 组合文件回退：KF8 段资源表空/不全时，图片实际在 MOBI6 段（1基引用）
            if (start != 0 && resBuf.Count < 20)
            {
                int fri6 = (int)U32(d, _off[0] + 0x6C);
                int end6 = boundary > 0 ? boundary : start;
                if (fri6 >= 0 && fri6 < end6)
                {
                    var altBuf = new Dictionary<int, byte[]>();
                    var altMime = new Dictionary<int, string>();
                    for (int i = fri6; i < end6; i++)
                    {
                        var rec = Record(i);
                        int skip = 0;
                        var mime = SniffMime(rec);
                        if (mime == null && rec.Length > 12 && rec[0] == 'C' && rec[1] == 'R' && rec[2] == 'E' && rec[3] == 'S')
                        {
                            var sub = new byte[rec.Length - 12];
                            Array.Copy(rec, 12, sub, 0, sub.Length);
                            mime = SniffMime(sub);
                            if (mime != null) skip = 12;
                        }
                        if (mime == null) continue;
                        var buf = new byte[rec.Length - skip];
                        Array.Copy(rec, skip, buf, 0, buf.Length);
                        altBuf[i - fri6] = buf;
                        altMime[i - fri6] = mime;
                    }
                    if (altBuf.Count > resBuf.Count) { resBuf = altBuf; resMime = altMime; }
                }
            }
            OrderedImages = new List<byte[]>();

            // 章节切分：KF8 优先按 skeleton/fragment 表重组（移植 KindleUnpack 逻辑）
            var parts = new List<string>();
            uint ver2 = U32(d, r0 + 0x24);
            int skelidx = (int)U32(d, r0 + 0xFC);
            int fragidx = (int)U32(d, r0 + 0xF8);
            int fdst = (int)U32(d, r0 + 0xC0);
            // 原源码：这些索引为段内相对值，需加段起点
            if (skelidx != -1) skelidx += start;
            if (fragidx != -1) fragidx += start;
            if (fdst != -1) fdst += start;
            if (ver2 >= 8 && skelidx > 0 && skelidx < _off.Length - 1)
            {
                try
                {
                    var k8 = new Kf8Processor(Record, skelidx, fragidx, fdst, text.Count);
                    k8.BuildParts(text.ToArray());
                    foreach (var pb in k8.Parts)
                    {
                        var s = enc.GetString(pb);
                        if (s.Trim().Length > 0) parts.Add(s);
                    }
                }
                catch { parts.Clear(); }
            }
            if (parts.Count == 0)
            {
                parts = new List<string>(Regex.Split(html, "<mbp:pagebreak\\s*/?>"));
                if (parts.Count < 2) parts = new List<string>(Regex.Split(html, "(?=<h[123][\\s>])"));
                if (parts.Count < 2)
                {
                    parts = new List<string>();
                    int pos = 0;
                    while (pos < html.Length)
                    {
                        int end = Math.Min(pos + 8000, html.Length);
                        if (end < html.Length)
                        {
                            int gt = html.IndexOf('>', end);
                            if (gt >= 0 && gt - end < 500) end = gt + 1;
                        }
                        parts.Add(html.Substring(pos, end - pos));
                        pos = end;
                    }
                }
            }
            Chapters = new List<EpubChapter>();
            int n = 1;
            foreach (var p0 in parts)
            {
                if (p0.Trim().Length == 0) continue;
                // 每章内部做图片替换（rscnames[编号-1]，1基）与 KF8 标签清理
                var p = Regex.Replace(p0, "<img\\b[^>]*>", m =>
                {
                    var tag = m.Value;
                    var ri = Regex.Match(tag, "recindex\\s*=\\s*[\"']?(\\d+)");
                    var ke = Regex.Match(tag, "kindle:embed:([0-9A-Za-z]+)");
                    int slot = -1;
                    if (ri.Success) slot = int.Parse(ri.Groups[1].Value) - 1;
                    else if (ke.Success) slot = FromBase32(ke.Groups[1].Value) - 1;
                    byte[] buf;
                    if (slot >= 0 && resBuf.TryGetValue(slot, out buf))
                    {
                        OrderedImages.Add(buf);
                        string mime = resMime[slot];
                        return "<img src=\"data:" + mime + ";base64," + Convert.ToBase64String(buf) + "\" style=\"max-width:100%\"/>";
                    }
                    return tag;
                });
                // style 背景图 / SVG image 的 kindle:embed 引用（url(...) 与 href/xlink:href）
                p = Regex.Replace(p, "kindle:embed:([0-9A-Za-z]+)(\\?mime=image/[^)\"']*)?", m =>
                {
                    int slot = FromBase32(m.Groups[1].Value) - 1;
                    byte[] buf;
                    if (slot >= 0 && resBuf.TryGetValue(slot, out buf))
                    {
                        OrderedImages.Add(buf);
                        return "data:" + resMime[slot] + ";base64," + Convert.ToBase64String(buf);
                    }
                    return m.Value;
                });
                p = Regex.Replace(p, "</?(?:mbp:|kindle:)[^>]*>", "");
                _chapters.Add(p);
                var hm = Regex.Match(p, "<h[123][^>]*>(.*?)</h[123]>", RegexOptions.Singleline);
                string title = hm.Success ? Regex.Replace(hm.Groups[1].Value, "<[^>]+>", "").Trim() : "";
                if (title.Length == 0) title = "节 " + n;
                if (title.Length > 40) title = title.Substring(0, 40);
                Chapters.Add(new EpubChapter { Title = title, Href = n.ToString() });
                n++;
            }
            if (Chapters.Count == 0) throw new InvalidDataException("没有可读文本");
            if (string.IsNullOrEmpty(Title)) Title = Path.GetFileNameWithoutExtension(file.Name);
        }

        private byte[] Record(int i)
        {
            int start = _off[i], end = _off[i + 1];
            var b = new byte[Math.Max(0, end - start)];
            if (b.Length > 0) Array.Copy(_data, start, b, 0, b.Length);
            return b;
        }

        private static string CleanTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim().TrimEnd('\0').Trim();
            if (s.Length == 0 || s.Length > 200) return null;
            foreach (var c in s)
            {
                if (char.IsControl(c) || c == '\uFFFD') return null;
            }
            return s;
        }

        private static int FromBase32(string s)
        {
            const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUV";
            int v = 0;
            foreach (var c in s.ToUpperInvariant())
            {
                int i = alphabet.IndexOf(c);
                if (i < 0) return 0;
                v = v * 32 + i;
            }
            return v;
        }

        private static string SniffMime(byte[] b)
        {
            if (b.Length < 8) return null;
            if (b[0] == 0xFF && b[1] == 0xD8) return "image/jpeg";
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
            if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return "image/gif";
            if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
            return null;
        }

        private static byte[] TrimTrailing(byte[] data, int trailers, int multibyte)
        {
            int size = data.Length;
            for (int t = 0; t < trailers; t++)
            {
                if (size < 4) break;
                int num = 0;
                for (int i = size - 4; i < size; i++)
                {
                    if ((data[i] & 0x80) != 0) num = 0;
                    num = (num << 7) | (data[i] & 0x7F);
                }
                size = Math.Max(0, size - num);
            }
            if (multibyte != 0 && size > 0)
            {
                int num = (data[size - 1] & 3) + 1;
                size = Math.Max(0, size - num);
            }
            var r = new byte[size];
            Array.Copy(data, r, size);
            return r;
        }

        private static byte[] PalmDoc(byte[] src)
        {
            var o = new List<byte>(src.Length * 2);
            int i = 0;
            while (i < src.Length)
            {
                int b = src[i++];
                if (b == 0) o.Add(0);
                else if (b <= 8) { for (int k = 0; k < b && i < src.Length; k++) o.Add(src[i++]); }
                else if (b < 128) o.Add((byte)b);
                else if (b >= 192) { o.Add(0x20); o.Add((byte)(b ^ 128)); }
                else
                {
                    if (i >= src.Length) break;
                    int c = (b << 8) | src[i++];
                    int m = (c >> 3) & 0x7FF;
                    int n = (c & 7) + 3;
                    if (m <= 0) continue;
                    for (int k = 0; k < n; k++)
                    {
                        int idx = o.Count - m;
                        o.Add(idx >= 0 ? o[idx] : (byte)0x20);
                    }
                }
            }
            return o.ToArray();
        }

        public string GetChapterHtml(int index)
        {
            if (index < 0 || index >= _chapters.Count) return "<html><body></body></html>";
            return "<html><head><meta charset='utf-8'></head><body>" + _chapters[index] + "</body></html>";
        }

        public byte[] FirstImageBytes()
        {
            foreach (var kv in _images) return kv.Value;
            return null;
        }

        // ===== Huffman/CDIC 解码（AZW3/KF8） =====
        private sealed class HuffReader
        {
            private struct Entry { public int Len; public bool Term; public uint Max; }
            private Entry[] _dict1 = new Entry[256];
            private uint[] _min = new uint[33];
            private uint[] _max = new uint[33];
            private List<byte[]> _dict = new List<byte[]>();
            private List<bool> _done = new List<bool>();

            public void LoadHuff(byte[] h)
            {
                if (h.Length < 24 || h[0] != 'H' || h[1] != 'U' || h[2] != 'F' || h[3] != 'F')
                    throw new InvalidDataException("HUFF 头无效");
                int off1 = (int)U32(h, 8), off2 = (int)U32(h, 12);
                for (int i = 0; i < 256; i++)
                {
                    uint v = U32(h, off1 + i * 4);
                    int len = (int)(v & 0x1F);
                    bool term = (v & 0x80) != 0;
                    uint max = v >> 8;
                    if (len == 0) throw new InvalidDataException("HUFF 码长为0");
                    if (len <= 8) term = true;
                    max = ((max + 1) << (32 - len)) - 1;
                    _dict1[i] = new Entry { Len = len, Term = term, Max = max };
                }
                for (int len = 1; len <= 32; len++)
                {
                    uint mincode = U32(h, off2 + (len - 1) * 8);
                    uint maxcode = U32(h, off2 + (len - 1) * 8 + 4);
                    _min[len] = mincode << (32 - len);
                    _max[len] = ((maxcode + 1) << (32 - len)) - 1;
                }
            }

            public void LoadCdic(byte[] c)
            {
                if (c.Length < 16 || c[0] != 'C' || c[1] != 'D' || c[2] != 'I' || c[3] != 'C')
                    throw new InvalidDataException("CDIC 头无效");
                int phrases = (int)U32(c, 8);
                int bits = (int)U32(c, 12);
                int n = Math.Min(1 << bits, phrases - _dict.Count);
                for (int i = 0; i < n; i++)
                {
                    int off = U16(c, 16 + i * 2);
                    int blen = U16(c, 16 + off);
                    int len = blen & 0x7FFF;
                    bool flag = (blen & 0x8000) != 0;
                    var slice = new byte[len];
                    Array.Copy(c, 18 + off, slice, 0, len);
                    _dict.Add(slice);
                    _done.Add(flag);
                }
            }

            public byte[] Unpack(byte[] data)
            {
                var padded = new byte[data.Length + 8];
                Array.Copy(data, padded, data.Length);
                int bitsleft = data.Length * 8;
                int pos = 0;
                ulong x = U64(padded, pos);
                int n = 32;
                var outp = new List<byte>();
                while (true)
                {
                    if (n <= 0) { pos += 4; x = U64(padded, pos); n += 32; }
                    uint code = (uint)(x >> n);
                    var e = _dict1[code >> 24];
                    int codelen = e.Len;
                    // 参考实现：term 时用 dict1 的 maxcode；非 term 时递增码长后取 maxcode 表
                    uint maxcode;
                    if (!e.Term)
                    {
                        while (code < _min[codelen]) codelen++;
                        maxcode = _max[codelen];
                    }
                    else maxcode = e.Max;
                    n -= codelen;
                    bitsleft -= codelen;
                    if (bitsleft < 0) break;
                    int r = (int)((maxcode - code) >> (32 - codelen));
                    if (r < 0 || r >= _dict.Count) break;
                    if (!_done[r])
                    {
                        _dict[r] = Unpack(_dict[r]);
                        _done[r] = true;
                    }
                    outp.AddRange(_dict[r]);
                }
                return outp.ToArray();
            }
        }
    }
}