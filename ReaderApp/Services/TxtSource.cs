using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;

namespace ReaderApp.Services
{
    public sealed class TxtSource
    {
        private string _text;
        public List<EpubChapter> Chapters { get; private set; }
        private List<int> _starts;

        public static async Task<TxtSource> OpenAsync(StorageFile file)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var src = new TxtSource();
            byte[] bytes;
            using (var s = await LibraryService.OpenReadAsync(file))
            using (var ms = new MemoryStream())
            {
                await s.CopyToAsync(ms);
                bytes = ms.ToArray();
            }
            string text;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            else
            {
                try
                {
                    var strict = new UTF8Encoding(false, true);
                    text = strict.GetString(bytes);
                }
                catch
                {
                    text = Encoding.GetEncoding("GB18030").GetString(bytes);
                }
            }
            src._text = text;

            src.Chapters = new List<EpubChapter>();
            src._starts = new List<int>();
            var rx = new Regex(@"(?m)^[ \t]*第[0-9零一二三四五六七八九十百千两]+[章节回卷集部篇].{0,40}$|(?m)^[ \t]*Chapter\s+\d+.{0,40}$", RegexOptions.IgnoreCase);
            var matches = rx.Matches(text);
            if (matches.Count >= 2)
            {
                foreach (Match m in matches)
                {
                    src._starts.Add(m.Index);
                    src.Chapters.Add(new EpubChapter { Title = m.Value.Trim(), Href = src._starts.Count.ToString() });
                }
            }
            else
            {
                const int chunk = 6000;
                int pos = 0, i = 1;
                while (pos < text.Length)
                {
                    int end = Math.Min(pos + chunk, text.Length);
                    if (end < text.Length)
                    {
                        int nl = text.IndexOf('\n', end);
                        if (nl >= 0 && nl - end < 500) end = nl + 1;
                    }
                    src._starts.Add(pos);
                    src.Chapters.Add(new EpubChapter { Title = "分段 " + i, Href = src._starts.Count.ToString() });
                    pos = end;
                    i++;
                }
            }
            if (src.Chapters.Count == 0)
            {
                src._starts.Add(0);
                src.Chapters.Add(new EpubChapter { Title = "全文", Href = "1" });
            }
            return src;
        }

        public string GetChapterHtml(int index)
        {
            int start = _starts[index];
            int end = index + 1 < _starts.Count ? _starts[index + 1] : _text.Length;
            var body = _text.Substring(start, end - start);
            var sb = new StringBuilder();
            sb.Append("<html><head><meta charset='utf-8'></head><body>");
            foreach (var line in body.Split('\n'))
            {
                var t = line.TrimEnd('\r');
                if (t.Trim().Length == 0) continue;
                sb.Append("<p>").Append(System.Net.WebUtility.HtmlEncode(t)).Append("</p>");
            }
            sb.Append("</body></html>");
            return sb.ToString();
        }
    }
}