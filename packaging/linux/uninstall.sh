#!/bin/sh
set -eu
rm -f "$HOME/.local/bin/powermeter" "$HOME/.local/share/applications/powermeter.desktop" \
      "$HOME/.local/share/icons/hicolor/256x256/apps/powermeter.png" "$HOME/.config/autostart/powermeter.desktop"
echo "Removed. Your history is kept in ~/.local/share/powermeter; delete that folder to remove it too."
