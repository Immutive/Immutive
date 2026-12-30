using System.Text.Json.Serialization;

namespace Windows.Foundation
{
    public delegate void TypedEventHandler<in T, in U>(T sender, U value);
}
namespace ManagedCommon
{
    public static class Logger
    {
        public static void LogDebug(string text, params object[] values) { }
        public static void LogError(string text, params object[] values) { }
    }
}
namespace Microsoft.CmdPal.Common.Services
{
    public interface IApplicationInfoService { string ConfigDirectory { get; } }
    public record Local(string ConfigDirectory) : IApplicationInfoService;
}
namespace Microsoft.CmdPal.UI.ViewModels.Settings { }
namespace Microsoft.CmdPal.UI.ViewModels
{
    // Deliberately small replacement for the Windows model and its converters.
    public record SettingsModel
    {
        public TimeSpan AutoGoHomeInterval { get; init; } = TimeSpan.FromSeconds(6);
        public int[] Values { get; init; } = [4, 7];
        public int Revision { get; init; }
        [JsonIgnore] public string? Ephemeral { get; init; }
        public SettingsModel NormalizePinnedCommands() => this;
    }

    [JsonSerializable(typeof(bool))]
    [JsonSerializable(typeof(SettingsModel))]
    internal partial class JsonSerializationContext : JsonSerializerContext { }
}
