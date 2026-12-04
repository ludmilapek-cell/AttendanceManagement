namespace AttendanceManagement.UnitTests.Architecture;

/// <summary>
/// The banned-API analyzer turns any read of the system clock into a build error in Domain, Application and
/// Infrastructure (punch times must come only from the external time API). This test stops the list from
/// being weakened by accident.
/// </summary>
public class BannedSymbolsTests
{
    [Theory]
    [InlineData("P:System.DateTime.Now")]
    [InlineData("P:System.DateTime.UtcNow")]
    [InlineData("P:System.DateTime.Today")]
    [InlineData("P:System.DateTimeOffset.Now")]
    [InlineData("P:System.DateTimeOffset.UtcNow")]
    [InlineData("P:System.TimeProvider.System")]
    public void System_clock_symbol_is_banned(string symbolId)
    {
        var bannedIds = File.ReadAllLines(Path.Combine(RepositoryLayout.RootDirectory, "BannedSymbols.txt"))
            .Select(line => line.Split(';', 2)[0].Trim())
            .Where(id => id.Length > 0 && !id.StartsWith("//", StringComparison.Ordinal));

        Assert.Contains(symbolId, bannedIds);
    }
}
