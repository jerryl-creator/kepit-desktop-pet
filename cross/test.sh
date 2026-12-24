#!/usr/bin/env bash
# Checks a built Kepit: session detection, then the real window. Usage: test.sh path/to/Kepit outdir
set -u
app="$1"; out="$2"; mkdir -p "$out"; bad=0
# GitHub shows ::error:: lines on the public build page.
fail() { echo "FAIL $1"; [ "${CI:-}" = true ] && echo "::error::FAIL $1"; bad=1; }
stamp() { perl -MPOSIX -e 'print strftime("%Y-%m-%dT%H:%M:%S.000Z", gmtime(time - $ARGV[0]))' "$1"; }
probe() { # name, expected, folder, json
  local d="$out/logs/$1/p$3"; mkdir -p "$d"; printf '%s\n{"type":"cost-state"}\n' "$4" > "$d/a.jsonl"
  "$app" --probe "$out/logs/$1" "$out/got.txt"; local got; got="$(cat "$out/got.txt")"
  if [ "$got" = "$2" ]; then echo "ok   $1: $got"; else fail "$1: wanted $2, got $got"; fi
}
tool() { echo "{\"type\":\"assistant\",\"timestamp\":\"$(stamp "$2")\",\"message\":{\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"name\":\"$1\"}]}}"; }
finished() { echo "{\"type\":\"assistant\",\"timestamp\":\"$(stamp 1)\",\"message\":{\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"text\",\"text\":\"ok\"}]}}"; }
probe prompt Thinking "" "{\"type\":\"user\",\"timestamp\":\"$(stamp 1)\",\"message\":{\"content\":\"hi\"}}"
probe edit Typing "" "$(tool Edit 1)"
probe stuck-edit NeedsYou "" "$(tool Edit 60)"
probe bash Hammer "" "$(tool Bash 1)"
probe search Search "" "$(tool Grep 1)"
probe question NeedsYou "" "$(tool AskUserQuestion 5)"
probe finished Done "" "$(finished)"
probe subagent-finished Idle "/subagents" "$(finished)"
"$app" --sheet "$out/sheet.png" && [ -s "$out/sheet.png" ] && echo "ok   sheet" || fail "sheet"
export KEPIT_HOME="$out/home"; rm -f "$out/smoke.txt"
"$app" --smoke "$out/smoke.txt" & pid=$!
sleep 4
case "$(uname)" in
  Darwin) screencapture -x "$out/screen.png" || true ;;
  Linux) import -window root "$out/screen.png" || true ;;
esac
( sleep 25; kill "$pid" 2>/dev/null ) & guard=$!
wait "$pid"; echo "exit code $?"; kill "$guard" 2>/dev/null
cat "$out/smoke.txt" 2>/dev/null; grep -q PASS "$out/smoke.txt" 2>/dev/null || fail "window: $(tr "\n" " " < "$out/smoke.txt" 2>/dev/null)"
exit $bad
