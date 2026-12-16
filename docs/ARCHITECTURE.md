# Architecture

```
src/
  PowerMeter.Core      measurement model, storage, settings, alerts (no Windows dependencies)
  PowerMeter.Sensors   Windows sensors: battery, CPU load, CPU and GPU power, per-program usage
  PowerMeter.App       process host: sampler, local web server, tray, widget, window
    Web/               the interface (HTML, CSS, JavaScript, embedded fonts)
tests/                 unit tests for Core
tools/dev-server.mjs   serves the interface with fake data, for design work without Windows
```

**Core** is plain .NET and is tested on both Linux and Windows in CI. It holds the estimator, the calibration fit, the SQLite storage (write-ahead log, per-minute totals, per-program hourly totals, sessions), the alert rules and the settings.

**Sensors** reads Windows. Battery discharge comes from the BatteryStatus WMI class, CPU load from `GetSystemTimes`, CPU package and discrete GPU power from LibreHardwareMonitor, and per-program CPU and GPU use from process times and the GPU Engine performance counters. Every sensor fails soft: a missing counter lowers the accuracy label, it does not stop the app.

**App** runs a sampler thread every two seconds. Each tick reads the sensors, estimates power, records the sample, attributes energy to programs, updates running totals and checks alert rules. A small HTTP server bound to 127.0.0.1 on a random port serves the embedded interface and a JSON API. It accepts only requests addressed to itself and requires JSON content for writes, so other web pages cannot drive it. The window is WebView2 pointed at that server. Closing the window hides it to the tray.

**Start at sign-in** is a scheduled task with highest privileges rather than a Run key, because the app needs administrator rights and Windows will not start such a program silently from a Run key. The task is created with battery restrictions off so it also runs on battery.
