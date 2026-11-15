using System.IO;
using CenterStage.Core.Native;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class ApplicationNameTests
{
    [Theory]
    [InlineData(@"\\untrusted.invalid\share\app.exe")]
    [InlineData(@"C:\app.exe")]
    [InlineData("../app")]
    [InlineData("*.exe")]
    [InlineData("bad?.exe")]
    [InlineData(".exe")]
    public void ExclusionsAndRules_RejectPathsPatternsAndEmptyExecutableStems(string name)
    {
        Assert.False(ApplicationName.IsValid(name));
        var exclusions = new AppSettings { ExcludedApplications = new() { name } };
        Assert.Contains(exclusions.Validate(), error => error.Contains("executable names"));
        var rules = new AppSettings { PerAppRules = new() { new AppRule { ProcessName = name } } };
        Assert.Contains(rules.Validate(), error => error.Contains("executable name"));
    }

    [Fact]
    public void LimitedNativeQuery_ReadsCurrentExecutableWithoutProcessMemoryAccess()
    {
        var path = NativeMethods.GetProcessImagePath((uint)Environment.ProcessId);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), Path.GetFileName(path), ignoreCase: true);
        Assert.Null(NativeMethods.GetProcessImagePath(0));
        Assert.Null(NativeMethods.GetProcessImagePath(uint.MaxValue));
    }
}
