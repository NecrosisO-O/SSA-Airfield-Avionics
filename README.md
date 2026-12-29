<div align="center">

# SSA Airfield & SuperGlass Cockpit

*A full-scale aerospace airfield next to KSC (`KSAA`) and a 4-seat Boeing-inspired interactive glass cockpit for the stock Mk3 Shuttle Cockpit — built for Kerbal Space Program 1.12.5.*

[![KSP 1.12.5](https://img.shields.io/badge/KSP-1.12.5%20%7C%20Windows-2b6cb0?style=flat-square)](#requirements)
[![Release](https://img.shields.io/badge/Release-v0.5.0--pre1-e67e22?style=flat-square)](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases/latest)
[![License](https://img.shields.io/badge/License-GPL--3.0%20%2F%20CC%20BY--NC--SA%204.0-2e7d32?style=flat-square)](#license)
[![简体中文](https://img.shields.io/badge/%E8%AF%AD%E8%A8%80-%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-4a5568?style=flat-square)](README.zh-CN.md)

[Download Latest Release](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases/latest) · [Features](#features) · [Requirements](#requirements) · [Installation](#installation) · [Airfield Reference](#airfield-reference-ksaa) · [Quick Start](#quick-start-first-ils-autoland) · [Status](#status)

<br>

![SSA SuperGlass Flight Deck on Runway 09L at Dusk](docs/images/hero-deck.jpg)

</div>

> [!NOTE]
> **Pre-release (`v0.5.0-pre1`).** Back up your saves before installing. See [Status & Known Limitations](#status) for tested configurations and current limits.

---

## Features

SSA Airfield (`GameData/SSAAirfield`) and the SuperGlass Cockpit (`GameData/SSAAvionics`) are built as a matched pair — launch from Runway 09L, fly a full orbital or atmospheric mission, return on the 27R ILS, let the autopilot autoland, and taxi into the lighted hangar. Both folders are modular and can also be installed independently.

### SSA Airfield (`GameData/SSAAirfield`)

- **Runway 09L / 27R (`KSAA`)**: A `5,980 × 120 m` asphalt runway just north of the KSC (`901.5 m` centerline spacing), with a 400 m displaced threshold on 09L, a 400 m stopway at the east end, full CAT II/III lighting (900 m ALS, sequenced flashing "running rabbit", REIL, 3.0° PAPI, TDZ, centerline and edge lights), and dual-direction ILS/DME.
- **418 m Sea Approach Pier**: The Runway 27R approach lighting system extends 418 m out over the eastern ocean on a coastal pier.
- **Apron 1, Dual-Bay OPF Hangar & AVDGS**: Two apron stands and a dual-bay Orbiter Processing Facility (`OPF-1` & `OPF-2`, `60 × 19 m` clearance) equipped with working **AVDGS** visual docking guidance displays.
- **Airport Facilities & KSC Taxiway Network**: Multi-propellant **Fuel Depot** (stock propellants plus optional CRP resources), rotating white/green **Aerodrome Beacon**, floodlights, and ICAO-numbered taxiways (`A`, `B`, `A1–A7`, `B1–B3`) linking directly to the stock KSC runway via `K1–K3`.
- **Three SPH Launch Sites**: `SSA Airfield 09L`, `SSA Airfield 27R`, and `SSA Airfield Apron` — all open by default (`OpenCost = 0`).

<p align="center">
  <img src="docs/images/ksaa-10-9.png" alt="Built-in KSAA 10-9 Airport Diagram" width="100%">
  <br>
  <sub><b>Built-in KSAA 10-9 Airport Diagram</b> — One of 10 day/night bilingual aeronautical charts (20 sheets total) accessible directly on the cockpit side displays.</sub>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/pier.jpg" alt="Runway 27R 418 m sea approach pier">
      <br>
      <sub><b>Runway 27R Sea Approach Pier</b> — 418 m approach-light structure extending over the eastern ocean.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/beacon-night.jpg" alt="Aerodrome beacon tower and night lighting">
      <br>
      <sub><b>Aerodrome Beacon & Night Lighting</b> — Rotating white/green beacon tower with full runway and taxiway lighting.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/fuel-depot.jpg" alt="Multi-propellant fuel depot at night">
      <br>
      <sub><b>Multi-Propellant Fuel Depot</b> — Refueling station beside Apron 1 supporting stock propellants and optional CRP resources.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/drag-chutes.jpg" alt="Rollout with dual drag chutes on runway 27R">
      <br>
      <sub><b>Autoland Rollout on 27R</b> — Dual drag chutes deployed on the centerline with the OPF hangar and beacon behind.</sub>
    </td>
  </tr>
</table>

### SuperGlass Cockpit (`GameData/SSAAvionics`)

- **4-Seat Interactive Flight Deck**: Boeing 737/787-inspired IVA for the stock **Mk3 Cockpit** (Captain, First Officer, plus two rear Mission Specialist stations) with metric instruments, dimmable warm cabin lighting, clean windscreen optics, and full **FreeIva** hatch & ceiling handrail support.
- **Collimated Conformal HUD**: Dual combiners projecting pitch ladder, flight path vector, glideslope cues, and a conformal runway outline that overlays the real runway outside.
- **Six Main Glass Displays & Clickable Panels**: Wide **PFD**, **ND** (with terrain elevation, weather radar overlay, and Vertical Situation Display), adaptive **EICAS** with CAS alerts, a **5-column Overhead Panel** (flight controls, electrical bus, cryo fuel crossfeed, engine start, RCS/SAS, thermal/SystemHeat, cargo/docking/life support, comms/nav, lighting, fire/chutes/abort), **Throttle Quadrant**, **CDU/FMC**, and Shuttle-style **Orbital DAP**.
- **Dual-Domain AFDS Autopilot & Autoland**: 737-style glareshield MCP (`HDG SEL`, `LNAV`, `VOR LOC`, `APP`, `ALT HLD`, `V/S`, `VNAV`, `LVL CHG`, `SPEED`, `A/T ARM`, `CMD A`, `CWS`) flying through AtmosphereAutopilot — including ILS capture, autoland flare, throttle retard, autobrake, auto-spoilers (`SPLR ARM`), and automatic drag-chute deployment.
- **Curved Touch Side Displays & 4 EFB Tablets**: Multi-pane curved pilot side displays running a live **KSAA Airport Moving Map**, **20 built-in day/night aeronautical charts** (Airport, Lighting, Apron/OPF, SID, STAR, ILS 09L/27R, Steep Approach, HAC/TAEM, VAC), performance calculators, and system synoptics — paired with 4 EFB tablets for cameras, crew, science, resources, alarms, MechJeb, orbit/return planning, flight log, and optional kOS/SCANsat.
- **EGPWS, RAAS & Voice Callouts**: Metric radar-altitude callouts (`1000` down to `10 m`), terrain/glideslope/sink-rate/stall/bank alerts, Runway Awareness (RAAS), structural breakup alarm, and orbital/maneuver cues.

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/cockpit-night.jpg" alt="Captain night view with collimated HUD on runway 09L">
      <br>
      <sub><b>Captain's Night Seat & Collimated HUD</b> — Backlit flight deck on Runway 09L with clean windscreen optics.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/hud.jpg" alt="Conformal HUD runway outline on 27R final approach">
      <br>
      <sub><b>Conformal HUD on 27R Final</b> — Synthetic runway outline aligned onto real Runway 27R and 3.0° PAPI.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/autopilot.jpg" alt="Glareshield MCP autopilot panel and glass displays">
      <br>
      <sub><b>Glareshield MCP & Glass Displays</b> — 737-style autopilot controls, landing gear, ND, PFD, and EICAS.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/overhead.jpg" alt="Five-column interactive overhead panel">
      <br>
      <sub><b>5-Column Interactive Overhead Panel</b> — Aero, electrical bus, cryo fuel, engines, RCS/SAS, thermal, life support, and lighting.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/side-display.jpg" alt="Curved side display showing KSAA moving map and Apron chart">
      <br>
      <sub><b>Curved Touch EFB & Spaceplane Console</b> — Live KSAA Airport Moving Map and Apron/OPF chart above the ascent/RCS panel.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/pedestal.jpg" alt="Triple throttle quadrant and Orbital DAP panel">
      <br>
      <sub><b>Throttle Quadrant & Orbital DAP</b> — Triple thrust levers with TO/GA, speedbrake, flaps, autobrake, and Orbital DAP.</sub>
    </td>
  </tr>
</table>

*All screenshots above are real in-game KSP captures (taken with optional EVE Volumetric Clouds, Scatterer, and TUFX installed; none of these visual mods is required).*

---

## Requirements

Built for **KSP 1.12.5 on Windows**. Installing dependencies via **[CKAN](https://github.com/KSP-CKAN/CKAN)** is strongly recommended so transitive dependencies are resolved automatically. For manual installs, include every required mod for the components you install:

| Mod | Tested Version | Required For |
|---|---|---|
| [Module Manager](https://github.com/sarbian/ModuleManager) | 4.2.3 | Both (core patching) |
| [Harmony 2 (`HarmonyKSP`)](https://github.com/KSPModdingLibs/HarmonyKSP) | 2.2.1 | Cockpit (MAS bridge & runtime hooks) |
| [Kerbal Konstructs](https://github.com/KSP-RO/Kerbal-Konstructs) | 1.12.2 | Airfield |
| [Custom Pre Launch Checks](https://github.com/KSP-RO/CustomPreLaunchChecks) | 1.8.1.1 | Airfield (required by Kerbal Konstructs) |
| [MOARdV's Avionics Systems (MAS)](https://github.com/FirstPersonKSP/AvionicsSystems) | 1.3.7 | Cockpit |
| [ASET Consolidated Props Pack](https://github.com/FirstPersonKSP/ASET_Props) | 2.0.7 | Cockpit (required by MAS) |
| [ASET Consolidated Avionics Pack](https://github.com/FirstPersonKSP/ASET_Avionics) | 3.0.1 | Cockpit (required by MAS) |
| [ASET Consolidated Agency](https://github.com/StoneBlue/ASET-Consolidated-Agency) | 2.0.2 | Cockpit (required by ASET packs) |
| [RasterPropMonitor Core](https://github.com/FirstPersonKSP/RasterPropMonitor) | 1.1.0.1 | Cockpit (required by ASET packs) |
| [B9 Part Switch](https://github.com/blowfishpro/B9PartSwitch) | 2.21.0.4 | Cockpit (IVA switcher) |
| [Reviva](https://github.com/FirstPersonKSP/reviva) | 1.0.2 | Cockpit (select SuperGlass on stock Mk3) |
| [AtmosphereAutopilot](https://github.com/Boris-Barboris/AtmosphereAutopilot) | 1.6.1 | Recommended — required for autopilot & autoland |
| [Community Resource Pack](https://github.com/UmbraSpaceIndustries/CommunityResourcePack) | 112.0.1 | Optional — adds LH2, FusionPellets, Food, Water & Oxygen to the Fuel Depot |

<sub>*Compatibility note: Kerbal Konstructs 1.12.3, MechJeb 2.15.4, FAR 0.17.0, and RealChute 1.4.10.1 were checked against the plugin APIs only and have not been flight-tested.*</sub>

### Optional Integrations

Automatically detected when installed:

- **Flight & Aerodynamics**: [Ferram Aerospace Research (FAR)](https://github.com/KSPModStewards/Ferram-Aerospace-Research), [MechJeb 2](https://github.com/MuMech/MechJeb2) *(adds 09L/27R landing presets & EFB autopilot tab)*, [RealChute](https://github.com/ChrisViral/RealChute) *(automatic drag-chute logic & chute panel)*, [Trajectories](https://github.com/neuoy/KSPTrajectories) *(reentry guidance)*
- **Navigation, Displays & IVA**: [FreeIva](https://github.com/FirstPersonKSP/FreeIva) *(full hatch & ceiling-handrail config)*, [NavInstruments](https://github.com/linuxgurugamer/NavInstruments) *(09L/27R HSI/ILS definitions)*, [SCANsat](https://github.com/KSPModStewards/SCANsat) *(EFB map app)*, [kOS](https://github.com/KSP-KOS/KOS) + [kOSPropMonitor](https://github.com/dsonbill/kOSPropMonitor) *(EFB terminal app)*
- **Atmosphere & Systems**: [TAC Life Support](https://github.com/KSP-RO/TacLifeSupport) *(overhead LSS panel & life support display)*, [Chatterer](https://github.com/Athlonic/Chatterer) *(radio audio)*, EVE Volumetric Clouds *(ND weather radar source)*

---

## Installation

1. **Back up your saves** and install the required mods listed above (include **AtmosphereAutopilot** if you plan to use the autopilot or autoland).
2. Download the release archive (`SSA-Airfield-Avionics_*.zip`) from [Releases](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/releases/latest).
   - **Do not** download GitHub's *Source code* archives — they omit the models, textures, charts, and audio assets.
3. Merge the archive's `GameData` folder into your KSP root directory so `GameData/SSAAirfield` and `GameData/SSAAvionics` sit alongside `GameData/Squad`.
   - *Modular install*: You may keep only `SSAAirfield` or only `SSAAvionics` if you only want one half.
4. **Set Pixel Light Count ≥ 32** in KSP's Graphics Settings. Lower values leave parts of the runway and apron lighting dark.

### Selecting the Cockpit & Launch Sites

- **Enable SuperGlass IVA**: In the SPH or VAB, right-click the stock **Mk3 Cockpit** and select **`SSA Super-Glass`** under **IVA**. In flight, press `C` to enter IVA and `V` to switch between the 4 crew seats.
- **Launch from SSA Airfield**: In the SPH toolbar, open the **Kerbal Konstructs (KK)** menu and choose **`SSA Airfield 09L`**, **`SSA Airfield 27R`**, or **`SSA Airfield Apron`**.

---

## Airfield Reference (`KSAA`)

SuperGlass includes calibrated ILS/DME guidance for both **SSA Airfield (`KSAA`)** and the **Stock KSC Runway**:

| Runway | CDU ID | ILS Ident | Frequency | True Course | Glideslope | GS Elev | TORA / LDA |
|---|---|---|---|---|---|---|---|
| **SSA 09L** | `SS09L` | `IS9L` | `109.50 MHz` | `090.4°` | `3.0°` *(3°/6°/15°/20° selectable)* | `70.7 m` | `5,980 m / 5,580 m` |
| **SSA 27R** | `SS27R` | `IS27` | `109.70 MHz` | `270.4°` | `3.0°` *(3°/6°/15°/20° selectable)* | `77.6 m` | `5,980 m / 5,980 m` |
| **KSC 09** | `KSC09` | `IKW` | `108.50 MHz` | `090.0°` | `3.0°` | `70.0 m` | Stock KSC |
| **KSC 27** | `KSC27` | `IWE` | `110.10 MHz` | `270.0°` | `3.0°` | `70.0 m` | Stock KSC |

### Cockpit Layout at a Glance

| Zone | Key Controls & Instruments |
|---|---|
| **Overhead Panel** | Flight controls & `SPLR ARM`, electrical bus, fuel crossfeed, engine start, RCS/SAS, thermal/SystemHeat, cargo/docking/TAC LSS, `ILS` / avionics power, exterior lights, fire/chutes/abort, cabin flood & panel dimmers |
| **Glareshield (MCP & EFIS)** | `HDG SEL`, `LNAV`, `VOR LOC`, `APP`, `ALT HLD`, `V/S`, `VNAV`, `LVL CHG`, `A/T ARM`, `SPEED`, `CMD A`, `CWS`, `DISENGAGE`, EFIS range/mode/WXR/TERR switches |
| **Main Panel & Center Post** | Dual HUD combiners, 6 glass displays (PFD, ND, EICAS, System pages), Landing Gear, Auto Brake, GPWS & Drag/Main Chute panels, Standby attitude & Reentry AoA/Bank controls |
| **Curved Side Displays & EFBs** | Live KSAA Airport Moving Map, 20 day/night charts, performance calculators, system synoptics, plus 4 EFB tablets (Cameras, Crew, Science, Resources, Alarms, MechJeb, Orbit/Return, Log, kOS, SCANsat) |
| **Center Pedestal & Left Console** | Triple throttle quadrant (TO/GA, speedbrake, flaps), **CDU/FMC**, **Orbital DAP**, **`NAV 1`** radio, action groups, and left spaceplane ascent/separation & propellant/RCS panels |

---

## Quick Start: First ILS Autoland

1. **Tune ILS (`Center Pedestal → NAV 1`)**: Make sure `ILS` is powered on the Overhead Panel. Dial `109.70` for **27R** (or `109.50` for **09L**) into the standby window and press **`TFR`**.
2. **Engage Autopilot (`Glareshield MCP`)**: Dial a heading and press **`HDG SEL`**, press **`ALT HLD`**, dial your target airspeed, switch **`A/T ARM`** on and press **`SPEED`**, then press **`CMD A`**.
3. **Arm Approach (`Glareshield MCP`)**: Fly toward the extended runway centerline ~25 km out and below the 3.0° glideslope, then press **`APP`**. Localizer (`VOR/LOC`) and glideslope (`G/S`) capture automatically.
4. **Configure for Landing (`Main Panel & Overhead`)**: Lower flaps and landing gear, arm **`SPLR ARM`** on the Overhead Panel, and select an **`AUTO BRAKE`** setting. Compatible drag chutes are armed by default.
5. **Flare & Rollout**: On a stabilized approach, the autopilot flares and retards thrust automatically. A late capture or low energy state can delay or skip throttle retard — verify idle before touchdown and close throttle manually if needed. Take over steering after touchdown.

> **Approach speed tip:** Target speed depends on your vessel's mass and wing loading. As a reference point, a ~110 t heavy spaceplane typically flies final approach at `120–140 m/s`.

---

<a id="status"></a>

## Status & Known Limitations

### Testing Coverage

- **Heavily flight-tested (Windows + FAR)**: Takeoff, 27R ILS approach & autoland, drag chutes, and autobrake.
- **Flown on earlier builds**: Ascent to orbit, atmospheric reentry, and return.
- **Recently added / lightly flight-tested**: Updated cabin windows & seats, curved side displays, parachute panel, cabin mood lighting, structural breakup warning, and reentry attitude hold.
- **Minimal-dependency ground checks**: Verified stock Mk3 spawning on 09L & 27R, switching between stock and SuperGlass interiors, and instruments/HUD/windscreen rendering with required mods only.
- **Not yet tested**: Flights under stock aerodynamics, and Linux/macOS installs. The HUD and windscreen shaders are compiled for **Windows only**.

### Known Limitations

- **Storage footprint**: Textures occupy roughly **1.1 GB** uncompressed.
- **Coastal terrain edits**: The airfield reshapes the terrain and shoreline east of KSC and may conflict with other mods altering the same area.
- **Reentry footprint prediction**: The built-in atmospheric entry table is tuned to a single heavy-spaceplane aerodynamic profile and does not generalize to arbitrary craft (install optional **Trajectories** for general reentry guidance).
- **Tablet localization**: A few short status messages on the EFB tablets currently appear in Chinese only.
- **Flight Data Recorder logs**: Autopilot flights write telemetry records to `GameData/SSAAvionics/PluginData/FDR`. You may delete these files at any time.

Found a bug? Please [open an issue](https://github.com/NecrosisO-O/SSA-Airfield-Avionics/issues) with reproduction steps. If attaching excerpts from `KSP.log`, review them for personal file paths or craft names first.

---

<details>
<summary><b>Building the Plugins from Source (Developers)</b></summary>

<br>

Clone this repository at the tag matching your release. With the .NET SDK and .NET Framework 4.8 reference assemblies installed, build from the repository root while pointing `KSPDir` to a KSP install containing the required mods:

```bash
dotnet build Source/SSAAvionics -p:KSPDir="C:/Path/To/Kerbal Space Program"
dotnet build Source/SSAAirfield -p:KSPDir="C:/Path/To/Kerbal Space Program"
```

The build embeds the precompiled shader bundle at `Source/SSAAvionics/Resources/ssa-hud-windows`. To rebuild it with **Unity 2019.4.18f1**:

1. Copy the shader and include files from `Source/SSAAvionics/Shaders` into your Unity project's `Assets` folder.
2. Place `SSACombinerBuild.cs` in `Assets/Editor` and copy `Source/SSAAvionics/Shaders/Data` alongside `Assets`.
3. Run Unity with `-executeMethod SSAAvionicsEditor.SSACombinerBuild.Build`.
4. Copy the generated `Build/ssa-hud-windows` back into `Source/SSAAvionics/Resources` before running `dotnet build`.

</details>

---

## License

- **Plugin & shader source code**: [GPL-3.0](LICENSE) *(with an additional permission under Section 7 allowing combination with Kerbal Space Program, Unity, and compatible mods)*.
- **Models, textures, audio, charts & screenshots** *(including cabin reflection/lighting data in `Shaders/Data` and embedded plugin resources)*: [CC BY-NC-SA 4.0](LICENSE-ASSETS.txt).
- **Third-party material**: [THIRD_PARTY.md](THIRD_PARTY.md) · **Release history**: [CHANGELOG.md](CHANGELOG.md).

*For in-game simulation only — not for real-world navigation. This project is not affiliated with The Boeing Company or the makers of Kerbal Space Program.*
