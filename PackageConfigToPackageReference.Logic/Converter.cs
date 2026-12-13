namespace PackageConfigToPackageReference;

public class Converter
{
    public Converter(TextWriter Output, TextWriter Error)
    {
        _output = Output;
        _error = Error;
    }

    public TextWriter Output => _output;
    private TextWriter _output;
    public TextWriter Error => _error;
    private TextWriter _error;

    public int ConvertProject(string path)
    {
        var result = PackagesConfigConverter.Convert(path);
        if (!result.Converted)
        {
            Output.WriteLine("No packages.config found next to the project: nothing to convert.");
            return 0;
        }

        Print(result);
        Output.WriteLine("Project converted, packages.config deleted.");
        return 0;
    }

    public int ConvertSolution(string path)
    {
        var result = SolutionConverter.Convert(path);
        foreach (var project in result.Projects)
        {
            Output.WriteLine(project.ProjectPath);
            if (project.Result is not null)
                Print(project.Result);
            if (project.Error is not null)
                Error.WriteLine($"Error: {project.Error}");
            Output.WriteLine();
        }

        var failed = result.Projects.Count(p => p.Error is not null);
        Output.WriteLine(result.Projects.Count == 0
            ? "No C# project with a packages.config: nothing to convert."
            : $"Projects converted: {result.Projects.Count - failed}, failed: {failed}.");

        if (result.PackagesFolderDeleted)
            Output.WriteLine("The packages folder was deleted.");
        if (result.PackagesFolderIssues.Count > 0)
        {
            Error.WriteLine("The packages folder was not deleted:");
            foreach (var issue in result.PackagesFolderIssues)
                Error.WriteLine($"  {issue}");
        }
        return failed == 0 && result.PackagesFolderIssues.Count == 0 ? 0 : 1;
    }

    void Print(ConversionResult result)
    {
        foreach (var reference in result.RemovedReferences)
            Output.WriteLine($"Removed reference: {reference}");
        foreach (var package in result.AddedPackages)
            Output.WriteLine($"Added package:     {package}");
        foreach (var warning in result.Warnings)
            Output.WriteLine($"Warning: {warning}");
    }

}