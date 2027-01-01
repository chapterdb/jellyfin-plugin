# Troubleshooting

Start with **Dashboard → Plugins → ChapterDB → Status**: it shows how the last run ended, what
it did, the problems it met and the allowance ChapterDB reported. **Test connection** checks the
URL and key without using any allowance.

For more, open the log: **Dashboard → Logs**, newest `log_*.log`, and search for `ChapterDB`.
Each run ends with a summary line such as:

```
ChapterDB: finished (102 requests, 15 returned chapters). filled=12, no match=87, suggestion waiting for you=3, checked recently=340
```

| Summary key | Meaning |
| --- | --- |
| `filled` / `refreshed` / `retracted` | Chapters added, updated after a correction, or removed after ChapterDB withdrew them |
| `no match` | ChapterDB has nothing for the file yet. It is asked again after 1, 3, 7, 14, then every 30 days. |
| `suggestion waiting for you` | An approximate match is on the Suggestions list |
| `unusable match` | ChapterDB answered, but with nothing this file can use |
| `skip markers only` | An exact match with skip markers but no chapters: the file got skip segments |
| `skip markers for own chapters` / `no markers` / `no usable markers` | Files with their own chapters: got ChapterDB's skip markers / ChapterDB has nothing / only an approximate match, which is not used for markers |
| `checked recently` | Skipped: already checked within its interval (misses back off; matched files follow **Check matched files for corrections**) |
| `forgotten (no longer in the library)` | Items removed from Jellyfin were dropped from the plugin's state |
| `dismissed by you` / `accepted earlier` | You rejected or accepted this set before |
| `reset` | Jellyfin replaced the plugin's chapters (for example *Replace all metadata*). The plugin fills the item again. |
| `shared: created` / `confirmed` / `already_submitted` | Sharing results |
| `no ids` | Not shared: the item has no TMDB, TVDB or AniList ID. Identify it in Jellyfin first. |
| `no file` / `unusable file` | Virtual item, missing file, or no running time yet. Run a library scan. |
| `failed` / `identity conflict` | A file couldn't be read, a lookup failed (server error, timeout, unreadable answer), or ChapterDB found the file and title IDs contradict each other. See the warnings above the summary. The rest of the run goes on. |

## "ChapterDB failed 10 lookups in a row … the run stopped"

ChapterDB was unreachable or answering with errors, so the run stopped instead of failing every
remaining item. Nothing already applied is changed. Check **Test connection**, your server's
network or proxy, and [ChapterDB's status](https://chapterdb.net); the next run carries on.

## The plugin shows *Malfunctioned* or *Not supported*

- The build doesn't match your Jellyfin line. This usually happens right after upgrading
  Jellyfin from 10.10 to 10.11, or from 10.11 to 12. Reinstall the plugin from the catalog,
  which picks the right build, or download the ZIP for your line. See
  [installation](installation.md#option-2-manual-install).
- If the log shows `Failed to load assembly` or `TypeLoadException` with the correct build,
  please [open an issue](../../../issues) with the log lines and your Jellyfin version.

## "ChapterDB: not configured yet"

No API key is saved. Enter one on the plugin page, click **Test connection**, then **Save**.

## "ChapterDB rejected the API key for 'read'" (or 'submit')

- The key is wrong, was deleted, or lacks the scope for your mode. **read** is needed to
  enrich, **submit** to contribute. Check the key under **Account → API keys** on ChapterDB.
- Only that operation stops. In *Contribute and enrich*, the other one keeps running.

## "ChapterDB returned HTTP 308, a redirect to …"

The server answered with a redirect, usually because the URL starts with `http://`. The plugin
never follows redirects, so your key can't be forwarded elsewhere, and it stops the run. Set the
URL to the address in the message (for the public service, `https://chapterdb.net`). A host name
without a scheme already means `https://`.

## The Status shows "state.json could not be read"

The plugin's record of what it applied was damaged (for example by a full disk). It kept the
damaged file as `state.json.corrupt` and used `state.json.bak`, the copy from the start of the
previous run, so at most one run's changes are lost. If there was no backup it started again:
files are fingerprinted and looked up again, and earlier rejections and undo history are lost.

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
- **It was checked recently.** Misses back off for up to 30 days, and matched files are checked
  for corrections on the schedule you chose. Changing a lookup setting (for example toggling
  *Include pending chapter sets*) starts a fresh check of every file.
- **The item has no provider IDs.** Approximate matches need TMDB, TVDB or AniList IDs. Make
  sure the item is identified in Jellyfin.

## Chapters appear but skip buttons don't

- Skip markers exist only if ChapterDB's set includes intro, credits, recap or preview markers
  *and* the plugin applied that set, or it is an exact match for the file (see
  [configuration](configuration.md#skip-markers-media-segments)).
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
