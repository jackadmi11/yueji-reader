using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace ReaderApp.Services
{
    [DataContract]
    public class StatsData
    {
        [DataMember] public Dictionary<string, int> PerDaySeconds { get; set; } = new Dictionary<string, int>();
        [DataMember] public int DailyGoalMinutes { get; set; } = 30;
    }

    [DataContract]
    public class Bookmark
    {
        [DataMember] public string BookId { get; set; }
        [DataMember] public int Page { get; set; }
        [DataMember] public string Label { get; set; }
        [DataMember] public string CreatedAt { get; set; }
        [DataMember] public string Note { get; set; }

        public string DisplayLabel
        {
            get
            {
                if (string.IsNullOrEmpty(Note)) return Label;
                var n = Note.Length > 24 ? Note.Substring(0, 24) + "…" : Note;
                return Label + "（注：" + n + "）";
            }
        }
    }

    public static class StatsService
    {
        private static StatsData _data;
        private static DateTime _lastTick = DateTime.MinValue;
        private static readonly System.Threading.SemaphoreSlim Gate = new System.Threading.SemaphoreSlim(1, 1);

        public static async Task<StatsData> LoadAsync()
        {
            if (_data != null) return _data;
            try
            {
                var f = await ApplicationData.Current.LocalFolder.TryGetItemAsync("stats.json") as StorageFile;
                if (f != null)
                {
                    using (var s = await f.OpenStreamForReadAsync())
                    {
                        var ser = new DataContractJsonSerializer(typeof(StatsData));
                        _data = ser.ReadObject(s) as StatsData;
                    }
                }
            }
            catch { }
            if (_data == null) _data = new StatsData();
            if (_data.PerDaySeconds == null) _data.PerDaySeconds = new Dictionary<string, int>();
            return _data;
        }

        public static async Task SaveAsync()
        {
            if (_data == null) return;
            await Gate.WaitAsync();
            try
            {
                var f = await ApplicationData.Current.LocalFolder.CreateFileAsync("stats.json", CreationCollisionOption.ReplaceExisting);
                using (var s = await f.OpenStreamForWriteAsync())
                {
                    var ser = new DataContractJsonSerializer(typeof(StatsData));
                    ser.WriteObject(s, _data);
                }
            }
            finally { Gate.Release(); }
        }

        public static void StartSession()
        {
            _lastTick = DateTime.Now;
        }

        public static async Task EndSessionAsync()
        {
            if (_lastTick == DateTime.MinValue) return;
            var now = DateTime.Now;
            int secs = (int)(now - _lastTick).TotalSeconds;
            _lastTick = DateTime.MinValue;
            if (secs <= 0) return;
            if (secs > 3600) secs = 3600;
            var data = await LoadAsync();
            string key = now.ToString("yyyy-MM-dd");
            int cur;
            data.PerDaySeconds.TryGetValue(key, out cur);
            data.PerDaySeconds[key] = cur + secs;
            await SaveAsync();
        }

        public static async Task<List<Bookmark>> LoadBookmarksAsync()
        {
            try
            {
                var f = await ApplicationData.Current.LocalFolder.TryGetItemAsync("bookmarks.json") as StorageFile;
                if (f != null)
                {
                    using (var s = await f.OpenStreamForReadAsync())
                    {
                        var ser = new DataContractJsonSerializer(typeof(List<Bookmark>));
                        return ser.ReadObject(s) as List<Bookmark> ?? new List<Bookmark>();
                    }
                }
            }
            catch { }
            return new List<Bookmark>();
        }

        public static async Task SaveBookmarksAsync(List<Bookmark> list)
        {
            await Gate.WaitAsync();
            try
            {
                var f = await ApplicationData.Current.LocalFolder.CreateFileAsync("bookmarks.json", CreationCollisionOption.ReplaceExisting);
                using (var s = await f.OpenStreamForWriteAsync())
                {
                    var ser = new DataContractJsonSerializer(typeof(List<Bookmark>));
                    ser.WriteObject(s, list);
                }
            }
            finally { Gate.Release(); }
        }
    }
}