# PackageConfigToPackageReference

A console tool that migrates a C# project, or every C# project of a solution, from `packages.config` to `PackageReference`. It edits the `.csproj` in place and then deletes `packages.config`.

## Requirements

The .NET 10 SDK, to build and run the tool. The projects it converts can target any framework that supports `PackageReference`.

## Usage

> **Projects are changed, and the `packages` folder is deleted, without a backup.** Commit your work first.

```
dotnet build PackageConfigToPackageReference.slnx
dotnet run --project PackageConfigToPackageReference -- "C:\path\to\App.csproj"
dotnet run --project PackageConfigToPackageReference -- "C:\path\to\App.sln"
```

`packages.config` must be in the same folder as the project. If it isn't there, nothing is changed.

### Solutions

Given a `.sln` or `.slnx` file, the tool converts each C# project that has a `packages.config` and ignores the others. A project that fails doesn't stop the rest.

It then deletes the `packages` folder next to the solution file. The folder is kept, and the reasons are printed, if:

- a project of the solution still has a `packages.config` (a failed conversion, or a project that isn't C#), still contains paths into a packages folder, or can't be read;
- the folder contains anything that doesn't look like a NuGet package.

Fix what is reported and run the tool again to delete it. Projects outside the solution and shared `.props` or `.targets` files are not checked, so make sure they don't use the same folder.

| Exit code | Meaning |
|---|---|
| 0 | Converted, or nothing to convert |
| 1 | Error, or `packages` folder kept; described on standard error |
| 2 | Wrong number of arguments |

## Example

Before:

```xml
<ItemGroup>
  <Reference Include="Newtonsoft.Json, Version=13.0.0.0, Culture=neutral, PublicKeyToken=30ad4fe6b2a6aeed">
    <HintPath>..\packages\Newtonsoft.Json.13.0.3\lib\net45\Newtonsoft.Json.dll</HintPath>
  </Reference>
  <Reference Include="System" />
</ItemGroup>
```

After:

```xml
<ItemGroup>
  <Reference Include="System" />
</ItemGroup>
<ItemGroup>
  <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
</ItemGroup>
```

## What it changes

- Removes references to assemblies inside the packages listed in `packages.config`, whether they point to the solution's `packages` folder or to the global NuGet cache. Framework references and local DLLs are kept.
- Adds a `PackageReference` with the same version for each listed package. Development dependencies get `PrivateAssets` set to `all`, so they don't flow to other projects.
- Removes what NuGet had added for those packages: `.props` and `.targets` imports, analyzers, and the `EnsureNuGetPackageBuildImports` check.
- Preserves the file's encoding, line endings and the formatting of everything else, apart from minor XML normalization.

## Warnings

The tool prints a warning when something needs a manual check:

- A path still points to a packages folder, for example a reference to a package that is not in `packages.config`.
- The project already has a `PackageReference` to a listed package. The existing one is kept.
- A package has an `allowedVersions` constraint, which is not carried over.

## Limitations

- Packages that rely on `install.ps1`, or that copy content files into the project, don't do so with `PackageReference`. The tool does not detect them.
- Central package management (`Directory.Packages.props`) is not supported: versions are always written to the project.
- Only C# projects are converted.
- A packages folder moved elsewhere with `repositoryPath` in `nuget.config` is not deleted.

After converting, restore and build the project, then check that it still runs correctly.

## Tests

```
dotnet test PackageConfigToPackageReference.slnx
```

## License

See [LICENSE.txt](LICENSE.txt).
