# 0.10.30B validation

This edition was prepared separately from the active private mining fixture. Its checks did not install code into or restart that mission. The B edition has not completed a new live multiplayer SDX2 flight/mining test.

Passed against the final B sources:

- 42 scanner hardware, active mode, live range, permission, session-rebind and box-intersection checks.
- 36 production voxel-reader checks, including 4 m/2 m samples, rotated boundaries, tiny overlaps, material-read bounds, partial Ice coverage, and geometry-only navigation scans.
- 6 visualization coverage and snapshot checks.
- 10 source-entrypoint guards for explicit and background scans, cancellation, asynchronous publication, cache reuse, replay namespaces, departure geometry, and partial-Ice planning.
- Public registration/setup regressions: second registration refusal without mutation, tracked deployment, lost-slot replacement, preserved historical multi-Miner rosters, assignment identity/count, one-Miner setup, matching six-role B package, Main manifest rejection, and local reservation ownership/release.
- 28 Flip & Burn compatibility checks using the installed mod's physics method and actual game compiler instrumentation, including authority, admitted/idle/unpowered/manual/other grids and patch detach.
- Complete .NET Framework 4.8 plugin build and a separate C# 7.3 compilation of every file in Pulsar's `plugin/src` source directory. The shared docking dependency is included there.
- All six packed ship modules remain below the game's 100,000-character limit, and all seven scripts, including optional Station Ledger, passed the installed game's programmable-block compiler and whitelist analyzer.

| Packed role | Characters |
| --- | ---: |
| Carrier Commander | 73,062 |
| Carrier Pilot | 74,139 |
| Carrier Operations | 95,576 |
| Carrier LCD | 57,439 |
| Miner Commander | 75,066 |
| Miner Pilot | 97,197 |

Build warnings include existing unused/default script fields and obsolete `BoundingBox.GetCorners()` calls in the planner. One policy-project build also reported that NuGet vulnerability metadata was unavailable; compilation and the executable checks passed. These checks do not establish live server-mod compatibility or a completed B mining mission.

## Review-relevant API surface

The current plugin is a larger update than the previous public 0.9.49B. It includes local setup/update transactions, station services, reconnect support and flight compatibility code. Readable sources are included for both plugin and scripts.

Scanner binding reads the specific Steam Workshop session component's public `ActiveDetector` and `DetailedScanRange` members. Other reflection is used by reconnect UI support and the optional Flip & Burn compatibility adapter. Unlike the older public edition, this release includes a Harmony transpiler for the recognized Flip & Burn rotation branch. It preflights the target shape, runs on the authoritative host, selects only an admitted Carrier grid with active gyro intent, expires that admission, and removes its patch on detach. It is not a scanner requirement and is not described as an absence of runtime patching.

File access covers logs, scoped planning/visualization records and fixed-name verified setup packages under the current game user-data directory. Current-process identity is read for log attribution; the plugin does not spawn external processes. Private HTTP transport, credential/config loading, coordination service deployment, personal test-account gates and test sensor environment overrides are absent from this public tree. Local in-process destination reservations are retained.

SDX2's native scanner and EMM-A do not have identical sampling/admission behavior; see the README's explicit comparison. Only Content/solid shape may be read over the whole admitted asteroid for navigation. Material reads and ore publication remain range-clipped. This is a reviewable source policy, not an anti-tamper claim.
