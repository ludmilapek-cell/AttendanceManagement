using System.Xml.Linq;

namespace AttendanceManagement.UnitTests.Architecture;

/// <summary>Reads the solution's project files so layering rules can be asserted from source.</summary>
internal static class RepositoryLayout
{
    public static string RootDirectory { get; } = FindRoot();

    public static string ProjectFile(string projectName) =>
        Path.Combine(RootDirectory, "src", projectName, $"{projectName}.csproj");

    public static XDocument LoadProject(string projectName) => XDocument.Load(ProjectFile(projectName));

    public static IReadOnlyList<string> ProjectReferences(string projectName) =>
        LoadProject(projectName)
            .Descendants("ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension((string)e.Attribute("Include")!.Value.Replace('\\', '/')))
            .Order(StringComparer.Ordinal)
            .ToList();

    public static IReadOnlyList<string> PackageReferences(string projectName) =>
        LoadProject(projectName)
            .Descendants("PackageReference")
            .Select(e => (string)e.Attribute("Include")!)
            .ToList();

    public static IReadOnlyList<string> FrameworkReferences(string projectName) =>
        LoadProject(projectName)
            .Descendants("FrameworkReference")
            .Select(e => (string)e.Attribute("Include")!)
            .ToList();

    public static string? Property(string projectName, string propertyName) =>
        LoadProject(projectName).Descendants(propertyName).Select(e => e.Value.Trim()).FirstOrDefault();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AttendanceManagement.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not locate AttendanceManagement.sln above the test output directory.");
    }
}
