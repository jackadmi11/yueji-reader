using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ReaderApp.Services
{
    // 移植自 KindleUnpack (GPLv3) mobi_index.py / mobi_k8proc.py，逻辑逐行对应
    public sealed class Kf8Processor
    {
        private readonly Func<int, byte[]> _load;
        public List<byte[]> Parts = new List<byte[]>();
        public List<string> PartNames = new List<string>();
        public List<int[]> SkelTbl = new List<int[]>();   // filenum, fragcnt, skelpos, skellen
        public List<object[]> FragTbl = new List<object[]>(); // insertpos, idtext, filenum, seqnum, startpos, length
        private int[] _fdstTbl = { 0, -1 };
        private int _rawSize;

        public Kf8Processor(Func<int, byte[]> load, int skelidx, int fragidx, int fdst, int rawSize)
        {
            _load = load;
            _rawSize = rawSize;
            if (fdst != -1)
            {
                var header = load(fdst);
                if (header.Length > 12 && header[0] == 'F' && header[1] == 'D' && header[2] == 'S' && header[3] == 'T')
                {
                    int num = (int)U32(header, 8);
                    var tbl = new List<int>();
                    for (int j = 0; j < num; j++) tbl.Add((int)U32(header, 12 + j * 8));
                    tbl.Add(rawSize);
                    _fdstTbl = tbl.ToArray();
                }
            }
            if (skelidx != -1)
            {
                var outtbl = GetIndexData(skelidx);
                int fileptr = 0;
                foreach (var e in outtbl.Item1)
                {
                    var tm = e.Item2;
                    SkelTbl.Add(new[] { fileptr, V(tm, 1, 0), V(tm, 6, 0), V(tm, 6, 1) });
                    fileptr++;
                }
            }
            if (fragidx != -1)
            {
                var res = GetIndexData(fragidx);
                var ctoc = res.Item2;
                foreach (var e in res.Item1)
                {
                    var tm = e.Item2;
                    int ctocoffset = V(tm, 2, 0);
                    string idtext = ctoc.ContainsKey(ctocoffset) ? ctoc[ctocoffset] : "";
                    FragTbl.Add(new object[] { int.Parse(e.Item1), idtext, V(tm, 3, 0), V(tm, 4, 0), V(tm, 6, 0), V(tm, 6, 1) });
                }
            }
        }

        private static int V(Dictionary<int, List<int>> tm, int tag, int idx)
        {
            List<int> l;
            if (tm.TryGetValue(tag, out l) && idx < l.Count) return l[idx];
            return 0;
        }

        private static uint U32(byte[] d, int o)
        {
            return (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);
        }

        private static int U16(byte[] d, int o) { return (d[o] << 8) | d[o + 1]; }

        // getVariableWidthValue
        private static int Vwi(byte[] data, int offset, out int consumed)
        {
            int value = 0;
            consumed = 0;
            while (true)
            {
                int v = data[offset + consumed];
                consumed++;
                bool finished = (v & 0x80) != 0;
                value = (value << 7) | (v & 0x7F);
                if (finished) break;
            }
            return value;
        }

        // readTagSection
        private static void ReadTagSection(int start, byte[] data, out int controlByteCount, out List<int[]> tags)
        {
            controlByteCount = 0;
            tags = new List<int[]>();
            if (start + 12 <= data.Length && data[start] == 'T' && data[start + 1] == 'A' && data[start + 2] == 'G' && data[start + 3] == 'X')
            {
                int firstEntryOffset = (int)U32(data, start + 4);
                controlByteCount = (int)U32(data, start + 8);
                for (int i = 12; i < firstEntryOffset; i += 4)
                {
                    int pos = start + i;
                    if (pos + 4 > data.Length) break;
                    tags.Add(new[] { (int)data[pos], data[pos + 1], data[pos + 2], data[pos + 3] });
                }
            }
        }

        private static int CountSetBits(int value)
        {
            int count = 0;
            for (int i = 0; i < 8; i++) { if ((value & 1) == 1) count++; value >>= 1; }
            return count;
        }

        // getTagMap
        private static Dictionary<int, List<int>> GetTagMap(int controlByteCount, List<int[]> tagTable, byte[] entryData, int startPos, int endPos)
        {
            var tags = new List<int[]>(); // tag, valueCount(-1=null), valueBytes, valuesPerEntry
            int controlByteIndex = 0;
            int dataStart = startPos + controlByteCount;
            foreach (var t in tagTable)
            {
                int tag = t[0], valuesPerEntry = t[1], mask = t[2], endFlag = t[3];
                if (endFlag == 1) { controlByteIndex++; continue; }
                if (startPos + controlByteIndex >= entryData.Length) break;
                int cbyte = entryData[startPos + controlByteIndex];
                int value = cbyte & mask;
                if (value != 0)
                {
                    if (value == mask)
                    {
                        if (CountSetBits(mask) > 1)
                        {
                            int consumed;
                            int vb = Vwi(entryData, dataStart, out consumed);
                            dataStart += consumed;
                            tags.Add(new[] { tag, -1, vb, valuesPerEntry });
                        }
                        else tags.Add(new[] { tag, 1, -1, valuesPerEntry });
                    }
                    else
                    {
                        while ((mask & 1) == 0) { mask >>= 1; value >>= 1; }
                        tags.Add(new[] { tag, value, -1, valuesPerEntry });
                    }
                }
            }
            var map = new Dictionary<int, List<int>>();
            foreach (var t in tags)
            {
                int tag = t[0], valueCount = t[1], valueBytes = t[2], valuesPerEntry = t[3];
                var values = new List<int>();
                if (valueCount >= 0)
                {
                    for (int i = 0; i < valueCount; i++)
                        for (int k = 0; k < valuesPerEntry; k++)
                        {
                            int consumed;
                            values.Add(Vwi(entryData, dataStart, out consumed));
                            dataStart += consumed;
                        }
                }
                else
                {
                    int total = 0;
                    while (total < valueBytes)
                    {
                        int consumed;
                        values.Add(Vwi(entryData, dataStart, out consumed));
                        dataStart += consumed;
                        total += consumed;
                    }
                }
                map[tag] = values;
            }
            return map;
        }

        // getIndexData → (outtbl[text,tagMap], ctoc_text)
        private Tuple<List<Tuple<string, Dictionary<int, List<int>>>>, Dictionary<int, string>> GetIndexData(int idx)
        {
            var outtbl = new List<Tuple<string, Dictionary<int, List<int>>>>();
            var ctocText = new Dictionary<int, string>();
            var data = _load(idx);
            if (data.Length < 4 || data[0] != 'I' || data[1] != 'N' || data[2] != 'D' || data[3] != 'X')
                return Tuple.Create(outtbl, ctocText);
            int len = (int)U32(data, 4);
            int count = (int)U32(data, 24);
            int nctoc = (int)U32(data, 52);
            int recOff = 0;
            int off = idx + count + 1;
            for (int j = 0; j < nctoc; j++)
            {
                var cdata = _load(off + j);
                int offset = 0;
                while (offset < cdata.Length)
                {
                    if (cdata[offset] == 0) break;
                    int idxOffs = offset;
                    int consumed;
                    int ilen = Vwi(cdata, offset, out consumed);
                    offset += consumed;
                    var name = Encoding.UTF8.GetString(cdata, offset, Math.Min(ilen, cdata.Length - offset));
                    offset += ilen;
                    ctocText[idxOffs + recOff] = name;
                }
                recOff += 0x10000;
            }
            int controlByteCount;
            List<int[]> tagTable;
            ReadTagSection(len, data, out controlByteCount, out tagTable);
            for (int i = idx + 1; i < idx + 1 + count; i++)
            {
                var d2 = _load(i);
                if (d2.Length < 4 || d2[0] != 'I' || d2[1] != 'N' || d2[2] != 'D' || d2[3] != 'X') continue;
                int idxtPos = (int)U32(d2, 20);
                int entryCount = (int)U32(d2, 24);
                var positions = new List<int>();
                for (int j = 0; j < entryCount; j++) positions.Add(U16(d2, idxtPos + 4 + 2 * j));
                positions.Add(idxtPos);
                for (int j = 0; j < entryCount; j++)
                {
                    int startPos = positions[j];
                    int endPos = positions[j + 1];
                    if (startPos >= d2.Length) continue;
                    int textLength = d2[startPos];
                    var text = Encoding.UTF8.GetString(d2, startPos + 1, Math.Min(textLength, d2.Length - startPos - 1));
                    var tagMap = GetTagMap(controlByteCount, tagTable, d2, startPos + 1 + textLength, endPos);
                    outtbl.Add(Tuple.Create(text, tagMap));
                }
            }
            return Tuple.Create(outtbl, ctocText);
        }

        // buildParts：按 skeleton/fragment 表重组 xhtml
        public void BuildParts(byte[] rawML)
        {
            var flows = new List<byte[]>();
            for (int j = 0; j < _fdstTbl.Length - 1; j++)
            {
                int start = _fdstTbl[j];
                int end = _fdstTbl[j + 1] < 0 ? rawML.Length : Math.Min(_fdstTbl[j + 1], rawML.Length);
                start = Math.Max(0, Math.Min(start, rawML.Length));
                var seg = new byte[Math.Max(0, end - start)];
                Array.Copy(rawML, start, seg, 0, seg.Length);
                flows.Add(seg);
            }
            if (flows.Count == 0) flows.Add(rawML);
            var text = flows[0];
            int fragptr = 0;
            int cnt = 0;
            foreach (var sk in SkelTbl)
            {
                int skelpos = sk[2], skellen = sk[3], fragcnt = sk[1];
                int baseptr = skelpos + skellen;
                var skeleton = Sub(text, skelpos, skellen);
                for (int i = 0; i < fragcnt && fragptr < FragTbl.Count; i++)
                {
                    var f = FragTbl[fragptr];
                    int insertpos = (int)f[0];
                    int length = (int)f[5];
                    string idtext = f[1] as string ?? "";
                    string aid = idtext.Length > 14 ? idtext.Substring(12, idtext.Length - 14) : "";
                    var slice = Sub(text, baseptr, length);
                    insertpos -= skelpos;
                    insertpos = Math.Max(0, Math.Min(insertpos, skeleton.Length));
                    // 移植 locate_beg_end_of_tag 修复分支：插入点落在标签内部时手动定位
                    int headGt = LastIndexOf(skeleton, (byte)'>', 0, insertpos);
                    int headLt = LastIndexOf(skeleton, (byte)'<', 0, insertpos);
                    int tailGt = IndexOf(skeleton, (byte)'>', insertpos);
                    int tailLt = IndexOf(skeleton, (byte)'<', insertpos);
                    bool incomplete = (tailGt < tailLt) || (headGt < headLt);
                    if (incomplete && aid.Length > 0)
                    {
                        int bp, ep;
                        LocateTag(skeleton, aid, out bp, out ep);
                        if (bp != ep && ep >= 0)
                        {
                            int startpos = (int)f[4];
                            insertpos = Math.Max(0, Math.Min(ep + 1 + startpos, skeleton.Length));
                        }
                    }
                    var merged = new byte[skeleton.Length + slice.Length];
                    Array.Copy(skeleton, 0, merged, 0, insertpos);
                    Array.Copy(slice, 0, merged, insertpos, slice.Length);
                    Array.Copy(skeleton, insertpos, merged, insertpos + slice.Length, skeleton.Length - insertpos);
                    skeleton = merged;
                    baseptr += length;
                    fragptr++;
                }
                Parts.Add(skeleton);
                PartNames.Add("part" + cnt.ToString("D4") + ".xhtml");
                cnt++;
            }
            if (Parts.Count == 0) Parts.Add(text);
        }

        private static int IndexOf(byte[] d, byte v, int from)
        {
            for (int i = Math.Max(0, from); i < d.Length; i++) if (d[i] == v) return i;
            return -1;
        }

        private static int LastIndexOf(byte[] d, byte v, int from, int count)
        {
            int end = Math.Min(d.Length, from + count);
            for (int i = end - 1; i >= Math.Max(0, from); i--) if (d[i] == v) return i;
            return -1;
        }

        // 移植 locate_beg_end_of_tag：找含指定 aid 属性的标签起止
        private static void LocateTag(byte[] ml, string aid, out int bp, out int ep)
        {
            bp = 0; ep = 0;
            var s = Encoding.UTF8.GetString(ml);
            var m = Regex.Match(s, "<[^>]*\\said\\s*=\\s*['\"]" + Regex.Escape(aid) + "['\"][^>]*>", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                bp = m.Index;
                ep = s.IndexOf('>', bp + 1);
            }
        }

        private static byte[] Sub(byte[] d, int start, int len)
        {
            start = Math.Max(0, Math.Min(start, d.Length));
            len = Math.Max(0, Math.Min(len, d.Length - start));
            var r = new byte[len];
            Array.Copy(d, start, r, 0, len);
            return r;
        }
    }
}