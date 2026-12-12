using System.Diagnostics;
using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace Emberglass.Tests.Network;

internal static class StockFixtureProcess
{
    internal const string Role = "EMBERGLASS_TEST_STOCK_ROLE";

    // The normal network test host may already have generated a ProjectM.Shared stub.
    // Run the author against the projected stock types in a new host.
    internal static bool RunInServer(string method)
    {
        if (Environment.GetEnvironmentVariable(Role) == "server") return false;
        var results = Path.Combine(AppContext.BaseDirectory, "stock-fixture", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(results);
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        start.ArgumentList.Add("vstest");
        start.ArgumentList.Add(typeof(StockFixtureProcess).Assembly.Location);
        start.ArgumentList.Add("--Tests:" + method);
        start.ArgumentList.Add("--ResultsDirectory:" + results);
        start.ArgumentList.Add("--Logger:trx;LogFileName=result.trx");
        start.Environment[Role] = "server";
        using var process = Process.Start(start)!;
        if (!process.WaitForExit(90000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(method);
        }
        Assert.Equal(0, process.ExitCode);
        var xml = XDocument.Load(Path.Combine(results, "result.trx"));
        var tests = xml.Descendants().Where(e => e.Name.LocalName == "UnitTestResult").ToList();
        Assert.NotEmpty(tests);
        Assert.All(tests, e =>
        {
            Assert.Contains(method, (string?)e.Attribute("testName"));
            Assert.Equal("Passed", (string?)e.Attribute("outcome"));
        });
        return true;
    }
}
