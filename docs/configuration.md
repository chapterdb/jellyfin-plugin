# Configuration

Open **Dashboard → Plugins → ChapterDB**. Change the settings and click **Save**. Lookups
run after every library scan, once a day, and when you start **Dashboard → Scheduled Tasks →
ChapterDB → Fetch chapters from ChapterDB** by hand.

![The ChapterDB settings page](screenshots/settings.png)

## Settings

| Setting | Default | What it does |
| --- | --- | --- |
| **ChapterDB URL** | `https://chapterdb.net` | The public service. Change it only for a server of your own. A host name without a scheme means `https://`. Redirects are never followed (the key must not go anywhere else): if the server redirects, the run stops and the status says which address to use. |
| **API key** | *(none)* | A key from your ChapterDB account. **read** for filling chapters, **submit** for sharing, both for combined mode. The key is sent only to the URL above. It is **write-only**: once saved it is never shown or sent back to a browser; type a new one to replace it, or use **Remove saved key**. |
| **Test connection** | | Checks the URL and key with ChapterDB's key check, which uses **no** allowance, and shows the account, the key's scopes, the allowance left and any warnings (missing scope, unencrypted `http://`). It tests what is typed in the fields, so you can test a key before saving it. |
| **Mode** | Fill my library | See [modes](#synchronization-modes). |
| **Check matched files for corrections** | Every month | How often a file that already has a ChapterDB answer (chapters, a suggestion or skip markers) is looked up again: every week, every month, every 3 months, or only when the file changes (files ChapterDB has nothing for still follow their own 1, 3, 7, 14, 30-day backoff, free of units). Every lookup that returns chapters uses one unit of your allowance, so this sets most of the plugin's monthly use; see [membership.md](membership.md). |
| **Allow approximate chapter matches** | On | Also ask for chapters from *other copies* of the title (same running time, or PAL speed-up). These are only offered as [suggestions](#suggestions-and-undo) unless the next option is on. |
| **Advanced: also apply high-confidence approximate matches** | Off | Apply approximate matches automatically when ChapterDB rates them *high confidence*. In ChapterDB's tests these were right about 88% of the time, so roughly 1 in 8 may be out of sync. Matches rated *possible* are never applied automatically. |
| **Include pending chapter sets** | On | Use chapter sets that are still collecting confirmations. Verified sets are preferred when both exist. Turn off to use only verified sets. |
| **Add skip markers to files that have their own chapters** | On for new installations; **off after updating from 0.6** | Files with chapters of their own keep them, but still get ChapterDB's intro, credits, recap and preview markers for that exact file as media segments. This sends those files to ChapterDB for lookup (the same data as any lookup, never names or paths), and each one ChapterDB has markers for uses a unit, then about one a month for correction checks. Installations updated from 0.6 start with it off, so the update adds no API use until you choose it. See [skip markers](#skip-markers-media-segments). |

## Status

The **Status** section shows the last run (when, how it ended, what it did per item), the
allowance ChapterDB reported in its last answer, the problems it met, and an estimate of the
plugin's monthly use from what your files' last lookups returned.

## Synchronization modes

| Mode | API key scopes | What a run does |
| --- | --- | --- |
| **Enrich library only** (default) | read | Fills in missing chapters, offers suggestions, and follows corrections to chapters it applied. |
| **Contribute only** | submit | Shares chapters found in your files. Makes no lookups and changes nothing in your library. Chapters applied earlier stay but are no longer refreshed. |
| **Contribute and enrich** | read, submit | Both: shares your files' chapters and fills in the rest. |

If ChapterDB refuses the key for one scope, or an allowance runs out, only that operation
stops for the rest of the run. The other one carries on. The next run tries again.

One failed lookup (a server error after three retries, a timeout after 30 seconds, or an answer
the plugin can't read) skips only that item. After 10 failures in a row the run stops, since
ChapterDB is then probably unreachable, and the next run carries on.

## Which items the plugin changes

The plugin only writes chapters to a movie or episode that has:

- **no chapters at all**;
- **only Jellyfin's generated placeholder chapters** ("Chapter 1", "Chapter 2"… at the
  interval set in **Dashboard → Playback**). The plugin first checks with a media probe that
  the file has no embedded chapters; or
- **chapters the plugin itself applied earlier**, and which nobody has edited since.

Chapters embedded in the file, chapters you edited, and any other existing chapters are never
replaced or deleted.

When ChapterDB corrects a set, items with unchanged ChapterDB chapters get the correction.
When ChapterDB withdraws a set, the plugin removes its chapters and puts back what the item
had before. If Jellyfin itself replaces the chapters, for example after **Refresh metadata →
Replace all metadata**, the plugin notices and fills the item again.

## Suggestions and Undo

![Suggestions and Undo](screenshots/suggestions-and-undo.png)

Below the settings:

- **Suggestions waiting for you** lists approximate matches that were not applied
  automatically. Each shows the item's current chapters beside the proposed ones, the
  confidence, and why ChapterDB thinks it fits.
  - **Accept** applies the chapters. This is refused if the file or its chapters changed
    since the suggestion was made.
  - **Reject** hides the suggestion until ChapterDB's chapters for that title change.
- **Chapters ChapterDB applied** lists every item the plugin changed. **Undo** puts back what
  the item had before and stops the same chapters from being applied again. Items whose
  chapters were edited since are left alone.

Suggestions are checked again on the same schedule as matched files (**Check matched files
for corrections**), so a corrected or withdrawn set updates or removes them.

## Skip markers (media segments)

When ChapterDB's chapters for a file include intro, recap, credits or preview markers, the
plugin offers them to Jellyfin as media segments (Intro, Recap, Outro, Preview). Clients that
support media segments can then show skip buttons.

- Files whose chapters came from ChapterDB get the markers of the same set.
- Files with **no chapters** get the markers of an **exact** match even when that match has no
  chapters, only markers.
- Files with **chapters of their own** keep them and, with **Add skip markers to files that have
  their own chapters** on, get the markers of an exact match for that file (or a high-confidence
  one if you allowed those to apply without asking). These lookups run after everything else in
  a run, so they never use the allowance before files that need chapters.
- Markers from approximate matches are never used on their own: those are suggestions.
- Skip markers are never added as chapters.
- In Jellyfin 10.11 and later, media segment providers can be enabled per library under
  **Dashboard → Libraries → (library) → Media segment providers**. Make sure **ChapterDB** is
  enabled there. Jellyfin's **Media Segment Scan** task, or the plugin's own run, refreshes
  them.
- Whether a skip button appears, and whether it skips automatically, is a client setting. In
  Jellyfin's web client it is under **Settings → Playback → Media segments**.
- If you also use another segment plugin, such as Intro Skipper, Jellyfin may store segments
  from both. Disable one of them for a library if you see duplicate skip prompts.

## Sharing chapters

In a contribute mode, the plugin submits the chapters in your files to ChapterDB so others with
the same release get them. It only shares:

- files with at least two chapters that did not come from ChapterDB;
- not Jellyfin's generated placeholders;
- each file once, unless its chapters change.

What is sent is listed in [privacy.md](privacy.md#when-sharing-is-on). Submissions never use
your API allowance. ChapterDB reviews submissions before they become verified.

## Where the plugin keeps its data

| File | Contents |
| --- | --- |
| `plugins/configurations/Jellyfin.Plugin.ChapterDB.xml` | Settings, including the API key |
| `plugins/Jellyfin.Plugin.ChapterDB/state.json` | Per item: file fingerprint, size and modification time, what was applied and what it replaced, skip markers, pending suggestions, last check time |
| `plugins/Jellyfin.Plugin.ChapterDB/state.json.bak` | A copy of `state.json` from the start of the previous run, used if `state.json` becomes unreadable |
| `plugins/Jellyfin.Plugin.ChapterDB/status.json` | The last run's summary for the Status section: counts, short error messages and the last allowance headers. No key, no paths, no item names |

Items removed from the library are forgotten after a run that saw every item.

Don't delete `state.json` while the plugin is installed. Without it the plugin forgets what it
applied: it then treats those chapters as yours, never updates or removes them, and in a
contribute mode would offer them back to ChapterDB as your files' own chapters.
