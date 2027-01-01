# Installation

## Before you start

- **Jellyfin 10.10.3 or newer**: 10.10, 10.11 or 12. Check **Dashboard → General** (or the
  version shown under the server name in the dashboard).
- **A ChapterDB account and API key.** Sign up at [chapterdb.net](https://chapterdb.net), then
  create a key under **Account → API keys**:
  - **read**: needed to fill in chapters (the default mode);
  - **submit**: needed only if you want to share chapters from your files;
  - a free account has one key, so give it both scopes if you plan to do both.
- Your Jellyfin server must be able to reach `https://chapterdb.net` over HTTPS (outbound port 443).

## Option 1: plugin repository (recommended)

Installing from a repository gives you update notifications and installs the right build for
your Jellyfin version automatically.

1. Open **Dashboard → Plugins → Repositories**, click **+**, and add:
   - **Repository name:** `ChapterDB`
   - **Repository URL:** `https://chapterdb.net/jellyfin/manifest.json`
2. Open **Dashboard → Plugins → Catalog**, find **ChapterDB** under *Metadata*, and click
   **Install**.
3. **Restart Jellyfin.** The plugin is not active until the server restarts.
4. [Configure the plugin](configuration.md): **Dashboard → Plugins → ChapterDB**.

> This is the only repository URL for the plugin. It lists the builds published on this
> project's [GitHub releases](https://github.com/chapterdb/jellyfin-plugin/releases), so an
> installation set up with an earlier version keeps updating without any change. Add it once:
> two repositories with the same plugin would list it twice in the catalog.

## Option 2: manual install

Use this if your server cannot reach GitHub or you prefer to pin a version.

1. Download the ZIP for your Jellyfin line from the
   [latest release](../../../releases/latest):

   | Your Jellyfin | File |
   | --- | --- |
   | 10.10.x | `chapterdb_<version>.10.zip` |
   | 10.11.x | `chapterdb_<version>.11.zip` |
   | 12.x | `chapterdb_<version>.12.zip` |

   A build for one line does not load on another: each Jellyfin line runs a different .NET
   version and plugin API.
2. Optional: check the file against `SHA256SUMS` from the same release
   (`sha256sum -c SHA256SUMS --ignore-missing`).
3. Stop Jellyfin and unzip into a new folder inside Jellyfin's `plugins` folder, for example
   `plugins/ChapterDB_0.7.0.12/`. The folder must contain `Jellyfin.Plugin.ChapterDB.dll`
   and `meta.json`.

   | Installation | Plugins folder |
   | --- | --- |
   | Docker (official image) | `/config/plugins` |
   | Debian/Ubuntu package | `/var/lib/jellyfin/plugins` |
   | Windows | `%ProgramData%\Jellyfin\Server\plugins` (or `%LocalAppData%\jellyfin\plugins`) |
   | macOS | `~/.local/share/jellyfin/plugins` |

4. Start Jellyfin. **Dashboard → Plugins** should list ChapterDB as *Active*.

Remove older `ChapterDB_*` folders when you install a newer version manually.

## Docker

Nothing Docker-specific is needed: install from the repository as above. Plugins live in the
`/config` volume, so they survive container updates. If you install manually, put the folder
in the host directory mounted as `/config/plugins`, and make sure the user Jellyfin runs as
can read it.

## Upgrading

- **From the repository:** Jellyfin shows the update under **Dashboard → Plugins**, and
  installs it automatically if automatic updates are on. Restart to finish.
- **When you upgrade Jellyfin to a new line** (for example 10.10 → 10.11): the old build stops
  loading, and Jellyfin marks it *Not supported* or *Malfunctioned*. Install the plugin again
  from the catalog to get the build for the new line. Your settings and the plugin's records
  are kept.
- Settings from older versions carry over. See [CHANGELOG.md](../CHANGELOG.md) for what changes
  in each release.

## Removing the plugin

1. Optional: undo the chapters ChapterDB applied. On the plugin page, use **Undo** in
   *Chapters ChapterDB applied*. Chapters already applied otherwise stay on your items.
2. **Dashboard → Plugins → ChapterDB → Uninstall**, then restart Jellyfin.
3. The plugin's records (`plugins/Jellyfin.Plugin.ChapterDB/state.json`) and settings
   (`plugins/configurations/Jellyfin.Plugin.ChapterDB.xml`) can be deleted afterwards.
4. Delete the API key on your ChapterDB account if you no longer need it.
