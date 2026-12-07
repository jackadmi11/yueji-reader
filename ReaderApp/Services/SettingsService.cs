using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace ReaderApp.Services
{
    [DataContract]
    public class AppSettings
    {
        [DataMember] public string Direction { get; set; } = "ltr";   // ltr | rtl
        [DataMember] public bool SwipeEnabled { get; set; } = true;
        [DataMember] public int FontSize { get; set; } = 18;
        [DataMember] public int TextTheme { get; set; } = 0;          // 纸色/夜间/白/绿
        [DataMember] public int ImgTheme { get; set; } = 0;           // 深/黑/纸
    }

    public static class SettingsService
    {
        private static AppSettings _current;

        public static async Task<AppSettings> LoadAsync()
        {
            if (_current != null) return _current;
            try
            {
                var f = await ApplicationData.Current.LocalFolder.TryGetItemAsync("settings.json") as StorageFile;
                if (f != null)
                {
                    using (var s = await f.OpenStreamForReadAsync())
                        _current = new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(s) as AppSettings;
                }
            }
            catch { }
            if (_current == null)
            {
                _current = new AppSettings();
                // 迁移旧版散落在 LocalSettings 的主题偏好
                object v;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue("imgTheme", out v) && v is int)
                    _current.ImgTheme = Math.Max(0, (int)v) % 3;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue("textTheme", out v) && v is int)
                    _current.TextTheme = Math.Max(0, (int)v) % 4;
            }
            return _current;
        }

        public static async Task SaveAsync(AppSettings s)
        {
            _current = s;
            var f = await ApplicationData.Current.LocalFolder.CreateFileAsync("settings.json", CreationCollisionOption.ReplaceExisting);
            using (var st = await f.OpenStreamForWriteAsync())
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(st, s);
        }
    }
}