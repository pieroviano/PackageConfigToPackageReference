# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

A .NET 10 console tool that converts a `.csproj` from `packages.config` to `PackageReference` items, in place, then deletes `packages.config`. Given a `.sln` or `.slnx`, it converts every C# project and then deletes the solution's `packages` folder.

## Commands

```
dotnet build PackageConfigToPackageReference.slnx
dotnet test PackageConfigToPackageReference.slnx
dotnet test PackageConfigToPackageReference.slnx --filter "FullyQualifiedName~Removes_package_imports"
dotnet run --project PackageConfigToPackageReference -- C:\path\App.csproj
```

Running the tool rewrites the target project without a backup: try it on a copy.

## Architecture

`Program.cs` only handles arguments, console output and exit codes (0 converted or nothing to convert, 1 error or packages folder kept, 2 usage). `SolutionConverter` finds the projects and handles the packages folder; the conversion of one project is in `PackagesConfigConverter.Convert`, which returns a `ConversionResult`; anything the user should check goes into its `Warnings`.

Behavior that is deliberate and should survive changes:

- **Write order**: both files are read and the whole conversion is done in memory first. The project is written next and `packages.config` deleted last, so a failure never loses the package list.
- **Path matching is textual** (`IsInPackage`): the packages folder may not be restored, so the disk is never consulted. It recognizes `packages\Id.Version\` and the global cache's `id\version\`, and ignores version differences because hint paths are often stale. The same matcher drives references, imports, analyzers and the conditions in the `EnsureNuGetPackageBuildImports` target.
- **Only packages listed in `packages.config` are removed.** Other paths into a packages folder are kept and reported by `FindLeftovers`, since removing them would drop a dependency.
- **Deleting the packages folder is guarded**: `SolutionConverter` keeps it if any project may still use it or if it holds anything not created by NuGet (a folder named `packages` can contain sources, as in JavaScript monorepos).
- **Projects in the same folder share one `packages.config`**, so in a solution it is deleted only after all of them are converted.
- **Minimal diffs**: the XML is loaded with whitespace preserved and saved with the original encoding, BOM and line endings; a test compares the output byte for byte. Remove elements through `RemoveWithWhitespace` / `RemoveWithEmptyParent`, not `XElement.Remove`, or blank lines are left behind.
- **Namespaces**: legacy projects use the MSBuild 2003 XML namespace and SDK-style ones have none. Look elements up by local name and create them in `root.Name.Namespace`.

When checking a converted legacy project end to end, build it with Visual Studio's MSBuild and `-restore`, and confirm which path the DLL was resolved from: MSBuild can silently pick up an assembly installed elsewhere on the machine, so a successful build alone proves nothing.
