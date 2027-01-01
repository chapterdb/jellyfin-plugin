#!/usr/bin/env python3
"""Build the Jellyfin plugin repository manifest (the URL added under Dashboard -> Plugins -> Repositories).

    python scripts/manifest.py --release dist/release.json \
        --base-url https://github.com/chapterdb/jellyfin-plugin/releases/download/v0.7.0 \
        --existing manifest.json --out manifest.json

Adds this release's builds to the existing manifest (newest first) and keeps older releases,
so servers that cannot run the newest build still find one made for them. Jellyfin installs the
highest version whose targetAbi the server supports and verifies the ZIP's MD5 checksum.
"""
import argparse
import json
from pathlib import Path

REPO_URL = "https://github.com/chapterdb/jellyfin-plugin"  # replaced at release time by --repo-url


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--release", required=True)
    ap.add_argument("--base-url", required=True, help="where this release's ZIPs are downloadable")
    ap.add_argument("--repo-url", default=REPO_URL)
    ap.add_argument("--image-url", default="https://chapterdb.net/logo.svg")
    ap.add_argument("--existing")
    ap.add_argument("--keep", type=int, default=5, help="releases to keep in the manifest")
    ap.add_argument("--out", required=True)
    a = ap.parse_args()

    release = json.loads(Path(a.release).read_text(encoding="utf-8"))
    entries = []
    if a.existing and Path(a.existing).is_file():
        for plugin in json.loads(Path(a.existing).read_text(encoding="utf-8")):
            if plugin.get("guid") == release["guid"]:
                entries = plugin.get("versions", [])
    fresh = [{
        "version": v["version"],
        "changelog": release["changelog"],
        "targetAbi": v["targetAbi"],
        "sourceUrl": f"{a.base_url.rstrip('/')}/{v['file']}",
        "checksum": v["checksum"],
        "timestamp": v["timestamp"],
    } for v in release["versions"]]
    known = {v["version"] for v in fresh}
    versions = fresh + [v for v in entries if v["version"] not in known]

    def key(v):
        return tuple(int(p) for p in v["version"].split("."))
    versions.sort(key=key, reverse=True)
    releases = []
    for v in versions:  # keep the newest N releases (a release = the first three version numbers)
        r = v["version"].rsplit(".", 1)[0]
        if r not in releases:
            releases.append(r)
    versions = [v for v in versions if v["version"].rsplit(".", 1)[0] in releases[:a.keep]]

    manifest = [{
        "guid": release["guid"],
        "name": "ChapterDB",
        "description": "Fills in missing chapters from ChapterDB for files that have none, matched to your exact copy. "
                       "Intro, recap, credits and preview markers from ChapterDB become skip segments. Can also share "
                       "the chapters in your files (off by default). Needs a free ChapterDB account and API key. "
                       f"Source: {a.repo_url}",
        "overview": "Chapters and skip markers for your library from ChapterDB.",
        "owner": "ChapterDB",
        "category": "Metadata",
        "imageUrl": a.image_url,
        "versions": versions,
    }]
    Path(a.out).write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"{a.out}: {len(versions)} versions")


if __name__ == "__main__":
    main()
