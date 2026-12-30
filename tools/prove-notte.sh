#!/bin/bash
# The night tests of Ripieno on the organ's Xeon (29 Dec 2026): speed and performance, alone, one measure at a time.
# Nothing is installed and nothing of the user's is changed; everything made goes into the work folder.
#   prove-notte.sh [work folder]      run (again: what is already done is skipped)
#   prove-notte.sh [work folder] --rapporto    only write rapporto.md again from the results so far
# Beside this file: Ripieno-*-x86_64.AppImage, RipienoCheck/, gradini.mid, passacaglia.cantoRipieno (tools/kit-prove-linux.sh makes them).
# Results: <work>/riassunto.tsv (one line a test), <work>/ris/<test>.log, <work>/rapporto.md (Italian, ready for docs/).
# To try it quickly: CORTO=1 (seconds instead of minutes), APP= CHECK= ORGANI="a|b" set by hand; SALTA=<regular expression> = tests left out.
set -u
export LC_ALL=C.UTF-8
here=$(cd "$(dirname "$0")" && pwd)
CORTO=${CORTO:-0}
settings=${SETTINGS:-$HOME/.config/Ripieno/settings.json}
PY=$(command -v python3 || command -v python) || { echo "manca python3"; exit 2; }

# Where the organs' caches are (settings.json); the work folder goes on the same disk: the system's one is small on that PC
packages=$("$PY" - "$settings" <<'P'
import json, os, sys
try: s = json.load(open(sys.argv[1], encoding='utf-8-sig'))
except Exception: s = {}
print(s.get('PackagesFolder') or os.path.expanduser('~/Documenti/Ripieno/RipienoCache'))
P
)
only=0; W=""
for a in "$@"; do case "$a" in --rapporto) only=1 ;; *) W=$a ;; esac; done
W=${W:-$(dirname "$packages")/collaudo-notte}
mkdir -p "$W/ris" "$W/tmp" "$W/cache" || exit 2
W=$(cd "$W" && pwd); R="$W/ris"; SUM="$W/riassunto.tsv"
export TMPDIR="$W/tmp"
APP=${APP:-$(ls -t "$here"/Ripieno-*-x86_64.AppImage 2>/dev/null | head -1)}
CHECK=${CHECK:-$here/RipienoCheck/RipienoCheck}
PIECE=${PIECE:-$here/passacaglia.cantoRipieno}

# An AppImage does not mount with TMPDIR on a disk under /run/media (fusermount3: Permission denied)
RIPIENO=(env TMPDIR=/tmp "$APP")
# What plays is measured as Ripieno plays it: with an organ loaded it holds the system's «performance» profile (PerformanceHold);
# RipienoCheck does not, and on «balanced» the Xeon stayed at 1.2 GHz of 3.9: a voice cost twice as much (30 Dec 2026). Loads are left as they are.
SUONA=("$CHECK")
if command -v powerprofilesctl >/dev/null && powerprofilesctl list 2>/dev/null | grep -q 'performance:'; then SUONA=(powerprofilesctl launch -p performance -- "$CHECK"); fi

report() { "$PY" "$here/prove-notte-rapporto.py" "$W"; }
if [ $only = 1 ]; then report; exit; fi

[ -f "$APP" ] && [ -f "$CHECK" ] && [ -f "$PIECE" ] || { echo "mancano i file del pacchetto accanto allo script (AppImage, RipienoCheck, passacaglia)"; exit 2; }
chmod +x "$APP" "$CHECK" 2>/dev/null
if command -v pgrep >/dev/null && pgrep -x Ripieno >/dev/null; then echo "Ripieno e' aperto: chiudilo, falserebbe le misure"; exit 3; fi
exec 9>"$W/in-corso"; if command -v flock >/dev/null && ! flock -n 9; then echo "lo script gira gia'"; exit 3; fi
# No suspend while it runs
if [ -z "${DENTRO:-}" ] && command -v systemd-inhibit >/dev/null && systemd-inhibit --what=idle:sleep true 2>/dev/null; then
  exec 9>&-; DENTRO=1 exec systemd-inhibit --what=idle:sleep --who=Ripieno --why="prove della notte" bash "$0" "$@"
fi
# The loudspeakers muted, and put back as they were
if command -v wpctl >/dev/null && ! wpctl get-volume @DEFAULT_AUDIO_SINK@ | grep -q MUTED; then
  wpctl set-mute @DEFAULT_AUDIO_SINK@ 1; trap 'wpctl set-mute @DEFAULT_AUDIO_SINK@ 0' EXIT
  trap 'exit 130' INT TERM HUP
fi

secs() { [ "$CORTO" = 1 ] && echo "$1" || echo "$2"; }   # the short form, the real one
say() { echo "$(date +%H:%M:%S) $*" | tee -a "$W/andamento.txt"; }
# run <name> <most seconds> <command...>: skipped when done; exit code, seconds and most memory of its own in the table
run() {
  local name=$1 most=$2 code t0 t1 peak=0 pid log="$R/$1.log"; shift 2
  if [ -f "$SUM" ] && cut -f1 "$SUM" | grep -qxF -- "$name"; then return; fi
  if [ -n "${SALTA:-}" ] && [[ $name =~ $SALTA ]]; then return; fi
  if [ "$(df -Pk "$W" | awk 'NR==2 {print $4}')" -lt "$(secs 1000000 5000000)" ]; then say "$name: saltata, poco spazio libero"; return; fi
  say "$name"
  { echo "\$ $*"; uptime 2>/dev/null; } > "$log"
  t0=$(date +%s.%N)
  timeout -k 20 "$most" "$@" >> "$log" 2>&1 & pid=$!
  : > "$R/$name.mem"
  while kill -0 $pid 2>/dev/null; do
    # the memory of what runs under this test (timeout's children), once every 5 seconds
    if command -v pgrep >/dev/null; then
      local kb=0 p
      for p in $(pgrep -P $pid) ; do kb=$((kb + $(ps -o rss= -p "$p" $(pgrep -P "$p" | sed 's/^/-p /') 2>/dev/null | awk '{s+=$1} END {print s+0}'))); done
      echo "$(date +%s) $kb" >> "$R/$name.mem"; [ $kb -gt $peak ] && peak=$kb
    fi
    for _ in 1 2 3 4 5; do kill -0 $pid 2>/dev/null || break; sleep 1; done
  done
  wait $pid; code=$?
  t1=$(date +%s.%N)
  printf '%s\t%s\t%s\t%s\n' "$name" "$code" "$("$PY" -c "print(round($t1-$t0,1))")" "$((peak / 1024))" >> "$SUM"
  find "$R" "$TMPDIR" -name brano.wav -delete 2>/dev/null   # ours, hundreds of MB each: measured already
  report >/dev/null 2>&1
}
# The file out of the system's cache: the next load reads the disk
cold() { dd if="$1" iflag=nocache count=0 status=none 2>/dev/null; }

# ---- the organs: smallest, Azzio, Giubiasco, NEOCLASSIC, the biggest (the Fourier caches are left out)
if [ -n "${ORGANI:-}" ]; then IFS='|' read -ra organs <<< "$ORGANI"; else
  mapfile -t organs < <("$PY" - "$packages" <<'P'
import os, sys
found = []
for d, _, files in os.walk(sys.argv[1]):
    for f in files:
        if f.endswith('.ripienoCache') and 'fourier' not in f.lower(): found.append(os.path.join(d, f))
found.sort(key=os.path.getsize)
picked = found[:1]
for name in ('azzio', 'giubiasco', 'neoclassic'):
    picked += [f for f in found if name in os.path.basename(f).lower()][-1:]
picked += found[-1:]
for f in sorted(dict.fromkeys(picked), key=os.path.getsize): print(f)
P
  )
fi
[ ${#organs[@]} -gt 0 ] || { echo "nessun organo in $packages"; exit 2; }
short() { basename "$1" | sed 's/\.[^.]*$//; s/[^A-Za-z0-9]\{1,\}/-/g' | cut -c1-28; }
size() { stat -c %s "$1"; }
memory() { awk '/^MemAvailable/ {a=$2} /^MemFree/ {f=$2} END {printf "%.0f", (a ? a : f) * 1024}' /proc/meminfo; }
# Whole in memory only with room for twice its cache: a PC that swaps measures nothing
whole() { [ $(( $(size "$1") * 2 )) -lt "$(memory)" ]; }
middle=${organs[0]}; for o in "${organs[@]}"; do case "${o,,}" in *azzio*) middle=$o ;; esac; done

: > "$W/organi.tsv"; for o in "${organs[@]}"; do printf '%s\t%s\t%s\n' "$(short "$o")" "$(size "$o")" "$o" >> "$W/organi.tsv"; done

# ---- 1. the PC, the disk
if [ ! -f "$W/pc.txt" ]; then
  { hostname; uname -r; lscpu | grep -E 'Model name|^CPU\(s\)|MHz|Thread|Core'; free -g; lsblk -d -o NAME,MODEL,ROTA,SIZE,TRAN; df -h "$packages" /
    cat /sys/devices/system/cpu/cpu0/cpufreq/scaling_governor; echo "profilo: $(powerprofilesctl get 2>&1), chi suona: ${SUONA[*]:0:4}"; aplay -l; aconnect -l; wpctl status; } > "$W/pc.txt" 2>&1 </dev/null &
  sleep 5; kill $! 2>/dev/null
fi
sha256sum "$APP" > "$W/appimage.txt"
big=${organs[-1]}
run disco 600 dd if="$big" of=/dev/null bs=4M iflag=direct count="$(secs 20 1500)"

# ---- 2. does it start, the pages
run avvio 60 "${RIPIENO[@]}" --prova-avvio
run autodiagnosi 180 "${RIPIENO[@]}" --autodiagnosi "$W/autodiagnosi.txt"
run barra 300 "${RIPIENO[@]}" --prova-barra
RIPIENO_SCATTI_MISURA=1280x720 run scatti 1200 "${RIPIENO[@]}" --scatti "$W/scatti" --organo "$middle"

# ---- 3. loads and processor, a round at a time: the first gives every figure, the others the spread
rounds=$(secs 1 3)
for n in $(seq 1 "$rounds"); do
  for o in "${organs[@]}"; do
    s=$(short "$o")
    for way in richiesta intero; do
      opt=(--mics all --cache "$W/cache"); [ $way = richiesta ] && opt+=(--su-richiesta)
      if [ $way = intero ] && ! whole "$o"; then say "$s intero: non provato, non sta in memoria con margine"; continue; fi
      cold "$o"; run "carica-$s-$way-freddo-$n" 1800 "$CHECK" load "$o" "${opt[@]}" --out "$R/carica-$s-$way-freddo-$n"
      run "carica-$s-$way-caldo-$n" 1800 "$CHECK" load "$o" "${opt[@]}" --out "$R/carica-$s-$way-caldo-$n"
    done
  done
  for o in "${organs[@]}"; do
    s=$(short "$o")
    case "$o" in "$middle"|"$big"|*[Gg]iubiasco*) ;; *) continue ;; esac
    way=(--mics all --cache "$W/cache"); whole "$o" || way+=(--su-richiesta)
    for q in auto massima; do for t in 0 1; do
      run "perf-$s-$q-fili$t-$n" 1800 "${SUONA[@]}" perf "$o" "${way[@]}" --stops all --quality $q --threads $t --frames 512,256,128 --seconds "$(secs 3 30)" --scheda-nativa --out "$R/perf-$s-$q-fili$t-$n"
    done; done
  done
  # ---- 4. once only, after the first round: the sound, the steps of keys, the memory after closing
  if [ "$n" = 1 ]; then
    for o in "${organs[@]}"; do
      s=$(short "$o")
      case "$o" in "$middle"|"$big"|*[Gg]iubiasco*) ;; *) continue ;; esac
      way=(--mics all --cache "$W/cache"); whole "$o" || way+=(--su-richiesta)
      for q in auto massima; do run "gradini-$s-$q" 900 "${SUONA[@]}" play "$o" "${way[@]}" --stops all --midi "$here/gradini.mid" --quality $q --threads 0 --out "$R/gradini-$s-$q"; done
      run "brano-$s" 5400 "${SUONA[@]}" play "$o" "${way[@]}" --stops all --midi "$(secs "$here/gradini.mid" "$PIECE")" --threads 0 --out "$R/brano-$s"
      run "canne-$s" 5400 "$CHECK" pipes "$o" "${way[@]}" $( [ "$CORTO" = 1 ] && echo --max-pipes 2 ) --out "$R/canne-$s"
    done
    run memoria 2400 "${RIPIENO[@]}" --prova-memoria "$middle" "$PIECE" "$(secs 2 10)" "$(secs 3 20)"
    run chiusura 1200 "${RIPIENO[@]}" --prova-chiusura "$middle" "$(secs 1 4)"
  fi
done
# ---- 5. an hour without a stop: late blocks, memory (the .mem file, one figure every 5 seconds)
way=(--mics all --cache "$W/cache"); whole "$middle" || way+=(--su-richiesta)
run ora 5400 "${SUONA[@]}" perf "$middle" "${way[@]}" --stops all --quality auto --threads 0 --frames 512 --seconds "$(secs 8 3600)" --scheda-nativa --out "$R/ora"
report
say "FINE. Rapporto: $W/rapporto.md"
