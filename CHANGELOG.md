# Changelog

## 0.5.0-pre1 (2026-12-27)

First public version, airfield and cockpit in one package.

- Airfield: runway 09L / 27R with lights, PAPI and ILS, sea pier, apron, double hangar with docking displays, fuel depot, beacon tower
- Cockpit: SuperGlass interior for the Mk3 shuttle cockpit with autopilot, flight management computer, head-up displays, side displays, tablets and parachute panel
- The autopilot now repairs the "strength" value of AtmosphereAutopilot, which a crash with the autopilot engaged could leave close to zero. Before, the autopilot lit up in every later flight but hardly moved the controls.
- Fixed bright triangular reflections on the windscreen when cabin lighting is on.
- Fixed moving black shadows that could cover the instruments and crew during climb with Environmental Visual Enhancements (EVE) installed.
- SuperGlass flight controls and callouts now run only when the vessel has a SuperGlass interior selected. Returning to a stock interior releases the controls.
- Added the full dependency list for manual installs and fixed detection of optional Chatterer and depot resources.
