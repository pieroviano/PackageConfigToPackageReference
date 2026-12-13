using System.Text;

namespace PackageConfigToPackageReference;

public class Program
{
    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine(
                "Usage: PackageConfigToPackageReference <full path of the .csproj, .sln or .slnx file>");
            return 2;
        }

        // Project files may declare legacy encodings such as windows-1252.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        try
        {
            var converter = new Converter(Console.Out, Console.Error);
            return SolutionConverter.IsSolution(args[0]) ? converter.ConvertSolution(args[0]) : converter.ConvertProject(args[0]);
        }
        catch (Exception ex) when (SolutionConverter.IsExpected(ex))
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }
}