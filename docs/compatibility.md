# Compatibility

One source tree is built once per Jellyfin server line. Each line runs its own .NET version
and plugin API, so a build for one line doesn't load on another. The fourth version number
names the line, and Jellyfin installs the newest build whose `targetAbi` it supports.

| Jellyfin | .NET | Build | Version example | Tested in CI against |
| --- | --- | --- | --- | --- |
| 10.10.3 – 10.10.x | 8 | `-p:JellyfinAbi=10.10` | 0.7.0.**10** | 10.10.3, 10.10 (latest) |
| 10.11.x | 9 | `-p:JellyfinAbi=10.11` | 0.7.0.**11** | 10.11.0, 10.11 (latest) |
| 12.x | 10 | `-p:JellyfinAbi=12` | 0.7.0.**12** | 12.0, latest |

Jellyfin releases before 10.10.3 are not supported.

## How compatibility is tested

On every push and pull request, [CI](../.github/workflows/ci.yml):

1. runs the unit tests on each line's .NET SDK against that line's Jellyfin packages;
2. packages the three ZIPs exactly as a release does;
3. starts the **real Jellyfin Docker image** for the oldest and newest release of each line,
   installs the ZIP, completes first-run setup, and checks that:
   - the plugin is *Active* at the expected version;
   - its settings page, scheduled task, configuration and Suggestions API respond;
   - a run of the scheduled task completes;
   - the server log has no plugin load errors.

   See [tests/smoke/jellyfin-smoke.sh](../tests/smoke/jellyfin-smoke.sh).

A [weekly job](../.github/workflows/compat.yml) repeats the load test against
`jellyfin/jellyfin:latest` and `:unstable`, to catch breaking Jellyfin changes before users do.

## Jellyfin API differences handled

- **10.11** moved media segment types to `MediaBrowser.Controller.MediaSegments` and
  `Jellyfin.Database.Implementations.Enums` (`JellyfinCompat.cs`). It also requires library
  options when refreshing segments, so a library's disabled segment providers stay disabled.
- **10.11** moved chapter reads and writes from `IItemRepository` to `IChapterManager`, and
  changed some library return types. `JellyfinAccess.cs` binds to whichever exists at runtime.
- **12** added `IMediaSegmentProvider.CleanupExtractedData`.
- The scheduled-task trigger type was renamed in 10.11.

## Adding a new Jellyfin line

1. Add a `PropertyGroup` to `JellyfinTarget.props`: target framework, package version, plugin
   revision, and define constants if the API changed.
2. Add a build stage to the `Dockerfile`, a matrix entry to `.github/workflows/ci.yml`, and the
   new line to `scripts/package.py`'s expectations if needed.
3. Add the oldest and newest images of the line to the CI load test.
4. Document the line here and in the README.
