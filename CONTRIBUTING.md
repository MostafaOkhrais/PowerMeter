# Contributing

Bug reports with the sensors report attached are the most useful contribution: right-click the tray icon and save the report, then paste it into the issue.

For code changes, run `dotnet test tests/PowerMeter.Core.Tests` and keep platform-specific code in `PowerMeter.Sensors`. The interface can be worked on without Windows using `node tools/dev-server.mjs`.
