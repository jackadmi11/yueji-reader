using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;

namespace ReaderApp.Services
{
    public static class WebPHelper
    {
        public static bool IsWebP(string name)
        {
            return Path.GetExtension(name).ToLowerInvariant() == ".webp";
        }

        public static async Task<BitmapImage> DecodeAsync(Stream input, int maxWidth = 0)
        {
            byte[] data;
            using (var ms = new MemoryStream())
            {
                await input.CopyToAsync(ms);
                data = ms.ToArray();
            }

            var decoder = new Universal.WebP.WebPDecoder();
            var size = await decoder.GetSizeAsync(data);
            int w = (int)size.Width, h = (int)size.Height;
            if (w <= 0 || h <= 0) throw new InvalidDataException("WebP 头无效");

            var buffer = await decoder.DecodeBgraAsync(data);
            byte[] src = buffer.ToArray();

            int ow = w, oh = h;
            byte[] pixels = src;
            if (maxWidth > 0 && w > maxWidth)
            {
                ow = maxWidth;
                oh = Math.Max(1, (int)((long)h * ow / w));
                pixels = DownscaleBgra(src, w, h, ow, oh);
            }

            var ras = new InMemoryRandomAccessStream();
            var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.BmpEncoderId, ras);
            enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                (uint)ow, (uint)oh, 96, 96, pixels);
            await enc.FlushAsync();
            ras.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ras);
            return bmp;
        }

        // 盒式降采样（每轴最多取4个样本，控制大图耗时）
        private static byte[] DownscaleBgra(byte[] src, int w, int h, int sw, int sh)
        {
            var dst = new byte[sw * sh * 4];
            for (int y = 0; y < sh; y++)
            {
                int sy0 = y * h / sh;
                int sy1 = Math.Max(sy0 + 1, (y + 1) * h / sh);
                int stepY = Math.Max(1, (sy1 - sy0) / 4);
                for (int x = 0; x < sw; x++)
                {
                    int sx0 = x * w / sw;
                    int sx1 = Math.Max(sx0 + 1, (x + 1) * w / sw);
                    int stepX = Math.Max(1, (sx1 - sx0) / 4);
                    int r = 0, g = 0, b = 0, a = 0, n = 0;
                    for (int sy = sy0; sy < sy1; sy += stepY)
                    {
                        for (int sx = sx0; sx < sx1; sx += stepX)
                        {
                            int i = (sy * w + sx) * 4;
                            b += src[i]; g += src[i + 1]; r += src[i + 2]; a += src[i + 3];
                            n++;
                        }
                    }
                    int o = (y * sw + x) * 4;
                    dst[o] = (byte)(b / n);
                    dst[o + 1] = (byte)(g / n);
                    dst[o + 2] = (byte)(r / n);
                    dst[o + 3] = (byte)(a / n);
                }
            }
            return dst;
        }
    }
}