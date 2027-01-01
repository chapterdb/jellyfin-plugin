# Earlier releases and their source

Versions before 0.7.0 were built from ChapterDB's private repository and offered from
chapterdb.net without a licence notice or source. Their complete corresponding source is
published here under **GPL-3.0-or-later**, one archive per version, in the
[`legacy-sources` release](https://github.com/chapterdb/jellyfin-plugin/releases/tag/legacy-sources).

Each archive contains that version's `plugin/` folder exactly as it was built (the unit tests
left out), the GPL text, and a `SOURCE-NOTICE.md` that says where it came from and how to
build it. Each one was rebuilt on 2027-01-01, and the DLL it produces is **byte-identical** to
the one ChapterDB served (SHA-256 below).

The periods come from ChapterDB's deployment records. For 0.1.0.0 and 0.2.0.0, no record survives
of them being offered for download; their source is published in case they were.

| Version | Offered from chapterdb.net | Source archive | Rebuilt DLL SHA-256 (identical to the served one) |
|---|---|---|---|
| 0.1.0.0 | no surviving record | [0.1.0.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.1.0.0-source.tar.gz) | 10.10: `5ca6172869c3fea0…` |
| 0.2.0.0 | no surviving record | [0.2.0.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.2.0.0-source.tar.gz) | 10.10: `74f406b95087e87c…` |
| 0.3.0.0 | 2026-11-30 to 2026-12-12 | [0.3.0.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.3.0.0-source.tar.gz) | 10.10: `43f531f72d082c6c…` |
| 0.3.1.0 | 2026-12-12 to 2026-12-16 | [0.3.1.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.3.1.0-source.tar.gz) | 10.10: `98d004ea21eabb08…` |
| 0.4.0.0 | 2026-12-16 to 2026-12-19 | [0.4.0.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.4.0.0-source.tar.gz) | 10.10: `deda66cc00761b4c…` |
| 0.5.0.0 | 2026-12-19 to 2026-12-27 | [0.5.0.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.5.0.0-source.tar.gz) | 10.10: `5dc2bb866ed27c8a…` |
| 0.6.0 | 2026-12-27 to the release of 0.7.0 | [0.6.0 source](https://github.com/chapterdb/jellyfin-plugin/releases/download/legacy-sources/chapterdb-jellyfin-plugin-0.6.0-source.tar.gz) | 10.10: `4844ca94e4010735…`<br>10.11: `9542e96fb085c9a5…`<br>12: `ae6e7d859958cce6…` |

Full hashes of the archives are in the release's `SHA256SUMS`; full DLL hashes are in each
archive's `SOURCE-NOTICE.md`.

From 0.7.0 on, this repository is the plugin's source and its history; each release's ZIPs can
be rebuilt byte-for-byte (see [development.md](development.md)).
