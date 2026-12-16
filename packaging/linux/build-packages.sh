#!/bin/bash
# Builds the tar.gz and the .deb from publish-linux/powermeter. Usage: build-packages.sh VERSION
set -euo pipefail
version=${1:?usage: build-packages.sh VERSION}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
out="$root/dist"
mkdir -p "$out"
work=$(mktemp -d)

# tarball with the user-level installer
dir="$work/powermeter-$version-linux-x64"
mkdir -p "$dir"
cp "$root/publish-linux/powermeter" "$here"/{powermeter.png,powermeter.desktop,install.sh,uninstall.sh,enable-power-counters.sh} "$dir/"
tar -C "$work" -czf "$out/PowerMeter-$version-linux-x64.tar.gz" "powermeter-$version-linux-x64"

# Debian package
pkg="$work/pkg"
mkdir -p "$pkg/DEBIAN" "$pkg/usr/bin" "$pkg/usr/share/applications" "$pkg/usr/share/icons/hicolor/256x256/apps" "$pkg/usr/share/powermeter"
install -m 0755 "$root/publish-linux/powermeter" "$pkg/usr/bin/powermeter"
install -m 0644 "$here/powermeter.desktop" "$pkg/usr/share/applications/powermeter.desktop"
install -m 0644 "$here/powermeter.png" "$pkg/usr/share/icons/hicolor/256x256/apps/powermeter.png"
install -m 0755 "$here/enable-power-counters.sh" "$pkg/usr/share/powermeter/enable-power-counters.sh"
cat > "$pkg/DEBIAN/control" <<CONTROL
Package: powermeter
Version: $version
Section: utils
Priority: optional
Architecture: amd64
Maintainer: Mostafa Okhrais <MostafaOkhrais@users.noreply.github.com>
Homepage: https://github.com/MostafaOkhrais/PowerMeter
Recommends: libnotify-bin, xdg-utils
Suggests: chromium | google-chrome-stable
Description: Laptop power meter with cost and per-program energy
 Shows how much electricity a laptop draws, what it costs and which
 programs use it. Readings are estimates close to the real draw.
 CPU power needs read access to the energy counters; see
 /usr/share/powermeter/enable-power-counters.sh.
CONTROL
dpkg-deb --build --root-owner-group "$pkg" "$out/PowerMeter-$version-amd64.deb" >/dev/null
rm -rf "$work"
ls -l "$out"
