using System;
using System.Collections.Generic;
using Windows.Storage;

namespace ReaderApp.Services
{
    public static class Trace
    {
        private static StorageFile _file;
        private static StorageFile _log;

        public static void Log(string line)
        {
            string entry = DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + " " + line;
            try
            {
                if (_file == null)
                {
                    _file = ApplicationData.Current.LocalFolder
                        .CreateFileAsync("trace.txt", CreationCollisionOption.OpenIfExists)
                        .AsTask().Result;
                }
                FileIO.AppendLinesAsync(_file, new List<string> { entry }).AsTask().Wait();
            }
            catch { }
            try
            {
                if (_log == null)
                {
                    _log = ApplicationData.Current.LocalFolder
                        .CreateFileAsync("app.log", CreationCollisionOption.OpenIfExists)
                        .AsTask().Result;
                }
                var props = _log.GetBasicPropertiesAsync().AsTask().Result;
                if (props.Size > 512 * 1024)
                {
                    _log = ApplicationData.Current.LocalFolder
                        .CreateFileAsync("app.log", CreationCollisionOption.ReplaceExisting)
                        .AsTask().Result;
                }
                FileIO.AppendLinesAsync(_log, new List<string> { entry }).AsTask().Wait();
            }
            catch { }
        }

        public static string ReadAndClear()
        {
            try
            {
                var f = ApplicationData.Current.LocalFolder.TryGetItemAsync("trace.txt").AsTask().Result as StorageFile;
                if (f == null) return null;
                string text = FileIO.ReadTextAsync(f).AsTask().Result;
                f.DeleteAsync().AsTask().Wait();
                _file = null;
                return text;
            }
            catch { return null; }
        }
    }
}