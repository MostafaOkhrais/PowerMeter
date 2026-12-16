# How the reading is produced

Power Meter reports the power drawn by the whole laptop, in watts. No software can measure that exactly, so every reading comes with the source it was derived from and an error bound.

## Sources, from best to worst

**Battery.** When the laptop runs on battery, Windows reports the discharge rate in milliwatts. That is the power the battery delivers to the whole machine, so it is used directly. The error bound is about 5 percent, with a floor of half a watt. While on battery the app also learns the *base load*: whatever remains after subtracting CPU and discrete GPU power from the discharge rate (screen, memory, storage, fans, radios, conversion losses). It is smoothed with a slow moving average so one busy minute does not distort it.

**CPU counter.** On mains the battery says nothing about the total. If the CPU package power counter is readable, the estimate is

```
(cpu / 0.90 + gpu + base + charging / 0.95) / chargerEfficiency
```

where 0.90 is the assumed efficiency of the CPU's voltage regulator, `base` is the learned figure above (or a default of 8 W until one is learned), charging power is added when the battery is charging, and the charger efficiency falls at light loads from about 90 percent to about 80 percent. The error bound is 12 percent of the reading when a base load has been learned, 25 percent when it has not.

**Model.** If the counter cannot be read (the driver is blocked, or the CPU does not expose it), CPU power is modelled from load: idle at 12 percent of the CPU's rated sustained power, rising linearly to the rating at full load. The rating is guessed from the model name suffix (U, P, H and so on). This is the weakest source and is labelled as such.

## Calibration

A cheap plug-in power meter turns an estimate into a measurement. Up to twelve readings are stored. With a spread of at least 10 W between points a straight line is fitted (slope clamped to 0.6 to 1.6); with less spread only the offset is corrected, so two similar readings cannot bend the line. Once three or more points exist, the error shown is the leave-one-out mean absolute error, that is, how wrong the fit is on points it did not see.

## Per-program energy

CPU energy above the idle level is divided among programs by the processor time each used in the interval. GPU energy above its running floor is divided by each program's GPU engine utilisation. What is left, the screen, idle draw and everything else, is shown as the device itself. Totals therefore always add up.

## What this does not do

- It does not measure at the wall. Charger and battery losses are modelled, not measured, unless you calibrate.
- A discrete GPU's power is only included if the driver exposes it. Many AMD mobile parts do not; their draw then falls into the learned base load on battery and is missing on mains.
- Per-program figures are an attribution, not a measurement. A program that waits on the disk or the network and uses little CPU time will be undercounted.
- Display brightness changes are only seen through the learned base load.

The numbers are good enough to compare activities, spot heavy programs and estimate a bill. They are not good enough for anything that needs a certified meter.
