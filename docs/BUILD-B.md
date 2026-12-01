# Building the public B edition

Use Windows, PowerShell 7, Python 3, .NET SDK 9, the .NET 8 runtime for the policy harness, installed Space Engineers 1 assemblies, and Pulsar Legacy libraries. No game installation or mod binaries are redistributed. NuGet restores need the package versions declared by the projects.

Set assembly locations for your installation, then build:

```powershell
$env:SpaceEngineersBin64 = 'C:\path\to\SpaceEngineers\Bin64'
$env:PulsarLibraries = 'C:\path\to\Pulsar\Libraries\Legacy'
dotnet build plugin/EMMA3.Client.csproj -c Release
```

The plugin project compiles the same complete `plugin/src` tree submitted to Pulsar. No private source directory is needed.

Rebuild all six ship scripts:

```powershell
pwsh -NoProfile -File scripts/build-modules.ps1
pwsh -NoProfile -File tests/verify-scripts.ps1
```

The first command restores and builds the packing tools and six role projects, then checks every packed role is strictly below 100,000 characters. It emits the six files in `scripts/`, their `module-build.json` hashes, and `build-inputs.json`. The second verifies input/hash freshness, rebuilds the optional Station script, and runs all seven through the installed game's programmable-block compiler and whitelist analyzer. The committed ready-to-paste package is under `scripts/0.10.30B`; copy freshly rebuilt outputs there only after these checks pass.

Run the public edition regressions:

```powershell
pwsh -NoProfile -File tests/verify-public-b.ps1
```

These executable harnesses compile the production scanner, voxel reader, visualization, registration and setup-policy sources with focused game-API stubs. The separate complete-plugin build and native seven-script compile catch missing-source and game-API/whitelist errors. None of these commands starts a game or modifies a running mission.
