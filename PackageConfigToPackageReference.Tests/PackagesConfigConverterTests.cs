using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PackageConfigToPackageReference.Tests;

public sealed class PackagesConfigConverterTests : IDisposable
{
    private const string Config = """
        <?xml version="1.0" encoding="utf-8"?>
        <packages>
          <package id="Newtonsoft.Json" version="13.0.3" targetFramework="net48" />
          <package id="Some.Analyzer" version="1.2.0-beta.1" targetFramework="net48" developmentDependency="true" />
        </packages>
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("pc2pr").FullName;

    private string ProjectPath => Path.Combine(_directory, "App.csproj");
    private string ConfigPath => Path.Combine(_directory, "packages.config");

    public void Dispose() => Directory.Delete(_directory, true);

    private static string Project(string body) =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
        {body}
        </Project>
        """;

    private (ConversionResult Result, XElement Root) Convert(string body, string config = Config)
    {
        File.WriteAllText(ProjectPath, Project(body));
        File.WriteAllText(ConfigPath, config);
        var result = PackagesConfigConverter.Convert(ProjectPath);
        return (result, XDocument.Load(ProjectPath).Root!);
    }

    private static string[] Includes(XElement root, string item) =>
        root.Descendants(root.Name.Namespace + item).Select(e => (string?)e.Attribute("Include") ?? "").ToArray();

    [Fact]
    public void Replaces_references_with_packages_and_deletes_config()
    {
        var (result, root) = Convert("""
              <ItemGroup>
                <Reference Include="Newtonsoft.Json, Version=13.0.0.0"><HintPath>..\packages\Newtonsoft.Json.13.0.3\lib\net45\Newtonsoft.Json.dll</HintPath></Reference>
                <Reference Include="System.Xml" />
                <Reference Include="Local"><HintPath>..\lib\Local.dll</HintPath></Reference>
              </ItemGroup>
              <ItemGroup><None Include="packages.config" /></ItemGroup>
            """);

        Assert.True(result.Converted);
        Assert.Empty(result.Warnings);
        Assert.False(File.Exists(ConfigPath));
        Assert.Equal(["System.Xml", "Local"], Includes(root, "Reference"));
        Assert.Equal(["Newtonsoft.Json", "Some.Analyzer"], Includes(root, "PackageReference"));
        Assert.Empty(Includes(root, "None"));
        Assert.Equal(2, root.Elements(root.Name.Namespace + "ItemGroup").Count());

        var items = root.Descendants(root.Name.Namespace + "PackageReference").ToList();
        Assert.Equal("13.0.3", (string?)items[0].Attribute("Version"));
        Assert.False(items[0].HasElements);
        Assert.Equal("1.2.0-beta.1", (string?)items[1].Attribute("Version"));
        Assert.Equal("all", (string?)items[1].Element(root.Name.Namespace + "PrivateAssets"));
    }

    [Theory]
    [InlineData(@"$(SolutionDir)packages\Newtonsoft.Json.12.0.1\lib\net45\Newtonsoft.Json.dll", true)]
    [InlineData(@"C:\Users\me\.nuget\packages\newtonsoft.json\13.0.3\lib\net45\Newtonsoft.Json.dll", true)]
    [InlineData("../packages/Newtonsoft.Json.13.0.3/lib/net45/Newtonsoft.Json.dll", true)]
    [InlineData(@"..\packages\Newtonsoft.Json.Bson.1.0.2\lib\net45\Newtonsoft.Json.Bson.dll", false)]
    [InlineData(@"..\lib\Newtonsoft.Json.dll", false)]
    public void Matches_only_paths_inside_a_configured_package(string hintPath, bool removed)
    {
        var (_, root) = Convert(
            $"<ItemGroup><Reference Include=\"X\"><HintPath>{hintPath}</HintPath></Reference></ItemGroup>");

        Assert.Equal(removed, Includes(root, "Reference").Length == 0);
    }

    [Fact]
    public void Keeps_and_reports_reference_to_package_missing_from_config()
    {
        var (result, root) = Convert("""
            <ItemGroup><Reference Include="Other"><HintPath>..\packages\Other.1.0.0\lib\Other.dll</HintPath></Reference></ItemGroup>
            """);

        Assert.Equal(["Other"], Includes(root, "Reference"));
        Assert.Contains("Other.1.0.0", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Removes_package_imports_analyzers_and_restore_check()
    {
        var (result, root) = Convert("""
              <Import Project="..\packages\Some.Analyzer.1.2.0-beta.1\build\Some.Analyzer.props" Condition="Exists('..\packages\Some.Analyzer.1.2.0-beta.1\build\Some.Analyzer.props')" />
              <ItemGroup><Analyzer Include="..\packages\Some.Analyzer.1.2.0-beta.1\analyzers\dotnet\cs\A.dll" /></ItemGroup>
              <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
              <Target Name="EnsureNuGetPackageBuildImports" BeforeTargets="PrepareForBuild">
                <PropertyGroup><ErrorText>Missing {0}</ErrorText></PropertyGroup>
                <Error Condition="!Exists('..\packages\Some.Analyzer.1.2.0-beta.1\build\Some.Analyzer.props')" Text="x" />
              </Target>
            """);

        var ns = root.Name.Namespace;
        Assert.Empty(result.Warnings);
        Assert.Equal(@"$(MSBuildToolsPath)\Microsoft.CSharp.targets",
            (string?)Assert.Single(root.Elements(ns + "Import")).Attribute("Project"));
        Assert.Empty(root.Descendants(ns + "Analyzer"));
        Assert.Empty(root.Elements(ns + "Target"));
    }

    [Fact]
    public void Does_not_duplicate_existing_package_reference()
    {
        var (result, root) = Convert(
            """<ItemGroup><PackageReference Include="newtonsoft.json" Version="12.0.1" /></ItemGroup>""");

        Assert.Equal(["newtonsoft.json", "Some.Analyzer"], Includes(root, "PackageReference"));
        Assert.Single(result.Warnings);
    }

    [Theory]
    [InlineData("\r\n", true)]
    [InlineData("\n", false)]
    public void Preserves_unrelated_content_line_endings_and_bom(string newLine, bool bom)
    {
        string Lines(string references) => Project($"""
              <!-- keep -->

              <PropertyGroup>
                <Name>perché</Name>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="System" />
            {references}
            """).ReplaceLineEndings(newLine) + newLine;

        var encoding = new UTF8Encoding(bom);
        File.WriteAllText(ProjectPath, Lines("""
                <Reference Include="A">
                  <HintPath>..\packages\A.1.0.0\lib\A.dll</HintPath>
                </Reference>
              </ItemGroup>
            """), encoding);
        File.WriteAllText(ConfigPath, """<packages><package id="A" version="1.0.0" /></packages>""");

        PackagesConfigConverter.Convert(ProjectPath);

        var expected = Lines("""
              </ItemGroup>
              <ItemGroup>
                <PackageReference Include="A" Version="1.0.0" />
              </ItemGroup>
            """);
        Assert.Equal([.. encoding.GetPreamble(), .. encoding.GetBytes(expected)], File.ReadAllBytes(ProjectPath));
    }

    [Fact]
    public void Without_config_leaves_project_untouched()
    {
        File.WriteAllText(ProjectPath, "<Project/>");

        Assert.False(PackagesConfigConverter.Convert(ProjectPath).Converted);
        Assert.Equal("<Project/>", File.ReadAllText(ProjectPath));
    }

    [Theory]
    [InlineData("<packages><package id=\"A\" /></packages>", typeof(InvalidDataException))]
    [InlineData("<packages><package", typeof(XmlException))]
    public void Invalid_config_changes_nothing(string config, Type exception)
    {
        File.WriteAllText(ProjectPath, "<Project/>");
        File.WriteAllText(ConfigPath, config);

        Assert.Throws(exception, () => PackagesConfigConverter.Convert(ProjectPath));
        Assert.Equal("<Project/>", File.ReadAllText(ProjectPath));
        Assert.True(File.Exists(ConfigPath));
    }
}
