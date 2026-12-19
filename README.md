<p align="center"><img src="packaging/linux/powermeter.png" width="96" alt="Thamara"></p>

# Power Meter by Thamara

How much electricity is your laptop using right now, what does it cost, and which program is responsible?

Power Meter reads the real sensors in your machine, shows the answer in a bowl that fills as the draw rises (the Thamara mark, used as a gauge), and keeps the history so you can see patterns over weeks. It runs on Windows and Linux.

![Live reading](docs/img/now.png)

> The figures are estimates. They are close to the real draw and every reading carries its margin of error, but they are not a certified measurement and do not replace a plug-in power meter. Screenshots use demo data.

## What makes it different

**It says how sure it is.** Each reading is labelled with its source and an error range. On battery the discharge rate is measured directly. On mains it combines the CPU package counter with a learned figure for the rest of the machine. With no counter at all it falls back to a load model and tells you so.

**It learns your machine.** The draw of the screen, board, memory and disk is learned whenever you run on battery, then reused on mains. Three to five readings from a plug-in meter (idle, video, heavy load, charging) correct the offset and slope, and the shown error is measured from your own readings.

**Notifications that are not noise.** It learns what is normal for each hour of the week and for each program, then speaks up only when something is off: unusual draw, a background program using power, a budget that will run out early, yesterday's summary, a debrief after a session. Every alert says why it fired, and a kind that repeats waits longer each time.

**History that survives.** Per-minute totals are kept indefinitely, per-program hours too, and sessions are written as they run, so a crash leaves a session marked as interrupted instead of losing it.

| Programs | Days |
| --- | --- |
| ![Programs](docs/img/apps.png) | ![Days](docs/img/days.png) |

| Sessions | Settings |
| --- | --- |
| ![Sessions](docs/img/sessions.png) | ![Settings](docs/img/settings.png) |

## Install

### Windows 10 or 11, 64-bit

Download one file from the [latest release](../../releases/latest):

- `PowerMeter-Setup.exe` installs it with a Start menu entry.
- `PowerMeter-portable.exe` is the same program as a single file.

The app asks for administrator permission because reading CPU power counters needs a kernel driver. If Windows blocks the driver, the app still runs with lower accuracy and shows the sensor status in Settings. The window uses WebView2, built into Windows 11 and most Windows 10 installs; without it the interface opens in your default browser.

### Linux, 64-bit

From the latest release:

- Debian and Ubuntu: `sudo apt install ./PowerMeter-<version>-amd64.deb`
- Any distribution: unpack `PowerMeter-<version>-linux-x64.tar.gz` and run `sh install.sh`. It installs for your user and needs no root.

Start it from the applications menu or run `powermeter`. Stop it with `powermeter --quit`. The window opens in app mode if Chrome, Chromium, Edge or Brave is installed, otherwise in your default browser. Notifications use `notify-send`.

On Linux, CPU power comes from the RAPL counters, which the kernel restricts to root. Without access the app still works with a lower-accuracy label. To allow reading them, run `sudo sh enable-power-counters.sh` (the `.deb` puts it in `/usr/share/powermeter`). This opens the counters to every user on the machine, which is what the restriction guards against (the PLATYPUS side channel), so enable it only if you accept that. `--undo` reverts it.

Not available on Linux: tray icon, desktop widget, foreground-program detection on Wayland, and per-program GPU use.

### First run

Unplug the charger for five to ten minutes while using the laptop normally. That is when the app measures the real draw and learns the rest of the machine. Your data stays on your computer: `%LOCALAPPDATA%\PowerMeter` on Windows, `~/.local/share/powermeter` on Linux. Nothing is sent anywhere.

## How accurate is it

[docs/ACCURACY.md](docs/ACCURACY.md) has the method, the formulas and the known limits. In short: on battery the figure is measured and the error is a few percent; on mains it is an estimate whose error is shown next to every reading and shrinks after calibration.

## Build from source

```
dotnet test tests/PowerMeter.Core.Tests
dotnet publish src/PowerMeter.App -c Release -o publish          # Windows
dotnet publish src/PowerMeter.Linux -c Release -o publish-linux  # Linux
```

The interface can be developed without either platform: `node tools/dev-server.mjs 5180 counter` serves it with made-up data at `http://127.0.0.1:5180`. The layout of the code is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), and contributions are described in [CONTRIBUTING.md](CONTRIBUTING.md).

## بالعربي

عدّاد كهرباء للابتوب على ويندوز ولينكس: بيعرض السحب بالواط، التكلفة، وأي برنامج بيستهلك أكثر، وبيحفظ السجل لأسابيع. الإشعارات ذكية، بتتعلّم من عادات استخدامك وبتقول ليش طلعت.

للتنزيل: حمّل الملف المناسب من صفحة الإصدارات وشغّله، ما في داعي تنزّل أي ملفات ثانية.

القراءات تقديرية: قريبة من السحب الفعلي، بس مش قياس معتمد ولا بديل عن عدّاد الكهربا.

## Credits

Built on the idea of [PowerMeter](https://github.com/designibraheem-bot/PowerMeter) by designibraheem-bot (MIT). This version is a ground-up rewrite in C# by Mostafa for Thamara, with a new measurement model, storage layer and interface. Windows CPU and GPU counters come from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). Fonts are Plus Jakarta Sans, IBM Plex Sans Arabic and IBM Plex Mono, all under the SIL Open Font License.

Made by [Thamara](https://thamara.tech), a Palestinian digital engineering studio. Built to Yield. [Instagram](https://www.instagram.com/thamara_tech)

Developer: Mostafa Okhrais, [GitHub](https://github.com/MostafaOkhrais) · [Instagram](https://www.instagram.com/mu_2006q)

## License

MIT. See [LICENSE](LICENSE).
