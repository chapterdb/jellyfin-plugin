# Configuration

Open **Dashboard → Plugins → ChapterDB**. Change the settings and click **Save**. Lookups
run after every library scan, once a day, and when you start **Dashboard → Scheduled Tasks →
ChapterDB → Fetch chapters from ChapterDB** by hand.

![The ChapterDB settings page](screenshots/settings.png)

## Settings

| Setting | Default | What it does |
| --- | --- | --- |
| **ChapterDB URL** | *(empty)* | Enter `https://chapterdb.net`. Always include `https://`: a URL without a scheme is treated as `http://`, and the plugin refuses redirects, so lookups would fail. |
| **API key** | *(empty)* | A key from your ChapterDB account. **read** for filling chapters, **submit** for sharing, both for combined mode. The key is sent only to the URL above. |
| **Synchronization mode** | Enrich library only | See [modes](#synchronization-modes). |
| **Allow approximate chapter matches** | On | Also ask for chapters from *other copies* of the title (same running time, or PAL speed-up). These are only offered as [suggestions](#suggestions-and-undo) unless the next option is on. |
| **Advanced: also apply high-confidence approximate matches** | Off | Apply approximate matches automatically when ChapterDB rates them *high confidence*. In ChapterDB's tests these were right about 88% of the time, so roughly 1 in 8 may be out of sync. Matches rated *possible* are never applied automatically. |
| **Include pending chapter sets** | On | Use chapter sets that are still collecting confirmations. Verified sets are preferred when both exist. Turn off to use only verified sets. |

## Synchronization modes

| Mode | API key scopes | What a run does |
| --- | --- | --- |
| **Enrich library only** (default) | read | Fills in missing chapters, offers suggestions, and follows corrections to chapters it applied. |
| **Contribute only** | submit | Shares chapters found in your files. Makes no lookups and changes nothing in your library. Chapters applied earlier stay but are no longer refreshed. |
| **Contribute and enrich** | read, submit | Both: shares your files' chapters and fills in the rest. |

If ChapterDB refuses the key for one scope, or an allowance runs out, only that operation
stops for the rest of the run. The other one carries on. The next run tries again.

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

Suggestions are checked again daily, so a corrected or withdrawn set updates or removes them.

## Skip markers (media segments)

When ChapterDB's chapters for a file include intro, recap, credits or preview markers, the
plugin offers them to Jellyfin as media segments (Intro, Recap, Outro, Preview). Clients that
support media segments can then show skip buttons.

- Segments are only provided for files whose chapters came from ChapterDB. Files that keep
  their own chapters do not get ChapterDB skip markers.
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

Don't delete `state.json` while the plugin is installed. Without it the plugin forgets what it
applied: it then treats those chapters as yours, never updates or removes them, and in a
contribute mode would offer them back to ChapterDB as your files' own chapters.
