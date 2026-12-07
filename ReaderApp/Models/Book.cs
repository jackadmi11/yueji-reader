using System;
using System.Runtime.Serialization;

namespace ReaderApp.Models
{
    [DataContract]
    public class Book
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public string Token { get; set; }
        [DataMember] public string Kind { get; set; } // comic | pdf
        [DataMember] public int PageCount { get; set; }
        [DataMember] public int CurrentPage { get; set; }
        [DataMember] public string CoverPath { get; set; }
        [DataMember] public string AddedAt { get; set; }
        [DataMember] public string LastReadAt { get; set; }
        [DataMember] public string Series { get; set; }
        [DataMember] public string Tags { get; set; }
        [DataMember] public string ModeOverride { get; set; } // auto|text|comic
        [DataMember] public string TextLayout { get; set; }   // null/paged=分页 scroll=滚动
        [DataMember] public string Direction { get; set; }      // null=跟随全局 ltr|rtl
        [DataMember] public int FontSizeOverride { get; set; }  // 0=跟随全局
        [DataMember] public int TextThemeOverride { get; set; } // 0=跟随全局，否则索引+1
        [DataMember] public int ImgThemeOverride { get; set; }  // 0=跟随全局，否则索引+1

        public string MetaText
        {
            get
            {
                var parts = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrEmpty(Series)) parts.Add(Series);
                if (!string.IsNullOrEmpty(Tags)) parts.Add(Tags);
                return string.Join(" · ", parts);
            }
        }

        public string ProgressText
        {
            get
            {
                if (PageCount <= 0) return "未开始";
                int pct = (int)Math.Round(100.0 * (CurrentPage + 1) / PageCount);
                return (CurrentPage + 1) + " / " + PageCount + " · " + pct + "%";
            }
        }

        public Uri CoverUri
        {
            get
            {
                if (string.IsNullOrEmpty(CoverPath)) return null;
                return new Uri("ms-appdata:///local/" + CoverPath);
            }
        }

        [IgnoreDataMember]
        public Windows.UI.Xaml.Media.Imaging.BitmapImage CoverImage
        {
            get
            {
                if (string.IsNullOrEmpty(CoverPath)) return null;
                return new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appdata:///local/" + CoverPath))
                {
                    DecodePixelWidth = 240
                };
            }
        }
    }
}