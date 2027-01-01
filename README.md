# ChapterDB for Jellyfin

Chapters and skip markers for your Jellyfin library, matched to your exact copy of each file.

The plugin looks up each movie and episode on [ChapterDB](https://chapterdb.net), a
community-made database of chapter markers. Files with no chapters, or with only the
placeholder chapters Jellyfin generates, get named chapters from ChapterDB. Intro, recap,
credits and preview markers become Jellyfin **media segments**, so clients that support
them can show *Skip* buttons. If you want to, the plugin can also share the chapters
already in your files so others with the same release get them.

![The ChapterDB settings page in the Jellyfin dashboard](docs/screenshots/settings.png)

| | |
| --- | --- |
| **Jellyfin** | 10.10.3+, 10.11 and 12 (a separate build for each, installed automatically) |
| **Needs** | A ChapterDB account and API key. [Free accounts](docs/membership.md) work. |
| **Default behaviour** | Fills in missing chapters. Never replaces chapters you or your files provide. Sharing is off. |
| **License** | [GPL-3.0-or-later](LICENSE) |

## What it does

- **Fills in missing chapters.** Chapters are applied automatically only when ChapterDB has
  chapters for *your exact file* (matched by file fingerprint).
- **Suggests the rest.** Chapters from another copy of the title, for example the same
  film at the same running time, wait on a **Suggestions** list. There you compare them
  with what the item has now and accept or reject them. Nothing approximate is applied
  without your say-so unless you turn on an advanced option.
- **Adds skip markers.** Intro, recap, credits and preview markers become Jellyfin media
  segments (Jellyfin 10.10+): for files that got ChapterDB's chapters, for files ChapterDB has
  only markers for, and (optional: on for new installations, opt-in after updating from 0.6)
  for files that keep their own chapters.
- **Keeps your chapters safe.** Chapters embedded in your files, or edited by you, are
  never replaced or deleted. Everything the plugin applied can be undone from its settings
  page.
- **Follows corrections.** When ChapterDB corrects or withdraws a chapter set, chapters the
  plugin applied are updated or removed. The item gets back what it had before.
- **Goes easy on your allowance.** Files with a ChapterDB answer are checked for corrections
  monthly by default (weekly, every 3 months or only when the file changes are options), and the
  settings page shows your last run, the allowance left and the expected monthly use.
- **Shares chapters (opt-in, off by default).** Chapters found in your files can be sent to
  ChapterDB. File names, paths and anything about your users are never sent.

![Suggestions and Undo on the plugin page](docs/screenshots/suggestions-and-undo.png)

## Quick start

1. Create a free account at [chapterdb.net](https://chapterdb.net) and create an API key
   with the **read** scope. Add **submit** too if you want to share chapters.
2. In Jellyfin, open **Dashboard → Plugins → Repositories** and add a repository:
   - **Name:** `ChapterDB`
   - **URL:** `https://chapterdb.net/jellyfin/manifest.json`
3. Install **ChapterDB** from the **Catalog** (category *Metadata*) and restart Jellyfin.
4. Open **Dashboard → Plugins → ChapterDB**, paste your API key, click **Test connection**,
   then **Save**. (The URL is already `https://chapterdb.net`.)
5. Run **Dashboard → Scheduled Tasks → ChapterDB → Fetch chapters from ChapterDB**, or wait
   for the next library scan.

Full instructions, including manual installation and Docker, are in
[docs/installation.md](docs/installation.md).

## Free and paid

**The plugin is free, and every feature in it works with a free ChapterDB account.** There
are no paid-only features in the plugin. A ChapterDB membership only raises how many API
lookups your account can make each month. Sharing chapters never uses your allowance.

A free account currently includes 500 API units a month. Each lookup that returns chapters
uses one unit. Lookups that find nothing use a separate allowance of 2,000 a day. Files with a
ChapterDB answer are checked again for corrections once a month by default, one unit each, so a
free account keeps about 450–500 matched files up to date. Larger libraries, or weekly checks,
can need a bigger allowance, which you can earn by contributing or buy as a membership.
See [docs/membership.md](docs/membership.md) for the
numbers and how to estimate what your library needs.

## Privacy

For each lookup the plugin sends ChapterDB a file fingerprint (an OpenSubtitles-style hash
of the file's size and its first and last 64 KiB), the file size and running time, and the
title's TMDB, TVDB, AniList or IMDb IDs with season and episode numbers. It never sends file
names, paths or anything about your Jellyfin users. Sharing is off by
default. [docs/privacy.md](docs/privacy.md) lists every field the plugin sends and stores.

## Documentation

- [Installation](docs/installation.md): plugin repository, manual install, Docker, upgrades, removal
- [Configuration](docs/configuration.md): every setting, sync modes, suggestions and undo
- [Skip markers](docs/configuration.md#skip-markers-media-segments): how media segments work and how to enable them
- [Free and paid use](docs/membership.md): allowances and how to estimate what your library needs
- [Privacy](docs/privacy.md): what is sent, what is stored locally, what ChapterDB keeps
- [Troubleshooting](docs/troubleshooting.md): common problems and log messages
- [Compatibility](docs/compatibility.md): supported Jellyfin versions and how they are tested
- [Development](docs/development.md): building, testing and releasing
- [Changelog](CHANGELOG.md)

## Support

- Bugs and feature requests: [GitHub issues](../../issues). Please read
  [troubleshooting](docs/troubleshooting.md) first and include your Jellyfin and plugin versions.
- Questions about your ChapterDB account, allowance or chapter data: contact ChapterDB at
  [chapterdb.net](https://chapterdb.net).
- Security problems: see [SECURITY.md](SECURITY.md). Please don't open a public issue.

## License

Copyright © 2026–2027 the ChapterDB plugin authors.

This plugin is free software: you can redistribute it and/or modify it under the terms of the
GNU General Public License as published by the Free Software Foundation, either version 3 of
the License, or (at your option) any later version. See [LICENSE](LICENSE). It links against
Jellyfin's GPL-3.0 packages, so binaries are distributed under the GPL as well.

The license covers this plugin's code. It does not cover the ChapterDB service or its chapter
data, which are provided under ChapterDB's [API Terms](https://chapterdb.net/legal). ChapterDB
is an independent project: it is not affiliated with, or endorsed by, the Jellyfin project, and
this plugin is a third-party plugin distributed from its own repository.

## Earlier releases

Versions 0.1 to 0.6 were built from ChapterDB's private repository. Their complete source is
published under the GPL in the
[`legacy-sources` release](https://github.com/chapterdb/jellyfin-plugin/releases/tag/legacy-sources),
verified to rebuild the exact DLLs that were served. See
[docs/earlier-releases.md](docs/earlier-releases.md).

## Contributors

See [AUTHORS.md](AUTHORS.md).
