# Troubleshooting

Start with the log: **Dashboard → Logs**, newest `log_*.log`, and search for `ChapterDB`. Each
run ends with a summary line such as:

```
ChapterDB: finished. filled=12, no match=340, suggestion waiting for you=3, checked recently=95
```

| Summary key | Meaning |
| --- | --- |
| `filled` / `refreshed` / `retracted` | Chapters added, updated after a correction, or removed after ChapterDB withdrew them |
| `no match` | ChapterDB has nothing for the file yet. It is asked again after 1, 3, 7, 14, then every 30 days. |
| `suggestion waiting for you` | An approximate match is on the Suggestions list |
| `unusable match` | ChapterDB answered, but with nothing this file can use (for example skip markers only) |
| `checked recently` | Skipped: already checked within its re-check interval |
| `dismissed by you` / `accepted earlier` | You rejected or accepted this set before |
| `reset` | Jellyfin replaced the plugin's chapters (for example *Replace all metadata*). The plugin fills the item again. |
| `shared: created` / `confirmed` / `already_submitted` | Sharing results |
| `no ids` | Not shared: the item has no TMDB, TVDB or AniList ID. Identify it in Jellyfin first. |
| `no file` / `unusable file` | Virtual item, missing file, or no running time yet. Run a library scan. |
| `failed` / `identity conflict` | A file couldn't be read, or ChapterDB found the file and title IDs contradict each other. See the warning above the summary. |

## The plugin shows *Malfunctioned* or *Not supported*

- The build doesn't match your Jellyfin line. This usually happens right after upgrading
  Jellyfin from 10.10 to 10.11, or from 10.11 to 12. Reinstall the plugin from the catalog,
  which picks the right build, or download the ZIP for your line. See
  [installation](installation.md#option-2-manual-install).
- If the log shows `Failed to load assembly` or `TypeLoadException` with the correct build,
  please [open an issue](../../../issues) with the log lines and your Jellyfin version.

## "ChapterDB: not configured yet"

The URL or API key is empty. Enter both on the plugin page and click **Save**.

## "ChapterDB rejected the API key for 'read'" (or 'submit')

- The key is wrong, was deleted, or lacks the scope for your mode. **read** is needed to
  enrich, **submit** to contribute. Check the key under **Account → API keys** on ChapterDB.
- Only that operation stops. In *Contribute and enrich*, the other one keeps running.

## "ChapterDB returned HTTP 301" / 308, or every lookup fails at once

The URL is missing `https://`. A bare `chapterdb.net` is treated as `http://chapterdb.net`.
The site redirects that to HTTPS, and the plugin refuses redirects so your key can't be
forwarded. Set the URL to `https://chapterdb.net`.

## "ChapterDB paused read requests until a later scan"

An allowance ran out: the monthly API units, or the daily allowance for misses. Chapters
already applied stay. The plugin tries again on later runs, and lookups resume when the
allowance resets. Check **Account → Usage** on ChapterDB, and see [membership.md](membership.md).

## "a run is already in progress"

The after-scan run and the daily run overlap. Only one runs at a time and the second one
skips. Accept, Reject and Undo also wait for a run to finish: if the page says *Not possible
right now*, try again when the task is done.

## No chapters appear for a file I know is on ChapterDB

- **Your file already has chapters.** The plugin never replaces chapters embedded in a file,
  or chapters you edited. Check the item's **Scenes** section, or the chapter list in the player.
- **It's on the Suggestions list.** Matches from another copy of the title wait for you there.
- **Your copy is a different release.** Exact matches need the same file. Sharing your
  version's chapters, or adding them on ChapterDB, helps the next person.
- **It was checked recently.** Misses back off for up to 30 days. Changing a lookup setting
  (for example toggling *Include pending chapter sets*) starts a fresh check.
- **The item has no provider IDs.** Approximate matches need TMDB, TVDB or AniList IDs. Make
  sure the item is identified in Jellyfin.

## Chapters appear but skip buttons don't

- Skip markers exist only if ChapterDB's set includes intro, credits, recap or preview markers
  *and* the plugin applied that set.
- On Jellyfin 10.11 and later, check that **ChapterDB** is enabled under the library's **Media
  segment providers**.
- Check your client: skip buttons need a client with media segment support, and the segment
  action set in its playback settings.
- Run **Scheduled Tasks → Media Segment Scan** once.

## Wrong chapters were applied

Use **Undo** on the plugin page. The item gets back what it had before, and the same chapters
won't be applied again. Please also report the set on ChapterDB so it gets fixed for everyone.
If this happens with approximate matches, turn off *Advanced: also apply high-confidence
approximate matches*.

## Getting more detail

Set the plugin's log level to Debug by adding this to Jellyfin's `logging.json` under
`Serilog:MinimumLevel:Override`, then restart:

```json
"Jellyfin.Plugin.ChapterDB": "Debug"
```

When you open an issue, include the Jellyfin version, the plugin version (**Dashboard →
Plugins**), how Jellyfin is installed (Docker, package, Windows…), and the `ChapterDB` log
lines. **Remove your API key** if it appears anywhere.
