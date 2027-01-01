#!/usr/bin/env bash
# Loads a packaged plugin ZIP into a throwaway Jellyfin server and checks that Jellyfin accepts it:
# the plugin is Active, its settings page, scheduled task and API respond, and nothing was disabled.
#   tests/smoke/jellyfin-smoke.sh dist/chapterdb_0.7.0.12.zip jellyfin/jellyfin:12.4
# Needs docker, curl, python3 (or $PYTHON) and unzip. The container and its temporary folder are always removed.
set -euo pipefail
py=${PYTHON:-python3}
zip=$1 image=$2 port=${SMOKE_PORT:-18096}
name="cdb-smoke-$$"
work=$(mktemp -d)
cleanup() { docker rm -f -v "$name" >/dev/null 2>&1 || true; rm -rf "$work"; }
trap cleanup EXIT

version=$(unzip -p "$zip" meta.json | $py -c 'import json,sys; print(json.load(sys.stdin)["version"])')
mkdir -p "$work/plugins/ChapterDB_$version"
unzip -q "$zip" -d "$work/plugins/ChapterDB_$version"

# Copied in rather than bind-mounted, so this works the same on Linux, macOS and Windows.
docker create --name "$name" -p "127.0.0.1:$port:8096" "$image" >/dev/null
docker cp "$work/plugins" "$name:/config/" >/dev/null
docker start "$name" >/dev/null
base="http://127.0.0.1:$port"
# Ready means three answers in a row with a server version: while it starts, Jellyfin can answer once
# and then go quiet again (12.4 restarts its web host after the first-start migrations).
up() { curl -fs "$base/System/Info/Public" 2>/dev/null | grep -q '"Version"'; }
ok=0
for _ in $(seq 1 120); do
  if up; then ok=$((ok + 1)); [[ $ok -ge 3 ]] && break; else ok=0; fi
  sleep 2
done
[[ $ok -ge 3 ]] || { docker logs "$name" | tail -50; echo "Jellyfin did not start"; exit 1; }

# First-run wizard, then an admin session.
auth='MediaBrowser Client="smoke", Device="ci", DeviceId="cdb-smoke", Version="1.0"'
# Jellyfin 10.11+ answers System/Info/Public while its startup migrations still run: retry the wizard.
for _ in $(seq 1 90); do
  curl -fs -X POST "$base/Startup/Configuration" -H 'Content-Type: application/json' \
    -d '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null 2>&1 && break
  sleep 2
done
curl -fs "$base/Startup/User" >/dev/null || true
curl -fs -X POST "$base/Startup/User" -H 'Content-Type: application/json' -d '{"Name":"smoke","Password":"smoke-test"}' >/dev/null
curl -fs -X POST "$base/Startup/Complete" >/dev/null
token=$(curl -fs -X POST "$base/Users/AuthenticateByName" -H 'Content-Type: application/json' \
  -H "Authorization: $auth" -d '{"Username":"smoke","Pw":"smoke-test"}' \
  | $py -c 'import json,sys; print(json.load(sys.stdin)["AccessToken"])')
api() { curl -fs -H "Authorization: $auth, Token=\"$token\"" "$base$1"; }

fail=0
status=$(api /Plugins | $py -c 'import json,sys; p=[x for x in json.load(sys.stdin) if x["Name"]=="ChapterDB"]; print(p[0]["Status"]+" "+p[0]["Version"] if p else "missing")')
echo "plugin: $status"; [[ $status == "Active $version" ]] || fail=1
api "/web/ConfigurationPage?name=ChapterDB" | grep -q 'ChapterDBConfigPage' && echo "settings page: ok" || { echo "settings page: missing"; fail=1; }
api /ScheduledTasks | grep -q '"Fetch chapters from ChapterDB"' && echo "scheduled task: ok" || { echo "scheduled task: missing"; fail=1; }
api /Plugins/108c71eb-b0db-4a22-96e5-125287d8bb3c/Configuration | grep -q '"IncludePending":true' && echo "configuration: ok" || { echo "configuration: unexpected"; fail=1; }
# A new installation has skip markers for files with their own chapters on (an update from 0.6 has them off).
api /Plugins/108c71eb-b0db-4a22-96e5-125287d8bb3c/Configuration | grep -q '"SkipMarkersForOwnChapters":true' && echo "new-install defaults: ok" || { echo "new-install defaults: unexpected"; fail=1; }
[[ $(api /ChapterDB/Suggestions) == "[]" ]] && echo "suggestions API: ok" || { echo "suggestions API: failed"; fail=1; }
# Running the task unconfigured must finish cleanly (no URL or key: it logs and returns).
task=$(api /ScheduledTasks | $py -c 'import json,sys; print([t["Id"] for t in json.load(sys.stdin) if t["Key"]=="ChapterDBFetchChapters"][0])')
curl -fs -X POST -H "Authorization: $auth, Token=\"$token\"" "$base/ScheduledTasks/Running/$task" >/dev/null
for _ in $(seq 1 30); do
  r=$(api "/ScheduledTasks/$task" | $py -c 'import json,sys; t=json.load(sys.stdin); print(t["State"], (t.get("LastExecutionResult") or {}).get("Status",""))')
  [[ $r == Idle\ * && $r != "Idle " ]] && break; sleep 1
done
echo "task run: $r"; [[ $r == "Idle Completed" ]] || fail=1
if docker logs "$name" 2>&1 | grep -E "Disabling plugin|Failed to load assembly|TypeLoadException|MissingMethodException" | grep -i -E "chapterdb|Jellyfin.Plugin.ChapterDB"; then
  echo "plugin errors in the server log"; fail=1
fi
[[ $fail == 0 ]] && echo "PASS $image $version" || { docker logs "$name" 2>&1 | grep -i chapterdb | tail -30; echo "FAIL $image $version"; exit 1; }
