namespace PackageConfigToPackageReference.Tests;

public sealed class SolutionConverterTests : IDisposable
{
    private const string Config = """<packages><package id="A" version="1.0.0" /></packages>""";
    private const string ProjectXml = """
        <Project><ItemGroup><Reference Include="A"><HintPath>..\packages\A.1.0.0\lib\A.dll</HintPath></Reference></ItemGroup></Project>
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("pc2pr").FullName;

    private string PackagesFolder => Path.Combine(_directory, "packages");

    public SolutionConverterTests() => Write("packages/A.1.0.0/lib/A.dll", "");

    public void Dispose() => Directory.Delete(_directory, true);

    private string Write(string path, string content)
    {
        var fullPath = Path.Combine(_directory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
        return fullPath;
    }

    private string WriteSlnx(params string[] projects) => Write("App.slnx",
        $"<Solution><Folder Name=\"/F/\">{string.Concat(projects.Select(p => $"<Project Path=\"{p}\" />"))}</Folder></Solution>");

    private bool Exists(string path) => File.Exists(Path.Combine(_directory, path));

    private bool HasPackageReference(string project) =>
        File.ReadAllText(Path.Combine(_directory, project)).Contains("<PackageReference Include=\"A\" Version=\"1.0.0\"");

    [Theory]
    [InlineData("App.slnx", """
        <Solution>
          <Folder Name="/Tests/"><Project Path="One/One.csproj" /></Folder>
          <Project Path="Two\Two.csproj" />
          <Project Path="Sdk/Sdk.csproj" />
        </Solution>
        """)]
    [InlineData("App.sln", """

        Microsoft Visual Studio Solution File, Format Version 12.00
        Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "Tests", "Tests", "{00000000-0000-0000-0000-000000000001}"
        EndProject
        Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "One", "One\One.csproj", "{00000000-0000-0000-0000-000000000002}"
        EndProject
        Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Two", "Two\Two.csproj", "{00000000-0000-0000-0000-000000000003}"
        EndProject
        Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Sdk", "Sdk\Sdk.csproj", "{00000000-0000-0000-0000-000000000004}"
        EndProject
        """)]
    public void Converts_projects_with_config_and_deletes_packages_folder(string solution, string content)
    {
        foreach (var name in new[] { "One", "Two" })
        {
            Write($"{name}/{name}.csproj", ProjectXml);
            Write($"{name}/packages.config", Config);
        }
        Write("Sdk/Sdk.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>");

        var result = SolutionConverter.Convert(Write(solution, content));

        Assert.Equal(["One.csproj", "Two.csproj"], result.Projects.Select(p => Path.GetFileName(p.ProjectPath)));
        Assert.All(result.Projects, p => Assert.Null(p.Error));
        Assert.True(HasPackageReference("One/One.csproj"));
        Assert.True(HasPackageReference("Two/Two.csproj"));
        Assert.False(Exists("One/packages.config"));
        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\"/>", File.ReadAllText(Path.Combine(_directory, "Sdk/Sdk.csproj")));
        Assert.Empty(result.PackagesFolderIssues);
        Assert.True(result.PackagesFolderDeleted);
        Assert.False(Directory.Exists(PackagesFolder));
    }

    [Fact]
    public void Converts_all_projects_sharing_one_config()
    {
        Write("P/One.csproj", ProjectXml);
        Write("P/Two.csproj", ProjectXml);
        Write("P/packages.config", Config);

        var result = SolutionConverter.Convert(WriteSlnx("P/One.csproj", "P/Two.csproj"));

        Assert.True(HasPackageReference("P/One.csproj"));
        Assert.True(HasPackageReference("P/Two.csproj"));
        Assert.False(Exists("P/packages.config"));
        Assert.True(result.PackagesFolderDeleted);
    }

    [Fact]
    public void Failed_project_does_not_stop_the_others_but_keeps_packages_folder()
    {
        Write("Bad/Bad.csproj", "<Project");
        Write("Bad/packages.config", Config);
        Write("Good/Good.csproj", ProjectXml);
        Write("Good/packages.config", Config);

        var result = SolutionConverter.Convert(WriteSlnx("Bad/Bad.csproj", "Good/Good.csproj"));

        Assert.NotNull(result.Projects[0].Error);
        Assert.Null(result.Projects[1].Error);
        Assert.True(HasPackageReference("Good/Good.csproj"));
        Assert.True(Exists("Bad/packages.config"));
        Assert.Contains("Bad.csproj", Assert.Single(result.PackagesFolderIssues));
        Assert.True(Directory.Exists(PackagesFolder));
    }

    [Theory]
    [InlineData("P/P.vbproj", "<Project/>", Config)]
    [InlineData("P/P.csproj", ProjectXml, null)]
    [InlineData("P/P.csproj", null, null)]
    public void Keeps_packages_folder_while_a_project_may_need_it(string project, string? content, string? config)
    {
        if (content is not null)
            Write(project, content);
        if (config is not null)
            Write("P/packages.config", config);

        var result = SolutionConverter.Convert(WriteSlnx(project));

        Assert.Empty(result.Projects);
        Assert.Single(result.PackagesFolderIssues);
        Assert.False(result.PackagesFolderDeleted);
        Assert.True(Directory.Exists(PackagesFolder));
    }

    [Theory]
    [InlineData("packages/my-library/index.js")]
    [InlineData("packages/notes.txt")]
    public void Keeps_packages_folder_with_content_not_from_NuGet(string file)
    {
        Write(file, "");

        var result = SolutionConverter.Convert(WriteSlnx());

        Assert.Single(result.PackagesFolderIssues);
        Assert.True(Exists(file));
    }

    [Fact]
    public void Missing_packages_folder_is_not_an_issue()
    {
        Directory.Delete(PackagesFolder, true);

        var result = SolutionConverter.Convert(WriteSlnx());

        Assert.False(result.PackagesFolderDeleted);
        Assert.Empty(result.PackagesFolderIssues);
    }
}
