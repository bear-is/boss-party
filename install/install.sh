#!/bin/bash
# Installs Boss Party on Linux and Mac:  curl -fsSL https://github.com/bear-is/boss-party/releases/latest/download/install.sh | bash
main() {
  set -e
  no() { echo "Not installed: $1"; exit 1; }
  if pgrep -f '[h]ollow_knight\.(x86_64|exe|app/Contents/MacOS)' >/dev/null; then no "close Hollow Knight first, then run this again."; fi
  local mods="" root lib dir tmp
  while IFS= read -r lib; do
    for dir in hollow_knight_Data hollow_knight.app/Contents/Resources/Data; do
      dir="$lib/steamapps/common/Hollow Knight/$dir/Managed/Mods"
      if [ -z "$mods" ] && [ -d "$dir/HKMP" ]; then mods=$dir; fi
    done
  done < <(for root in "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/snap/steam/common/.local/share/Steam" "$HOME/Library/Application Support/Steam"; do
    [ -d "$root" ] || continue
    echo "$root"
    [ -f "$root/steamapps/libraryfolders.vdf" ] && sed -n 's/.*"path"[[:space:]]*"\([^"]*\)".*/\1/p' "$root/steamapps/libraryfolders.vdf"
  done)
  [ -n "$mods" ] || no "could not find Hollow Knight with Easy HKMP in Steam. Install Easy HKMP first."
  tmp=$(mktemp -d)
  echo "Downloading Boss Party..."
  curl -fsSL -o "$tmp/BossParty.zip" https://github.com/bear-is/boss-party/releases/latest/download/BossParty.zip || no "the download failed."
  if command -v unzip >/dev/null; then unzip -qo "$tmp/BossParty.zip" -d "$mods" || no "could not unpack the mod."; else python3 -I -m zipfile -e "$tmp/BossParty.zip" "$mods" || no "could not unpack the mod."; fi
  [ -f "$mods/BossParty/BossParty.dll" ] || no "the mod did not arrive in the Mods folder."
  if [ -d "$mods/HitFreezeFix" ]; then mkdir -p "$mods/Disabled"; mv "$mods/HitFreezeFix" "$mods/Disabled/HitFreezeFix-$(date +%s)"; fi
  echo "Done! Boss Party is installed. Start Hollow Knight from Steam."
}

show() { # a window with the result, for when there is no terminal
  if command -v kdialog >/dev/null; then kdialog --title "Boss Party" --msgbox "$1"
  elif command -v zenity >/dev/null; then zenity --info --title="Boss Party" --text="$1"
  elif command -v notify-send >/dev/null; then notify-send "Boss Party" "$1"
  elif command -v xmessage >/dev/null; then xmessage "$1"; fi
}

if [ -t 1 ]; then
  (main); code=$?
  if [ -t 0 ]; then read -r -p "Press Enter to close "; fi
else
  result=$(main 2>&1); code=$?
  echo "$result"
  show "$(echo "$result" | tail -n 1)" >/dev/null 2>&1
fi
exit $code
