using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Storage;

namespace ReaderApp.Services
{
    public class EpubChapter
    {
        public string Title { get; set; }
        public string Href { get; set; }
    }

    public sealed class EpubSource : IDisposable
    {
        private Stream _fs;
        private ZipArchive _zip;
        private string _opfDir;

        public string Title { get; private set; }
        public List<EpubChapter> Chapters { get; private set; }

        private EpubSource() { }

        public static async Task<EpubSource> OpenAsync(StorageFile file)
        {
            var src = new EpubSource();
            src._fs = await LibraryService.OpenReadAsync(file);
            src._zip = new ZipArchive(src._fs, ZipArchiveMode.Read);

            string opfPath = null;
            var container = src._zip.GetEntry("META-INF/container.xml");
            if (container != null)
            {
                using (var s = container.Open())
                {
                    var doc = XDocument.Load(s);
                    var rf = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile");
                    if (rf != null) opfPath = (string)rf.Attribute("full-path");
                }
            }
            if (opfPath == null)
            {
                var e = src._zip.Entries.FirstOrDefault(x => x.FullName.EndsWith(".opf", StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new InvalidDataException("EPUB 缺少 OPF");
                opfPath = e.FullName;
            }
            src._opfDir = opfPath.Contains("/") ? opfPath.Substring(0, opfPath.LastIndexOf('/') + 1) : "";

            XDocument opf;
            using (var s = src._zip.GetEntry(opfPath).Open()) opf = XDocument.Load(s);

            var dcTitle = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "title");
            src.Title = dcTitle != null ? dcTitle.Value : null;

            var manifest = new Dictionary<string, string>();
            foreach (var item in opf.Descendants().Where(e => e.Name.LocalName == "item"))
            {
                var id = (string)item.Attribute("id");
                var href = (string)item.Attribute("href");
                if (id != null && href != null) manifest[id] = href;
            }
            string spineToc = null;
            var spine = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "spine");
            if (spine != null) spineToc = (string)spine.Attribute("toc");

            var ordered = new List<string>();
            if (spine != null)
            {
                foreach (var ir in spine.Elements().Where(e => e.Name.LocalName == "itemref"))
                {
                    var idref = (string)ir.Attribute("idref");
                    string href;
                    if (idref != null && manifest.TryGetValue(idref, out href)) ordered.Add(href);
                }
            }
            if (ordered.Count == 0)
                ordered = manifest.Values.Where(h => h.EndsWith(".html") || h.EndsWith(".xhtml") || h.EndsWith(".htm")).ToList();

            // NCX 目录
            var ncxTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string ncxHref = null;
            if (spineToc != null && manifest.ContainsKey(spineToc)) ncxHref = manifest[spineToc];
            if (ncxHref == null)
            {
                var ncxEntry = src._zip.Entries.FirstOrDefault(x => x.FullName.EndsWith(".ncx", StringComparison.OrdinalIgnoreCase));
                if (ncxEntry != null) ncxHref = src.Rel(src._opfDir, ncxEntry.FullName);
            }
            if (ncxHref != null)
            {
                var entry = src._zip.GetEntry(src.Resolve(ncxHref));
                if (entry != null)
                {
                    using (var s = entry.Open())
                    {
                        var ncx = XDocument.Load(s);
                        foreach (var np in ncx.Descendants().Where(e => e.Name.LocalName == "navPoint"))
                        {
                            var label = np.Descendants().FirstOrDefault(e => e.Name.LocalName == "text");
                            var content = np.Descendants().FirstOrDefault(e => e.Name.LocalName == "content");
                            var srcAttr = content != null ? (string)content.Attribute("src") : null;
                            if (label != null && srcAttr != null)
                            {
                                var key = srcAttr.Split('#')[0];
                                if (!ncxTitles.ContainsKey(key)) ncxTitles[key] = label.Value;
                            }
                        }
                    }
                }
            }

            src.Chapters = new List<EpubChapter>();
            int i = 1;
            foreach (var href in ordered)
            {
                string title;
                if (!ncxTitles.TryGetValue(href, out title)) title = "章节 " + i;
                src.Chapters.Add(new EpubChapter { Title = title, Href = href });
                i++;
            }
            if (src.Chapters.Count == 0) throw new InvalidDataException("EPUB 没有可读章节");
            return src;
        }

        private string Rel(string dir, string full)
        {
            return full.StartsWith(dir) ? full.Substring(dir.Length) : full;
        }

        public string Resolve(string href)
        {
            var parts = (_opfDir + href).Split('/');
            var stack = new List<string>();
            foreach (var p in parts)
            {
                if (p == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); }
                else if (p != "." && p.Length > 0) stack.Add(p);
            }
            return string.Join("/", stack);
        }

        public async Task<string> GetChapterHtmlAsync(int index)
        {
            var entry = _zip.GetEntry(Resolve(Chapters[index].Href));
            if (entry == null) return "<html><body>章节缺失</body></html>";
            string html;
            using (var s = entry.Open())
            using (var r = new StreamReader(s, Encoding.UTF8)) html = await r.ReadToEndAsync();

            // 内嵌图片转 data URI
            html = System.Text.RegularExpressions.Regex.Replace(html,
                "(<img[^>]*?src\\s*=\\s*[\"'])([^\"']+)([\"'])",
                m =>
                {
                    var srcVal = m.Groups[2].Value;
                    if (srcVal.StartsWith("data:") || srcVal.StartsWith("http")) return m.Value;
                    try
                    {
                        var imgEntry = _zip.GetEntry(Resolve(NormalizeHref(Chapters[index].Href, srcVal)));
                        if (imgEntry == null) return m.Value;
                        using (var s2 = imgEntry.Open())
                        using (var ms = new MemoryStream())
                        {
                            s2.CopyTo(ms);
                            string mime = MimeOf(imgEntry.Name);
                            return m.Groups[1].Value + "data:" + mime + ";base64," + Convert.ToBase64String(ms.ToArray()) + m.Groups[3].Value;
                        }
                    }
                    catch { return m.Value; }
                });
            return html;
        }

        private string NormalizeHref(string chapterHref, string rel)
        {
            var dir = chapterHref.Contains("/") ? chapterHref.Substring(0, chapterHref.LastIndexOf('/') + 1) : "";
            return dir + rel;
        }

        private static string MimeOf(string name)
        {
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".png") return "image/png";
            if (ext == ".gif") return "image/gif";
            if (ext == ".webp") return "image/webp";
            if (ext == ".svg") return "image/svg+xml";
            return "image/jpeg";
        }

        public void Dispose()
        {
            if (_zip != null) { _zip.Dispose(); _zip = null; }
            if (_fs != null) { _fs.Dispose(); _fs = null; }
        }
    }
}