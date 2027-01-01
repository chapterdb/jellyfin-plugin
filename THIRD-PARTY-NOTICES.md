# Third-party notices

The plugin's release ZIPs contain only `Jellyfin.Plugin.ChapterDB.dll` and `meta.json`.
Everything else the plugin uses is provided by the Jellyfin server at runtime.

| Component | Used for | License | Shipped in the ZIP |
| --- | --- | --- | --- |
| Jellyfin.Controller, Jellyfin.Model (10.10.3 / 10.11.0 / 12.0.0) | Plugin API | GPL-3.0-only | No (provided by Jellyfin) |
| ASP.NET Core / .NET runtime | Settings-page API controller, HTTP | MIT | No (provided by Jellyfin) |
| xunit, xunit.runner.visualstudio | Tests only | Apache-2.0 | No |
| Microsoft.NET.Test.Sdk | Tests only | MIT | No |

Because the plugin links against Jellyfin's GPL-3.0 packages, the plugin is licensed under
GPL-3.0-or-later, and its binaries are distributed under GPL-3.0.

The OpenSubtitles hash algorithm used for file fingerprints is a public, widely implemented
algorithm. This plugin's implementation is original.

The screenshots in `docs/screenshots` show Jellyfin's web interface (GPL-2.0) with synthetic
test media and a mock ChapterDB service.
