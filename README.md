# Savonius Rotor Builder V5.0

A Windows desktop app for designing a hydrokinetic Savonius rotor with twisted buckets and end plates. From one dashboard it:

- builds the rotor and its fluid zones in SolidWorks, checks the geometry and exports it
- creates a two-zone mesh in Ansys Fluent
- runs a steady frozen-rotor (MRF) analysis and reports torque, power and Cp by tip speed ratio
- saves graphs and CFD images (600 dpi PNG and PDF) and a Markdown file with all parameters and results
- runs a queue of designs one after another and emails a comparison report through Gmail

**Status:** SolidWorks building and Ansys meshing work. The analysis step runs, but the steady frozen-rotor method distorts the flow around a cross-flow rotor, so its torque, Cp and flow images are a check of the setup and not final results. A transient sliding-mesh analysis is not included yet.

## Requirements

- Windows, SolidWorks, the .NET SDK and the Microsoft Edge WebView2 Runtime
- For meshing and analysis: Ansys 2025 R2 Student, and Python with `python -m pip install ansys-fluent-core matplotlib`

## Start

Run `SavoniusRotorBuilder\StartSavoniusBuilder.cmd`. If SolidWorks is not in its default folder, edit the `SWAPI` line in that file first. Models are saved to `Documents\SavoniusRotor` unless you choose another folder.

Starting a mesh or analysis closes other running Ansys programs, because the Student licence may allow only one session.

More detail is in [SavoniusRotorBuilder/README.txt](SavoniusRotorBuilder/README.txt). The dashboard includes [three.js](https://threejs.org) under its MIT licence.
