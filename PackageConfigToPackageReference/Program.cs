using System.Text;
using System.Xml;

namespace PackageConfigToPackageReference;

public class Program
{
    public static int Main(string[] args)
    {

        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: PackageConfigToPackageReference <full path of the .csproj file>");
            return 2;
        }

        // Project files may declare legacy encodings such as windows-1252.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        try
        {
            var result = PackagesConfigConverter.Convert(args[0]);
            if (!result.Converted)
            {
                Console.WriteLine("No packages.config found next to the project: nothing to convert.");
                return 0;
            }

            foreach (var reference in result.RemovedReferences)
                Console.WriteLine($"Removed reference: {reference}");
            foreach (var package in result.AddedPackages)
                Console.WriteLine($"Added package:     {package}");
            foreach (var warning in result.Warnings)
                Console.WriteLine($"Warning: {warning}");
            Console.WriteLine("Project converted, packages.config deleted.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidDataException or XmlException)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }
}