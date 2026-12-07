using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;

namespace ReaderApp.Services
{
    public sealed class ComicSource : IDisposable
    {
        private static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp" };
        private Stream _fileStream;
        private ZipArchive _zip;

        public List<string> Pages { get; private set; }

        private ComicSource() { }

        public static async Task<ComicSource> OpenAsync(StorageFile file)
        {
            var src = new ComicSource();
            src._fileStream = await LibraryService.OpenReadAsync(file);
            src._zip = new ZipArchive(src._fileStream, ZipArchiveMode.Read);
            var list = new List<string>();
            foreach (var e in src._zip.Entries)
            {
                if (e.Length <= 0 || e.FullName.EndsWith("/")) continue;
                string ext = Path.GetExtension(e.Name).ToLowerInvariant();
                bool ok = ImageExts.Contains(ext);
                if (!ok)
                {
                    var head = new byte[12];
                    int n = 0;
                    using (var s = e.Open())
                    {
                        int r;
                        while (n < 12 && (r = s.Read(head, n, 12 - n)) > 0) n += r;
                    }
                    ok = Sniff(head, n) != null;
                }
                if (ok) list.Add(e.FullName);
            }
            src.Pages = list.OrderBy(n => n, NaturalStringComparer.Instance).ToList();
            return src;
        }

        // 返回 "webp"/"jpg"/"png"/"gif"/"bmp" 或 null
        public static string Sniff(byte[] h, int n)
        {
            if (n >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F'
                && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return "webp";
            if (n >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return "jpg";
            if (n >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return "png";
            if (n >= 6 && h[0] == 'G' && h[1] == 'I' && h[2] == 'F' && h[3] == '8') return "gif";
            if (n >= 2 && h[0] == 'B' && h[1] == 'M') return "bmp";
            return null;
        }

        public string PageKind(int index)
        {
            var entry = _zip.GetEntry(Pages[index]);
            string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (ext == ".webp") return "webp";
            if (ImageExts.Contains(ext)) return ext.TrimStart('.');
            var head = new byte[12];
            int n = 0;
            using (var s = entry.Open())
            {
                int r;
                while (n < 12 && (r = s.Read(head, n, 12 - n)) > 0) n += r;
            }
            return Sniff(head, n) ?? "jpg";
        }

        public Stream OpenPage(int index)
        {
            var entry = _zip.GetEntry(Pages[index]);
            return entry.Open();
        }

        public void Dispose()
        {
            if (_zip != null) { _zip.Dispose(); _zip = null; }
            if (_fileStream != null) { _fileStream.Dispose(); _fileStream = null; }
        }
    }
}