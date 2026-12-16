# Savonius Rotor Builder V5.0

A Windows desktop app for designing a hydrokinetic Savonius rotor with twisted buckets and end plates. From one dashboard it:

- builds the rotor and its fluid zones in SolidWorks, checks the geometry and exports it
- creates a two-zone mesh in Ansys Fluent
- runs a steady frozen-rotor (MRF) analysis and reports torque, power and Cp by tip speed ratio

**Status:** SolidWorks building and Ansys meshing work. The analysis step is new and has not completed a full run yet. Frozen-rotor results are estimates for comparing designs.

## Requirements

- Windows, SolidWorks, the .NET SDK and the Microsoft Edge WebView2 Runtime
- For meshing and analysis: Ansys 2025 R2 Student, and Python with `python -m pip install ansys-fluent-core`

## Start

Run `SavoniusRotorBuilder\StartSavoniusBuilder.cmd`. If SolidWorks is not in its default folder, edit the `SWAPI` line in that file first. Models are saved to `Documents\SavoniusRotor` unless you choose another folder.

Starting a mesh or analysis closes other running Ansys programs, because the Student licence may allow only one session.

More detail is in [SavoniusRotorBuilder/README.txt](SavoniusRotorBuilder/README.txt). The dashboard includes [three.js](https://threejs.org) under its MIT licence.
