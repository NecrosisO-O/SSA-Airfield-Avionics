# SSA Airfield & SuperGlass Cockpit

[简体中文](README.zh-CN.md)

An airport next to the Space Center and a glass cockpit for the stock Mk3 shuttle cockpit, for Kerbal Space Program 1.12.5. They belong together: take off from 09L, come back on the 27R ILS and let the autopilot land.

![Landing on runway 27R](docs/images/threshold.jpg)

> **Pre-release.** Expect bugs and keep a backup of your saves. [Status](#status) says what has been flown and what has not.

## Contents

**SSA Airfield**, `GameData/SSAAirfield`

- Runway 09L / 27R, 5,980 m long and 120 m wide, with approach lights, running rabbit, PAPI, touchdown zone lights and an ILS in both directions
- The approach lights of 27R stand on a 418 m pier in the sea
- Apron with two stands, a double hangar with docking displays, a fuel depot, a beacon tower and taxiways to the stock KSC
- Three launch sites in the SPH: `SSA Airfield 09L`, `SSA Airfield 27R` and `SSA Airfield Apron`

**SuperGlass cockpit**, `GameData/SSAAvionics`

- Four seats, clickable panels in the style of the 737 and mostly metric instruments
- Head-up displays whose runway outline lies on the real runway
- Autopilot with heading, altitude, speed, route and ILS modes, including automatic landing. It flies through Atmosphere Autopilot.
- Flight management computer with routes, arrivals and return planning
- Ground proximity warnings with voice, autobrake, entry attitude hold, parachute panel, cabin light
- Two curved touch displays with airport charts, taxi map and system pages, and tablets for cameras, science, resources, alarms and more

| | |
|---|---|
| ![Cockpit](docs/images/cockpit.png) | ![Head-up display](docs/images/hud.jpg) |
| ![Autopilot panel](docs/images/autopilot.jpg) | ![Side display](docs/images/side-display.jpg) |
| ![Pier of the approach lights](docs/images/pier.jpg) | ![Drag chutes](docs/images/drag-chutes.jpg) |

All pictures are in-game, taken with volumetric clouds, Scatterer and TUFX installed. None of these is needed.

## Requirements

For KSP 1.12.5 on Windows, install the required mods through CKAN and accept their dependencies. For a manual install, include the dependencies listed below. The versions are the ones used for testing. Kerbal Konstructs 1.12.3, MechJeb 2.15.4, FAR 0.17.0 and RealChute 1.4.10.1 were checked against the plugin code only.

| Mod | Version | |
|---|---|---|
| Module Manager | 4.2.3 | required |
| Harmony 2 | 2.2.1 | required |
| Kerbal Konstructs | 1.12.2 | required for the airfield |
| Custom Pre Launch Checks | 1.8.1.1 | required by Kerbal Konstructs |
| MOARdV's Avionics Systems | 1.3.7 | required for the cockpit |
| ASET Consolidated Props Pack, ASET Consolidated Avionics Pack | 2.0.7, 3.0.1 | required by Avionics Systems |
| ASET Consolidated Agency, RasterPropMonitor Core | 2.0.2, 1.1.0.1 | required by the ASET packs |
| B9 Part Switch, Reviva | 2.21.0.4, 1.0.2 | required to choose the cockpit |
| AtmosphereAutopilot | 1.6.1 | needed for the autopilot |
| Community Resource Pack | 112.0.1 | needed for hydrogen, fusion pellets, food, water and oxygen at the depot |

Optional integrations include Chatterer, MechJeb 2, Ferram Aerospace Research, RealChute, TAC Life Support, FreeIva, SCANsat, kOS with kOSPropMonitor, Trajectories, NavInstruments, and volumetric clouds for the weather radar.

## Installation

1. Back up your saves and install the required mods. Include AtmosphereAutopilot if you plan to use automatic landing.
2. Download `SSA-Airfield-Avionics_0.5.0-pre1.zip` from [Releases](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases). Merge its `GameData` folder into the KSP folder. Check that `GameData/SSAAirfield` and `GameData/SSAAvionics` sit alongside `GameData/Squad`. GitHub's *Source code* archives lack the game assets.
3. In the graphics settings, set the pixel light count to 32 or more. With fewer lights parts of the airport stay dark.

To get the cockpit, open the part menu of the Mk3 shuttle cockpit in the editor and choose **SSA Super-Glass** under *IVA*.

## The first automatic landing

1. Pedestal, `NAV 1`: turn the standby frequency to `109.70` for 27R (`109.50` for 09L) and press `TFR`.
2. Glareshield: set the heading and press `HDG SEL`, press `ALT HLD`, set the speed, switch `A/T ARM` on and press `SPEED`.
3. Press `CMD A`. The aircraft now flies what you have set.
4. Fly towards the extended centre line, about 25 km out and below the glide path, and press `APP`. Localizer and glide slope are captured when the aircraft reaches them.
5. Lower the flaps and gear, arm `SPLR ARM` on the overhead panel and set autobrake. Compatible drag chutes are armed by default.
6. On a normal approach the autopilot flares and reduces thrust. A late capture or low energy can delay or prevent the throttle reduction. Check for idle before touchdown and close the throttle manually if needed. Take over steering at touchdown.

Approach speed depends on your aircraft. The test aircraft weighs about 110 t on landing and flies its approach at 120 to 140 m/s.

## Status

Most flights used one spaceplane with Ferram Aerospace Research and a large set of mods on one Windows PC.

- **Flown often:** take-off, ILS approach and automatic landing on 27R, drag chutes, autobrake
- **Flown with earlier builds only:** ascent to orbit, entry and return
- **New and hardly flown:** the present windows and seats, side displays, parachute panel, cabin light, break-up alarm, entry attitude hold
- **Ground checks with required mods only.** We loaded a stock Mk3 on 09L and 27R, switched between stock and SuperGlass interiors, and checked the instruments, HUD and windows.
- **Test limits.** Flights with stock aerodynamics and installs on Linux and macOS remain untested. The HUD and glass shaders are built for Windows.

Known limits:

- The textures take about 1.1 GB.
- The airfield changes the terrain and the coast east of the KSC. Mods that change the same area may collide with it.
- The prediction of the landing point during entry works only for the test aircraft, which is not part of the package.
- Some short messages on the tablets are in Chinese only.
- The autopilot records its flights in `GameData/SSAAvionics/PluginData/FDR`. You can delete these files at any time.

If something breaks, [open an issue](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/issues) with steps to reproduce it. Check `KSP.log` for personal paths and craft names before sharing the relevant lines.

## Building the plugins

Get the [source repository](https://github.com/NecrosisO-O/SSA-Airfield-Avionics) at the tag that matches your download. From the repository root, use the .NET SDK with .NET Framework 4.8 reference assemblies and point `KSPDir` to a game with the required mods installed.

```
dotnet build Source/SSAAvionics -p:KSPDir="C:/Path/To/Kerbal Space Program"
dotnet build Source/SSAAirfield -p:KSPDir="C:/Path/To/Kerbal Space Program"
```

The build uses the compiled bundle in `Source/SSAAvionics/Resources/ssa-hud-windows`. To rebuild it with Unity 2019.4.18f1, copy the shader and include files from `Source/SSAAvionics/Shaders` to the project's `Assets` folder, put `SSACombinerBuild.cs` in `Assets/Editor` and copy `Data` next to `Assets`. Run `-executeMethod SSAAvionicsEditor.SSACombinerBuild.Build` and copy `Build/ssa-hud-windows` back into `Resources` before building the plugin.

## Licence

- **Plugin and shader code** is licensed under [GPL-3.0](LICENSE). As an additional permission under section 7, you may combine it with Kerbal Space Program, Unity and the mods it works with.
- **Models, textures, sounds, charts and pictures**, including the cabin reflections and lighting data in `Shaders/Data` and embedded in the plugin, are licensed under [CC BY-NC-SA 4.0](LICENSE-ASSETS.txt).
- **Third-party material:** [THIRD_PARTY.md](THIRD_PARTY.md)

For the game only, not for real navigation. This project is not affiliated with Boeing or with the makers of Kerbal Space Program.
