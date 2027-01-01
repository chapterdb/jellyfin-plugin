#!/usr/bin/env python3
"""Package built plugin DLLs into Jellyfin plugin ZIPs, one per Jellyfin server line.

    python scripts/package.py --bin bin --out dist

--bin holds one folder per line (10.10, 10.11, 12), each with Jellyfin.Plugin.ChapterDB.dll.
Writes to --out:
  chapterdb_<version>.zip   the DLL and meta.json, as Jellyfin's plugin installer expects
  release.json              version, targetAbi, file name, MD5 and SHA-256 of every ZIP
  SHA256SUMS                for people who download a ZIP by hand
The ZIPs are reproducible: fixed file times (SOURCE_DATE_EPOCH, default 0 => 1980-01-01).
"""
import argparse
import hashlib
import json
import os
import re
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DLL = "Jellyfin.Plugin.ChapterDB.dll"


def props():
    text = (ROOT / "JellyfinTarget.props").read_text(encoding="utf-8")
    base = re.search(r"<PluginVersion>([^<]+)</PluginVersion>", text).group(1).strip()
    lines = {}
    for m in re.finditer(r"<PropertyGroup Condition=\"'\$\(JellyfinAbi\)' == '([^']+)'\">(.*?)</PropertyGroup>", text, re.S):
        pkg = re.search(r"<JellyfinPackageVersion>([^<]+)<", m.group(2)).group(1).strip()
        rev = re.search(r"<PluginRevision>([^<]+)<", m.group(2)).group(1).strip()
        lines[m.group(1)] = {"targetAbi": pkg + ".0", "version": f"{base}.{rev}"}
    return base, lines


def guid():
    text = (ROOT / "Jellyfin.Plugin.ChapterDB" / "Plugin.cs").read_text(encoding="utf-8")
    return re.search(r'PluginId = Guid\.Parse\("([0-9a-f-]{36})"\)', text).group(1)


def changelog(base):
    """The CHANGELOG.md section for this version, as plain text for Jellyfin's catalog."""
    text = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
    m = re.search(rf"^## {re.escape(base)}\b[^\n]*\n(.*?)(?=^## |\Z)", text, re.S | re.M)
    return (m.group(1).strip() if m else f"See CHANGELOG.md for {base}.")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--bin", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--timestamp", help="ISO time for meta.json and release.json (default: SOURCE_DATE_EPOCH or now)")
    a = ap.parse_args()

    base, lines = props()
    plugin_guid = guid()
    epoch = os.environ.get("SOURCE_DATE_EPOCH")
    ts = a.timestamp or datetime.fromtimestamp(int(epoch) if epoch and epoch != "0" else datetime.now(timezone.utc).timestamp(),
                                               timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    notes = changelog(base)
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    versions, sums = [], []
    for line, info in lines.items():
        dll = Path(a.bin) / line / DLL
        if not dll.is_file():
            sys.exit(f"missing {dll}")
        meta = {
            "category": "Metadata",
            "changelog": notes,
            "description": "Fills in missing chapters from ChapterDB for files that have none, matched to your exact copy. "
                           "Can also share the chapters in your files (off by default). Needs a free ChapterDB account and API key.",
            "guid": plugin_guid,
            "name": "ChapterDB",
            "overview": "Chapters for your library from ChapterDB.",
            "owner": "ChapterDB",
            "targetAbi": info["targetAbi"],
            "timestamp": ts,
            "version": info["version"],
            "status": "Active",
            "autoUpdate": True,
            "assemblies": [DLL],
        }
        name = f"chapterdb_{info['version']}.zip"
        path = out / name
        fixed = (1980, 1, 1, 0, 0, 0)
        with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
            for arcname, data in ((DLL, dll.read_bytes()),
                                  ("meta.json", (json.dumps(meta, indent=2) + "\n").encode())):
                zi = zipfile.ZipInfo(arcname, fixed)
                zi.compress_type = zipfile.ZIP_DEFLATED
                zi.external_attr = 0o644 << 16
                z.writestr(zi, data)
        blob = path.read_bytes()
        md5, sha = hashlib.md5(blob).hexdigest(), hashlib.sha256(blob).hexdigest()
        versions.append({"version": info["version"], "targetAbi": info["targetAbi"], "file": name,
                         "checksum": md5, "sha256": sha, "timestamp": ts, "jellyfin": line})
        sums.append(f"{sha}  {name}")
    release = {"guid": plugin_guid, "release": base, "changelog": notes, "versions": versions}
    (out / "release.json").write_text(json.dumps(release, indent=2) + "\n", encoding="utf-8")
    (out / "SHA256SUMS").write_text("\n".join(sums) + "\n", encoding="utf-8")
    print(json.dumps(release, indent=2))


if __name__ == "__main__":
    main()
