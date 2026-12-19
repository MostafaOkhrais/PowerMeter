# Changelog

## 2.0.0

Rewrite in C# on .NET 8.

- Battery discharge is used as the measurement when unplugged, and the rest of the machine's draw is learned from it.
- Storage rebuilt: per-minute totals kept indefinitely, raw samples for three days, sessions written continuously and recovered after a crash.
- Per-program energy from process CPU time and GPU engine utilisation.
- New interface with an error band on every reading.
- Desktop widget, tray menu, budgets and quiet hours.
- Single-file executable and installer; no Python or extra files.
- Smart notifications: unusual draw for the hour, background power hogs, budget forecast, daily summary and session debrief, each with its reason and a back-off when repeated.
- Thamara identity: palette, fonts, mark and name, with the draw shown in a bowl gauge built from the Thamara mark.
- Linux version (.deb and tar.gz) using the battery, RAPL, NVIDIA and AMD sensors.

## 1.x

Python and PowerShell version, kept on the `main` branch.
