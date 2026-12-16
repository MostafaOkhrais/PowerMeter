# Power Meter

A Windows tray app that shows how much electricity your laptop is drawing right now, what that costs, and which programs are responsible. It runs in a small window, keeps a long history, and can pin a live readout to the desktop.

![Live reading](docs/img/now.png)

The figures are estimates. They are close to the real draw and carry an error bound, but they are not a certified measurement and do not replace a plug-in power meter. Screenshots here use demo data.

## What it does

- **Live power in watts**, updated every two seconds, with the margin of error drawn on the dial and on the chart.
- **Three sources, labelled honestly.** On battery it reads the discharge rate, which is a real measurement. On mains it combines the CPU package counter with a learned figure for the rest of the machine. If no counter is available it falls back to a load model and says so.
- **Per-program energy.** Dynamic CPU and GPU energy is shared among programs by the time each one actually used.
- **History that survives restarts.** Per-minute totals are kept indefinitely, raw samples for three days, and sessions are written as they run, so a crash leaves a session marked as interrupted instead of losing it.
- **Sessions.** Start one before a render or a game and compare it with earlier ones.
- **Budgets and notifications.** Daily and monthly limits, a sustained-high-draw warning, and quiet hours.
- **Desktop widget.** Always on top, draggable, remembers its position.
- **Calibration with a plug-in meter.** Three to five readings (idle, video, heavy load, charging) correct the offset and slope. The error shown is measured from your own readings once there are enough of them.

| Programs | Days |
| --- | --- |
| ![Programs](docs/img/apps.png) | ![Days](docs/img/days.png) |

## Install

Download one file from the [latest release](../../releases/latest):

- `PowerMeter-Setup.exe` installs it with a Start menu entry and an optional desktop shortcut.
- `PowerMeter-portable.exe` is the same program as a single file. Nothing else needs to be downloaded or unpacked.

Requirements: Windows 10 or 11, 64-bit. The app asks for administrator permission because reading CPU power counters needs a kernel driver. If Windows blocks the driver, the app still runs with lower accuracy and shows the driver status in Settings. The interface uses WebView2, which is built into Windows 11 and most Windows 10 installs; if it is missing the interface opens in your default browser instead.

For the best first result, unplug the charger for five to ten minutes while using the laptop normally. That is when the app measures the real draw and learns how much the rest of the machine uses.

Your data stays on your computer, in `%LOCALAPPDATA%\PowerMeter`. Nothing is sent anywhere.

## How accurate is it

See [docs/ACCURACY.md](docs/ACCURACY.md) for the method, the formulas and the known limits. In short: on battery the figure is measured and the error is a few percent; on mains it is an estimate whose error is shown next to every reading and shrinks after calibration.

## Build from source

```
dotnet test tests/PowerMeter.Core.Tests
dotnet publish src/PowerMeter.App -c Release -o publish
```

The result is `publish/PowerMeter.exe`. The interface can be developed without Windows: `node tools/dev-server.mjs 5180 counter` serves it with made-up data at `http://127.0.0.1:5180`. The code layout is described in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## بالعربي

عدّاد كهرباء للابتوب على ويندوز: بيعرض السحب بالواط، التكلفة، وأي برنامج بيستهلك أكثر. للتنزيل: حمّل `PowerMeter-Setup.exe` من صفحة الإصدارات وشغّله، ما في داعي تنزّل أي ملفات ثانية.

القراءات تقديرية: قريبة من السحب الفعلي، بس مش قياس معتمد ولا بديل عن عدّاد الكهربا.

## Credits

Built on the idea of [PowerMeter](https://github.com/designibraheem-bot/PowerMeter) by designibraheem-bot (MIT). This version is a ground-up rewrite in C# by Mostafa, with a new measurement model, storage layer and interface. CPU and GPU counters come from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). Fonts are Noto Kufi Arabic and IBM Plex Sans Arabic, both under the SIL Open Font License.

Made by Mostafa: [GitHub](https://github.com/MostafaOkhrais) · [Instagram](https://www.instagram.com/mu_2006q)

## License

MIT. See [LICENSE](LICENSE).
