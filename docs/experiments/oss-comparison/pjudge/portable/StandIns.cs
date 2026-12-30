using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

// Test substitutes only. No WinRT, file resize or UI settings access.
namespace ImageResizer.Helpers
{
    internal static class ResourceLoaderInstance
    {
        private static readonly Dictionary<string, string> Messages = XDocument
            .Load(System.IO.Path.Combine(AppContext.BaseDirectory, "Resources.resw"))
            .Root.Elements("data").ToDictionary(x => (string)x.Attribute("name"), x => (string)x.Element("value"));

        public static string GetString(string name) => Messages[name];
    }
}

namespace ImageResizer.Properties
{
    public sealed class Settings
    {
        public bool ShrinkOnly => throw new NotSupportedException();
        public bool Replace => throw new NotSupportedException();
        public bool IgnoreOrientation => throw new NotSupportedException();
        public bool RemoveMetadata => throw new NotSupportedException();
        public bool KeepDateModified => throw new NotSupportedException();
        public int JpegQualityLevel => throw new NotSupportedException();
        public int PngInterlaceOption => throw new NotSupportedException();
        public int TiffCompressOption => throw new NotSupportedException();
        public string FileName => throw new NotSupportedException();
        public int SelectedSizeIndex => throw new NotSupportedException();
        public IReadOnlyList<SizeStub> Sizes => throw new NotSupportedException();
        public SizeStub CustomSize => throw new NotSupportedException();
    }
    public sealed class SizeStub
    {
        public double Width => throw new NotSupportedException();
        public double Height => throw new NotSupportedException();
        public string Name => throw new NotSupportedException();
        public int Unit => throw new NotSupportedException();
        public int Fit => throw new NotSupportedException();
    }
}
