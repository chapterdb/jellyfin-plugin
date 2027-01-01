# Development

## Layout

| Path | What |
| --- | --- |
| `Jellyfin.Plugin.ChapterDB/` | The plugin |
| `Jellyfin.Plugin.ChapterDB.Tests/` | Unit tests (xUnit) with synthetic fixtures |
| `JellyfinTarget.props` | Plugin version and the per-Jellyfin-line build settings |
| `scripts/package.py` | Builds release ZIPs (DLL + `meta.json`), `release.json` and `SHA256SUMS` |
| `scripts/manifest.py` | Builds the Jellyfin plugin repository manifest |
| `tests/smoke/jellyfin-smoke.sh` | Loads a ZIP into a throwaway Jellyfin container and checks it |
| `tests/smoke/mock_chapterdb.py` | A tiny mock ChapterDB API with synthetic answers, for demos and screenshots |

## Build and test

With the .NET SDK for the line you're working on (8 for 10.10, 9 for 10.11, 10 for 12):

```sh
dotnet test Jellyfin.Plugin.ChapterDB.Tests -c Release -p:JellyfinAbi=12
dotnet publish Jellyfin.Plugin.ChapterDB -c Release -p:JellyfinAbi=12 -o out
```

Without a local SDK, or to run every line:

```sh
docker build --target test .              # unit tests on 10.10, 10.11 and 12
docker build --target package -o dist .   # the three release ZIPs in ./dist
tests/smoke/jellyfin-smoke.sh dist/chapterdb_0.7.0.12.zip jellyfin/jellyfin:12.4
```

The smoke test needs Docker, `curl`, `unzip` and Python 3. It removes its container when it's
done. On Windows (Git Bash), set `MSYS_NO_PATHCONV=1`, and `TMPDIR` to a Windows path.

## Trying it against a real server

Use a **throwaway** Jellyfin and generated media, never your real library:

```sh
ffmpeg -f lavfi -i testsrc2=size=640x360:rate=10 -t 600 -c:v libx264 "Demo (2020).mkv"
python3 tests/smoke/mock_chapterdb.py   # answers /v1/match on port 8080 with synthetic chapters
```

Set the plugin URL to the mock (for example `http://<host>:8080`) and any API key. To test
against ChapterDB itself, use your own account and key.

## Conventions

- The plugin must never replace chapters it didn't apply, and never apply approximate matches
  without the user's consent. There are tests for both. Keep them passing.
- No new network destinations, telemetry or data fields without updating
  [privacy.md](privacy.md) in the same change.
- User-facing text: short, plain sentences.

## Releasing

1. Set `<PluginVersion>` in `JellyfinTarget.props`, and move the `CHANGELOG.md` section from
   *unreleased* to the version (`## 0.7.1`).
2. Merge to `main` with CI green.
3. Tag and push: `git tag v0.7.1 && git push origin v0.7.1`.

The [release workflow](../.github/workflows/release.yml) checks the tag against the version and
changelog, runs the full CI including the real-Jellyfin load tests, and creates a GitHub
Release with the three ZIPs, `SHA256SUMS`, `release.json` and `manifest-entries.json`. The
repository URL users add is `https://chapterdb.net/jellyfin/manifest.json`, the one
authoritative manifest: ChapterDB merges the release's entries into it, so it points at the
GitHub release ZIPs. It keeps older releases too, so servers on an older Jellyfin line still
find a build for them.

CI builds with the .NET SDKs pinned in the [Dockerfile](../Dockerfile) and `SOURCE_DATE_EPOCH`
set to the commit time, so `docker build --target package --build-arg SOURCE_DATE_EPOCH=$(git
log -1 --format=%ct) -o dist .` on any machine gives byte-identical ZIPs. Check them against a
release's `SHA256SUMS`.

ZIP packaging is deterministic (fixed file times, and timestamps from the commit), so the ZIPs
change only when the DLLs do.
