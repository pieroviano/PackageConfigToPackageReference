namespace PackageConfigToPackageReference;

public class Converter
{
    public static int ConvertProject(string path)
    {
        var result = PackagesConfigConverter.Convert(path);
        if (!result.Converted)
        {
            Console.WriteLine("No packages.config found next to the project: nothing to convert.");
            return 0;
        }

        Print(result);
        Console.WriteLine("Project converted, packages.config deleted.");
        return 0;
    }

    public static int ConvertSolution(string path)
    {
        var result = SolutionConverter.Convert(path);
        foreach (var project in result.Projects)
        {
            Console.WriteLine(project.ProjectPath);
            if (project.Result is not null)
                Print(project.Result);
            if (project.Error is not null)
                Console.Error.WriteLine($"Error: {project.Error}");
            Console.WriteLine();
        }

        var failed = result.Projects.Count(p => p.Error is not null);
        Console.WriteLine(result.Projects.Count == 0
            ? "No C# project with a packages.config: nothing to convert."
            : $"Projects converted: {result.Projects.Count - failed}, failed: {failed}.");

        if (result.PackagesFolderDeleted)
            Console.WriteLine("The packages folder was deleted.");
        if (result.PackagesFolderIssues.Count > 0)
        {
            Console.Error.WriteLine("The packages folder was not deleted:");
            foreach (var issue in result.PackagesFolderIssues)
                Console.Error.WriteLine($"  {issue}");
        }
        return failed == 0 && result.PackagesFolderIssues.Count == 0 ? 0 : 1;
    }

    static void Print(ConversionResult result)
    {
        foreach (var reference in result.RemovedReferences)
            Console.WriteLine($"Removed reference: {reference}");
        foreach (var package in result.AddedPackages)
            Console.WriteLine($"Added package:     {package}");
        foreach (var warning in result.Warnings)
            Console.WriteLine($"Warning: {warning}");
    }

}