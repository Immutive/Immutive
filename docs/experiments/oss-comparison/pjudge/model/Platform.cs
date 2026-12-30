// Linux-only seams. No implementation of settings, JSON, provider loading, or storage.
namespace Windows.Foundation
{
    public delegate void TypedEventHandler<in TSender, in TResult>(TSender sender, TResult args);
}

namespace Windows.UI
{
    public struct Color
    {
        public byte A, R, G, B;
    }
}

namespace Windows.Graphics
{
    public readonly record struct RectInt32(int X, int Y, int Width, int Height);
}

namespace ManagedCommon
{
    internal static class Logger
    {
        public static void LogDebug(string message, params object[] values) { }
        public static void LogError(string message, params object[] values) { }
    }
}

namespace Microsoft.CmdPal.UI.ViewModels.Settings
{
    internal static class Helper
    {
        public static string GetKeyName(uint key) => throw new PlatformNotSupportedException();
        public static uint GetKeyValue(string key) => throw new PlatformNotSupportedException();
    }
}

namespace Microsoft.CmdPal.UI.ViewModels
{
    // These tests never invoke provider connection code.
    public sealed class CommandProviderWrapper
    {
        public string ProviderId => throw new PlatformNotSupportedException();
        public string DisplayName => throw new PlatformNotSupportedException();
        public object? Extension => throw new PlatformNotSupportedException();
        public TopLevelViewModel[] FallbackItems => throw new PlatformNotSupportedException();
    }

    public sealed class TopLevelViewModel
    {
        public string Id => throw new PlatformNotSupportedException();
    }
}
