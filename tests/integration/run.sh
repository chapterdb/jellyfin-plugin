#!/usr/bin/env bash
# Integration tests on real Jellyfin servers against a mock ChapterDB, on an isolated Docker network
# (no internet: no real ChapterDB, no metadata providers). For each Jellyfin line it installs 0.6.0
# from a local repository, updates to the new build, runs the scenarios, fault modes, a concurrent run,
# libraries of $SIZES synthetic files, a crash mid-run, and an uninstall.
#   tests/integration/run.sh <old-zips-dir> <new-zips-dir> [results.jsonl]
# Env: LINES="10.10=jellyfin/jellyfin:10.10.7 10.11=jellyfin/jellyfin:10.11.11 12=jellyfin/jellyfin:12.4"
#      SIZES="10 100 1000 10000"  PYTHON=python3
# Every container, volume and network it makes is named cdb-it-*-<run id> and removed on exit.
set -euo pipefail
export MSYS_NO_PATHCONV=1
here=$(cd "$(dirname "$0")" && pwd)
old=$1 new=$2 out=${3:-integration-results.jsonl}
if command -v cygpath >/dev/null; then # Git Bash on Windows: docker and python want C:/ paths
  here=$(cygpath -m "$here") old=$(cygpath -m "$old") new=$(cygpath -m "$new") out=$(cygpath -m "$out")
fi
py=${PYTHON:-python3}
lines=${LINES:-"10.10=jellyfin/jellyfin:10.10.7 10.11=jellyfin/jellyfin:10.11.11 12=jellyfin/jellyfin:12.4"}
sizes=${SIZES:-"10 100 1000 10000"}
id=$$
net=cdb-it-net-$id media=cdb-it-media-$id mockc=cdb-it-mock-$id
work=$(mktemp -d)
jfc=""
sampler=""
cleanup() {
  [[ -n $sampler ]] && kill "$sampler" 2>/dev/null || true
  [[ -n $jfc ]] && docker rm -f -v "$jfc" >/dev/null 2>&1 || true
  docker rm -f -v "$mockc" >/dev/null 2>&1 || true
  docker volume rm "$media" >/dev/null 2>&1 || true
  docker network rm "$net" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT
: > "$out"
note() { echo "== $*" >&2; }
record() { grep '^RESULT ' | sed "s/^RESULT {/{\"line\":\"$1\",/" | tee -a "$out"; }

docker network create --internal "$net" >/dev/null
docker volume create "$media" >/dev/null
first_image=${lines%% *}; first_image=${first_image#*=}
note "making synthetic media ($sizes)"
start=$(date +%s)
docker run --rm -i --network none -e SIZES="$sizes" -v "$media:/media" --entrypoint sh "$first_image" -s < "$here/make_media.sh" >&2
note "media ready in $(( $(date +%s) - start ))s"

# Repository: the released 0.6.0 ZIPs and the new build, served by the mock.
mkdir -p "$work/zips"
$py "$here/make_manifest.py" "$work/zips" "$old"/chapterdb_*.zip "$new"/chapterdb_*.zip >&2
docker create --name "$mockc" --network "$net" --network-alias mock $(for i in $(seq 1 9); do printf -- '--network-alias mock%s ' "$i"; done) -e ZIP_DIR=/zips python:3.12-alpine python -u /mock.py >/dev/null
docker cp "$here/mock_chapterdb.py" "$mockc:/mock.py" >/dev/null
docker cp "$work/zips" "$mockc:/zips" >/dev/null
docker start "$mockc" >/dev/null

drive() { # line phase [args]
  local line=$1; shift
  docker run --rm -i --network "$net" python:3.12-alpine python -u - "$@" < "$here/driver.py" | record "$line" || true
}
sample() { # container file: CPU % and memory every 2 s
  while true; do docker stats --no-stream --format '{{.CPUPerc}} {{.MemUsage}}' "$1" >> "$2" 2>/dev/null || true; sleep 2; done
}
summarize() { # file -> {"cpu_avg":..,"cpu_max":..,"mem_max_mib":..}
  $py - "$1" <<'EOF'
import json, re, sys
cpu, mem = [], []
for line in open(sys.argv[1]):
    m = re.match(r"([\d.]+)%\s+([\d.]+)(KiB|MiB|GiB)", line)
    if m:
        cpu.append(float(m[1])); mem.append(float(m[2]) * {"KiB": 1 / 1024, "MiB": 1, "GiB": 1024}[m[3]])
print(json.dumps({"cpu_avg": round(sum(cpu) / len(cpu), 1) if cpu else None, "cpu_max": max(cpu, default=None),
                  "mem_max_mib": round(max(mem, default=0), 1), "samples": len(cpu)}))
EOF
}

for entry in $lines; do
  line=${entry%%=*} image=${entry#*=} rev=${line##*.}
  [[ $line == 12 ]] && rev=12
  jfc=cdb-it-jf-${line//./-}-$id
  note "Jellyfin $line ($image)"
  docker run --rm --network "$net" python:3.12-alpine python -c "import urllib.request as u; u.urlopen(u.Request('http://mock:8080/_publish', b'{\"version\": \"0.6.0\"}', method='POST'))"
  docker run -d --name "$jfc" --network "$net" --network-alias jellyfin -v "$media:/media:ro" "$image" >/dev/null
  drive "$line" setup
  drive "$line" install "0.6.0.$rev"
  drive "$line" legacy-config
  drive "$line" update "0.8.0.$rev"
  drive "$line" upgraded-settings
  drive "$line" scenarios
  drive "$line" faults
  drive "$line" concurrent
  for n in $sizes; do
    : > "$work/stats-$n"
    sample "$jfc" "$work/stats-$n" & sampler=$!
    drive "$line" scale "$n"
    kill "$sampler"; sampler=""
    echo "{\"line\":\"$line\",\"check\":\"resources $n\",\"ok\":true,\"usage\":$(summarize "$work/stats-$n")}" | tee -a "$out"
  done
  note "crash in the middle of a run"
  drive "$line" start-task
  sleep 8
  docker kill --signal KILL "$jfc" >/dev/null
  docker start "$jfc" >/dev/null
  drive "$line" after-crash
  state_ok=$(docker exec "$jfc" sh -c 'f=$(find /config -path "*ChapterDB*" -name state.json | head -1); test -n "$f" && echo "$f"' || true)
  echo "{\"line\":\"$line\",\"check\":\"state file present after crash\",\"ok\":$([[ -n $state_ok ]] && echo true || echo false)}" | tee -a "$out"
  busy=$(docker logs "$jfc" 2>&1 | grep -c "a run is already in progress" || true)
  echo "{\"line\":\"$line\",\"check\":\"overlapping runs were refused\",\"ok\":$([[ $busy -ge 1 ]] && echo true || echo false),\"times\":$busy}" | tee -a "$out"
  errors=$(docker logs "$jfc" 2>&1 | grep -E "Disabling plugin|Failed to load assembly|TypeLoadException|MissingMethodException|AmbiguousMatch" | grep -ci chapterdb || true)
  keyleak=$(docker logs "$jfc" 2>&1 | grep -c "it-valid-key" || true)
  echo "{\"line\":\"$line\",\"check\":\"server log: no load errors, no key\",\"ok\":$([[ $errors == 0 && $keyleak == 0 ]] && echo true || echo false),\"load_errors\":$errors,\"key_in_log\":$keyleak}" | tee -a "$out"
  drive "$line" uninstall
  docker logs "$jfc" > "$work/jellyfin-$line.log" 2>&1 || true
  cp "$work/jellyfin-$line.log" "$(dirname "$out")/" 2>/dev/null || true
  docker rm -f -v "$jfc" >/dev/null; jfc=""
done
total=$(grep -c '"ok": *false\|"ok":false' "$out" || true)
note "done: $total failed checks"
[[ $total == 0 ]]
