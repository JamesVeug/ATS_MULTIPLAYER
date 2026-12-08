#!/bin/bash
# Two copies of Against the Storm on this machine, for the multiplayer mod's checks, in Git Bash: `source scripts/dev.sh`.
# It drives the Against the Storm harness (UNITY_BUILD_MCP's against_the_storm branch, its worktree beside this one:
# ATS_MCP_ROOT; the ats branch's UNITY_BUILD_MCP-ats until 2026-12-09, ATS_MCP until 2026-12-01), whose instance 2 is the host and
# instance 3 the guest, each on a test profile of the harness's, with only the API, the harness and this mod loaded.
#
#   mp_start [host-profile] [guest-profile]   quit both, build and deploy the mod, start the host on the world map
#                                             (default 'MCP Test Tutorial') and the guest at the main menu ('MCP Test 2'),
#                                             and give them names, ports and player IDs. MP_GUEST_PLUGINS (a JSON list of
#                                             plugin folders) gives the guest other mods than the host, for W-06's check:
#                                             MP_GUEST_PLUGINS='["ATS_API_Devs-API","ATS_Control","ATS_Multiplayer","JamesGames-EverythingsMoveable"]'
#                                             MP_PORT (default 7777) is the host's port, and the guest's Join field's
#   mp_play [host-profile] [guest-profile]    for a person to play: as mp_start, but the mod built only when a source is newer
#                                             than the deployed DLL, the two copies loading at once, each in a 1920 x 1080
#                                             window side by side (MP_PLAY_SIZE='1920 1080', MP_PLAY_AT='0 0 1920 0': the
#                                             host's x y then the guest's, on the display they open on); the host hosts from
#                                             its menu and presses Continue (its settlement, or the world map), the guest joins.
#                                             MP_PLAY_CONTINUE=false leaves the host at its menu and the guest unjoined.
#   mp_host <tool> ['<json>']                 call one of the mod's tools on the host (status, host, leave, test_host_save...)
#   mp_guest <tool> ['<json>']                the same on the guest (status, join '{"address":"127.0.0.1:7777"}', leave...)
#   mp_line host|guest                        one line of status
#   mp_wait host|guest <text> [seconds]       poll the status line until it contains <text>
#   mp_shot host|guest                        a screenshot's path
#   mp_harness host|guest <tool> ['<json>']   any harness tool on that copy
#   mp_compare                                R-01: the host's and the guest's settlements, part by part (exit 0 when equal)
#   mp_snapshot host|guest <file>             that copy's settlement fingerprints into a file, to compare later
#   mp_compare_files <file> <file>            two such files compared (R-02: a guest against its own load)
#   mp_clocks                                 R-03: both settlement clocks and calendars, one line each
#   mp_parts                                  R-04: the state parts on both (host: version, changes sent; guest: version, written, failed)
#   mp_meter                                  R-14: what the sync costs each copy over the last 10 s (bytes a second, sync ms a frame, frame ms)
#   mp_checks                                 R-13: the guest's checks of its parts against the host's (passed, skipped, repairs) and R-12's news
#   mp_quit                                   quit both cleanly (each player's profile stays the one the game opens next)

ATS_MCP_ROOT="${ATS_MCP_ROOT:-/c/GitProjects/UNITY_BUILD_MCP-against_the_storm}"
MP_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MP_PLUGINS='["ATS_API_Devs-API","ATS_Control","ATS_Multiplayer"]'

_mp_port() { case "$1" in host) echo 8776 ;; guest) echo 8777 ;; *) echo "host or guest" >&2; return 1 ;; esac; }

_mp_call() {
  local port tool="$2" args="${3:-{\}}"
  port="$(_mp_port "$1")" || return 1
  if [ "$tool" = "status" ]; then
    curl -s -m 10 "http://127.0.0.1:$port/mods/multiplayer/status"
  else
    curl -s -m 28 -X POST -H "Content-Type: application/json" -d "$args" "http://127.0.0.1:$port/mods/multiplayer/$tool"
  fi
  echo
}

mp_host() { _mp_call host "$@"; }
mp_guest() { _mp_call guest "$@"; }

mp_line() {
  _mp_call "$1" status | python -c "
import sys,json
d=json.load(sys.stdin); w=d.get('world') or {}; s=d.get('settlement') or {}
print('$1:', d['phase'], '| profile', d['profile'], '| room', d['room'], '| host' if d['isHost'] else '| guest' if d['inRoom'] else '| alone',
      '| sync', d['sync']['phase'], '| loaded', d['worldSync']['worldsLoaded'], 'sent', d['worldSync']['worldsSent'],
      '| players', [p['name'] for p in d['players']], '| world', w.get('hash'), 'level', w.get('level'), 'year', w.get('year'),
      '| settlement', s.get('settlement'), 'host', s.get('hostPhase'), 'held' if s.get('held') else '', 'clock held' if s.get('clockHeldHere') else '',
      '| last', d['lastOperation'], d['lastResult'], '| notice:', d['notice'])" 2>/dev/null || echo "$1: no answer"
}

mp_snapshot() { _mp_call "$1" settlement '{"detail": true}' > "$2"; }

mp_compare_files() { python "$MP_ROOT/scripts/compare_settlements.py" "$1" "$2" "${3:-before}" "${4:-after}"; }

mp_compare() {
  local dir; dir="$(mktemp -d)"
  _mp_call host settlement '{"detail": true}' > "$dir/host.json"
  _mp_call guest settlement '{"detail": true}' > "$dir/guest.json"
  python "$MP_ROOT/scripts/compare_settlements.py" "$dir/host.json" "$dir/guest.json"
  local code=$?; rm -rf "$dir"; return $code
}

mp_clocks() {
  local w
  for w in host guest; do _mp_call $w clock | python -c "
import sys,json; d=json.load(sys.stdin); c=d.get('calendar') or {}; g=d['guest']
print('$w:', 'time', d['time'], 'speed', d['scale'], 'locked' if d['locked'] else '', '| year', c.get('year'), c.get('season'), c.get('quarter'), 'progress', c.get('progress'),
      '| host time', d['hostTime'], 'speed', d['hostScale'], '| guests may' if d['guestsMay'] else '', '| jumps', g['jumps'], 'offset', g['lastOffset'], 'asked', g['asked'], 'refused', g['refused'])" 2>/dev/null || echo "$w: no answer"; done
}

mp_parts() {
  local w
  for w in host guest; do _mp_call $w state_sync | python -c "
import sys,json; d=json.load(sys.stdin); side=d['host'] if '$w'=='host' else d['guest']
print('$w:', ' | '.join('%s v%s %s' % (k, v['version'], ('sent %s+%s %sB' % (v['wholes'], v['changes'], v['bytes'])) if '$w'=='host' else ('wrote %s+%s failed %s' % (v['wholes'], v['applied'], v['failed']))) for k, v in side.items()), '| objects', d['objects'], '| puppets', d['puppets'])" 2>/dev/null || echo "$w: no answer"; done
}

mp_meter() {
  local w
  for w in host guest; do _mp_call $w state_sync | python -c "
import sys,json; m=json.load(sys.stdin)['meter']
print('$w:', 'out %s B/s in %s B/s | sync %s ms/s, %s ms/frame, worst %s ms | frame %s ms, worst %s ms, %s fps | by %s' % (m['bytesOutPerSecond'], m['bytesInPerSecond'], m['syncMsPerSecond'], m['syncMsPerFrame'], m['syncMsWorstFrame'], m['frameMs'], m['frameMsWorst'], m['fps'], m['syncMsPerSecondBy']))" 2>/dev/null || echo "$w: no answer"; done
}

mp_checks() {
  _mp_call guest state_sync | python -c "
import sys,json; d=json.load(sys.stdin); g=d['guest']
print('guest checks: passed', sum(v['checksPassed'] for v in g.values()), 'skipped', sum(v['checksSkipped'] for v in g.values()), '| repairs', d['repairs'], d['lastRepair'], {k: v['repairs'] for k, v in g.items() if v['repairs']}, '| slowest check', max((v['checkMs'], k) for k, v in g.items()), '| news', d['news'])" 2>/dev/null || echo "guest: no answer"
}

mp_wait() {
  local who="$1" text="$2" seconds="${3:-120}" line i
  for ((i = 0; i < seconds; i += 2)); do
    line="$(mp_line "$who" 2>/dev/null)"
    case "$line" in *"$text"*) echo "$line"; return 0 ;; esac
    sleep 2
  done
  echo "not seen within $seconds s: $text"; echo "$line"; return 1
}

mp_harness() {
  local port; port="$(_mp_port "$1")" || return 1
  ATS_CONTROL_PORT="$port" "$ATS_MCP_ROOT/scripts/mcp.sh" "$2" "${3:-{\}}"
}

mp_shot() { mp_harness "$1" screenshot '{"maxWidth": 1100}' | grep -o 'C:.*jpg'; }

mp_quit() {
  (unset ATS_CONTROL_PORT
   "$ATS_MCP_ROOT/scripts/mcp.sh" game_quit '{"instance": 3}' | tail -1
   "$ATS_MCP_ROOT/scripts/mcp.sh" game_quit '{"instance": 2}' | tail -1)
}

mp_start() {
  local host="${1:-MCP Test Tutorial}" guest="${2:-MCP Test 2}"
  (unset ATS_CONTROL_PORT
   mp_quit >/dev/null 2>&1
   dotnet build "$MP_ROOT/ATS_Multiplayer/ATS_Multiplayer.csproj" -c Release -p:DeployToGame=true 2>&1 | grep -E " error |Build succeeded"
   "$ATS_MCP_ROOT/scripts/mcp.sh" game_quickstart "{\"instance\": 2, \"only_plugins\": $MP_PLUGINS, \"profile\": \"$host\", \"stay_in_menu\": ${MP_HOST_MENU:-false}, \"timeout\": 400}" | grep -E "^phase|isError|did not"
   "$ATS_MCP_ROOT/scripts/mcp.sh" game_quickstart "{\"instance\": 3, \"only_plugins\": ${MP_GUEST_PLUGINS:-$MP_PLUGINS}, \"profile\": \"$guest\", \"stay_in_menu\": true, \"timeout\": 400}" | grep -E "^phase|isError|did not")
  local port="${MP_PORT:-7777}"
  mp_host configure "{\"name\":\"Host\",\"port\":$port,\"playerId\":\"host-0001\"}" >/dev/null
  mp_guest configure "{\"name\":\"Guest\",\"port\":$((port + 1)),\"playerId\":\"guest-0001\",\"joinAddress\":\"127.0.0.1:$port\"}" >/dev/null
  mp_line host; mp_line guest
}

mp_play() {
  local host="${1:-MCP Test Tutorial}" guest="${2:-MCP Test 2}" port="${MP_PORT:-7777}" mcp="$ATS_MCP_ROOT/scripts/mcp.sh"
  local size=(${MP_PLAY_SIZE:-1920 1080}) at=(${MP_PLAY_AT:-0 0 1920 0}) started=$SECONDS
  local dll="${ATS_PROFILE_PATH:-$APPDATA/Thunderstore Mod Manager/DataFolder/AgainstTheStorm/profiles/Default}/BepInEx/plugins/ATS_Multiplayer/ATS_Multiplayer.dll"
  (unset ATS_CONTROL_PORT
   mp_quit >/dev/null 2>&1
   if [ ! -f "$dll" ] || [ -n "$(find "$MP_ROOT/ATS_Multiplayer" "$MP_ROOT/UnityRealtimeNetworkService" "$MP_ROOT/Directory.Build.props" \
        -not -path '*/obj/*' -not -path '*/bin/*' \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' \) -newer "$dll" -print -quit)" ]; then
     dotnet build "$MP_ROOT/ATS_Multiplayer/ATS_Multiplayer.csproj" -c Release -p:DeployToGame=true 2>&1 | grep -E " error |Build succeeded"
   else
     echo "the deployed mod is newer than every source: no build"
   fi
   # one at a time to the control server (the second asks the first to let go of the game's single-instance mutex): both then load
   # at once; their profiles are switched one after the other (the game's list of profiles is one file both copies write: switched
   # at once, the guest stayed on whatever profile the game last opened, once the player's own)
   "$mcp" game_launch "{\"instance\": 2, \"only_plugins\": $MP_PLUGINS, \"timeout\": 240}" | tail -1
   "$mcp" game_launch "{\"instance\": 3, \"only_plugins\": ${MP_GUEST_PLUGINS:-$MP_PLUGINS}, \"timeout\": 240}" | tail -1
   "$mcp" game_quickstart "{\"instance\": 2, \"profile\": \"$host\", \"stay_in_menu\": true, \"timeout\": 400}" | grep -E "^phase|isError|did not" | sed 's/^/host: /'
   "$mcp" game_quickstart "{\"instance\": 3, \"profile\": \"$guest\", \"stay_in_menu\": true, \"timeout\": 400}" | grep -E "^phase|isError|did not" | sed 's/^/guest: /')
  mp_harness guest profile_list | grep -q "\"current\": \"$guest\"" || echo "WARNING: the guest is not on $guest"
  mp_host configure "{\"name\":\"Host\",\"port\":$port,\"playerId\":\"host-0001\"}" >/dev/null
  mp_guest configure "{\"name\":\"Guest\",\"port\":$((port + 1)),\"playerId\":\"guest-0001\",\"joinAddress\":\"127.0.0.1:$port\"}" >/dev/null
  # after the menu: the game applies its own resolution as it starts
  mp_host window "{\"width\":${size[0]},\"height\":${size[1]},\"x\":${at[0]},\"y\":${at[1]}}" >/dev/null
  mp_guest window "{\"width\":${size[0]},\"height\":${size[1]},\"x\":${at[2]},\"y\":${at[3]}}" >/dev/null
  if [ "${MP_PLAY_CONTINUE:-true}" != false ]; then
    mp_host host >/dev/null; mp_wait host "| host" 60 >/dev/null || mp_line host
    (unset ATS_CONTROL_PORT; "$mcp" game_quickstart "{\"instance\": 2, \"profile\": \"$host\", \"timeout\": 400}" | grep -E "^phase|isError|did not" | sed 's/^/host: /')
    mp_guest join "{\"address\":\"127.0.0.1:$port\"}" >/dev/null; mp_wait guest "last join ok" 240 >/dev/null || mp_line guest
  fi
  mp_line host; mp_line guest
  echo "mp_play took $((SECONDS - started)) s"
}
