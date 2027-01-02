#!/usr/bin/env bash
# Compares replay between two systems. Build the solution first, then run from the repository root.
#   tests/cross-platform.sh produce DIR        replay each world to its last tick, and save it on the way
#   tests/cross-platform.sh verify OWN OTHER   compare two such folders, then continue OTHER's saves on this system
set -euo pipefail

bin=$(pwd -W 2>/dev/null || pwd)/tests/Society.Tests/bin/Debug/net10.0
# Name, tick to save at, last tick, then the runner's options. The last four are two camps, no viable site, and a small camp
# whose households farm by their own choice, saved in the middle of cutting and continued past the October boundary.
worlds=(
    "region-0-on 23 168 --seed 0 --coast on"
    "region-42-on 23 168 --seed 42 --coast on"
    "region-42-off 23 168 --seed 42 --coast off"
    "region-8760-on 23 168 --seed 8760 --coast on"
    "founded-7 9 168 --scenario founders --seed 7"
    "founded-16 23 168 --scenario founders --seed 16"
    "failed-32 23 168 --scenario founders --seed 32 --width 64 --height 48"
    "farmed-42 4355 6600 --scenario founders --seed 42 --width 64 --height 48"
)
# Scripted fixture of the probe, then the ticks at which it is saved. The camps are saved with a catch on the way home, in
# the middle of cutting, and just before and on the July and October boundaries.
walks=(
    "repeat 8"
    "long 8"
    "worked 4343 4344 4353 6551 6552"
    "worked-dry 4343 4344"
    "worked-fish 10"
    "shortage 2390"
)

runner() { dotnet "$bin/Society.Headless.dll" "$@"; }

# The probe writes final.json where it runs.
probe() { (cd "$1" && dotnet "$bin/Society.ReplayProbe.dll" "${@:2}" | tr -d '\r' > checkpoints.txt); }

same() {
    cmp "$1" "$2"
    echo "same  $(sha256sum < "$1" | cut -c1-64)  $3"
}

case "${1:-} $#" in
"produce 2")
    mkdir -p "$2/control" "$2/writer"
    probe "$2/control" control
    probe "$2/writer" write probe.society
    for walk in "${walks[@]}"; do
        read -r name ticks <<< "$walk"
        mkdir -p "$2/walk-$name"
        probe "$2/walk-$name" walk-control "$name"
        for tick in $ticks; do
            mkdir -p "$2/walk-$name-$tick-writer"
            probe "$2/walk-$name-$tick-writer" walk-write "$name" "$tick" walk.society
        done
    done
    for world in "${worlds[@]}"; do
        read -r name tick last options <<< "$world"
        read -ra options <<< "$options"
        runner "${options[@]}" --ticks "$last" --dump "$2/$name" > /dev/null
        runner "${options[@]}" --ticks "$tick" --save "$2/$name.society" --founding | tr -d '\r' \
            | sed -n '/^founding=/,$p' > "$2/$name.founding.txt"
    done
    ;;
"verify 3")
    own=$2
    other=$3
    same "$own/control/checkpoints.txt" "$other/control/checkpoints.txt" "probe checkpoints"
    same "$own/control/final.json" "$other/control/final.json" "probe at tick 168"
    mkdir -p "$own/reader"
    cp "$other/writer/probe.society" "$own/reader/probe.society"
    probe "$own/reader" read probe.society
    same "$own/control/checkpoints.txt" "$own/reader/checkpoints.txt" "probe checkpoints, continued from the other save"
    same "$own/control/final.json" "$own/reader/final.json" "probe at tick 168, continued from the other save"
    for walk in "${walks[@]}"; do
        read -r name ticks <<< "$walk"
        same "$own/walk-$name/checkpoints.txt" "$other/walk-$name/checkpoints.txt" "walk $name checkpoints"
        same "$own/walk-$name/final.json" "$other/walk-$name/final.json" "walk $name at its last tick"
        for tick in $ticks; do
            reader="$own/walk-$name-$tick-reader"
            mkdir -p "$reader"
            cp "$other/walk-$name-$tick-writer/walk.society" "$reader/walk.society"
            probe "$reader" walk-read "$name" walk.society
            # The reader reports only the checkpoints from the saved tick on.
            sed -n "/^tick=$tick /,\$p" "$own/walk-$name/checkpoints.txt" > "$reader/expected.txt"
            same "$reader/expected.txt" "$reader/checkpoints.txt" "walk $name, continued from the other save at tick $tick"
            same "$own/walk-$name/final.json" "$reader/final.json" "walk $name at its last tick, continued from the other save at tick $tick"
        done
    done
    for world in "${worlds[@]}"; do
        read -r name tick last _ <<< "$world"
        same "$own/$name/tick-$last.json" "$other/$name/tick-$last.json" "$name at tick $last"
        same "$own/$name.founding.txt" "$other/$name.founding.txt" "$name founding report"
        runner --load "$other/$name.society" | grep -q "^tick=$tick " || { echo "$name.society is not at tick $tick" >&2; exit 1; }
        runner --load "$other/$name.society" --ticks "$last" --dump "$own/resumed/$name" > /dev/null
        runner --load "$other/$name.society" --founding | tr -d '\r' | sed -n '/^founding=/,$p' > "$own/resumed/$name.founding.txt"
        same "$own/$name.founding.txt" "$own/resumed/$name.founding.txt" "$name founding, loaded from the other save"
        same "$own/$name/tick-$last.json" "$own/resumed/$name/tick-$last.json" "$name, continued from the other save"
    done
    ;;
*)
    sed -n '2,4s/^# *//p' "$0" >&2
    exit 2
    ;;
esac
