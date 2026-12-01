# EMM-A 0.10.30B

Public, single-Miner edition for Space Engineers 1 and Pulsar Legacy. This release brings the current modular scripts and plugin into the scanner-limited B edition.

## Scanner requirement

Install SDX2's [Asteroid Scanner](https://steamcommunity.com/sharedfiles/filedetails/?id=3580646786). From the Carrier seat, enable **Toggle asteroid scanner** on a working ore detector on that Carrier's grid. The action shows **Scan On** for the selected detector. A lidar block, vanilla ore detector, or ordinary ore-detection mode does not enable EMM-A ore surveys.

The plugin reads the mod's **live `DetailedScanRange`**, measured from the player, through its public session component. It does not substitute a fixed range. The examined mod defaults to 5,000 m, but a different valid live value is respected. Missing mode, inaccessible or unpowered hardware, invalid range, or leaving the Carrier seat prevents new ore surveys. Existing issued ship missions are preserved. Ordinary services can continue out of seat when accessible, powered detector hardware remains available.

An asteroid box touching the scan sphere, even by 5 cm, qualifies for navigation and a partial survey. **The whole box and solid shape can be used for flight clearance; ore is revealed only inside scanner range.** Coarse material samples are 4 m apart and refined samples 2 m apart. Their centers must lie inside or on the sphere. A tiny overlap may contain no sample centers and reveal no ore. Move closer to survey more. A partially covered Ice asteroid cannot become a whole-asteroid Ice plan.

This is not an exact reproduction of the mod's display. The examined native scanner admits asteroids by center distance, samples at 8 m resolution, and shows ore percentages plus deposit markers. EMM-A admits overlapping boxes and uses finer, range-clipped samples to generate mining work. Old unrestricted ore caches and visualization snapshots are excluded from this edition; coverage changes invalidate incompatible jobs and cached results.

## Scripts and setup

Use the **matching six 0.10.30B ship scripts**. Operations is the fourth Carrier script; its existing block suffix is `(Fleet)`.

| Carrier | Miner |
| --- | --- |
| [Commander](scripts/0.10.30B/EMM-A%20Carrier.txt) | [Commander](scripts/0.10.30B/EMM-A%20Miner.txt) |
| [Pilot](scripts/0.10.30B/EMM-A%20Carrier%20Pilot.txt) | [Pilot](scripts/0.10.30B/EMM-A%20Miner%20Pilot.txt) |
| [Operations](scripts/0.10.30B/EMM-A%20Carrier%20Fleet.txt) | |
| [LCD](scripts/0.10.30B/EMM-A%20Carrier%20LCD.txt) | |

Paste each complete Raw file into its matching programmable block. Ship prefixes still come from Commander `[EMMA]` settings; do not clear saved fleet state or timer Custom Data to update.

For plugin-assisted setup, place the six files and `module-build.json` from `scripts/0.10.30B` in **`<current game user data>/Storage/EMMA3/public-b/setup-package`**. Run `/emma setup-check 1`, inspect its feedback, then `/emma setup-apply` for an empty initial fixture. Existing fleets use `/emma update-check` followed by `/emma update-apply`; `/emma update-status` and `/emma update-resume` report or continue that transaction. Host authority, script-edit permission, compatible hardware, and the update procedure's fleet safety checks still apply. The B updater rejects Main or older-edition manifests instead of silently installing them.

Only one live Miner registration per Carrier is supported. A tracked Miner can reconnect or deploy from storage, and a reported-lost Miner can be replaced. Existing larger rosters are preserved and held; this edition does not delete extra ships or registrations. Secure and reduce such a fleet using its compatible previous edition before switching. Back up the world before any edition migration.

The optional [Station Ledger](scripts/0.10.30B/EMM-A%20Station%20Ledger.txt) is separate. Its file and `sha256.txt` belong in **`Storage/EMMA3/public-b/station-package`**. Update it explicitly with `/emma update-station`; ship setup does not install it.

The `EMM-A Startup On` and `EMM-A Startup Off` groups apply only on explicit `/emma startup`, not reconnect or script/plugin reload. Timer and script Custom Data are retained.

## Public edition boundaries

Private HTTP coordination, credentials and relay controls are excluded. Local destination reservations remain. The related unfinished controls are sealed as WIP. This is not a tamper-proof enforcement claim: the readable sources are provided for review.

Logs are attributed to the current game profile/process, grid and programmable block. Concurrent accounts must keep separate game user-data directories. No private test fixtures, personal account IDs, captured saves, or coordination credentials are included here.

## Build and verification

See [build and test instructions](docs/BUILD-B.md) and [validation scope](docs/VALIDATION-0.10.30B.md). Plugin source is in `plugin/src`; readable script modules and build tools are in `scripts/src` and `scripts/tools`. Pulsar's `SourceDirectories` entry is self-contained, including the shared docking geometry source.

[Pulsar submission](https://github.com/StarCpt/PluginHub/pull/366) · [HangarManager companion](https://github.com/lucakrowinkel123-dot/HangarManager)
