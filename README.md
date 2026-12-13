# PackageConfigToPackageReference

A console tool that migrates a C# project from `packages.config` to `PackageReference`. It edits the `.csproj` in place and then deletes `packages.config`.

## Requirements

The .NET 10 SDK, to build and run the tool. The projects it converts can target any framework that supports `PackageReference`.

## Usage

> **The project is changed without a backup.** Commit your work first.

```
dotnet build PackageConfigToPackageReference.slnx
dotnet run --project PackageConfigToPackageReference -- "C:\path\to\App.csproj"
```

`packages.config` must be in the same folder as the project. If it isn't there, nothing is changed.

| Exit code | Meaning |
|---|---|
| 0 | Project converted, or nothing to convert |
| 1 | Error, described on standard error |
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
- Only `.csproj` files are accepted, one at a time.

After converting, restore and build the project, then check that it still runs correctly.

## Tests

```
dotnet test PackageConfigToPackageReference.slnx
```

## License

See [LICENSE.txt](LICENSE.txt).
