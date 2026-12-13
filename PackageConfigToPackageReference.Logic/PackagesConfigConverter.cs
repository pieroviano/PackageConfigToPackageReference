using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PackageConfigToPackageReference;

public sealed record ConversionResult(
    bool Converted,
    IReadOnlyList<string> RemovedReferences,
    IReadOnlyList<string> AddedPackages,
    IReadOnlyList<string> Warnings);

/// <summary>Replaces the packages.config of a project with PackageReference items.</summary>
public static partial class PackagesConfigConverter
{
    internal const string PackagesConfigFileName = "packages.config";
    private const string EnsureImportsTargetName = "EnsureNuGetPackageBuildImports";

    private sealed record Package(string Id, string Version, bool IsDevelopmentDependency, string? AllowedVersions);

    /// <summary>
    /// Converts the project in place and deletes its packages.config.
    /// Nothing is written unless both files were read and processed successfully.
    /// </summary>
    public static ConversionResult Convert(string projectPath) => Convert(projectPath, deleteConfig: true);

    /// <param name="projectPath">The project to convert.</param>
    /// <param name="deleteConfig">False when other projects in the same folder still need the file.</param>
    internal static ConversionResult Convert(string projectPath, bool deleteConfig)
    {
        projectPath = Path.GetFullPath(projectPath);
        if (!string.Equals(Path.GetExtension(projectPath), ".csproj", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Not a .csproj file: {projectPath}", nameof(projectPath));
        if (!File.Exists(projectPath))
            throw new FileNotFoundException($"Project file not found: {projectPath}", projectPath);

        var configPath = Path.Combine(Path.GetDirectoryName(projectPath)!, PackagesConfigFileName);
        if (!File.Exists(configPath))
            return new ConversionResult(false, [], [], []);

        var packages = ReadPackages(configPath);
        var originalBytes = File.ReadAllBytes(projectPath);
        var project = Load(originalBytes);
        var root = project.Root!;
        if (root.Name.LocalName != "Project")
            throw new InvalidDataException($"Not an MSBuild project: {projectPath}");

        var warnings = new List<string>();

        var references = Elements(root, "Reference").Where(r => IsPackageReferenceItem(r, packages)).ToList();
        var removedReferences = references.Select(r => (string?)r.Attribute("Include") ?? "").ToList();

        // Chosen before removing anything, so the new group takes the place of the old references.
        var anchor = FindAnchor(root, references.FirstOrDefault());
        var newGroup = AddPackageReferences(root, anchor, packages, warnings, out var addedPackages);

        foreach (var reference in references)
            RemoveWithEmptyParent(reference);
        RemovePackageArtifacts(root, packages);

        if (newGroup is { HasElements: false })
            RemoveWithWhitespace(newGroup);

        warnings.AddRange(FindLeftovers(root, packages));

        File.WriteAllBytes(projectPath, Save(project, originalBytes));
        if (deleteConfig)
            File.Delete(configPath);
        return new ConversionResult(true, removedReferences, addedPackages, warnings);
    }

    /// <summary>Tells whether a project file of any type contains paths into a packages folder.</summary>
    internal static bool UsesPackagesFolder(string projectPath) =>
        FindLeftovers(Load(File.ReadAllBytes(projectPath)).Root!, []).Any();

    private static List<Package> ReadPackages(string configPath)
    {
        var root = Load(File.ReadAllBytes(configPath)).Root!;
        if (root.Name.LocalName != "packages")
            throw new InvalidDataException($"Not a NuGet packages.config file: {configPath}");

        return Elements(root, "package").Select(element =>
        {
            var id = (string?)element.Attribute("id");
            var version = (string?)element.Attribute("version");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(version))
                throw new InvalidDataException($"Package without id or version in {configPath}: {element}");

            var development = (string?)element.Attribute("developmentDependency");
            return new Package(id.Trim(), version.Trim(),
                string.Equals(development?.Trim(), "true", StringComparison.OrdinalIgnoreCase),
                (string?)element.Attribute("allowedVersions"));
        }).ToList();
    }

    private static bool IsPackageReferenceItem(XElement reference, List<Package> packages) =>
        IsInPackage((string?)reference.Attribute("Include"), packages) ||
        IsInPackage((string?)reference.Attribute("HintPath"), packages) ||
        Elements(reference, "HintPath").Any(h => IsInPackage(h.Value, packages));

    /// <summary>
    /// Recognizes both cache layouts: "packages\Id.Version\..." and the global "id\version\...".
    /// The version is not compared, because hint paths are often stale.
    /// </summary>
    private static bool IsInPackage(string? text, List<Package> packages)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        var segments = SplitPath(text);
        for (var i = 0; i < segments.Length - 1; i++)
        {
            foreach (var package in packages)
            {
                if (!segments[i].StartsWith(package.Id, StringComparison.OrdinalIgnoreCase))
                    continue;

                var rest = segments[i][package.Id.Length..];
                if (rest.Length == 0 ? VersionRegex().IsMatch(segments[i + 1])
                                     : rest[0] == '.' && VersionRegex().IsMatch(rest[1..]))
                    return true;
            }
        }
        return false;
    }

    // Also splits on the delimiters of MSBuild conditions such as !Exists('..\packages\...').
    private static string[] SplitPath(string text) =>
        text.Split(['\\', '/', '\'', '"', '(', ')', ';'], StringSplitOptions.TrimEntries);

    /// <summary>Removes what NuGet and Visual Studio add to a project besides assembly references.</summary>
    private static void RemovePackageArtifacts(XElement root, List<Package> packages)
    {
        var obsolete = Elements(root, "Import").Where(i => IsInPackage((string?)i.Attribute("Project"), packages))
            .Concat(Elements(root, "Analyzer").Where(a => IsInPackage((string?)a.Attribute("Include"), packages)))
            .Concat(root.Descendants().Where(e =>
                e.Parent!.Name.LocalName == "ItemGroup" &&
                string.Equals((string?)e.Attribute("Include"), PackagesConfigFileName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        foreach (var element in obsolete)
            RemoveWithEmptyParent(element);

        // This target fails the build when the packages folder is missing.
        foreach (var target in Elements(root, "Target")
                     .Where(t => (string?)t.Attribute("Name") == EnsureImportsTargetName).ToList())
        {
            foreach (var error in Elements(target, "Error")
                         .Where(e => IsInPackage((string?)e.Attribute("Condition"), packages)).ToList())
                RemoveWithWhitespace(error);

            if (target.Elements().All(e => e.Name.LocalName == "PropertyGroup" &&
                                           e.Elements().All(p => p.Name.LocalName == "ErrorText")))
                RemoveWithWhitespace(target);
        }
    }

    private static XElement? FindAnchor(XElement root, XElement? firstReference)
    {
        var inside = firstReference ?? Elements(root, "Reference").FirstOrDefault();
        return inside?.AncestorsAndSelf().First(e => e.Parent == root)
               ?? root.Elements().LastOrDefault(e => e.Name.LocalName == "ItemGroup")
               ?? root.Elements().LastOrDefault(e => e.Name.LocalName == "PropertyGroup");
    }

    private static XElement AddPackageReferences(XElement root, XElement? anchor, List<Package> packages,
        List<string> warnings, out List<string> added)
    {
        var ns = root.Name.Namespace;
        var group = new XElement(ns + "ItemGroup");
        var existing = Elements(root, "PackageReference")
            .Select(e => ((string?)e.Attribute("Include"))?.Trim())
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        added = [];

        foreach (var package in packages)
        {
            if (!existing.Add(package.Id))
            {
                warnings.Add($"{package.Id} {package.Version} was not added: the project already has a PackageReference to it.");
                continue;
            }
            if (package.AllowedVersions is not null)
                warnings.Add($"{package.Id}: the allowedVersions constraint '{package.AllowedVersions}' was not carried over.");

            var item = new XElement(ns + "PackageReference",
                new XAttribute("Include", package.Id), new XAttribute("Version", package.Version));
            if (package.IsDevelopmentDependency)
            {
                item.Add("\n      ", new XElement(ns + "PrivateAssets", "all"),
                    "\n      ", new XElement(ns + "IncludeAssets", "runtime; build; native; contentfiles; analyzers"),
                    "\n    ");
            }
            group.Add("\n    ", item);
            added.Add($"{package.Id} {package.Version}");
        }
        group.Add("\n  ");

        if (anchor is not null)
            anchor.AddAfterSelf("\n  ", group);
        else
            root.Add("  ", group, "\n");
        return group;
    }

    /// <summary>Reports paths into a packages folder that the conversion does not know how to replace.</summary>
    private static IEnumerable<string> FindLeftovers(XElement root, List<Package> packages)
    {
        foreach (var element in root.DescendantsAndSelf())
        {
            var values = element.Attributes().Select(a => a.Value);
            if (!element.HasElements)
                values = values.Append(element.Value);

            foreach (var value in values)
            {
                if (IsInPackage(value, packages) ||
                    SplitPath(value).SkipLast(1).Contains("packages", StringComparer.OrdinalIgnoreCase))
                    yield return $"<{element.Name.LocalName}> still points to a packages folder, check it manually: {value.Trim()}";
            }
        }
    }

    private static IEnumerable<XElement> Elements(XElement parent, string localName) =>
        parent.Descendants().Where(e => e.Name.LocalName == localName);

    private static void RemoveWithEmptyParent(XElement element)
    {
        var parent = element.Parent!;
        RemoveWithWhitespace(element);
        if (parent.Name.LocalName is "ItemGroup" or "ImportGroup" &&
            parent.Nodes().All(n => n is XText text && string.IsNullOrWhiteSpace(text.Value)))
            RemoveWithWhitespace(parent);
    }

    private static void RemoveWithWhitespace(XElement element)
    {
        if (element.PreviousNode is XText text && string.IsNullOrWhiteSpace(text.Value))
            text.Remove();
        element.Remove();
    }

    private static XDocument Load(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    /// <summary>Serializes the document with the encoding, BOM and line endings of the original file.</summary>
    private static byte[] Save(XDocument document, byte[] original)
    {
        var encoding = Encoding.GetEncoding(document.Declaration?.Encoding ?? "utf-8");
        if (encoding.CodePage == Encoding.UTF8.CodePage)
            encoding = new UTF8Encoding(original.AsSpan().StartsWith(Encoding.UTF8.Preamble));

        var settings = new XmlWriterSettings
        {
            Encoding = encoding,
            OmitXmlDeclaration = document.Declaration is null,
            NewLineChars = encoding.GetString(original).Contains("\r\n") ? "\r\n" : "\n",
            NewLineHandling = NewLineHandling.Replace
        };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
            document.Save(writer);
        return stream.ToArray();
    }

    [GeneratedRegex(@"^\d+(\.\d+){0,3}(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex VersionRegex();
}
