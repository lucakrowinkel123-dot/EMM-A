# EMM-A client plugin

EMM-A 0.9.49B automates asteroid mining for one carrier and one registered miner in Space Engineers 1. This plugin update works with the five 0.9.46B programmable-block scripts.

From the carrier seat, use **Toggle asteroid scanner** on a working ore detector on the carrier's grid. The toolbar action shows **Scan On** when this detector is the active scanner. SDX2's Asteroid Scanner adds that action to ore detectors. Its detailed scan range in the examined Workshop version is 5,000 m. The longer basic scan provides a different level of information. [Asteroid Scanner on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3580646786)

EMM-A reads the scanner's current detailed range in metres. Missing hardware, an unreadable range, or leaving the carrier seat prevents new ore scans. While you are out of the seat, ordinary ship services can continue with an accessible, powered detector.

**What the range covers.** SDX2's native detailed scan measures from the player to the asteroid's center. EMM-A uses the same player position and detailed range. An asteroid whose box overlaps the sphere by 5 cm qualifies as a candidate. EMM-A reads a material sample only when its center is inside or on the sphere. If the overlap contains no sample centers, the scan reveals no ore. Move closer to survey more of the asteroid. EMM-A also uses solid voxel geometry for flight clearance. [Pulsar review](https://github.com/StarCpt/PluginHub/pull/366)

After updating from a whole-asteroid build, the HUD can resume drawing route overlays generated under the new scan rules. Older overlay files are ignored. This upgrade preserves the routes already issued to the ship's programmable blocks.

## 0.9.46B scripts

Open a script, choose **Raw**, and paste the entire file into the matching block's editor.

| Carrier | Miner |
| --- | --- |
| [Carrier Commander](scripts/0.9.46B/EMM-A%20Carrier.txt) | [Miner Commander](scripts/0.9.46B/EMM-A%20Miner.txt) |
| [Carrier Pilot](scripts/0.9.46B/EMM-A%20Carrier%20Pilot.txt) | [Miner Pilot](scripts/0.9.46B/EMM-A%20Miner%20Pilot.txt) |
| [Carrier LCD](scripts/0.9.46B/EMM-A%20Carrier%20LCD.txt) | |

A stored miner keeps its registration. A carrier with an existing multi-miner save must finish its fleet work and reduce its roster to the miner it wants to keep using its previous Commander before switching. Back up that save before changing registrations.

The [0.8.56 release](https://github.com/lucakrowinkel123-dot/EMM-A/tree/v0.8.56) has its own plugin and four scripts.

## Source and build

The [plugin source](plugin/src) targets .NET Framework 4.8 and Pulsar Legacy. On Windows, use the installed Space Engineers 1 game assemblies and the Pulsar Legacy libraries. The project reads their locations from SpaceEngineersBin64 and PulsarLibraries or uses the defaults in Directory.Build.props.

~~~powershell
dotnet build plugin/EMMA3.Client.csproj -c Release
~~~

Run the detector boundary checks with `dotnet run --project tests/DetectorCoverage -c Release`. Run the scan-target and per-instance logging regressions with `dotnet run --project tests/PluginIsolation/PluginIsolation.Tests.csproj -c Release`. Plugin and script logs, including startup diagnostics, are written under `Storage/EMMA3` in the current game user data directory.

[Companion project](https://github.com/lucakrowinkel123-dot/HangarManager)
