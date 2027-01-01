#!/usr/bin/env bash
# Compares replay between two systems. Build the solution first, then run from the repository root.
#   tests/cross-platform.sh produce DIR        replay each world to tick 168, and save it at tick 23
#   tests/cross-platform.sh verify OWN OTHER   compare two such folders, then continue OTHER's saves on this system
set -euo pipefail

bin=$(pwd -W 2>/dev/null || pwd)/tests/Society.Tests/bin/Debug/net10.0
# Name, then the runner's options. The last two find a camp and no viable site.
worlds=(
    "region-0-on --seed 0 --coast on"
    "region-42-on --seed 42 --coast on"
    "region-42-off --seed 42 --coast off"
    "region-8760-on --seed 8760 --coast on"
    "founded-16 --scenario founders --seed 16"
    "failed-32 --scenario founders --seed 32 --width 64 --height 48"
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
    for world in "${worlds[@]}"; do
        read -r name options <<< "$world"
        read -ra options <<< "$options"
        runner "${options[@]}" --ticks 168 --dump "$2/$name" > /dev/null
        runner "${options[@]}" --ticks 23 --save "$2/$name.society" --founding | tr -d '\r' \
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
    for world in "${worlds[@]}"; do
        name=${world%% *}
        same "$own/$name/tick-168.json" "$other/$name/tick-168.json" "$name at tick 168"
        same "$own/$name.founding.txt" "$other/$name.founding.txt" "$name founding report"
        runner --load "$other/$name.society" | grep -q "^tick=23 " || { echo "$name.society is not at tick 23" >&2; exit 1; }
        runner --load "$other/$name.society" --ticks 168 --dump "$own/resumed/$name" > /dev/null
        runner --load "$other/$name.society" --founding | tr -d '\r' | sed -n '/^founding=/,$p' > "$own/resumed/$name.founding.txt"
        same "$own/$name.founding.txt" "$own/resumed/$name.founding.txt" "$name founding, loaded from the other save"
        same "$own/$name/tick-168.json" "$own/resumed/$name/tick-168.json" "$name, continued from the other save"
    done
    ;;
*)
    sed -n '2,4s/^# *//p' "$0" >&2
    exit 2
    ;;
esac
