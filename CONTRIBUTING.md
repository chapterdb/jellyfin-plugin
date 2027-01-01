# Contributing

Thanks for helping. Bug reports, fixes, translations of the settings page and documentation
improvements are all welcome.

- **Bugs:** open an issue using the bug template. Include your Jellyfin version, plugin version,
  install type and the `ChapterDB` log lines (with your API key removed).
- **Changes:** open a pull request against `main`. CI must pass: unit tests on every Jellyfin
  line, and the real-Jellyfin load tests. See [docs/development.md](docs/development.md).
- **Chapter data:** wrong or missing chapters are fixed on [chapterdb.net](https://chapterdb.net),
  not here.

Ground rules for plugin behaviour:

1. Never replace or delete chapters the plugin didn't apply.
2. Never apply approximate matches without the user's consent.
3. Send nothing new to ChapterDB, or anywhere else, without documenting it in
   [docs/privacy.md](docs/privacy.md) in the same pull request.

By contributing, you agree that your contribution is licensed under the
[GPL-3.0-or-later](LICENSE), like the rest of the plugin.
