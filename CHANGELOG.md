# ChapterDB plugin changelog

## 0.8.0 (0.8.0.10, 0.8.0.11, 0.8.0.12)

**Update notice**
- The settings page says when a newer ChapterDB plugin is available for your Jellyfin
  line: "Update available: ChapterDB x.y.z", what's new, and how to update (the
  ChapterDB repository in **Dashboard → Plugins → Catalog** offers it too). The log says
  it once per new version. The plugin reads the public release list
  `https://chapterdb.net/downloads/plugins.json` with a plain GET (no API key, no
  identifiers) at most once a day during a scheduled run, and when the settings page
  opens (at most once an hour). Offline or on any error nothing happens; old versions are
  never disabled.

**Allowance**
- **Upgrade offer when the allowance runs out.** When ChapterDB stops lookups because
  the monthly allowance (or the read burst limit) is used up, newer servers say which
  plan comes next. The plugin logs that once per run, for example "ChapterDB monthly
  allowance used (500/500). Supporter gives 25,000/month for $4.99/month:
  https://chapterdb.net/...", and the settings page's Status shows it until a run no
  longer hits the limit. The link is only clickable when it points at chapterdb.net or
  your ChapterDB server. Older servers: nothing changes. No extra requests and no
  retries.
- The settings page shows the server's plans on one line (API units a month per plan,
  read from the server's public `GET /v1/membership` with no API key, cached for an
  hour) with a "Compare plans" link; just the link when the server doesn't answer.

## 0.7.0 (0.7.0.10, 0.7.0.11, 0.7.0.12)

First release from the standalone public repository,
[chapterdb/jellyfin-plugin](https://github.com/chapterdb/jellyfin-plugin), under
GPL-3.0-or-later. Includes everything listed under 0.6.1, which was never published. The
source of every earlier release is published too (see the README). The repository URL
`https://chapterdb.net/jellyfin/manifest.json` is unchanged.

**Allowance use**
- **Matched files are checked for corrections monthly, not daily.** New setting
  *Check matched files for corrections*: every week, every month (default), every
  3 months, or only when the file changes. Each lookup that returns chapters uses
  one unit of the account's allowance, so 0.6 used about 30 units a month for every
  matched file (a free account could keep about 16 matched files up to date); with
  the monthly default it is about 1 (about 450 to 500 files on the same allowance).
  Suggestions follow the same schedule. New files are still looked up at once, and
  a changed file or changed lookup settings still cause a fresh lookup.
- Identical lookups in one run (the same file in two libraries) are sent once.
- The settings page shows the last run, the allowance ChapterDB reported
  (`X-RateLimit-*` headers) and an estimate of monthly use.

**Fixes**
- Fixed the plugin failing to load on real Jellyfin servers
  (`AmbiguousMatchException` on `GetItemById`; the plugin showed as Malfunctioned).
- A host name without a scheme now means **https**, and new installs point at
  `https://chapterdb.net`. An empty saved URL becomes the public service once.
  Plain `http://` URLs still work for servers on your own network; the connection
  test warns about them.
- A redirect (e.g. http to https) now stops the run with a message naming the
  address to use, instead of failing every item with "HTTP 308". Redirects are still
  never followed, so the API key is never sent to another address.
- One failed lookup (server error, timeout, malformed answer) no longer ends the
  whole run: the item is skipped and the run goes on. After 10 failures in a row the
  run stops and the next one carries on. Requests time out after 30 seconds; server
  errors are retried after 2, 4 and 8 seconds.
- Files with chapters of their own can now get ChapterDB's skip markers (new
  option: **on for new installations, off when updating from 0.6 or earlier** until you turn it
  on, because it adds lookups that use your allowance): intro, credits, recap and preview segments for that exact
  file, without touching the chapters. These lookups run after all others. An exact
  match that has only skip markers now gives segments too (it used to count as a miss).
  **This means files with their own chapters are now looked up too** (fingerprint, size,
  running time and title IDs, as for any lookup): once at first, then on the correction
  schedule when ChapterDB has an answer, or on the miss backoff when it has none. Lookups that
  find markers use a unit; those that find nothing don't. Turn the option off to keep such
  files out of lookups entirely, as before.
- Changed skip markers (including a replaced file's old ones) are refreshed in Jellyfin. The
  refresh is remembered in `state.json` until it has run, so a stopped, failed or crashed run
  can't leave stale skip buttons behind. A failure saving the run status can no longer leave
  the plugin "busy" until Jellyfin restarts.
- A run that ends early (stopped, or an unexpected error) saves what it found first, so the
  next run doesn't look the same files up, and use units, again.
- An unreadable `state.json` is kept as `state.json.corrupt` and the backup from the
  start of the previous run is used; the problem is logged and shown on the settings
  page. Items removed from the library are forgotten after a complete run. The state
  is saved every 30 seconds during a run instead of every 100 items.
- The User-Agent carries the real plugin version.

**Settings page**
- Redesigned in Jellyfin's own style: Connection, mode, lookups and allowance, skip
  markers, contributing, status, suggestions and undo.
- **Test connection** checks the URL and key with ChapterDB's free key check
  (`GET /v1/keys/current`, uses no allowance) and shows the account, the key's
  scopes, the remaining allowance and warnings (no "read" scope, no "submit" scope
  while contributing, unencrypted http).
- The API key is **write-only** in the dashboard: it is saved on the server but never
  sent back to a browser. A saved key can be replaced or removed.

## 0.6.1 (never published; superseded by 0.7.0)

- **Only exact matches are applied automatically.** Chapters from another copy
  of the title (runtime or PAL matches, reviewed or not) are no longer applied
  on their own: in ChapterDB's tests about 28% of them had a different chapter
  layout. Existing installations get this too. Chapters applied earlier stay
  until ChapterDB's answer for the file changes.
- New advanced option, off by default: *also apply high-confidence approximate
  matches* (rated by the server; about 88% right in ChapterDB's tests). Matches
  rated "possible", and matches from servers that don't rate them, are never
  applied.
- **Suggestions page** (Dashboard → Plugins → ChapterDB): matches that were not
  applied automatically wait there. Each shows the item's current chapters beside
  the proposed ones, the confidence and an explanation, and which entries are
  chapters and which are skip markers. Accept applies the chapters (refused if the
  item or its chapters changed since). Reject keeps that suggestion away until
  ChapterDB's chapters for it change.
- **Undo**: chapters the plugin applied can be undone from the same page. The
  item gets back what it had before, and the same chapters are not applied again.
  Chapters edited since are left alone.
- Chapters you or your files provided are never replaced (unchanged): suggestions
  only exist for items with no chapters, Jellyfin's generated ones, or ChapterDB's own.
- The plugin tells the server it understands match confidence
  (`X-ChapterDB-Capabilities`). A server set to give older clients exact matches
  only still sends this version approximate matches, which it offers as suggestions.
- A suggestion is looked up again daily, like any match, so a corrected or withdrawn
  set updates or removes it. Undo never restores chapters onto a file that was
  replaced since.
- Skip markers are never applied as chapters (unchanged).

- Files ChapterDB has nothing for are asked about less often: 1, 3, 7, 14,
  then every 30 days while the file stays unchanged (spread by up to 10% per
  file), instead of every day. A match, a changed file or changed lookup
  settings start again at a day. Skip-marker-only answers count as misses.
  Files with chapters from ChapterDB are still rechecked daily (changed in 0.7.0).
- Shared chapters now say they were read from the file's own chapter track
  (`source_kind: embedded`), so ChapterDB can record where the names came from.
  Files already shared are not sent again: the record of what was shared hashes
  the same fields as before.

## 0.6.0 (0.6.0.10, 0.6.0.11, 0.6.0.12)

- **Works on Jellyfin 10.11 and 12.** 0.5.0.0 was built only for Jellyfin 10.10,
  and newer servers refused to load it ("Failed to load assembly ... Disabling
  plugin"). The plugin is now built once per Jellyfin line: 0.6.0.10 for 10.10
  (.NET 8), 0.6.0.11 for 10.11 (.NET 9) and 0.6.0.12 for 12 (.NET 10). The
  repository manifest lists all three and Jellyfin installs the one made for it;
  existing 0.5.0.0 installs update the usual way.
- On 10.11 and later, refreshing skip segments respects each library's segment
  provider settings, as Jellyfin now requires.
- No behaviour or settings change otherwise.

## 0.5.0.0

- **Skip buttons on Jellyfin 10.10+.** Intro, recap, credits and preview
  markers from the ChapterDB chapters the plugin applied are offered to
  Jellyfin as media segments, so clients that support segments can show
  skip buttons. Only files whose chapters came from ChapterDB get segments;
  no extra network calls are made.
- The plugin remembers which marker intervals it applied, so segments survive
  a server restart. Existing state files keep working.

## 0.4.0.0

- Choose Enrich library only, Contribute only, or Contribute and enrich.
  Existing installations keep their sharing choice and enrichment enabled.
- When one operation runs out of allowance, continue the other operation.
  Long holds leave unfinished items for a later scan.

## 0.3.1.0

- **Pending chapter sets are used by default.** Most chapter sets are still
  collecting confirmations, so with only verified sets almost no files
  matched. *Include pending chapter sets* is now on, and existing installs are
  switched on once when they upgrade. Verified sets are still preferred when
  both exist. Turn the option off again for verified-only matching.

## 0.3.0.0

Upgrade the ChapterDB API together with this release: lookups use the
reviewed-match fields of `POST /v1/match`.

- **Chapter ownership.** The plugin records which chapter set and revision it
  applied, the digest of what it wrote, and the list it replaced. Unchanged
  applied chapters follow corrections and are retracted, restoring the earlier
  list, when ChapterDB no longer has a usable match. Chapters edited in
  Jellyfin are left alone and are never shared.
- **Refills after Jellyfin replaces them.** If Jellyfin swaps the applied
  chapters for an empty list, its generated placeholders, or the list that was
  there before (for example after *Refresh metadata → Replace all metadata*),
  the item is filled again. Items filled by 0.2 are covered too.
- **Placeholder chapters.** Jellyfin's generated dummy chapters can now be
  replaced, once a media probe confirms the file has no embedded chapters. The
  probe runs once per file version. A single existing chapter is kept.
- **Approximate matches.** The "same running time" option is now *Allow
  approximate chapter matches*. It is still on by default, and the value saved
  by 0.2 carries over. Exact and reviewed matches are always used.
- **Fewer repeated checks.** Each item is checked against ChapterDB at most
  once a day, unless the file or the lookup settings change. File fingerprints
  are reused while size and modification time are unchanged.
- **Safer HTTP.** The API key is never forwarded across redirects (redirects
  are rejected), response bodies are capped at 1 MiB, rate-limit waits are
  capped at 30 seconds, and a server URL without a scheme is treated as
  `http://`.
- **Jellyfin 10.11.** Chapter reads and writes bind to the chapter service in
  newer Jellyfin releases while still targeting 10.10.
- Generic chapter names such as "Chapter 3" are now submitted as written; the
  server decides whether they are placeholders.

## 0.2.0.0

- Fills chapters for movies and episodes with none, and optionally shares
  chapters from the library.
