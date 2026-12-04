namespace AttendanceManagement.UnitTests.Architecture;

/// <summary>
/// Guards the layered structure from docs/plans/2026-12-04-system-design.md (section 1, D1):
/// dependencies point inward only, and the inner layers stay free of EF Core, ASP.NET Core and SQL Server.
/// </summary>
public class LayerDependencyTests
{
    private const string Domain = "AttendanceManagement.Domain";
    private const string Application = "AttendanceManagement.Application";
    private const string Infrastructure = "AttendanceManagement.Infrastructure";
    private const string Api = "AttendanceManagement.Api";

    public static TheoryData<string, string[]> AllowedProjectReferences => new()
    {
        { Domain, [] },
        { Application, [Domain] },
        { Infrastructure, [Application, Domain] },
        { Api, [Application, Infrastructure] },
    };

    [Theory]
    [MemberData(nameof(AllowedProjectReferences))]
    public void Project_references_only_point_inward(string project, string[] allowed)
    {
        var actual = RepositoryLayout.ProjectReferences(project);

        var disallowed = actual.Except(allowed).ToList();

        Assert.True(disallowed.Count == 0,
            $"{project} must not reference {string.Join(", ", disallowed)}. Allowed: [{string.Join(", ", allowed)}].");
    }

    [Fact]
    public void Domain_has_no_package_or_framework_dependencies()
    {
        Assert.Empty(RepositoryLayout.PackageReferences(Domain));
        Assert.Empty(RepositoryLayout.FrameworkReferences(Domain));
    }

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application)]
    public void Inner_layers_do_not_depend_on_persistence_or_web_frameworks(string project)
    {
        string[] forbiddenPrefixes =
        [
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.Data.SqlClient",
            "System.Data.SqlClient",
            "Microsoft.Extensions.Http",
        ];

        var offending = RepositoryLayout.PackageReferences(project)
            .Concat(RepositoryLayout.FrameworkReferences(project))
            .Where(p => forbiddenPrefixes.Any(f => p.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        Assert.True(offending.Count == 0, $"{project} must not depend on {string.Join(", ", offending)}.");
    }

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application)]
    [InlineData(Infrastructure)]
    public void Layers_below_the_Api_ban_the_system_clock(string project)
    {
        Assert.Equal("true", RepositoryLayout.Property(project, "BanSystemClock"));
    }
}
