# SOLIDWORKS AUTOMATION RULEBOOK
## Preventing ANSYS Mechanical Tetrahedral Meshing Failures

**Purpose:** Establish mandatory geometry-generation, validation, and export rules for automated SolidWorks models created using C# and the SolidWorks API for subsequent ANSYS Workbench / Mechanical analysis.

---

# 1. OBJECTIVE

The automation system must generate clean, valid, watertight and mesh-friendly CAD geometry.

The following ANSYS errors must be prevented wherever possible:

1. Patch-conforming tetrahedron mesh failed, possibly because of bad boundary mesh.
2. Patch-conforming tetrahedral mesh failed because of duplicated nodes in boundary mesh.
3. The current meshing options and settings cannot generate a mesh.

**Important:** A successful SolidWorks rebuild does not guarantee that the geometry is suitable for ANSYS meshing. CAD validity and mesh suitability must be checked separately.

The automation must perform geometry validation before exporting any model.

# 2. REQUIRED AUTOMATION WORKFLOW

The automation must follow this sequence:

1. Validate all input parameters.
2. Create the base geometry.
3. Create subsequent features.
4. Rebuild the model after every major feature.
5. Validate feature-generation status.
6. Validate solid bodies.
7. Detect duplicate geometry.
8. Detect overlapping bodies.
9. Check zero-thickness and non-manifold geometry.
10. Check tiny edges and sliver faces.
11. Validate sketches and profiles.
12. Verify expected body count.
13. Verify solid-body volume.
14. Create an ANSYS-specific simplified configuration.
15. Export geometry in Parasolid format.
16. Re-import exported geometry for verification.
17. Generate a geometry validation report.
18. Allow ANSYS export only when all critical checks pass.

The automation must stop if a critical geometry error is detected.

# 3. INPUT PARAMETER VALIDATION

Before creating geometry, validate every input parameter.

## 3.1 Dimensional validation

- All dimensions must be numeric and finite.
- Reject NaN and Infinity.
- Reject zero or negative values where positive dimensions are required.
- Validate length, width, height, diameter, radius, thickness and offsets.
- Ensure all dimensions use a consistent unit system.
- Convert dimensions explicitly before passing values to the SolidWorks API.
- SolidWorks API geometry values are generally expressed in metres.
- Never mix millimetres, inches and metres without conversion.

## 3.2 Geometric relationship validation

Check the following:

- Hole diameter must be compatible with local material thickness and width.
- Fillet radius must be compatible with the surrounding geometry.
- Chamfer dimensions must not consume an entire adjacent face.
- Pattern spacing must not create unintended overlapping features.
- Extrusion depth must be sufficient to intersect the intended target.
- Cut features must intersect the intended body.
- Loft sections must maintain a valid geometric relationship.
- Sweep profiles must not collide with themselves.
- Sheet thickness must be positive and compatible with bend geometry.

Do not accept a feature merely because the API returns a feature object.

Verify that the feature rebuilds successfully and produces the expected geometry.

# 4. SOLID BODY VALIDATION

Every generated solid body must be validated.

Check:

- Body is a valid solid body.
- Body is not null.
- Body has positive volume.
- Body has a finite bounding box.
- Body has plausible surface area.
- Body has the expected dimensions.
- Body count matches the design specification.
- No unexpected surface bodies remain.
- No unexpected wire bodies remain.
- No detached or tiny solid fragments exist.

Use available SolidWorks API body-validation functionality, including `IBody2` validity checks where supported by the installed API version.

## 4.1 Closed-solid requirement

Where a closed solid is required:

- No open boundary edges.
- No missing faces.
- No unintended gaps.
- No self-intersecting faces.
- No zero-thickness connections.
- No invalid shells.

If a condition cannot be reliably checked through the API, report it as `NOT VERIFIED`.

Do not report a check as passed if it was not actually performed.

# 5. DUPLICATE GEOMETRY PREVENTION

**CRITICAL RULE: Never allow unintended duplicate or coincident geometry in the exported analysis model.**

This is particularly important for the ANSYS error:

`Duplicated nodes in boundary mesh.`

## 5.1 Duplicate body detection

Before exporting:

- Compare all solid bodies.
- Check bounding boxes.
- Compare body volumes.
- Compare centre of mass.
- Compare surface areas.
- Identify bodies with suspiciously identical geometric properties.
- Perform a more exact geometric comparison on potential duplicate candidates.

Bounding-box and volume comparisons are screening methods only. They are not proof that two bodies are duplicates.

## 5.2 Overlapping faces

Do not allow:

- Duplicate coincident faces.
- Overlapping external surfaces.
- Duplicate solids occupying the same space.
- Unintended intersecting solids.
- Zero-thickness overlaps.
- Unintended internal faces.

If two components are intended to form one continuous solid, use a valid Boolean Union / Combine operation and validate the resulting body.

If components are intended to remain separate, preserve their separate bodies and define their contact or interface intentionally.

## 5.3 Body relationship classification

Every pair of bodies must have an expected relationship:

| Relationship | Meaning |
|---|---|
| DISJOINT | Bodies must not intersect. |
| TOUCHING | Bodies intentionally contact. |
| BONDED | Bodies have an intended bonded interface. |
| UNION_REQUIRED | Bodies must form one solid. |
| FORBIDDEN_OVERLAP | Any intersection is an error. |

The automation must know the intended relationship before deciding whether an intersection is acceptable.

Never automatically merge every intersecting body.

# 6. ZERO-THICKNESS AND NON-MANIFOLD GEOMETRY

The automation must prevent:

- Single-point connections where a solid connection is required.
- Single-edge connections where a solid connection is required.
- Knife-edge intersections.
- Zero-thickness regions.
- Self-intersecting extrusions.
- Invalid lofts.
- Invalid sweeps.
- Collapsed faces.
- Zero-area surfaces.
- Non-manifold edges.

For a physical connection between two components:

- Use a real finite-area interface.
- Use a valid Boolean union when one continuous solid is intended.
- Preserve separate bodies when separate components are intended.
- Do not create connections through zero-thickness geometry.

# 7. TINY EDGES AND SLIVER FACE PREVENTION

Very small geometric features can create poor boundary triangulation and tetrahedral meshing failures.

The automation must inspect:

- Short edges.
- Tiny faces.
- Sliver faces.
- Narrow gaps.
- Small fillets.
- Small chamfers.
- Tiny residual faces after Boolean operations.
- Very short sketch segments.
- Duplicate sketch entities.

## 7.1 Minimum feature size

Define a configurable minimum meaningful geometric feature size based on the overall model dimensions and intended analysis scale.

Let:

`L = Bounding box diagonal`

Suggested initial screening thresholds:

- Minimum meaningful edge length: `max(10 Ã— model tolerance, 0.001 Ã— L)`
- Minimum meaningful face area: `max(100 Ã— toleranceÂ², 1e-6 Ã— LÂ²)`

These are starting QA thresholds, not universal engineering limits.

The developer must allow physically important small features to be explicitly exempted.

Do not automatically delete small geometry if it is physically important.

## 7.2 Analysis geometry simplification

Create two configurations:

**MANUFACTURING**
- Full manufacturing geometry.
- All required details.
- Fillets and chamfers.
- Manufacturing features.

**ANSYS_ANALYSIS**
- Simplified geometry.
- Remove unnecessary cosmetic details.
- Remove non-functional grooves.
- Remove logos and text.
- Remove unnecessary threads.
- Remove unnecessary tiny fillets and chamfers.
- Preserve physically important geometry.

The analysis configuration must preserve the geometry controlling fluid flow, torque, pressure, structural loads and other relevant physics.

# 8. SKETCH VALIDATION RULES

Before creating any extrusion, cut, loft or sweep, validate the sketch.

Check:

1. Correct sketch plane.
2. Closed profile where required.
3. No open endpoints.
4. No duplicate entities.
5. No self-intersections.
6. No overlapping segments.
7. No zero-length segments.
8. No unintended multiple contours.
9. No invalid arcs.
10. No unintended construction geometry used as profile geometry.

For closed profiles:

- Every endpoint must connect to the intended neighbouring entity.
- The profile must not cross itself.
- Duplicate coincident loops must not exist.
- Tiny residual loops must not exist.

If a sketch fails validation, stop before generating the 3D feature.

# 9. FEATURE GENERATION RULES

After each major feature:

1. Execute rebuild.
2. Check the feature status.
3. Check for feature errors.
4. Check whether the feature is suppressed unexpectedly.
5. Check the resulting body count.
6. Check body volume.
7. Verify that the intended body changed.
8. Check for unexpected detached bodies.

Mandatory validation checkpoints:

- Base feature.
- Extrusions.
- Cuts.
- Boolean operations.
- Patterns.
- Lofts.
- Sweeps.
- Fillets.
- Chamfers.
- Final rebuild.
- Before export.

## 9.1 Pattern validation

Before accepting a pattern:

- Verify quantity.
- Verify direction.
- Verify pitch.
- Verify seed feature.
- Check all instances.
- Check for unintended intersections.
- Check for coincident or nearly coincident cuts.
- Check for tiny residual faces.

## 9.2 Fillet and chamfer validation

- Apply fillets only when supported by the local geometry.
- Avoid unnecessary tiny fillets in analysis geometry.
- Check the resulting faces and edges.
- Validate the body after every fillet/chamfer operation.
- Do not repeatedly reduce a failed radius without diagnosing the failure.

# 10. HYDROKINETIC TURBINE-SPECIFIC RULES

These rules apply to the Savonius turbine CAD automation.

## 10.1 Rotor geometry

- Ensure each bucket is a valid solid or an intentionally defined surface.
- Check twisted bucket geometry for self-intersections.
- Maintain consistent loft-section orientation.
- Avoid collapsed leading and trailing edges.
- Ensure bucket-to-shaft connections are intentional.
- Validate bucket overlap and gap dimensions.
- Detect duplicate bucket bodies.
- Detect unintended shaft/rotor overlap.

## 10.2 Rotating fluid domain

- Create a valid closed rotating fluid volume.
- Ensure the rotating fluid body has positive volume.
- Subtract the rotor volume as required by the CFD domain strategy.
- Do not leave the rotor volume duplicated as fluid.
- Avoid tiny leftover fluid slivers.
- Ensure the rotating/stationary interface geometry is intentional.
- Ensure there are no duplicate rotating fluid volumes.

## 10.3 Stationary water domain

- Create a valid stationary fluid body.
- Ensure correct inlet and outlet geometry.
- Ensure side, bottom and top boundaries are identifiable.
- Subtract rotor and rotating-region volumes as required by the domain strategy.
- Avoid overlapping fluid bodies.
- Avoid unintended gaps.
- Avoid tiny residual fluid volumes.

## 10.4 Solid-fluid separation

Never export the same physical volume as both a solid rotor and fluid region unintentionally.

The automation must distinguish:

- SOLID_ROTOR
- SOLID_SHAFT
- FLUID_ROTATING
- FLUID_STATIONARY

The correct Boolean operations depend on the intended ANSYS CFD workflow.

Do not automatically union solid and fluid bodies.

# 11. BODY NAMING RULES

Use meaningful, stable body names.

Recommended naming convention:

| Body | Name |
|---|---|
| Rotor | SOLID_ROTOR |
| Shaft | SOLID_SHAFT |
| Rotating fluid | FLUID_ROTATING |
| Stationary fluid | FLUID_STATIONARY |
| Inlet | FLUID_INLET |
| Outlet | FLUID_OUTLET |
| Side wall | FLUID_SIDE_WALL |
| Bottom | FLUID_BOTTOM |
| Top | FLUID_TOP |

Avoid naming bodies only by their creation order.

The automation must also prevent duplicate features and bodies when the same generation process is executed more than once.

# 12. EXPORT RULES

Preferred export format:

**Parasolid (.x_t)**

STEP may also be used where required.

Avoid STL for workflows requiring analytic CAD solid geometry and reliable face/edge topology.

Before export:

- Activate the correct configuration.
- Verify body count.
- Verify body names.
- Verify solid/fluid classification.
- Verify that no construction bodies are exported.
- Verify hidden-body handling.
- Verify suppressed-body handling.
- Verify export units.
- Verify file path.
- Verify file existence.
- Verify file size.

Do not assume that a successful export API return means the exported geometry is valid.

## 12.1 Export re-import verification

After export:

1. Open the exported Parasolid in a clean SolidWorks document.
2. Check body count.
3. Check body types.
4. Check body volumes.
5. Check bounding boxes.
6. Compare against the original analysis configuration.
7. Record any mismatch.

For Parasolid round-trip comparison, use a documented, configurable tolerance that
accounts for SolidWorks kernel translation precision without weakening the other
quality gates. The current program allows 1e-4 relative deviation in volume and
surface area, and 1e-5 m maximum deviation in bounding-box coordinates and centroid.
Report the measured deviations and limits for every failed body pair. Continue to
require matching body count and valid imported solids.

Do not mark the export as validated if re-import verification fails.

# 13. AUTOMATED PRE-EXPORT QUALITY GATE

The automation must implement a mandatory quality gate.

## Critical checks

Any critical failure must block export.

- [ ] Model rebuild succeeds.
- [ ] No failed features.
- [ ] No unexpected suppressed features.
- [ ] Expected solid-body count is present.
- [ ] Every required solid has positive volume.
- [ ] No unexpected surface bodies.
- [ ] No unexpected wire bodies.
- [ ] No duplicate solid bodies.
- [ ] No unintended body overlap.
- [ ] No zero-thickness connection detected.
- [ ] No invalid closed-solid geometry.
- [ ] No invalid sketches.
- [ ] No unintended duplicate fluid volumes.
- [ ] No missing required bodies.
- [ ] Export file exists.
- [ ] Exported geometry re-imports successfully.
- [ ] Re-imported body count matches expectations.
- [ ] Re-imported body volumes match within the configured tolerance.

## Warning checks

Warnings require engineering review.

- [ ] Tiny edges.
- [ ] Tiny faces.
- [ ] Sliver faces.
- [ ] Narrow gaps.
- [ ] Tiny fillets.
- [ ] Tiny chamfers.
- [ ] Excessive face count.
- [ ] Excessive edge count.
- [ ] Complex twisted surfaces.
- [ ] Very small residual bodies.

Physically important features must not be deleted just to clear warnings.

# 14. C# AUTOMATION ARCHITECTURE

Implement geometry validation as separate services.

## 14.1 GeometryBuildService

Responsibilities:

- Create features.
- Create sketches.
- Create solid bodies.
- Rebuild after operations.
- Return feature and body identifiers.

## 14.2 GeometryValidationService

Responsibilities:

- Check rebuild status.
- Check body validity.
- Check volume.
- Check surface area.
- Check bounding boxes.
- Check body count.
- Detect duplicate-body candidates.
- Check tiny edges and faces where supported.
- Validate sketches where supported.
- Report unverified checks.

## 14.3 BodyRelationshipService

Responsibilities:

- Maintain expected body relationships.
- Detect unintended intersections.
- Identify duplicate bodies.
- Identify forbidden overlaps.
- Distinguish intentional contact from accidental contact.

## 14.4 AnalysisExportService

Responsibilities:

- Activate ANSYS_ANALYSIS configuration.
- Validate export body selection.
- Export Parasolid.
- Re-import exported geometry.
- Compare body count and volume.
- Generate final validation report.

## 14.5 API implementation requirements

- Use API methods supported by the installed SolidWorks version.
- Check HRESULTs and COM return values.
- Check null references.
- Check feature errors.
- Release COM objects correctly.
- Avoid unstable face and edge indices.
- Prefer persistent references or deterministic geometric identification.
- Do not select geometry based on screen position.
- Log every failed operation.

Do not assume face IDs and edge ordering remain stable after rebuild.

# 15. REQUIRED AUTOMATION PSEUDOCODE

```csharp
ValidateInputParameters();

BuildBaseGeometry();
RebuildAndCheck("Base Geometry");

foreach (var feature in PlannedFeatures)
{
    CreateFeature(feature);

    RebuildAndCheck(feature.Name);

    if (FeatureFailed())
    {
        StopBuildAndReport();
        return;
    }
}

ValidateExpectedBodies();

ValidateBodyVolumesAndBoundingBoxes();

FindDuplicateBodyCandidates();

ValidateBodyRelationships();

ValidateSketches();

ValidateSmallEdgesAndFaces();

ValidateSolidBodies();

if (AnyCriticalFailure())
{
    WriteValidationReport();
    BlockExport();
    return;
}

ActivateAnalysisConfiguration();

ExportParasolid();

if (!ExportFileExistsOrHasPlausibleSize())
{
    WriteValidationReport();
    BlockExport();
    return;
}

ReimportExportedGeometry();

CompareBodyCountAndVolumes();

if (AnyCriticalFailure())
{
    BlockANSYSReadyStatus();
    return;
}

MarkGeometryAsCADValidated();
```

Important: The pseudocode describes the required logic. The developer must implement actual API calls and checks supported by the installed SolidWorks API. Do not implement placeholder methods that always return PASS.

# 16. VALIDATION REPORT FORMAT

Generate a report for every automated model.

```text
PROJECT: Savonius Turbine
CONFIGURATION: ANSYS_ANALYSIS
SOLIDWORKS VERSION: [Version]
EXPORT FORMAT: Parasolid X_T
EXPORT FILE: [Path]
DATE/TIME: [Timestamp]

MODEL REBUILD: PASS / FAIL

EXPECTED BODY COUNT: [Number]
ACTUAL BODY COUNT: [Number]

INVALID BODIES: [Count]
ZERO-VOLUME BODIES: [Count]
DUPLICATE BODY CANDIDATES: [Count]
UNINTENDED OVERLAPS: [Count]
OPEN SHELLS: [Count]
TINY EDGES: [Count]
TINY FACES: [Count]
SLIVER FACES: [Count]
SKETCH WARNINGS: [Count]

EXPORT RE-IMPORT: PASS / FAIL
BODY COUNT MATCH: PASS / FAIL
VOLUME COMPARISON: PASS / FAIL / NOT VERIFIED

FINAL STATUS:
BLOCKED
REVIEW REQUIRED
CAD VALIDATED
ANSYS MESH VALIDATED
```

## Status definitions

**BLOCKED:** One or more critical checks failed.

**REVIEW REQUIRED:** No critical failure, but geometry warnings require engineering review.

**CAD VALIDATED:** All implemented critical CAD checks passed.

**ANSYS MESH VALIDATED:** Only after a successful ANSYS mesh generation test.

Never label a model ANSYS MESH VALIDATED based only on SolidWorks checks.

# 17. ANSYS-SIDE VALIDATION

SolidWorks automation cannot guarantee that ANSYS will generate a successful mesh.

The downstream validation procedure must:

1. Import the Parasolid geometry.
2. Verify body count and body types.
3. Verify geometry scale and position.
4. Run geometry validation in SpaceClaim.
5. Check for small faces and edges.
6. Inspect duplicate or overlapping faces.
7. Generate a coarse trial mesh.
8. If Patch Conforming fails, test Patch Independent as a diagnostic alternative.
9. Isolate and mesh individual bodies to identify the problematic body.
10. Refine the mesh only after a valid coarse mesh is generated.

A successful coarse mesh does not prove mesh independence or CFD accuracy.

# 18. NON-NEGOTIABLE RULES

The automation developer must follow these rules:

1. Never export a model with a failed rebuild.
2. Never ignore a failed feature.
3. Never export unexpected duplicate bodies.
4. Never allow unintended overlapping fluid volumes.
5. Never create zero-thickness connections.
6. Never knowingly create self-intersecting sketches, lofts or sweeps.
7. Never accept invalid or zero-volume bodies.
8. Never include unnecessary cosmetic details in analysis geometry.
9. Never assume visually correct geometry is topologically valid.
10. Never assume SolidWorks rebuild success guarantees ANSYS meshing success.
11. Never automatically delete physically important small geometry.
12. Never Boolean-unite bodies without checking design intent.
13. Always validate the exported neutral file.
14. Always retain a geometry validation log.
15. Always block export when critical geometry validation fails.
16. Always distinguish PASS, FAIL and NOT VERIFIED.
17. Always verify the final analysis configuration rather than only the manufacturing configuration.
18. Never report ANSYS mesh validation without an actual ANSYS mesh test.

# 19. CURRENT ANSYS ERROR DIAGNOSTIC PROCEDURE

For the current error:

```text
Patch-conforming tetrahedral mesh failed,
possibly because of bad boundary mesh.

Patch-conforming tetrahedral mesh failed
because of duplicated nodes in boundary mesh.
```

Follow this procedure:

1. Identify the exact Part6 body in SolidWorks.
2. Inspect its sketches and recent features.
3. Check for duplicate or overlapping faces.
4. Check for duplicate solid bodies.
5. Check for tiny edges and sliver faces.
6. Inspect Boolean operations and patterned cuts.
7. Rebuild the body.
8. Export Part6 alone as Parasolid.
9. Re-import and test Part6 independently.
10. If Part6 passes, add the other bodies one at a time.
11. Identify the body interaction that causes the failure.
12. Repair the geometry before generating the complete model again.

Do not randomly change mesh settings before identifying the defective body or body interaction.

---

# FINAL INSTRUCTION TO THE AUTOMATION AI

Whenever SolidWorks automation generates or modifies geometry, it must automatically perform the geometry validation procedure defined in this rulebook.

Geometry generation and geometry validation are two separate mandatory stages.

The system must not consider a model complete merely because all features were created successfully.

A model can be marked READY FOR ANSYS EXPORT only when all critical geometry checks pass.

A model can be marked ANSYS MESH VALIDATED only after an actual ANSYS meshing operation succeeds.

**Priority: Clean topology > correct solid-body structure > valid export > successful ANSYS mesh.**

# 20. SOLIDWORKS COORDINATE ORIENTATION: Y IS UP

This project uses the SolidWorks global coordinate convention with **+Y as Top / vertical**. This project rule supersedes any Z-up examples or references in the supplied rulebook.

- Gravity and vertical height are along global Y.
- The Savonius rotor shaft and rotation axis are global +Y.
- The rotor bottom is at Y = 0; the rotor top is at positive Y.
- Horizontal flow is global +X.
- The lateral channel direction is global Z.
- The horizontal ground / plate plane is XZ.
- Use the SolidWorks Top Plane (normal to global Y) for height-offset rotor sections, end plates, and channel cross-sections.
- CFD water depth, bottom clearance, top clearance, rotating-zone axial bounds, torque axis, and top/bottom boundary naming use Y.
- CFD side clearances and side-wall faces use Z.
- Keep this convention consistent in geometry, transforms, previews, manifests, ANSYS instructions, exported files, and reports.
- If an API call or template does not expose the expected plane orientation, verify the global axes before building; do not silently switch to a Z-up model.
