# Builds the test repository manifest from plugin ZIPs (their meta.json), pointing at the mock server.
#   python make_manifest.py <out-dir> <zip>...
import hashlib
import json
import shutil
import sys
import zipfile
from pathlib import Path

out = Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)
versions = []
for name in sys.argv[2:]:
    zip_path = Path(name)
    meta = json.loads(zipfile.ZipFile(zip_path).read("meta.json"))
    shutil.copy(zip_path, out / zip_path.name)
    versions.append({
        "version": meta["version"], "changelog": "test", "targetAbi": meta["targetAbi"],
        "sourceUrl": f"http://mock:8080/zips/{zip_path.name}",
        "checksum": hashlib.md5(zip_path.read_bytes()).hexdigest(), "timestamp": meta.get("timestamp", "2026-01-01T00:00:00Z"),
    })
versions.sort(key=lambda v: [int(x) for x in v["version"].split(".")], reverse=True)
manifest = [{"guid": "108c71eb-b0db-4a22-96e5-125287d8bb3c", "name": "ChapterDB", "overview": "test", "description": "test",
             "owner": "test", "category": "Metadata", "versions": versions}]
(out / "manifest.json").write_text(json.dumps(manifest, indent=2))
print(f"{len(versions)} versions")
