#!/bin/sh
# Makes synthetic media for the integration tests inside a Jellyfin image (which ships ffmpeg):
#   /media/scenario/...   one file per scenario, told apart by running time (see mock_chapterdb.py)
#   /media/scaleN/...     N files of 120 s for N in $SIZES, each with unique trailing bytes so every
#                         file has its own fingerprint; every tenth has embedded chapters of its own.
# Nothing here comes from a real library.
set -eu
ff=/usr/lib/jellyfin-ffmpeg/ffmpeg
out=/media
sizes=${SIZES:-"10 100 1000 10000"}
mkdir -p "$out/base"

make() { # seconds output [chapters-metadata]
  if [ -n "${3:-}" ]; then
    $ff -hide_banner -loglevel error -y -f lavfi -i "color=c=gray:s=64x36:r=1:d=$1" -i "$3" -map_metadata 1 -map_chapters 1 \
      -c:v libx264 -preset ultrafast -g 30 "$2"
  else
    $ff -hide_banner -loglevel error -y -f lavfi -i "color=c=gray:s=64x36:r=1:d=$1" -c:v libx264 -preset ultrafast -g 30 "$2"
  fi
}

cat > "$out/base/chapters.txt" <<'EOF'
;FFMETADATA1
[CHAPTER]
TIMEBASE=1/1000
START=0
END=30000
title=Part One
[CHAPTER]
TIMEBASE=1/1000
START=30000
END=60000
title=Part Two
[CHAPTER]
TIMEBASE=1/1000
START=60000
END=90000
title=Part Three
[CHAPTER]
TIMEBASE=1/1000
START=90000
END=120000
title=Part Four
EOF

scenario() { # folder seconds tmdb [chapters]
  mkdir -p "$out/scenario/$1"
  make "$2" "$out/scenario/$1/$1.mkv" "${4:-}"
  printf '<?xml version="1.0" encoding="utf-8"?>\n<movie><title>%s</title><year>2020</year><uniqueid type="tmdb" default="true">%s</uniqueid></movie>\n' \
    "${1% (*}" "$3" > "$out/scenario/$1/movie.nfo"
}

if [ ! -f "$out/scenario/.done" ]; then
  scenario "Exact Named (2020)" 121 900000121
  scenario "Approximate (2020)" 122 900000122
  scenario "Markers Only (2020)" 123 900000123
  scenario "Embedded Chapters (2020)" 124 900000124 "$out/base/chapters.txt"
  scenario "Not In ChapterDB (2020)" 125 900000125
  touch "$out/scenario/.done"
fi

make 120 "$out/base/plain.mkv"
make 120 "$out/base/chapters.mkv" "$out/base/chapters.txt"
for n in $sizes; do
  [ -f "$out/scale$n/.done" ] && continue
  i=0
  while [ $i -lt "$n" ]; do
    dir="$out/scale$n/Movie $n-$i (2020)"
    mkdir -p "$dir"
    if [ $((i % 10)) -eq 0 ]; then src="$out/base/chapters.mkv"; else src="$out/base/plain.mkv"; fi
    { cat "$src"; printf 'cdb-it-%s-%08d' "$n" "$i"; } > "$dir/Movie $n-$i (2020).mkv"
    i=$((i + 1))
  done
  touch "$out/scale$n/.done"
done
du -sh "$out" | cut -f1
