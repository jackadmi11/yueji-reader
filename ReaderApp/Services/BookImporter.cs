using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ReaderApp.Models;
using ReaderApp.Services;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Streams;

namespace ReaderApp.Services
{
    public static class BookImporter
    {
        // 按需把 MOBI/EPUB 的全部插图按文档顺序提取到本地页缓存
        public static async Task<int> ExtractPagesAsync(Book book, StorageFile file)
        {
            List<byte[]> images = null;
            string ext = Path.GetExtension(file.Name).ToLowerInvariant();
            if (ext == ".mobi" || ext == ".azw3" || ext == ".azw" || book.Kind == "mobi")
            {
                var src = await MobiSource.OpenAsync(file);
                images = src.OrderedImages;
            }
            else if (ext == ".epub" || book.Kind == "epub")
            {
                images = new List<byte[]>();
                using (var src = await EpubSource.OpenAsync(file))
                {
                    for (int i = 0; i < src.Chapters.Count; i++)
                    {
                        var html = await src.GetChapterHtmlAsync(i);
                        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "data:image/[a-z+]+;base64,([A-Za-z0-9+/=]+)"))
                            images.Add(Convert.FromBase64String(m.Groups[1].Value));
                    }
                }
            }
            if (images == null || images.Count == 0) return 0;
            var pagesFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync("pages_" + book.Id, CreationCollisionOption.OpenIfExists);
            int pi = 0;
            foreach (var ib in images)
            {
                var pf = await pagesFolder.CreateFileAsync(pi.ToString("D5") + ".img", CreationCollisionOption.ReplaceExisting);
                using (var ps = await pf.OpenAsync(FileAccessMode.ReadWrite))
                    await ps.AsStreamForWrite().WriteAsync(ib, 0, ib.Length);
                pi++;
            }
            return pi;
        }
        public static async Task<Book> ImportAsync(StorageFile file)
        {
            string ext = Path.GetExtension(file.Name).ToLowerInvariant();
            string kind;
            if (ext == ".cbz" || ext == ".zip") kind = "comic";
            else if (ext == ".pdf") kind = "pdf";
            else if (ext == ".epub") kind = "epub";
            else if (ext == ".txt") kind = "txt";
            else if (ext == ".mobi" || ext == ".azw3" || ext == ".azw") kind = "mobi";
            else throw new NotSupportedException("暂不支持的格式：" + ext);

            var book = new Book
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = Path.GetFileNameWithoutExtension(file.Name),
                Token = StorageApplicationPermissions.FutureAccessList.Add(file),
                Kind = kind,
                CurrentPage = 0,
                AddedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            };

            var covers = await LibraryService.CoversFolderAsync();
            var coverFile = await covers.CreateFileAsync(book.Id + ".jpg", CreationCollisionOption.ReplaceExisting);

            if (kind == "comic")
            {
                using (var src = await ComicSource.OpenAsync(file))
                {
                    book.PageCount = src.Pages.Count;
                    if (book.PageCount == 0) throw new InvalidDataException("压缩包内没有图片");
                    string kind0 = src.PageKind(0);
                    using (var pageStream = src.OpenPage(0))
                    {
                        if (kind0 == "webp")
                        {
                            var webpCover = await covers.CreateFileAsync(book.Id + ".webp", CreationCollisionOption.ReplaceExisting);
                            using (var outStream = await webpCover.OpenAsync(FileAccessMode.ReadWrite))
                            {
                                await pageStream.CopyToAsync(outStream.AsStreamForWrite());
                            }
                            book.CoverPath = "covers/" + webpCover.Name;
                        }
                        else
                        {
                            using (var outStream = await coverFile.OpenAsync(FileAccessMode.ReadWrite))
                            {
                                await pageStream.CopyToAsync(outStream.AsStreamForWrite());
                            }
                        }
                    }
                }
            }
            else if (kind == "pdf")
            {
                var doc = await PdfDocument.LoadFromFileAsync(file);
                book.PageCount = (int)doc.PageCount;
                if (book.PageCount == 0) throw new InvalidDataException("PDF 没有页面");
                using (var page = doc.GetPage(0))
                using (var outStream = await coverFile.OpenAsync(FileAccessMode.ReadWrite))
                {
                    var opts = new PdfPageRenderOptions { DestinationWidth = 300 };
                    await page.RenderToStreamAsync(outStream, opts);
                }
            }
            else if (kind == "epub")
            {
                using (var src = await EpubSource.OpenAsync(file))
                {
                    book.PageCount = src.Chapters.Count;
                    if (!string.IsNullOrEmpty(src.Title)) book.Title = src.Title;
                    var firstHtml = await src.GetChapterHtmlAsync(0);
                    var m = System.Text.RegularExpressions.Regex.Match(firstHtml, "<img[^>]*src=\"data:(image/[a-z+]+);base64,([^\"]+)\"");
                    if (m.Success)
                    {
                        var mime = m.Groups[1].Value;
                        var ext2 = mime == "image/png" ? ".png" : (mime == "image/webp" ? ".webp" : ".jpg");
                        var cf = await covers.CreateFileAsync(book.Id + ext2, CreationCollisionOption.ReplaceExisting);
                        using (var outStream = await cf.OpenAsync(FileAccessMode.ReadWrite))
                        {
                            var bytes = Convert.FromBase64String(m.Groups[2].Value);
                            await outStream.AsStreamForWrite().WriteAsync(bytes, 0, bytes.Length);
                        }
                        book.CoverPath = "covers/" + cf.Name;
                    }
                }
            }
            else if (kind == "mobi")
            {
                var ms2 = await MobiSource.OpenAsync(file);
                if (!string.IsNullOrEmpty(ms2.Title)) book.Title = ms2.Title;
                if (ms2.IsImageBook())
                {
                    // 纯图片书：走漫画管线，按文档顺序存图
                    book.Kind = "comicimg";
                    book.PageCount = ms2.OrderedImages.Count;
                    var pagesFolder = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync("pages_" + book.Id, Windows.Storage.CreationCollisionOption.OpenIfExists);
                    int pi = 0;
                    foreach (var ib in ms2.OrderedImages)
                    {
                        var pf = await pagesFolder.CreateFileAsync(pi.ToString("D5") + ".img", Windows.Storage.CreationCollisionOption.ReplaceExisting);
                        using (var ps = await pf.OpenAsync(FileAccessMode.ReadWrite))
                            await ps.AsStreamForWrite().WriteAsync(ib, 0, ib.Length);
                        pi++;
                    }
                    if (ms2.OrderedImages.Count > 0)
                    {
                        using (var outStream = await coverFile.OpenAsync(FileAccessMode.ReadWrite))
                            await outStream.AsStreamForWrite().WriteAsync(ms2.OrderedImages[0], 0, ms2.OrderedImages[0].Length);
                    }
                }
                else
                {
                    book.PageCount = ms2.Chapters.Count;
                    var img = ms2.FirstImageBytes();
                    if (img != null)
                    {
                        using (var outStream = await coverFile.OpenAsync(FileAccessMode.ReadWrite))
                            await outStream.AsStreamForWrite().WriteAsync(img, 0, img.Length);
                    }
                }
            }
            else // txt
            {
                var src = await TxtSource.OpenAsync(file);
                book.PageCount = src.Chapters.Count;
            }

            if (string.IsNullOrEmpty(book.CoverPath)) book.CoverPath = "covers/" + coverFile.Name;
            return book;
        }
    }
}