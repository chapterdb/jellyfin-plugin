# Privacy

This page lists exactly what the plugin sends, what it stores on your server, and where to find
what ChapterDB keeps. The plugin is open source, so you can check every line.

## Where the plugin connects

The plugin connects to the ChapterDB URL in its settings (`https://chapterdb.net`
unless you change it) for lookups, (if you turned sharing on) submissions, the key check behind
**Test connection** (`GET /v1/keys/current`, which sends only the key), and the plans line on the
settings page (`GET /v1/membership`, which sends nothing: no key, no headers of its own).

Its only other request is the **update check**: a plain `GET https://chapterdb.net/downloads/plugins.json`,
the public list of plugin releases, at most once a day during a scheduled run and when you open the
settings page (at most once an hour). It sends no API key, no identifiers and no headers of its own;
the plugin compares the list with its own version on your server. If the check fails (for example,
the server is offline) nothing happens, and an old version keeps working as before. Jellyfin also
checks for plugin updates through the repository you added. There is no telemetry or analytics.
The plugin refuses HTTP redirects, so your API key can't be forwarded to another host.

Every request carries your **API key** (header `X-API-Key`), a `User-Agent` naming the plugin
version, and a header saying which match features the plugin understands. ChapterDB sees your
server's public IP address, as with any web request. ChapterDB's traffic passes through Cloudflare.

## For each lookup (`POST /v1/match`)

| Field | Example | Why |
| --- | --- | --- |
| File fingerprint | `8e245d9679d31e12` | Finds chapters for your exact file. An OpenSubtitles-style hash of the file size and the first and last 64 KiB. It can't be used to rebuild the file. |
| File size and running time | `1468006400`, `5421000` ms | Confirms the match and finds copies with the same running time. |
| Title IDs | TMDB, TVDB or AniList ID; for episodes the series IDs, season and episode numbers, and the episode's own TVDB, TMDB and IMDb IDs when Jellyfin has them | Finds chapters made for other copies of the same title. |
| Your lookup settings | include pending sets, allow approximate matches | Decides which matches ChapterDB may return. |

Which files are looked up: files with no chapters or only Jellyfin's generated ones, files with
chapters from ChapterDB (to follow corrections), and, while **Add skip markers to files that
have their own chapters** is on (the default for new installations; off after updating from 0.6
until you turn it on), files with chapters of their own, to find their skip markers. With that
option off, files with their own chapters are never looked up.

A lookup does **not** send file names, folder names, paths, the movie's or episode's title
text, your Jellyfin user names, watch history or anything about your users or devices.

Lookups do tell ChapterDB which titles are on your server, through the IDs and fingerprints.
ChapterDB's [Privacy Policy](https://chapterdb.net/legal/privacy) (section *Media server
lookups*) describes what it keeps: for each file, the last match it served your account
(fingerprint and chapter set), so chapters it gave you aren't counted as new evidence when they
come back. It also keeps usage counters for your allowance and aggregate match statistics.
Aggregate statistics identify files only by a keyed hash, with no account attached.

## When sharing is on

In a contribute mode, the plugin also submits, for each eligible file:

| Field | Example |
| --- | --- |
| Chapter start times and names | `00:00 Opening`, `04:12 The Heist` |
| File fingerprint, size and running time | as above |
| Title IDs, season and episode | as above |
| For movies: the title and year as Jellyfin has them | `Heat`, `1995` |
| Source and edition labels derived from the file name | `bluray`, `Extended` |
| Where the chapters came from | `embedded` (the file's own chapter track) |

Only the derived labels leave your server, never the file name itself. For example,
`Heat (1995) Extended 1080p BluRay.mkv` is sent as `source: bluray`, `edition: Extended`.
Chapters the plugin got from ChapterDB are never sent back. Submissions are linked to your
ChapterDB account. The Privacy Policy section *Contributions and community activity* explains
what ChapterDB stores and shows about them.

## What the plugin stores on your server

| File | Contents |
| --- | --- |
| `plugins/configurations/Jellyfin.Plugin.ChapterDB.xml` | Settings, **including the API key in plain text**, like other Jellyfin plugin settings. Anyone with read access to Jellyfin's config folder can see it. The dashboard never sends the key back to a browser: the settings page only says whether one is saved. |
| `plugins/Jellyfin.Plugin.ChapterDB/state.json` (and `state.json.bak`) | Per Jellyfin item: file path, size, modification time and fingerprint; the chapter set it applied and the chapters it replaced; skip markers; pending suggestions; last check time; a hash of what was shared. The file path stays on your server. |
| `plugins/Jellyfin.Plugin.ChapterDB/status.json` | The last run's counts, short error messages, the last allowance headers and, when the run stopped at the allowance, ChapterDB's upgrade offer. No key, paths or item names. |
| `plugins/Jellyfin.Plugin.ChapterDB/update.json` | When the update check last ran and the newer release it found (version, date, release notes). |

Only Jellyfin administrators can open the plugin page and use its API (Suggestions, Undo,
Status, Update, Plans, Test connection, key changes). The plugin never sends Jellyfin user names, passwords,
API tokens or other credentials of your media server anywhere. Error messages it logs or shows
never contain the API key.

The plugin's settings and behaviour don't decide what ChapterDB allows: allowances, scopes and
access are checked by ChapterDB's server for every request, so changing the plugin can't raise
them.

## Your choices

- Keep sharing off (the default) and the plugin only reads from ChapterDB.
- Use **Contribute only** to share without making lookups.
- Remove the API key or uninstall the plugin to stop all requests.
- Ask ChapterDB for a copy of your data or to delete your account:
  [chapterdb.net/legal](https://chapterdb.net/legal).
