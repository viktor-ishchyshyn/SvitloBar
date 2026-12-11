using SvitloBar.Services;

namespace SvitloBar.Tests.Services;

public sealed class AutostartServiceTests
{
    [Fact]
    public void FormatCommandLine_QuotesPathAndAvoidsDoubleQuoting()
    {
        string formatted = AutostartService.FormatCommandLine(@"C:\Program Files\SvitloBar\SvitloBar.exe");
        Assert.Equal("\"C:\\Program Files\\SvitloBar\\SvitloBar.exe\"", formatted);

        string alreadyQuoted = AutostartService.FormatCommandLine("\"C:\\Program Files\\SvitloBar\\SvitloBar.exe\"");
        Assert.Equal("\"C:\\Program Files\\SvitloBar\\SvitloBar.exe\"", alreadyQuoted);
    }

    [Fact]
    public void ExtractAndMatchExecutablePath_HandlesQuotedUnquotedAndArguments()
    {
        const string exePath = @"C:\Users\Viktor\AppData\Local\SvitloBar\SvitloBar.exe";

        Assert.Equal(exePath, AutostartService.ExtractExecutablePath($"\"{exePath}\" --minimized"));
        Assert.Equal(@"C:\Apps\SvitloBar.exe", AutostartService.ExtractExecutablePath(@"C:\Apps\SvitloBar.exe --tray"));

        Assert.True(AutostartService.MatchesExecutablePath($"\"{exePath}\"", exePath.ToLowerInvariant()));
        Assert.True(AutostartService.MatchesExecutablePath($"\"{exePath}\" --minimized", exePath));
        Assert.False(AutostartService.MatchesExecutablePath("\"C:\\Other\\SvitloBar.exe\"", exePath));
        Assert.False(AutostartService.MatchesExecutablePath(null, exePath));
    }

    [Fact]
    public void SetEnabledAndIsEnabled_RoundTripsAgainstRegistryStore()
    {
        const string exePath = @"C:\Tools\Svitlo Bar\SvitloBar.exe";
        var store = new InMemoryRegistryRunStore();
        var service = new AutostartService(store, () => exePath);

        Assert.False(service.IsEnabled());

        service.SetEnabled(true);
        Assert.True(service.IsEnabled());
        Assert.Equal($"\"{exePath}\"", store.GetValue(AutostartService.ValueName));

        // Different executable path in registry should report disabled for this binary.
        var otherLocationService = new AutostartService(store, () => @"D:\Moved\SvitloBar.exe");
        Assert.False(otherLocationService.IsEnabled());

        service.SetEnabled(false);
        Assert.False(service.IsEnabled());
        Assert.Null(store.GetValue(AutostartService.ValueName));
    }

    private sealed class InMemoryRegistryRunStore : IRegistryRunStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public string? GetValue(string valueName) =>
            _values.TryGetValue(valueName, out var value) ? value : null;

        public void SetValue(string valueName, string value) => _values[valueName] = value;

        public void DeleteValue(string valueName) => _values.Remove(valueName);
    }
}
