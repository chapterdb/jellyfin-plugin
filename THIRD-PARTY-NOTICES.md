# Third-party notices

The plugin's release ZIPs contain only `Jellyfin.Plugin.ChapterDB.dll` and `meta.json`.
Everything else the plugin uses is provided by the Jellyfin server at runtime.

| Component | Used for | License | Shipped in the ZIP |
| --- | --- | --- | --- |
| Jellyfin.Controller, Jellyfin.Model (10.10.3 / 10.11.0 / 12.0.0) | Plugin API | GPL-3.0-only | No (provided by Jellyfin) |
| ASP.NET Core / .NET runtime | Settings-page API controller, HTTP | MIT | No (provided by Jellyfin) |
| Packages Jellyfin's packages depend on, used at build time only: Jellyfin.Common, .Data, .Extensions, .Naming, .Database.Implementations, .MediaEncoding.Keyframes | (build only) | GPL-3.0-only | No |
| Microsoft.Extensions.*, Microsoft.EntityFrameworkCore.*, System.Text.Json, System.Threading.Tasks.Dataflow, NEbml | (build only) | MIT | No |
| Polly, Polly.Core | (build only) | BSD-3-Clause | No |
| BitFaster.Caching, Diacritics | (build only) | MIT | No |
| ICU4N, ICU4N.Transliterator, J2N | (build only) | Apache-2.0 | No |
| xunit, xunit.runner.visualstudio | Tests only | Apache-2.0 | No |
| Microsoft.NET.Test.Sdk | Tests only | MIT | No |

The full list per Jellyfin line, with versions, is produced by
`dotnet list Jellyfin.Plugin.ChapterDB/Jellyfin.Plugin.ChapterDB.csproj package --include-transitive`.
All of these licenses are compatible with the GPL-3.0.

Because the plugin links against Jellyfin's GPL-3.0-only packages, the plugin is licensed under
GPL-3.0-or-later, and its binaries are distributed under GPL-3.0. (The Jellyfin server's own
repository carries the GPL-2.0 text while its NuGet packages declare GPL-3.0-only; Jellyfin's
official plugins are GPL-3.0, and this plugin follows them.)

The OpenSubtitles hash algorithm used for file fingerprints is a public, widely implemented
algorithm. This plugin's implementation is original.

The screenshots in `docs/screenshots` show Jellyfin's web interface (GPL-2.0) with synthetic
test media and a mock ChapterDB service.
