# Architecture

```
src/
  PowerMeter.Core            measurement model, storage, settings, alerts, insights (no OS dependencies)
  PowerMeter.Host            sampler engine, local web server, and the interface (HTML, CSS, JS, fonts)
  PowerMeter.Sensors         Windows sensors
  PowerMeter.Sensors.Linux   Linux sensors, read from /proc and /sys
  PowerMeter.App             Windows shell: tray, widget, WebView2 window, autostart
  PowerMeter.Linux           Linux shell: console process, app-mode window, notify-send, autostart
tests/                       unit tests for Core and the Linux sensors
tools/dev-server.mjs         serves the interface with fake data, for design work without an OS-specific build
packaging/linux/             tar.gz and .deb scripts
installer/                   Inno Setup script
```

Both shells are thin. Everything else is shared through one contract, `ISensorSuite` in Core, which a platform implements to supply battery state, CPU load, CPU and GPU power and per-program usage.

**Core** holds the estimator, the calibration fit, the SQLite storage (write-ahead log, per-minute totals, per-program hourly totals, sessions), the alert rules, and the insight engine behind the smart notifications. It is tested on Linux and Windows in CI.

**Estimator.** On battery the discharge rate is the measurement, and what the CPU and GPU do not account for is learned as the base load of the rest of the machine. On mains that base load is reused and combined with CPU and GPU power and any charging power. With no hardware counter it falls back to a load model and labels the reading as such.

**Sensors.** On Windows, battery discharge comes from the BatteryStatus WMI class, CPU load from `GetSystemTimes`, CPU package and discrete GPU power from LibreHardwareMonitor, and per-program use from process times and the GPU Engine counters. On Linux, battery comes from `/sys/class/power_supply`, CPU power from the RAPL energy counters in `/sys/class/powercap`, load from `/proc/stat`, NVIDIA power from `nvidia-smi` and AMD power from hwmon. The Linux sensors take a root directory, so tests run them against a fake tree. Every sensor fails soft: a missing counter lowers the accuracy label and never stops the app.

**Host.** The engine runs a sampler every two seconds: read sensors, estimate power, record the sample, attribute energy to programs, update running totals, evaluate alert rules and insights. A small HTTP server bound to 127.0.0.1 serves the embedded interface and a JSON API. It accepts only requests addressed to itself and requires JSON content for writes, so other web pages cannot drive it.

**Smart notifications.** `UsageModel` learns typical draw for each hour of the week from 28 days of history, and `AppModel` learns what each program normally uses. `InsightEngine` compares the present with those models and produces at most one alert at a time: unusual draw for the hour, a background program using power, a monthly budget that will run out early, a summary of yesterday, and a debrief after a session. `Throttle` doubles the wait each time a kind repeats, up to a week. Every alert carries the reason it fired.

**Windows start at sign-in** is a scheduled task with highest privileges, because the app needs administrator rights and Windows does not start such a program silently from a Run key. **Linux start at login** is an XDG autostart entry.
