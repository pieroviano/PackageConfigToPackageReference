using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PackageConfigToPackageReference;

/// <summary>Outcome for one project: either a result or an error message.</summary>
public sealed record ProjectOutcome(string ProjectPath, ConversionResult? Result, string? Error);

/// <param name="Projects">Only the projects that had a packages.config.</param>
/// <param name="PackagesFolderDeleted">True if the packages folder existed and was deleted.</param>
/// <param name="PackagesFolderIssues">Why the packages folder was kept; empty if it was deleted or did not exist.</param>
public sealed record SolutionConversionResult(
    IReadOnlyList<ProjectOutcome> Projects,
    bool PackagesFolderDeleted,
    IReadOnlyList<string> PackagesFolderIssues);

/// <summary>Converts every C# project of a solution, then deletes the solution's packages folder.</summary>
public static partial class SolutionConverter
{
    public static bool IsSolution(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".sln" or ".slnx";

    public static SolutionConversionResult Convert(string solutionPath)
    {
        solutionPath = Path.GetFullPath(solutionPath);
        if (!IsSolution(solutionPath))
            throw new ArgumentException($"Not a .sln or .slnx file: {solutionPath}", nameof(solutionPath));
        if (!File.Exists(solutionPath))
            throw new FileNotFoundException($"Solution file not found: {solutionPath}", solutionPath);

        var projects = ReadProjects(solutionPath);
        var outcomes = projects
            .Where(p => IsCSharpProject(p) && File.Exists(p) && File.Exists(ConfigPathOf(p)))
            .GroupBy(ConfigPathOf, StringComparer.OrdinalIgnoreCase)
            .ToList()
            .SelectMany(group => ConvertFolder(group.Key, group))
            .ToList();

        var packagesFolder = Path.Combine(Path.GetDirectoryName(solutionPath)!, "packages");
        if (!Directory.Exists(packagesFolder))
            return new SolutionConversionResult(outcomes, false, []);

        var issues = projects.Select(FindPackagesFolderUse).OfType<string>()
            .Concat(FindForeignContent(packagesFolder))
            .ToList();
        if (issues.Count == 0)
        {
            try
            {
                Directory.Delete(packagesFolder, recursive: true);
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                issues.Add($"deletion failed: {ex.Message}");
            }
        }
        return new SolutionConversionResult(outcomes, issues.Count == 0, issues);
    }

    /// <summary>Failures caused by the files being processed rather than by a bug.</summary>
    internal static bool IsExpected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or XmlException;

    /// <summary>Projects in one folder share its packages.config, so it is deleted only after the last one.</summary>
    private static List<ProjectOutcome> ConvertFolder(string configPath, IEnumerable<string> projects)
    {
        var outcomes = new List<ProjectOutcome>();
        foreach (var project in projects)
        {
            try
            {
                outcomes.Add(new ProjectOutcome(project, PackagesConfigConverter.Convert(project, deleteConfig: false), null));
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                outcomes.Add(new ProjectOutcome(project, null, ex.Message));
            }
        }

        if (outcomes.All(o => o.Error is null))
        {
            try
            {
                File.Delete(configPath);
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                outcomes[^1] = outcomes[^1] with { Error = $"Project converted, but packages.config was not deleted: {ex.Message}" };
            }
        }
        return outcomes;
    }

    private static List<string> ReadProjects(string solutionPath)
    {
        IEnumerable<string> paths;
        if (Path.GetExtension(solutionPath).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            paths = XDocument.Load(solutionPath).Descendants()
                .Where(e => e.Name.LocalName == "Project")
                .Select(e => (string?)e.Attribute("Path"))
                .OfType<string>();
        }
        else
        {
            paths = File.ReadLines(solutionPath)
                .Select(line => ProjectLineRegex().Match(line))
                .Where(m => m.Success && !m.Groups["type"].Value.Equals(
                    "2150E333-8FDC-42A3-9474-1A3956D46DE8", StringComparison.OrdinalIgnoreCase)) // solution folder
                .Select(m => m.Groups["path"].Value);
        }

        var directory = Path.GetDirectoryName(solutionPath)!;
        return paths
            .Select(p => Path.GetFullPath(Path.Combine(directory, p.Replace('\\', Path.DirectorySeparatorChar))))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsCSharpProject(string path) =>
        Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase);

    // Web site projects are listed as a folder instead of a file.
    private static string ConfigPathOf(string project) => Path.Combine(
        Directory.Exists(project) ? project : Path.GetDirectoryName(project)!,
        PackagesConfigConverter.PackagesConfigFileName);

    private static string? FindPackagesFolderUse(string project)
    {
        if (File.Exists(ConfigPathOf(project)))
            return $"{project} still uses packages.config.";
        if (Directory.Exists(project))
            return null;
        if (!File.Exists(project))
            return $"{project} was not found, so it could not be checked.";
        try
        {
            return PackagesConfigConverter.UsesPackagesFolder(project)
                ? $"{project} still contains paths into a packages folder."
                : null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return $"{project} could not be checked: {ex.Message}";
        }
    }

    /// <summary>A folder named "packages" may also hold sources, so anything not created by NuGet blocks the deletion.</summary>
    private static IEnumerable<string> FindForeignContent(string packagesFolder) =>
        Directory.EnumerateFileSystemEntries(packagesFolder)
            .Where(entry => Directory.Exists(entry)
                ? !VersionedFolderRegex().IsMatch(Path.GetFileName(entry)) &&
                  !Directory.EnumerateFiles(entry, "*.nupkg").Any()
                : !Path.GetFileName(entry).Equals("repositories.config", StringComparison.OrdinalIgnoreCase))
            .Select(entry => $"{entry} does not look like a NuGet package.");

    [GeneratedRegex("""^\s*Project\("\{(?<type>[^}]*)\}"\)\s*=\s*"[^"]*"\s*,\s*"(?<path>[^"]+)"\s*,""")]
    private static partial Regex ProjectLineRegex();

    [GeneratedRegex(@"^.+\.\d+\.\d+(\.\d+){0,2}(-[0-9A-Za-z.-]+)?$")]
    private static partial Regex VersionedFolderRegex();
}
