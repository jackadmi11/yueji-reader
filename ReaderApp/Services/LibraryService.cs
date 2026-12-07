using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using ReaderApp.Models;
using Windows.Storage;
using Windows.Storage.AccessCache;

namespace ReaderApp.Services
{
    public static class LibraryService
    {
        private const string FileName = "library.json";
        private static readonly System.Threading.SemaphoreSlim Gate = new System.Threading.SemaphoreSlim(1, 1);

        public static async Task<Stream> OpenReadAsync(StorageFile file)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return await file.OpenStreamForReadAsync();
                }
                catch (IOException)
                {
                    if (attempt >= 4) throw;
                    await Task.Delay(120);
                }
            }
        }

        public static async Task<List<Book>> LoadAsync()
        {
            await Gate.WaitAsync();
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                var file = await folder.TryGetItemAsync(FileName) as StorageFile;
                if (file == null) return new List<Book>();
                using (var stream = await file.OpenStreamForReadAsync())
                {
                    var ser = new DataContractJsonSerializer(typeof(List<Book>));
                    var list = ser.ReadObject(stream) as List<Book>;
                    return list ?? new List<Book>();
                }
            }
            catch
            {
                return new List<Book>();
            }
            finally
            {
                Gate.Release();
            }
        }

        public static async Task SaveAsync(List<Book> books)
        {
            await Gate.WaitAsync();
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                var file = await folder.CreateFileAsync(FileName, CreationCollisionOption.ReplaceExisting);
                using (var stream = await file.OpenStreamForWriteAsync())
                {
                    var ser = new DataContractJsonSerializer(typeof(List<Book>));
                    ser.WriteObject(stream, books);
                }
            }
            finally
            {
                Gate.Release();
            }
        }

        public static Book Find(List<Book> books, string id)
        {
            return books.FirstOrDefault(b => b.Id == id);
        }

        public static async Task<StorageFile> ResolveFileAsync(Book book)
        {
            return await StorageApplicationPermissions.FutureAccessList.GetFileAsync(book.Token);
        }

        public static async Task<StorageFolder> CoversFolderAsync()
        {
            return await ApplicationData.Current.LocalFolder.CreateFolderAsync("covers", CreationCollisionOption.OpenIfExists);
        }
    }
}