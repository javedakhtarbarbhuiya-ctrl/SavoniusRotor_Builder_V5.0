SAVONIUS ROTOR BUILDER V5.0 (units: mm)

Needs a Windows PC with SolidWorks. The fluid-domain scopes build bodies with plain SolidWorks solids; no Flow Simulation add-in is used.
The app uses the local SolidWorks COM API directly. It does not start an HTTP server or need a localhost port. The dashboard runs inside the desktop app and sends build requests over an in-process WebView2 bridge.

1. Extract this whole folder.
2. Make sure the .NET SDK and Microsoft Edge WebView2 Runtime are installed.
3. Double-click StartSavoniusBuilder.cmd. The first run restores the pinned WebView2 package from NuGet and builds the app.
4. The dashboard opens inside the Savonius Rotor Builder window. Keep the app open while you build.
5. Set your design in the dashboard (buckets, overlap, twist, hub, top and bottom plates).
6. "Build in SolidWorks": builds the Y-up rotor, validates the CAD geometry, and saves Parasolid X_T plus the part, STEP, STL, report and manifest in Documents\SavoniusRotor. Fluid scopes also save the CFD Parasolid and report.
7. ANSYS Fluent prep tab: planning values and the SpaceClaim / Meshing / Fluent steps. Check the manifest after import.
8. Results tab: filled by Run analysis, or type the driving torque from Fluent for each tip speed ratio. The dashboard gives power, Ct and Cp.

9. Floater tab: sizes a round floater with a cage, ropes and pump around the rotor (hand calculations). Build floating unit makes it in SolidWorks, plus two water models for Ansys with the same channel: TURBINE_ONLY and WITH_FLOATER. Meshing and solving these two models is not included yet.
10. Batch tab: builds, meshes and analyses several designs one after another without anyone at the PC, then emails a comparison report. Set up the email once with Email settings: a Gmail address and its app password (myaccount.google.com/apppasswords). Windows encrypts the password for your user account. Files are in the Batch folder inside the output folder. Floater designs are not included yet.

Power = torque x rotor speed. Cp = power / (0.5 x water density x D x H x V^3).
If SolidWorks is installed elsewhere, edit the SWAPI line in the .cmd. The first run needs internet access to restore WebView2 from NuGet; later runs use the restored package. The WebView2 Runtime is required when running the app.
The ANSYS Fluent prep tab can also mesh and solve in Ansys Fluent 2025 R2 Student. This needs Python with ansys-fluent-core (python -m pip install ansys-fluent-core matplotlib). Starting a mesh or analysis closes other running Ansys programs. The steady frozen-rotor analysis is a check of the setup; do not use its torque, Cp or flow images as final results. SolidWorks uses +Y as Top/vertical and rotor axis, +X as flow, and Z as the lateral direction.

If a build fails, the red message appears in the dashboard log and in Documents\SavoniusRotor\build_log.txt. Send that text.
The launcher publishes the app into %LOCALAPPDATA%\SavoniusRotorBuilder.
