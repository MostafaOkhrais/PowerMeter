# Contributing

Bug reports with the sensors report attached are the most useful contribution. On Windows, right-click the tray icon and save the report; on Linux, run `powermeter` from a terminal and attach the output, plus `ls /sys/class/power_supply /sys/class/powercap`.

For code changes, run `dotnet test tests/PowerMeter.Core.Tests` and keep platform-specific code in the Sensors projects and the two shells. The interface can be worked on without either platform using `node tools/dev-server.mjs`.
