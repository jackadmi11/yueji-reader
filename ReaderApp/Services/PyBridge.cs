using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Jint.Native.Array;
using Jint.Native.Object;

namespace ReaderApp.Services
{
    // Jint 桥接层：让 KindleUnpack(GPLv3) Python 源码原样运行于 UWP
    public sealed class PyBridge : IDisposable
    {
        private readonly Engine _engine;
        private readonly Dictionary<string, byte[]> _vfs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _lastError = "";
        private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

        public PyBridge(byte[] bookBytes)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _vfs["/in/book.mobi"] = bookBytes;
            _dirs.Add("/in");
            _engine = new Engine();
            InstallHost();
            LoadModules();
        }

        private ObjectInstance NewObj()
        {
            return new ObjectInstance(_engine);
        }

        private ArrayInstance NewArr(params JsValue[] items)
        {
            var a = new ArrayInstance(_engine);
            for (int i = 0; i < items.Length; i++) a.Put(i.ToString(), items[i], true);
            return a;
        }

        private static void Push(ArrayInstance a, JsValue v)
        {
            a.Put(a.GetLength().ToString(), v, true);
        }

        private void Set(ObjectInstance o, string name, object val)
        {
            o.FastAddProperty(name, JsValue.FromObject(_engine, val), true, true, true);
        }

        private void InstallHost()
        {
            var host = NewObj();
            Set(host, "log", (Func<string, object>)(s => { _lastError += s + "\n"; return null; }));
            Set(host, "lastError", (Func<string>)(() => _lastError));
            Set(host, "newUuid", (Func<string>)(() => Guid.NewGuid().ToString()));
            Set(host, "utcNowStr", (Func<string, string>)(fmt => DateTime.UtcNow.ToString(fmt.Replace("%Y", "yyyy").Replace("%m", "MM").Replace("%d", "dd").Replace("%H", "HH").Replace("%M", "mm").Replace("%S", "ss"))));
            Set(host, "htmlUnescape", (Func<string, string>)(System.Net.WebUtility.HtmlDecode));
            Set(host, "urlUnquote", (Func<string, string>)(Uri.UnescapeDataString));
            Set(host, "reEscape", (Func<string, string>)(Regex.Escape));
            Set(host, "encodeUtf8", (Func<string, JsValue>)(s => ToJsBytes(Encoding.UTF8.GetBytes(s))));
            Set(host, "decodeBytes", (Func<JsValue, string, string, string>)((arr, enc, errors) =>
            {
                var bytes = FromJsBytes(arr);
                Encoding e;
                if (enc == "utf-8" || enc == "utf8") e = Encoding.UTF8;
                else if (enc == "latin-1" || enc == "latin1" || enc == "iso-8859-1") e = Latin1;
                else if (enc == "cp1252" || enc == "windows-1252") e = Encoding.GetEncoding(1252);
                else if (enc == "gbk" || enc == "gb18030") e = Encoding.GetEncoding("GB18030");
                else e = Encoding.UTF8;
                return e.GetString(bytes);
            }));
            Set(host, "zlibDecompress", (Func<JsValue, JsValue>)(arr =>
            {
                var data = FromJsBytes(arr);
                using (var ms = new MemoryStream(data))
                {
                    if (ms.Length >= 2) { ms.ReadByte(); ms.ReadByte(); }
                    using (var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress))
                    using (var outMs = new MemoryStream())
                    {
                        ds.CopyTo(outMs);
                        return ToJsBytes(outMs.ToArray());
                    }
                }
            }));
            Set(host, "structUnpack", (Func<string, JsValue, int, JsValue>)((fmt, arr, off) => StructUnpack(fmt, FromJsBytes(arr), off)));
            Set(host, "structPack", (Func<string, JsValue, JsValue>)((fmt, vals) => StructPack(fmt, vals)));
            Set(host, "structCalcsize", (Func<string, int>)(StructCalcsize));
            Set(host, "reSearch", (Func<string, string, int, bool, JsValue>)((pat, s, flags, anchor) => ReSearch(pat, s, flags, anchor, false)));
            Set(host, "reFullmatch", (Func<string, string, int, JsValue>)((pat, s, flags) => ReSearch(pat, s, flags, true, true)));
            Set(host, "reFindall", (Func<string, string, int, JsValue>)((pat, s, flags) => ReFindall(pat, s, flags)));
            Set(host, "reFinditer", (Func<string, string, int, JsValue>)((pat, s, flags) => ReFindall(pat, s, flags)));
            Set(host, "reSub", (Func<string, string, JsValue, int, int, string>)((pat, s, repl, count, flags) => ReSub(pat, s, repl, count, flags)));
            Set(host, "reSubn", (Func<string, string, JsValue, int, int, JsValue>)((pat, s, repl, count, flags) =>
            {
                var r = ReSub(pat, s, repl, count, flags);
                return NewArr(JsValue.FromObject(_engine, r), JsValue.FromObject(_engine, 0));
            }));
            Set(host, "reSplit", (Func<string, string, int, int, JsValue>)((pat, s, maxsplit, flags) => ReSplit(pat, s, maxsplit, flags)));
            Set(host, "vfsRead", (Func<string, JsValue>)(p => ToJsBytes(VfsRead(p))));
            Set(host, "vfsWrite", (Action<string, JsValue>)((p, arr) => { _vfs[Normalize(p)] = FromJsBytes(arr); }));
            Set(host, "vfsExists", (Func<string, bool>)(p => _vfs.ContainsKey(Normalize(p)) || _dirs.Contains(Normalize(p))));
            Set(host, "vfsIsDir", (Func<string, bool>)(p => _dirs.Contains(Normalize(p))));
            Set(host, "vfsMkdir", (Action<string>)(p => _dirs.Add(Normalize(p))));
            Set(host, "vfsListdir", (Func<string, JsValue>)(p => VfsListdir(p)));
            Set(host, "vfsWalk", (Func<string, JsValue>)(p => NewArr()));
            Set(host, "vfsRemove", (Action<string>)(p => _vfs.Remove(Normalize(p))));
            Set(host, "vfsStat", (Func<string, JsValue>)(p =>
            {
                var o = NewObj();
                Set(o, "st_size", _vfs.ContainsKey(Normalize(p)) ? _vfs[Normalize(p)].Length : 0);
                return o;
            }));
            _engine.SetValue("_host", host);
        }

        private static string Normalize(string p)
        {
            return (p ?? "").Replace('\\', '/');
        }

        private byte[] VfsRead(string p)
        {
            byte[] b;
            if (_vfs.TryGetValue(Normalize(p), out b)) return b;
            throw new FileNotFoundException(p);
        }

        private JsValue VfsListdir(string p)
        {
            p = Normalize(p).TrimEnd('/') + "/";
            var names = new HashSet<string>();
            foreach (var k in _vfs.Keys)
            {
                if (k.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    var rest = k.Substring(p.Length);
                    var i = rest.IndexOf('/');
                    names.Add(i < 0 ? rest : rest.Substring(0, i));
                }
            }
            return NewArr(names.OrderBy(x => x).Select(n => JsValue.FromObject(_engine, n)).ToArray());
        }

        private JsValue ToJsBytes(byte[] b)
        {
            return NewArr(b.Select(x => JsValue.FromObject(_engine, (int)x)).ToArray());
        }

        private static byte[] FromJsBytes(JsValue v)
        {
            var a = v.TryCast<ArrayInstance>();
            if (a != null)
            {
                var len = (int)a.GetLength();
                var b = new byte[len];
                for (int i = 0; i < len; i++) b[i] = (byte)(int)a.Get(i.ToString()).AsNumber();
                return b;
            }
            if (v.IsString()) return Latin1.GetBytes(v.AsString());
            return new byte[0];
        }

        // ---------- struct ----------
        private static List<char> ParseFmt(string fmt)
        {
            var chars = new List<char>();
            int i = 0;
            while (i < fmt.Length)
            {
                char c = fmt[i];
                if (c == '>' || c == '<' || c == '!' || c == '=' || c == '@') { i++; continue; }
                int num = 0;
                while (i < fmt.Length && char.IsDigit(fmt[i])) { num = num * 10 + (fmt[i] - '0'); i++; }
                if (i >= fmt.Length) break;
                char t = fmt[i++];
                if (t == 's' || t == 'p')
                {
                    for (int k = 0; k < Math.Max(1, num); k++) chars.Add('s');
                }
                else
                {
                    for (int k = 0; k < Math.Max(1, num); k++) chars.Add(t);
                }
            }
            return chars;
        }

        private static int TypeSize(char t)
        {
            switch (t)
            {
                case 'b': case 'B': case 'c': case '?': case 'x': return 1;
                case 'h': case 'H': return 2;
                case 'i': case 'I': case 'l': case 'L': case 'f': return 4;
                case 'q': case 'Q': case 'd': return 8;
                default: return 1;
            }
        }

        private JsValue StructUnpack(string fmt, byte[] data, int offset)
        {
            var vals = new List<JsValue>();
            int pos = offset;
            foreach (var t in ParseFmt(fmt))
            {
                if (t == 'x') { pos++; continue; }
                if (t == 's')
                {
                    vals.Add(JsValue.FromObject(_engine, Latin1.GetString(data, pos, 1)));
                    pos++;
                    continue;
                }
                int size = TypeSize(t);
                ulong u = 0;
                for (int i = 0; i < size; i++) u = (u << 8) | data[pos + i];
                pos += size;
                object val;
                switch (t)
                {
                    case 'b': val = (sbyte)(u & 0xFF); break;
                    case 'B': val = (byte)u; break;
                    case 'h': val = (short)(u & 0xFFFF); break;
                    case 'H': val = (ushort)u; break;
                    case 'i': case 'l': val = (int)u; break;
                    case 'I': case 'L': val = (uint)u; break;
                    case 'q': val = (long)u; break;
                    case 'Q': val = (double)u; break;
                    case '?': val = u != 0; break;
                    case 'c': val = Latin1.GetString(new[] { (byte)u }); break;
                    default: val = (double)u; break;
                }
                vals.Add(JsValue.FromObject(_engine, val));
            }
            return NewArr(vals.ToArray());
        }

        private JsValue StructPack(string fmt, JsValue vals)
        {
            var list = new List<byte>();
            var args = vals.TryCast<ArrayInstance>();
            int ai = 0;
            foreach (var t in ParseFmt(fmt))
            {
                if (t == 'x') { list.Add(0); continue; }
                double num = args != null ? args.Get((ai++).ToString()).AsNumber() : 0;
                ulong u = (ulong)(long)num;
                int size = TypeSize(t);
                var tmp = new byte[size];
                for (int i = size - 1; i >= 0; i--) { tmp[i] = (byte)(u & 0xFF); u >>= 8; }
                list.AddRange(tmp);
            }
            return ToJsBytes(list.ToArray());
        }

        private static int StructCalcsize(string fmt)
        {
            return ParseFmt(fmt).Sum(t => TypeSize(t));
        }

        // ---------- re ----------
        private static RegexOptions MapFlags(int f)
        {
            var o = RegexOptions.None;
            if ((f & 2) != 0) o |= RegexOptions.IgnoreCase;
            if ((f & 8) != 0) o |= RegexOptions.Multiline;
            if ((f & 16) != 0) o |= RegexOptions.Singleline;
            if ((f & 64) != 0) o |= RegexOptions.IgnorePatternWhitespace;
            return o;
        }

        private JsValue MatchToJs(Match m)
        {
            if (m == null || !m.Success) return JsValue.Null;
            var o = NewObj();
            var groups = NewArr();
            for (int i = 0; i < m.Groups.Count; i++)
                Push(groups, JsValue.FromObject(_engine, m.Groups[i].Success ? m.Groups[i].Value : null));
            Set(o, "_g", groups);
            Set(o, "_s", m.Index);
            Set(o, "_e", m.Index + m.Length);
            Set(o, "group", (Func<int, JsValue>)(i => groups.Get(i.ToString())));
            Set(o, "groups", (Func<JsValue>)(() =>
            {
                var t = NewArr();
                for (int i = 1; i < m.Groups.Count; i++) Push(t, groups.Get(i.ToString()));
                return t;
            }));
            Set(o, "start", (Func<int, int>)(i => m.Index));
            Set(o, "end", (Func<int, int>)(i => m.Index + m.Length));
            return o;
        }

        private JsValue ReSearch(string pat, string s, int flags, bool anchor, bool full)
        {
            try
            {
                var rx = new Regex(anchor ? (full ? "\\A(?:" + pat + ")\\z" : "\\A(?:" + pat + ")") : pat, MapFlags(flags));
                return MatchToJs(rx.Match(s));
            }
            catch (Exception e) { _lastError += "re: " + e.Message + "\n"; return JsValue.Null; }
        }

        private JsValue ReFindall(string pat, string s, int flags)
        {
            var rx = new Regex(pat, MapFlags(flags));
            var arr = NewArr();
            foreach (Match m in rx.Matches(s))
            {
                if (m.Groups.Count > 2)
                {
                    var t = NewArr();
                    for (int i = 1; i < m.Groups.Count; i++) Push(t, JsValue.FromObject(_engine, m.Groups[i].Value));
                    Push(arr, t);
                }
                else if (m.Groups.Count == 2) Push(arr, JsValue.FromObject(_engine, m.Groups[1].Value));
                else Push(arr, JsValue.FromObject(_engine, m.Value));
            }
            return arr;
        }

        private string ReSub(string pat, string s, JsValue repl, int count, int flags)
        {
            var rx = new Regex(pat, MapFlags(flags));
            if (repl.IsString())
            {
                var rep = repl.AsString();
                rep = Regex.Replace(rep, @"\\(\d+)", "$$$1");
                return count > 0 ? rx.Replace(s, rep, count) : rx.Replace(s, rep);
            }
            int n = 0;
            return rx.Replace(s, m =>
            {
                n++;
                if (count > 0 && n > count) return m.Value;
                var r = _engine.Invoke(repl, MatchToJs(m));
                return r.IsString() ? r.AsString() : "";
            }, count > 0 ? count : int.MaxValue);
        }

        private JsValue ReSplit(string pat, string s, int maxsplit, int flags)
        {
            var rx = new Regex(pat, MapFlags(flags));
            var parts = maxsplit > 0 ? rx.Split(s, maxsplit + 1) : rx.Split(s);
            return NewArr(parts.Select(p => JsValue.FromObject(_engine, p)).ToArray());
        }

        // ---------- 模块加载 ----------
        private void LoadModules()
        {
            var asm = typeof(PyBridge).GetTypeInfo().Assembly;
            Func<string, string> ReadRes = name =>
            {
                using (var s = asm.GetManifestResourceStream("ReaderApp.PyLib." + name))
                using (var r = new StreamReader(s))
                    return r.ReadToEnd();
            };
            _engine.Execute(ReadRes("_shim.py"));
            string[] mods = { "compatibility_utils", "unipath", "mobi_utils", "mobi_uncompress", "mobi_sectioner", "mobi_header", "mobi_index", "mobi_k8proc", "mobi_k8resc", "mobi_cover", "mobi_dict", "mobi_html", "mobi_ncx", "mobi_opf", "mobi_nav", "mobi_pagemap", "mobi_split", "kindleunpack" };
            foreach (var m in mods)
            {
                _engine.Execute(RewriteImports(ReadRes(m + ".py")));
            }
            _engine.Execute(RewriteImports(ReadRes("_driver.py")));
        }

        private static string RewriteImports(string src)
        {
            src = Regex.Replace(src, @"^from \.[a-zA-Z_0-9]+ import .*$", "", RegexOptions.Multiline);
            src = Regex.Replace(src, @"^from __future__ import .*$", "", RegexOptions.Multiline);
            src = Regex.Replace(src, @"^import (sys|os|re|struct|codecs|binascii|uuid|datetime|itertools|zlib|array|traceback|getopt)\b.*$", "", RegexOptions.Multiline);
            src = Regex.Replace(src, @"^from (datetime|itertools|xml\.sax\.saxutils) import .*$", "", RegexOptions.Multiline);
            src = Regex.Replace(src, @"^import (html|urllib).*$", "", RegexOptions.Multiline);
            return src;
        }

        public Dictionary<string, object> Run()
        {
            var result = _engine.Invoke("run", "/in/book.mobi", "/out");
            return ToDict(result);
        }

        private Dictionary<string, object> ToDict(JsValue v)
        {
            var d = new Dictionary<string, object>();
            var o = v.TryCast<ObjectInstance>();
            if (o == null) return d;
            foreach (var p in o.GetOwnProperties())
            {
                d[p.Key] = ToPlain(o.Get(p.Key));
            }
            return d;
        }

        private object ToPlain(JsValue v)
        {
            var a = v.TryCast<ArrayInstance>();
            if (a != null)
            {
                var list = new List<object>();
                for (uint i = 0; i < a.GetLength(); i++) list.Add(ToPlain(a.Get(i.ToString())));
                return list;
            }
            var o = v.TryCast<ObjectInstance>();
            if (o != null) return ToDict(v);
            if (v.IsString()) return v.AsString();
            if (v.IsNumber()) return v.AsNumber();
            if (v.IsBoolean()) return v.AsBoolean();
            return null;
        }

        public void Dispose()
        {
        }
    }
}