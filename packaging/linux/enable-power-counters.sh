#!/bin/sh
# Lets every user on this machine read the CPU energy counters, so Power Meter can measure CPU power.
# Linux restricts these files to root because they can leak information about what a machine is computing
# (the PLATYPUS side channel). Only run this on a machine you are comfortable with that on.
# Undo with: sudo sh enable-power-counters.sh --undo
set -eu
[ "$(id -u)" -eq 0 ] || { echo "Run with sudo." >&2; exit 1; }
conf=/etc/tmpfiles.d/powermeter-rapl.conf
if [ "${1:-}" = "--undo" ]; then
  rm -f "$conf"
  chmod 0400 /sys/class/powercap/intel-rapl*/energy_uj /sys/class/powercap/intel-rapl*/*/energy_uj 2>/dev/null || true
  echo "Restored the default restriction."
  exit 0
fi
cat > "$conf" <<'CONF'
z /sys/class/powercap/intel-rapl:*/energy_uj 0444 root root - -
z /sys/class/powercap/intel-rapl:*:*/energy_uj 0444 root root - -
CONF
systemd-tmpfiles --create "$conf"
echo "Done. It persists across reboots. Restart Power Meter to pick it up."
