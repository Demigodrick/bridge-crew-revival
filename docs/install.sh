#!/usr/bin/env bash
# Bridge Crew Revival installer for Linux (Steam + Proton).
#
#   curl -fsSL https://demigodrick.github.io/bridge-crew-revival/install.sh | bash
#   curl -fsSL https://demigodrick.github.io/bridge-crew-revival/install.sh | bash -s -- --uninstall
#
# or from the release zip:  ./install.sh  [game folder]  [--uninstall]  [--import-save | --no-import]
#                           [--voice-language=german | english]  [--quest-controls=yes | no]
#
# Finds the game in your Steam libraries, installs BepInEx 5 (from its GitHub release, checksum
# verified), sets the BepInEx entrypoint this game needs, and copies the mod (from the zip it's in,
# or the latest GitHub release), plus offline speech recognition for voice commands (Vosk and its small
# English model, checksum verified). Run it again to update or remove it (it asks). It then offers to copy your settings from your
# Ubisoft cloud save (avatar, options) by starting the game once.
# It also asks which language the voice commands are in, English or German (the German model is a second,
# small download); --voice-language=german or STBC_VOICE_LANGUAGE=german answers that without asking.
# And whether you play on a Meta Quest through SteamVR: yes turns on the mod's Quest controller buttons and has
# SteamVR use the layout that goes with them (its settings backed up first); --quest-controls=yes / no or
# STBC_QUEST_CONTROLS answers that without asking.
set -euo pipefail

REPO="Demigodrick/bridge-crew-revival"
BEPINEX_VERSION="5.4.23.5"
BEPINEX_URL="https://github.com/BepInEx/BepInEx/releases/download/v${BEPINEX_VERSION}/BepInEx_win_x64_${BEPINEX_VERSION}.zip"
BEPINEX_SHA256="82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4"
VOSK_URL="https://github.com/alphacep/vosk-api/releases/download/v0.3.45/vosk-win64-0.3.45.zip"
VOSK_SHA256="f1dcc9cca460630f81ea8f71794f69c80bed6556d2a4e6237b5785e1d2dff34b"
VOSK_MODEL_URL="https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip"
VOSK_MODEL_SHA256="30f26242c4eb449f948e42cb302dd7a686cb29a3423a8367f99ff41780942498"
VOSK_MODEL_DE_URL="https://alphacephei.com/vosk/models/vosk-model-small-de-0.15.zip"
VOSK_MODEL_DE_SHA256="b7e53c90b1f0a38456f4cd62b366ecd58803cd97cd42b06438e2c131713d5e43"
APP_ID=527100
LAUNCH_OPTIONS='WINEDLLOVERRIDES="winhttp=n,b" %command%'

say()   { printf '%s\n' "$*"; }
step()  { printf '\n%s\n' "$*"; }        # a numbered step heading
ok()    { printf '  OK   %s\n' "$*"; }  # something done
info()  { printf '       %s\n' "$*"; }  # detail under a step
warn()  { printf '  !!   %s\n' "$*"; }  # needs the player's attention
fail()  { printf '\n  Error: %s\n' "$*" >&2; exit 1; }

usage() {
  cat <<'EOF'
Bridge Crew Revival installer (Linux)
  install.sh [game folder] [--uninstall] [--import-save | --no-import] [--voice-language=german | english]
             [--quest-controls=yes | no]
  --import-save  copy your Ubisoft cloud save (starts the game once; Ubisoft Connect must be signed in)
  --no-import    don't ask about it
  --voice-language=german | english   the voice commands' language, without asking
  --quest-controls=yes | no           Quest controller buttons through SteamVR, without asking
Environment: STBC_VERSION=0.6.1 installs that release instead of the latest.
             STBC_VOICE_LANGUAGE=german does the same as --voice-language=german.
             STBC_QUEST_CONTROLS=yes does the same as --quest-controls=yes.
EOF
}

download() { # url file
  if command -v curl >/dev/null; then curl -fL --progress-bar -o "$2" "$1"
  elif command -v wget >/dev/null; then wget -q --show-progress -O "$2" "$1"
  else fail "need curl or wget to download."; fi
}

extract() { # zip dir
  if command -v unzip >/dev/null; then unzip -oq "$1" -d "$2"
  elif command -v python3 >/dev/null; then python3 -I -m zipfile -e "$1" "$2"
  else fail "need unzip or python3 to extract zip files."; fi
}

# ---- Find the game ----------------------------------------------------------------------------

find_game() {
  local roots=(
    "$HOME/.local/share/Steam"
    "$HOME/.steam/steam"
    "$HOME/.steam/root"
    "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"   # Flatpak
    "$HOME/snap/steam/common/.local/share/Steam"                   # Snap
  )
  local root lib libs=()
  for root in "${roots[@]}"; do
    [ -f "$root/steamapps/libraryfolders.vdf" ] || continue
    libs+=("$root")
    # "path"  "/mnt/games/SteamLibrary"
    while IFS= read -r lib; do libs+=("$lib"); done < <(
      sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$root/steamapps/libraryfolders.vdf")
  done
  for lib in "${libs[@]}"; do
    local manifest="$lib/steamapps/appmanifest_${APP_ID}.acf"
    [ -f "$manifest" ] || continue
    local dir
    dir="$(sed -n 's/^[[:space:]]*"installdir"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$manifest" | head -n1)"
    if [ -n "$dir" ] && [ -f "$lib/steamapps/common/$dir/stbc.exe" ]; then
      printf '%s\n' "$lib/steamapps/common/$dir"
      return 0
    fi
  done
  return 1
}

# ---- Ubisoft save import ------------------------------------------------------------------------

# Beta mode (the update question's unlisted B): the PvP test, [Debug] PvpTest in the mod's config.
pvp_test() { # game -> "true" / "false" (unset: false)
  local cfg="$1/BepInEx/config/stbc.revival.cfg"
  [ -f "$cfg" ] && sed -n '/^\[Debug\]/,/^\[/ s/^PvpTest = \([a-z]*\).*/\1/p' "$cfg" | head -n1 | grep -q true \
    && echo true || echo false
}

set_pvp_test() { # game, true|false
  local cfg="$1/BepInEx/config/stbc.revival.cfg"
  mkdir -p "$1/BepInEx/config"
  if [ -f "$cfg" ] && sed -n '/^\[Debug\]/,/^\[/p' "$cfg" | grep -q '^PvpTest = '; then
    # Only the key inside [Debug]; keeps BepInEx's CRLF line endings.
    sed -i "/^\[Debug\]/,/^\[/ s/^PvpTest = [^\r]*/PvpTest = $2/" "$cfg"
  else
    # BepInEx reads a section named twice as one, and tidies the file when the game starts.
    printf '\n[Debug]\n\nPvpTest = %s\n' "$2" >> "$cfg"
  fi
}

# ---- Quest controller buttons through SteamVR ---------------------------------------------------

quest_choice() { # text -> yes, no, or nothing
  case "$1" in [yY1tT]*) echo yes ;; [nN0fF]*) echo no ;; esac
}

quest_controls() { # game -> true / false ([VR] QuestControls in the mod's config, in any [VR] section)
  local cfg="$1/BepInEx/config/stbc.revival.cfg"
  [ -f "$cfg" ] && awk '/^\[/ { vr = ($0 ~ /^\[VR\]/) } vr && /^QuestControls = true/ { found = 1 } END { exit !found }' "$cfg" \
    && echo true || echo false
}

set_quest_controls() { # game, true|false
  local cfg="$1/BepInEx/config/stbc.revival.cfg"
  mkdir -p "$1/BepInEx/config"
  if [ -f "$cfg" ] && awk '/^\[/ { vr = ($0 ~ /^\[VR\]/) } vr && /^QuestControls = / { found = 1 } END { exit !found }' "$cfg"; then
    # Only the key inside [VR] sections; keeps BepInEx's CRLF line endings.
    awk -v v="$2" '/^\[/ { vr = ($0 ~ /^\[VR\]/) } vr && /^QuestControls = / { cr = ($0 ~ /\r$/) ? "\r" : ""; $0 = "QuestControls = " v cr } { print }' "$cfg" > "$cfg.new" && mv -f "$cfg.new" "$cfg"
  else
    # BepInEx reads a section named twice as one, and tidies the file when the game starts.
    printf '\n[VR]\n\nQuestControls = %s\n' "$2" >> "$cfg"
  fi
}

steamvr_settings() { # -> SteamVR's settings file (steamvr.vrsettings), or fails
  local root
  for root in "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" \
              "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/snap/steam/common/.local/share/Steam"; do
    [ -f "$root/config/steamvr.vrsettings" ] && { printf '%s\n' "$root/config/steamvr.vrsettings"; return 0; }
  done
  return 1
}

set_quest_binding() { # binding file, on|off -> prints done, steamvr-running, no-steamvr, not-yet or unchanged
  if pgrep -x vrserver >/dev/null 2>&1 || pgrep -x vrmonitor >/dev/null 2>&1; then echo steamvr-running; return 0; fi
  local file
  file="$(steamvr_settings)" || { echo no-steamvr; return 0; }
  command -v python3 >/dev/null || { echo no-steamvr; return 0; }
  # SteamVR's Touch layout for Bridge Crew (app 527100): on, pointed at the mod's file (what it was is kept beside
  # that file, steamvr-before.json); off, put back as it was. SteamVR's settings are backed up first.
  python3 -I - "$file" "$1" "$2" <<'EOF'
import json, os, re, shutil, sys
from pathlib import Path
path, binding, mode = sys.argv[1], sys.argv[2], sys.argv[3]
ours = "BepInEx/vr/quest-binding.json"
before_file = os.path.join(os.path.dirname(binding), "steamvr-before.json")
with open(path, encoding="utf-8") as f: settings = json.load(f)
app = settings.get("steam.app.527100") or {}
keys = [k for k in app if re.match(r"^oculus_touch(?:_.+)?_CurrentURL_legacy$", k)]
try:
    with open(before_file, encoding="utf-8") as f: before = json.load(f)
except Exception:
    before = {}
if mode == "on":
    if not keys: print("not-yet"); sys.exit(0)
    url = Path(os.path.abspath(binding)).as_uri()
    for key in keys:
        prefix = key[:-len("CurrentURL_legacy")]
        for k in (key, prefix + "AutosaveURL_legacy"):
            if k in app and not str(app[k]).endswith(ours): before[k] = app[k]
        app[key] = url
        app[prefix + "AutosaveURL_legacy"] = url
        app[prefix + "NeedToUpdateAutosave_legacy"] = False
    with open(before_file, "w", encoding="utf-8") as f: json.dump(before, f, indent=2)
else:
    keys = [k for k in keys if str(app[k]).endswith(ours)]
    if not keys: print("unchanged"); sys.exit(0)
    for key in keys:
        prefix = key[:-len("CurrentURL_legacy")]
        for k in (key, prefix + "AutosaveURL_legacy"):
            if k in before: app[k] = before[k]
            elif str(app.get(k, "")).endswith(ours): del app[k]
text = json.dumps(settings, indent=3)
json.loads(text)
shutil.copyfile(path, path + ".before-revival-quest.bak")
tmp = path + ".revival-new"
with open(tmp, "w", encoding="utf-8") as f: f.write(text)
os.replace(tmp, path)
print("done")
EOF
}

install_quest_controls() { # game choice(yes/no/"")
  local binding="$1/BepInEx/vr/quest-binding.json" choice="$2" on answer="" result
  [ -f "$binding" ] || return 0
  on="$(quest_controls "$1")"
  if [ -z "$choice" ]; then
    { : < /dev/tty; } 2>/dev/null || return 0
    if [ "$on" = true ]; then printf '       Playing on a Meta Quest through SteamVR (Virtual Desktop, Steam Link)? Use Quest controller buttons? [Y/n] ' > /dev/tty
    else printf '       Playing on a Meta Quest through SteamVR (Virtual Desktop, Steam Link)? Use Quest controller buttons? [y/N] ' > /dev/tty; fi
    read -r answer < /dev/tty || answer=""
    choice="$(quest_choice "$answer")"
    [ -n "$choice" ] || { [ "$on" = true ] && choice=yes || choice=no; }
  fi
  if [ "$choice" = yes ]; then
    set_quest_controls "$1" true
    result="$(set_quest_binding "$binding" on 2>/dev/null)" || result=error
    case "$result" in
      done) ok "Quest controller buttons on (A confirm, B back, X help, Y outside view, hold B to stand up and walk)" ;;
      steamvr-running) warn "Quest controller buttons are on, but SteamVR is running: quit it and run the installer again so SteamVR uses them." ;;
      not-yet) warn "Quest controller buttons are on, but SteamVR hasn't seen the game with your Quest yet: play once in VR, quit the game and SteamVR, then run the installer again." ;;
      *) warn "Quest controller buttons are on, but SteamVR's settings weren't found. In SteamVR's controller settings for Bridge Crew, choose \"Bridge Crew Revival: Quest controllers\"." ;;
    esac
  elif [ "$on" = true ]; then
    set_quest_controls "$1" false
    result="$(set_quest_binding "$binding" off 2>/dev/null)" || result=error
    if [ "$result" = steamvr-running ]; then warn "Quest controller buttons are off; quit SteamVR and run the installer again to give SteamVR its own layout back."
    else ok "Quest controller buttons off"; fi
  fi
  return 0
}

install_starter() { # game from: Revival's starter (core/ in the zip; older releases don't have it), which BepInEx's
  # loader (Doorstop) runs first: it gives the game's old Mono a working time zone when Proton's can't be read (a zone
  # Wine can't name made BepInEx stop before it started), then starts BepInEx as before. Only pointed at once it's there.
  [ -f "$2/core/StbcRevival.Doorstop.dll" ] || return 0
  local ini="$1/doorstop_config.ini"
  [ -f "$ini" ] || return 0
  mkdir -p "$1/BepInEx/core"
  cp "$2/core/StbcRevival.Doorstop.dll" "$1/BepInEx/core/" || { warn "Couldn't install Revival's starter."; return 0; }
  # The value only, keeping the line's own ending (CRLF or LF).
  sed -i 's/^\(target_assembly *= *\).*\(\r\)$/\1BepInEx\\core\\StbcRevival.Doorstop.dll\2/; t; s/^\(target_assembly *= *\).*$/\1BepInEx\\core\\StbcRevival.Doorstop.dll/' "$ini"
  grep -q '^target_assembly *= *BepInEx\\core\\StbcRevival.Doorstop.dll' "$ini" || warn "Couldn't point the mod loader at Revival's starter (in $ini)."
}

install_designer() { # game from: the bridge designer (designer/ in the zip; older releases don't have it), for those
  # who want it: just the program, in BepInEx/bridges beside the layouts it saves. It finds the game from where it is.
  [ -f "$2/designer/bridge-designer" ] || return 0
  mkdir -p "$1/BepInEx/bridges"
  # Replaced, not overwritten: a designer still open keeps running its old copy.
  { cp "$2/designer/bridge-designer" "$1/BepInEx/bridges/.bridge-designer.new" &&
    chmod +x "$1/BepInEx/bridges/.bridge-designer.new" &&
    mv -f "$1/BepInEx/bridges/.bridge-designer.new" "$1/BepInEx/bridges/bridge-designer"; } ||
    warn "Couldn't install the bridge designer."
  return 0
}

ask() { # question -> 0 for yes; reads the terminal even when the script is piped into bash
  local answer=""
  { : < /dev/tty; } 2>/dev/null || return 1   # no terminal (automated run): don't ask
  printf '%s [y/N] ' "$1" > /dev/tty
  read -r answer < /dev/tty || return 1
  case "$answer" in [yY]*) return 0 ;; *) return 1 ;; esac
}

set_import_flag() { # game value
  local cfg="$1/BepInEx/config/stbc.revival.cfg"
  if [ -f "$cfg" ] && grep -q '^FetchUbisoftSave' "$cfg"; then
    sed -i "s/^FetchUbisoftSave = .*/FetchUbisoftSave = $2/" "$cfg"
  elif [ "$2" = true ]; then
    printf '\n[Import]\n\nFetchUbisoftSave = true\n' >> "$cfg"
  fi
}

launch_option_set() { # the WINEDLLOVERRIDES launch option, in any Steam user's settings
  local root
  for root in "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/snap/steam/common/.local/share/Steam"; do
    grep -qs 'winhttp=n,b' "$root"/userdata/*/config/localconfig.vdf && return 0
  done
  return 1
}

# ---- Proton prefix --------------------------------------------------------------------------------

# Load winhttp.dll (BepInEx's loader) from the game folder in the game's own Wine prefix. Unlike the
# WINEDLLOVERRIDES launch option this also covers the game when Ubisoft Connect restarts it, and nobody
# has to edit Steam settings. The prefix exists once the game has been started under Proton.
# Voice commands: Vosk (libvosk.dll and the three runtime DLLs it needs, Windows builds as the game runs
# under Proton) and the model, in BepInEx/vosk. Run in a subshell: a failure there is only a warning.
install_vosk() { # game tmp
  local vosk="$1/BepInEx/vosk" dll
  info "Downloading voice recognition (Vosk and its English model, about 55 MB)..."
  download "$VOSK_URL" "$2/vosk.zip"
  echo "$VOSK_SHA256  $2/vosk.zip" | sha256sum -c --quiet - || fail "the Vosk download was damaged (checksum mismatch)."
  download "$VOSK_MODEL_URL" "$2/vosk-model.zip"
  echo "$VOSK_MODEL_SHA256  $2/vosk-model.zip" | sha256sum -c --quiet - || fail "the voice model download was damaged (checksum mismatch)."
  extract "$2/vosk.zip" "$2/vosk"
  extract "$2/vosk-model.zip" "$2/vosk-model"
  mkdir -p "$vosk"
  for dll in libvosk.dll libgcc_s_seh-1.dll libstdc++-6.dll libwinpthread-1.dll; do
    cp "$(find "$2/vosk" -name "$dll" | head -n1)" "$vosk/" || fail "$dll is missing from the Vosk download."
  done
  rm -rf "$vosk/model"
  mv "$(find "$2/vosk-model" -mindepth 1 -maxdepth 1 -type d | head -n1)" "$vosk/model"
  # 0.7.2 wrote VoiceCommands = false (then off by default); with Vosk here for the first time, switch it on.
  [ -f "$1/BepInEx/config/stbc.revival.cfg" ] && sed -i 's/^VoiceCommands = false/VoiceCommands = true/' "$1/BepInEx/config/stbc.revival.cfg"
  return 0
}

# The voice commands' language: [Voice] VoiceLanguage in the mod's config (English when it isn't there).
voice_choice() { # text -> German, English, or nothing
  case "$1" in [gGdD]*) echo German ;; [eE]*) echo English ;; esac
}

voice_language() { # game -> German / English
  local cfg="$1/BepInEx/config/stbc.revival.cfg" language=""
  [ -f "$cfg" ] && language="$(sed -n '/^\[Voice\]/,/^\[/ s/^VoiceLanguage = \([A-Za-z]*\).*/\1/p' "$cfg" | head -n1)"
  echo "${language:-English}"
}

set_voice_language() { # game, German|English
  local cfg="$1/BepInEx/config/stbc.revival.cfg"
  mkdir -p "$1/BepInEx/config"
  if [ -f "$cfg" ] && sed -n '/^\[Voice\]/,/^\[/p' "$cfg" | grep -q '^VoiceLanguage = '; then
    # Only the key inside [Voice]; keeps BepInEx's CRLF line endings.
    sed -i "/^\[Voice\]/,/^\[/ s/^VoiceLanguage = [^\r]*/VoiceLanguage = $2/" "$cfg"
  else
    # BepInEx reads a section named twice as one, and tidies the file when the game starts.
    printf '\n[Voice]\n\nVoiceLanguage = %s\n' "$2" >> "$cfg"
  fi
}

ask_voice_language() { # game -> German / English; fails without a terminal (automated run: don't ask)
  local answer="" default
  default="$(voice_language "$1")"
  { : < /dev/tty; } 2>/dev/null || return 1
  printf '       Language of the voice commands? [E]nglish / [G]erman (Enter = %s) ' "$default" > /dev/tty
  read -r answer < /dev/tty || answer=""
  voice_choice "$answer" | grep . || echo "$default"
}

install_vosk_german() { # game tmp: the German model, next to the English one. Run in a subshell.
  local vosk="$1/BepInEx/vosk"
  info "Downloading the German voice model (about 45 MB)..."
  download "$VOSK_MODEL_DE_URL" "$2/vosk-model-de.zip"
  echo "$VOSK_MODEL_DE_SHA256  $2/vosk-model-de.zip" | sha256sum -c --quiet - || fail "the German voice model download was damaged (checksum mismatch)."
  extract "$2/vosk-model-de.zip" "$2/vosk-model-de"
  rm -rf "$vosk/model-de"
  mv "$(find "$2/vosk-model-de" -mindepth 1 -maxdepth 1 -type d | head -n1)" "$vosk/model-de"
}

prefix_reg() { # game -> path of the prefix's user.reg
  printf '%s\n' "$(cd "$1/../.." && pwd)/compatdata/$APP_ID/pfx/user.reg"
}

set_prefix_override() { # game on|off -> 0 if the prefix now has the override (or, for off, doesn't)
  local reg
  reg="$(prefix_reg "$1")"
  [ -f "$reg" ] || return 1
  [ -f "$reg.stbc-backup" ] || cp "$reg" "$reg.stbc-backup"
  # Drop any winhttp line in [Software\\Wine\\DllOverrides], then (for on) add ours right after the
  # section header and its #time line; add the section if the prefix has none.
  awk -v on="$2" '
    function add() { if (on == "on") print "\"winhttp\"=\"native,builtin\""; added = 1 }
    index($0, "[Software\\\\Wine\\\\DllOverrides]") == 1 { print; insection = 1; found = 1; next }
    insection && /^#time=/ { print; next }
    insection && !added { add() }
    insection && /^"winhttp"=/ { next }
    insection && (/^\[/ || /^$/) { insection = 0 }
    { print }
    END {
      if (!found && on == "on") { print ""; print "[Software\\\\Wine\\\\DllOverrides]"; add() }
    }' "$reg" > "$reg.stbc-tmp" && mv "$reg.stbc-tmp" "$reg"
  if [ "$2" = on ]; then grep -q '^"winhttp"="native,builtin"' "$reg"; else return 0; fi
}

start_game() {
  local url="steam://rungameid/$APP_ID"
  if command -v steam >/dev/null; then steam "$url" >/dev/null 2>&1 &
  elif command -v flatpak >/dev/null && flatpak info com.valvesoftware.Steam >/dev/null 2>&1; then
    flatpak run com.valvesoftware.Steam "$url" >/dev/null 2>&1 &
  else xdg-open "$url" >/dev/null 2>&1 &
  fi
}

# Report what the game is doing, from its Unity log (the mod's messages are copied there too).
watch_log() { # log from-line -> prints new milestones, echoes the new line count
  local log="$1" from="$2" total line
  total=$( { wc -l < "$log"; } 2>/dev/null || echo 0)
  [ "$total" -lt "$from" ] && from=0   # the log was restarted
  if [ "$total" -gt "$from" ]; then
    tail -n +"$((from + 1))" "$log" | head -n "$((total - from))" | while IFS= read -r line; do
      case "$line" in
        "Initialize engine version"*) info "- game starting" >&2 ;;
        *"Bridge Crew Revival"*" loaded."*) info "- mod loaded" >&2 ;;
        *"Ubisoft save import: this run"*) info "- waiting for your save: choose your controller in the game if it asks" >&2 ;;
        *"Ubisoft save import: quitting"*) info "- closing the game" >&2 ;;
      esac
    done
  fi
  echo "$total"
}

# The import starts Ubisoft Connect inside the game's Proton prefix, and it stays running afterwards,
# which keeps Steam showing the game as running. Close it, but only the copy in this game's prefix:
# other Ubisoft games have their own prefixes and their own copies.
close_ubisoft_connect() {
  local pid closed=0 waited=0
  while pgrep -f '\\stbc\.exe' >/dev/null 2>&1 && [ "$waited" -lt 30 ]; do sleep 2; waited=$((waited + 2)); done
  for pid in $(pgrep -f 'Ubisoft Game Launcher' 2>/dev/null); do
    tr '\0' '\n' < "/proc/$pid/environ" 2>/dev/null | grep -q "compatdata/$APP_ID" || continue
    kill "$pid" 2>/dev/null && closed=1
  done
  [ "$closed" = 1 ] && ok "Closed Ubisoft Connect (it was only needed for the import)"
  return 0
}

import_save() { # game -> prints the outcome
  local game="$1" result="$1/BepInEx/config/stbc.revival.import.txt" log="$1/stbc_Data/output_log.txt"
  local waited=0 seen loaded=0
  if ! grep -qs '^"winhttp"="native,builtin"' "$(prefix_reg "$game")" && ! launch_option_set; then
    warn "Can't import yet: the mod won't load until the game has been started once."
    info "Start the game from Steam, quit it, then run this installer again."
    return
  fi
  rm -f "$result"
  set_import_flag "$game" true
  seen=$( { wc -l < "$log"; } 2>/dev/null || echo 0)
  info "Starting Star Trek: Bridge Crew. When it asks you to choose a controller, choose one:"
  info "the game only connects to Ubisoft after that. It closes by itself when it's done."
  start_game
  while [ ! -f "$result" ] && [ "$waited" -lt 420 ]; do
    sleep 5; waited=$((waited + 5))
    seen=$(watch_log "$log" "$seen")
    grep -qs 'Bridge Crew Revival.* loaded\.' "$log" && loaded=1
    if [ $((waited % 30)) -eq 0 ]; then
      info "... still waiting ($((waited / 60))m$((waited % 60))s)"
      [ "$loaded" = 0 ] && [ "$waited" -ge 90 ] && info "    The mod hasn't loaded yet. If the game is at its menu, quit it: it started without the mod."
    fi
  done
  if [ ! -f "$result" ]; then
    set_import_flag "$game" false
    warn "Your save didn't arrive within 7 minutes, so nothing was imported."
    info "Run the installer again to retry. (Details: BepInEx/LogOutput.log in the game folder.)"
    return
  fi
  case "$(sed -n 1p "$result")" in
    ok)   ok "$(sed -n 2p "$result")"; close_ubisoft_connect ;;
    none) ok "Your Ubisoft account has no Bridge Crew save, so there was nothing to import."; close_ubisoft_connect ;;
    *)    warn "$(sed -n 2p "$result")"; info "Run the installer again to retry." ;;
  esac
}

main() {
  local uninstall=0 game="" import="" beta="" voice="" quest="" arg
  voice="$(voice_choice "${STBC_VOICE_LANGUAGE:-}")"
  quest="$(quest_choice "${STBC_QUEST_CONTROLS:-}")"
  for arg in "$@"; do
    case "$arg" in
      --uninstall) uninstall=1 ;;
      --import-save) import=yes ;;
      --no-import) import=no ;;
      --voice-language=*) voice="$(voice_choice "${arg#*=}")" ;;
      --quest-controls=*) quest="$(quest_choice "${arg#*=}")" ;;
      -h|--help) usage; exit 0 ;;
      *) game="$arg" ;;
    esac
  done

  say "Bridge Crew Revival installer"
  say "Adds online multiplayer over Steam to Star Trek: Bridge Crew. Nothing to set up: just answer"
  say "the questions as they come."

  step "1. Finding the game"
  if [ -z "$game" ]; then
    game="$(find_game)" || fail "couldn't find Star Trek: Bridge Crew in your Steam libraries.
  If it's installed somewhere unusual, run the installer with its folder:
    bash install.sh \"/path/to/Star Trek Bridge Crew\""
  fi
  [ -f "$game/stbc.exe" ] || fail "\"$game\" isn't the Bridge Crew folder (there's no stbc.exe in it)."
  ok "Found it: $game"

  # The game itself runs as "S:\...\stbc.exe"; Proton's launcher wrapper (".../stbc.exe") lingers while
  # anything else, e.g. Ubisoft Connect, still runs in the game's prefix, so match the backslash.
  if pgrep -f '\\stbc\.exe' >/dev/null 2>&1; then
    fail "Star Trek: Bridge Crew is running. Quit it, then run the installer again."
  fi

  # Already installed, and not told to uninstall: update (Enter), or remove? (Only with a terminal to ask.)
  if [ "$uninstall" = 0 ] && [ -f "$game/BepInEx/plugins/StbcRevival.dll" ] && { : < /dev/tty; } 2>/dev/null; then
    local answer=""
    info "Bridge Crew Revival is installed."
    printf '       Update it, or remove it? [U]pdate / [R]emove (Enter = update) ' > /dev/tty
    read -r answer < /dev/tty || answer=""
    case "$answer" in
      [rR]*) uninstall=1 ;;
      [bB]*) if [ "$(pvp_test "$game")" = true ]; then beta=false; else beta=true; fi ;;
    esac
  fi

  # ---- Uninstall ------------------------------------------------------------------------------

  if [ "$uninstall" = 1 ]; then
    step "2. Removing Bridge Crew Revival"
    rm -f "$game/BepInEx/plugins/StbcRevival.dll" "$game/BepInEx/plugins/StbcRevival.pdb" \
          "$game/BepInEx/plugins/StbcCore.dll" "$game/BepInEx/plugins/StbcCore.pdb"
    rm -rf "$game/BepInEx/plugins/RollPatchData" "$game/BepInEx/plugins/PhaserData"
    for log in roll-patch.log roll-patch.prev.log phaser-cone.log enemy-ai.log; do
      rm -f "$game/BepInEx/$log" "$game/BepInEx/plugins/$log"
    done
    rm -f "$game/BepInEx/native/rnnoise.dll" "$game/BepInEx/native/speexdsp.dll"
    rmdir "$game/BepInEx/native" 2>/dev/null || true
    rm -f "$game/BepInEx/bridges/bridge-designer" "$game/BepInEx/core/StbcRevival.Doorstop.dll"
    # SteamVR's own controller layout back, if the Quest buttons had it use the mod's.
    if [ "$(set_quest_binding "$game/BepInEx/vr/quest-binding.json" off 2>/dev/null)" = steamvr-running ]; then
      warn "SteamVR is running: quit it and run the uninstaller again to give SteamVR its own Quest layout back."
    fi
    # Without winhttp.dll BepInEx doesn't load at all; the BepInEx folder is left for you to delete.
    rm -f "$game/winhttp.dll" "$game/doorstop_config.ini" "$game/.doorstop_version" "$game/changelog.txt"
    set_prefix_override "$game" off || true
    ok "Removed the mod and switched off its loader (BepInEx)"
    info "Your settings and the voice-command files (BepInEx/vosk, so a reinstall needn't download them again)"
    info "are left in \"$game/BepInEx\"; delete that folder too if you like."
    info "If you ever set launch options for the game in Steam, you can clear them."
    say ""
    say "Done. Star Trek: Bridge Crew is back to normal."
    exit 0
  fi

  tmp="$(mktemp -d)"
  trap 'rm -rf "$tmp"' EXIT

  step "2. Installing"

  # ---- The mod's files: next to this script (release zip), or the GitHub release --------------

  local here="" plugins version
  if [ -n "${BASH_SOURCE[0]:-}" ] && [ -f "${BASH_SOURCE[0]}" ]; then
    here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
  fi
  # A zip's own copy, unless the website has a newer release (running an old zip's installer again would
  # otherwise put the same old version back).
  local zipped=0 mine latest
  [ -n "$here" ] && [ -f "$here/plugins/StbcRevival.dll" ] && zipped=1
  if [ "$zipped" = 1 ] && [ -z "${STBC_VERSION:-}" ]; then
    mine="$(basename "$here")"; mine="${mine#BridgeCrewRevival-}"
    latest="$(curl -fsSL --max-time 15 https://demigodrick.github.io/bridge-crew-revival/version.txt 2>/dev/null | tr -d '[:space:]' || true)"
    case "$mine$latest" in *[!0-9.]*|"") ;; *)
      if [ "$latest" != "$mine" ] && [ "$(printf '%s\n%s\n' "$mine" "$latest" | sort -V | tail -n1)" = "$latest" ]; then
        info "This zip has Bridge Crew Revival $mine; $latest is out, so that's what goes in."
        zipped=0
      fi ;;
    esac
  fi
  if [ "$zipped" = 1 ]; then
    plugins="$here/plugins"
  else
    local base="https://github.com/$REPO/releases/latest/download"
    [ -n "${STBC_VERSION:-}" ] && base="https://github.com/$REPO/releases/download/v${STBC_VERSION#v}"
    info "Downloading Bridge Crew Revival..."
    download "$base/BridgeCrewRevival.zip" "$tmp/mod.zip"
    download "$base/BridgeCrewRevival.zip.sha256" "$tmp/mod.zip.sha256"
    echo "$(cut -d' ' -f1 "$tmp/mod.zip.sha256")  $tmp/mod.zip" | sha256sum -c --quiet - \
      || fail "the Bridge Crew Revival download was damaged (checksum mismatch). Try again."
    extract "$tmp/mod.zip" "$tmp/mod"
    plugins="$(dirname "$(find "$tmp/mod" -name StbcRevival.dll | head -n1)")"
  fi
  [ -f "$plugins/StbcRevival.dll" ] && [ -f "$plugins/StbcCore.dll" ] || fail "the mod's files are missing."
  version="$(basename "$(dirname "$plugins")")"   # BridgeCrewRevival-<version>
  version="${version#BridgeCrewRevival-}"
  case "$version" in [0-9]*) ;; *) version="" ;; esac

  # ---- BepInEx --------------------------------------------------------------------------------

  if [ -f "$game/winhttp.dll" ] && [ -f "$game/BepInEx/core/BepInEx.dll" ]; then
    ok "Mod loader (BepInEx $BEPINEX_VERSION) already installed"
  else
    info "Downloading the mod loader (BepInEx $BEPINEX_VERSION)..."
    download "$BEPINEX_URL" "$tmp/bepinex.zip"
    echo "$BEPINEX_SHA256  $tmp/bepinex.zip" | sha256sum -c --quiet - \
      || fail "the BepInEx download was damaged (checksum mismatch). Try again."
    extract "$tmp/bepinex.zip" "$game"
    ok "Mod loader (BepInEx $BEPINEX_VERSION) installed"
  fi

  # Unity 5.4 needs BepInEx to start from MonoBehaviour's static constructor: the default
  # (Application) loads plugins during the script-domain reload and the game hangs on a black screen.
  local cfg="$game/BepInEx/config/BepInEx.cfg"
  mkdir -p "$game/BepInEx/config" "$game/BepInEx/plugins"
  if [ -f "$cfg" ]; then
    # Only the Type key inside [Preloader.Entrypoint]; keeps BepInEx's CRLF line endings.
    sed -i '/^\[Preloader\.Entrypoint\]/,/^\[/ s/^Type = [^\r]*/Type = MonoBehaviour/' "$cfg"
  else
    # BepInEx fills in every other setting on first launch.
    printf '[Preloader.Entrypoint]\n\nAssembly = UnityEngine.dll\n\nType = MonoBehaviour\n\nMethod = .cctor\n' > "$cfg"
  fi
  grep -q '^Type = MonoBehaviour' "$cfg" || fail "couldn't set up the mod loader (in $cfg)."

  # ---- Install ----------------------------------------------------------------------------------

  cp "$plugins/"Stbc*.dll "$game/BepInEx/plugins/"
  cp "$plugins/"Stbc*.pdb "$game/BepInEx/plugins/" 2>/dev/null || true
  # Cleo's 3D flight data and phaser cone models: in plugins/ in the zip, beside the DLL.
  for d in RollPatchData PhaserData; do
    if [ -d "$plugins/$d" ]; then mkdir -p "$game/BepInEx/plugins/$d" && cp -r "$plugins/$d/." "$game/BepInEx/plugins/$d/"; fi
  done
  # Voice chat's native DLLs, beside plugins/ in the zip (older releases don't have them).
  if [ -f "$plugins/../native/rnnoise.dll" ]; then
    mkdir -p "$game/BepInEx/native"
    cp "$plugins/../native/"*.dll "$game/BepInEx/native/"
  fi
  # Ship classes, bridge sets and the second sector of our own, beside plugins/ in the zip.
  for d in ships bridges vr galaxies; do
    if [ -d "$plugins/../$d" ]; then mkdir -p "$game/BepInEx/$d" && cp -r "$plugins/../$d/." "$game/BepInEx/$d/"; fi
  done
  install_designer "$game" "$plugins/.."
  install_starter "$game" "$plugins/.."
  ok "Bridge Crew Revival${version:+ $version} installed"
  if [ -n "$beta" ]; then
    set_pvp_test "$game" "$beta"
    if [ "$beta" = true ]; then
      ok "Beta mode on: the PvP test mission is in the Revival missions (choose B again to turn it off)"
    else
      ok "Beta mode off: the PvP test mission is gone again"
    fi
  fi
  if [ -f "$game/BepInEx/vosk/libvosk.dll" ] && [ -d "$game/BepInEx/vosk/model" ]; then
    ok "Voice recognition (Vosk) already installed"
  elif (install_vosk "$game" "$tmp"); then
    ok "Voice recognition (Vosk) installed"
    info "Voice commands: as captain, hold V (or the voice button) and give an order, e.g. \"red alert\"."
  else
    warn "Voice commands won't work (see above). Everything else does; run the installer again to retry."
  fi
  if [ -f "$game/BepInEx/vosk/libvosk.dll" ]; then
    local choice="$voice"
    [ -n "$choice" ] || choice="$(ask_voice_language "$game")" || choice=""
    if [ "$choice" = German ]; then
      if [ -d "$game/BepInEx/vosk/model-de" ] || (install_vosk_german "$game" "$tmp"); then
        set_voice_language "$game" German
        ok "Voice commands in German"
        info "Voice commands: hold V (or the voice button) and give an order in German, e.g. \"Roter Alarm\"."
      else
        warn "German voice commands won't work (see above). They stay as they were; run the installer again to retry."
      fi
    elif [ "$choice" = English ] && [ "$(voice_language "$game")" = German ]; then
      set_voice_language "$game" English
    fi
  fi
  install_quest_controls "$game" "$quest"
  local loader_on=1
  if set_prefix_override "$game" on; then
    ok "Mod loader switched on for the game (no Steam launch options needed)"
  elif launch_option_set; then
    ok "Mod loader switched on by the game's Steam launch options"
  else
    loader_on=0
  fi

  # ---- Ubisoft save ---------------------------------------------------------------------------

  step "3. Your avatar and settings (optional)"
  if [ "$import" != yes ] && [ -f "$game/BepInEx/config/stbc.revival.save.json" ]; then
    ok "Already kept on this PC; nothing to do"
  elif [ "$import" = no ]; then
    info "Skipped"
  else
    info "Bridge Crew only saved your avatar and settings on Ubisoft's servers. They can be copied to"
    info "this PC once: the game starts, signs in with Ubisoft Connect (which must be installed and"
    info "signed in), copies your save and closes again. It takes a minute or two."
    if [ "$import" = yes ] || ask "       Copy them now?"; then
      import_save "$game"
    else
      info "Skipped. To do it later, run the installer again and answer yes."
    fi
  fi

  # ---- Summary ----------------------------------------------------------------------------------

  say ""
  if [ "$loader_on" = 1 ]; then
    say "All done: Bridge Crew Revival${version:+ $version} is installed."
    say "Launch Star Trek: Bridge Crew from Steam as usual. To update later, run the same command again."
  else
    say "Installed, with one step left: the game has never been started on this PC, so the mod loader"
    say "can't be switched on yet. Start the game once from Steam, quit it, and run this installer again."
    say "(Or set the game's Steam launch options, Properties > General, to: $LAUNCH_OPTIONS)"
  fi
}

# Everything runs from here, so a partly downloaded script (curl | bash) does nothing.
main "$@"
