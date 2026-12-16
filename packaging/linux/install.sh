#!/bin/sh
# Installs Power Meter for the current user. No root needed.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
bin="$HOME/.local/bin"
apps="$HOME/.local/share/applications"
icons="$HOME/.local/share/icons/hicolor/256x256/apps"
mkdir -p "$bin" "$apps" "$icons"
install -m 0755 "$here/powermeter" "$bin/powermeter"
install -m 0644 "$here/powermeter.png" "$icons/powermeter.png"
sed "s|^Exec=powermeter|Exec=$bin/powermeter|" "$here/powermeter.desktop" > "$apps/powermeter.desktop"
echo "Installed to $bin/powermeter. Start it from your applications menu, or run: powermeter"
echo "For CPU power readings, run once: sudo sh $here/enable-power-counters.sh   (see the README first)"
