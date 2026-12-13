namespace PackageConfigToPackageReference;

public class Converter
{
    public Converter(TextWriter output, TextWriter error)
    {
        _output = output;
        _error = error;
    }

    private TextWriter _output;
    private TextWriter _error;

    public int ConvertProject(string path)
    {
        var result = PackagesConfigConverter.Convert(path);
        if (!result.Converted)
        {
            _output.WriteLine("No packages.config found next to the project: nothing to convert.");
            return 0;
        }

        Print(result);
        _output.WriteLine("Project converted, packages.config deleted.");
        return 0;
    }

    public int ConvertSolution(string path)
    {
        var result = SolutionConverter.Convert(path);
        foreach (var project in result.Projects)
        {
            _output.WriteLine(project.ProjectPath);
            if (project.Result is not null)
                Print(project.Result);
            if (project.Error is not null)
                _error.WriteLine($"Error: {project.Error}");
            _output.WriteLine();
        }

        var failed = result.Projects.Count(p => p.Error is not null);
        _output.WriteLine(result.Projects.Count == 0
            ? "No C# project with a packages.config: nothing to convert."
            : $"Projects converted: {result.Projects.Count - failed}, failed: {failed}.");

        if (result.PackagesFolderDeleted)
            _output.WriteLine("The packages folder was deleted.");
        if (result.PackagesFolderIssues.Count > 0)
        {
            _error.WriteLine("The packages folder was not deleted:");
            foreach (var issue in result.PackagesFolderIssues)
                _error.WriteLine($"  {issue}");
        }
        return failed == 0 && result.PackagesFolderIssues.Count == 0 ? 0 : 1;
    }

    void Print(ConversionResult result)
    {
        foreach (var reference in result.RemovedReferences)
            _output.WriteLine($"Removed reference: {reference}");
        foreach (var package in result.AddedPackages)
            _output.WriteLine($"Added package:     {package}");
        foreach (var warning in result.Warnings)
            _output.WriteLine($"Warning: {warning}");
    }

}