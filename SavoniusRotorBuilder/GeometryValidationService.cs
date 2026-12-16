using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SavoniusRotor
{
    internal sealed class GeometryValidationCheck
    {
        internal string Name;
        internal string Status;
        internal bool Critical;
        internal string Detail;
    }

    internal sealed class GeometryBodySnapshot
    {
        internal string Name;
        internal double Volume;
        internal double Area;
        internal double[] Center;
        internal double[] Box;
    }

    internal sealed class GeometryValidationReport
    {
        internal string Scope;
        internal string SolidWorksVersion = "NOT VERIFIED";
        internal string ExportFormat = "Parasolid X_T";
        internal string ExportFile = "NOT CREATED";
        internal int ExpectedBodyCount = -1;
        internal int ActualBodyCount = -1;
        internal readonly List<GeometryValidationCheck> Checks = new List<GeometryValidationCheck>();
        internal readonly List<GeometryBodySnapshot> Bodies = new List<GeometryBodySnapshot>();
        internal bool ExportReimportPassed;
        internal bool HasCriticalFailure
        {
            get
            {
                foreach (GeometryValidationCheck check in Checks)
                    if (check.Critical && check.Status != "PASS") return true;
                return false;
            }
        }
        internal bool HasWarnings
        {
            get
            {
                foreach (GeometryValidationCheck check in Checks)
                    if (check.Status == "WARN" || check.Status == "NOT VERIFIED") return true;
                return false;
            }
        }
        internal string FinalStatus
        {
            get { return HasCriticalFailure ? "BLOCKED" : HasWarnings ? "REVIEW REQUIRED" : "CAD VALIDATED"; }
        }
        internal bool ReadyForExport { get { return !HasCriticalFailure; } }

        internal void Add(string name, string status, bool critical, string detail)
        {
            Checks.Add(new GeometryValidationCheck { Name = name, Status = status, Critical = critical, Detail = detail });
        }

        internal string ToText()
        {
            var output = new StringBuilder();
            output.AppendLine("PROJECT: Savonius Turbine");
            output.AppendLine("CONFIGURATION: ANSYS_ANALYSIS_GEOMETRY (generated directly; no separate manufacturing variant)");
            output.AppendLine("SOLIDWORKS VERSION: " + SolidWorksVersion);
            output.AppendLine("COORDINATE CONVENTION: X = flow, +Y = Top / rotor axis, Z = lateral");
            output.AppendLine("EXPORT FORMAT: " + ExportFormat);
            output.AppendLine("EXPORT FILE: " + ExportFile);
            output.AppendLine("DATE/TIME: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            output.AppendLine("BUILD SCOPE: " + (Scope ?? "NOT SET"));
            output.AppendLine();
            foreach (GeometryValidationCheck check in Checks)
                output.AppendLine(check.Name.ToUpperInvariant() + ": " + check.Status + (String.IsNullOrEmpty(check.Detail) ? "" : " — " + check.Detail));
            output.AppendLine();
            output.AppendLine("BODY DETAILS (SI UNITS):");
            foreach (GeometryBodySnapshot body in Bodies)
                output.AppendLine("  " + body.Name + ": volume=" + body.Volume.ToString("G8", CultureInfo.InvariantCulture) + " m^3; area=" +
                    body.Area.ToString("G8", CultureInfo.InvariantCulture) + " m^2; bbox=[" + String.Join(", ", ArrayStrings(body.Box)) + "] m");
            output.AppendLine("EXPECTED BODY COUNT: " + (ExpectedBodyCount < 0 ? "configured count" : ExpectedBodyCount.ToString(CultureInfo.InvariantCulture)));
            output.AppendLine("ACTUAL BODY COUNT: " + (ActualBodyCount < 0 ? StatusDetail("body_count") : ActualBodyCount.ToString(CultureInfo.InvariantCulture)));
            output.AppendLine("INVALID BODIES: " + CountOrStatus("solid_body_validity"));
            output.AppendLine("ZERO-VOLUME BODIES: " + CountOrStatus("positive_volume"));
            output.AppendLine("DUPLICATE BODY CANDIDATES: " + CountOrStatus("duplicate_body_check"));
            output.AppendLine("UNINTENDED OVERLAPS: " + CountOrStatus("body_relationships"));
            output.AppendLine("OPEN SHELLS: " + CountOrStatus("surface_body_check"));
            output.AppendLine("TINY EDGES: " + CountWarning("tiny_edges"));
            output.AppendLine("TINY FACES: " + CountWarning("tiny_faces"));
            output.AppendLine("SLIVER FACES: NOT VERIFIED (area screening only)");
            output.AppendLine("SKETCH WARNINGS: " + CountFailed("sketch_profile"));
            output.AppendLine("EXPORT RE-IMPORT: " + (ExportReimportPassed ? "PASS" : "FAIL / NOT RUN"));
            output.AppendLine("BODY COUNT MATCH: " + StatusOf("export_body_count"));
            output.AppendLine("VOLUME COMPARISON: " + StatusOf("export_volume_comparison"));
            output.AppendLine("FINAL STATUS: " + FinalStatus);
            output.AppendLine("ANSYS MESH STATUS: NOT RUN");
            return output.ToString();
        }

        int CountFailed(string name)
        {
            int count = 0;
            foreach (GeometryValidationCheck check in Checks)
                if (check.Name == name && check.Status == "FAIL") count++;
            return count;
        }

        string CountOrStatus(string name)
        {
            int failures = 0;
            bool notVerified = false;
            bool found = false;
            foreach (GeometryValidationCheck check in Checks)
            {
                if (check.Name != name) continue;
                found = true;
                if (check.Status == "FAIL") failures++;
                if (check.Status == "NOT VERIFIED") notVerified = true;
            }
            if (failures > 0) return failures.ToString(CultureInfo.InvariantCulture);
            return !found || notVerified ? "NOT VERIFIED" : "0";
        }

        int CountWarning(string name)
        {
            foreach (GeometryValidationCheck check in Checks)
                if (check.Name == name)
                {
                    string value = (check.Detail ?? "").Split(' ')[0];
                    int count;
                    return Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) ? count : 0;
                }
            return 0;
        }

        string StatusOf(string name)
        {
            for (int i = Checks.Count - 1; i >= 0; i--)
                if (Checks[i].Name == name) return Checks[i].Status;
            return "NOT VERIFIED";
        }

        string StatusDetail(string name)
        {
            for (int i = Checks.Count - 1; i >= 0; i--)
                if (Checks[i].Name == name) return Checks[i].Detail ?? "NOT VERIFIED";
            return "NOT VERIFIED";
        }

        static string[] ArrayStrings(double[] values)
        {
            var result = new string[values == null ? 0 : values.Length];
            for (int i = 0; i < result.Length; i++) result[i] = values[i].ToString("G6", CultureInfo.InvariantCulture);
            return result;
        }
    }

    // Actual SolidWorks API checks used by the pre-export gate. Unsupported checks are
    // recorded explicitly instead of being reported as successful.
    internal sealed class GeometryValidationService
    {
        const double ModelToleranceMeters = 1e-9;
        const double ParasolidRoundTripRelativeTolerance = 1e-4;
        const double ParasolidRoundTripLinearToleranceMeters = 1e-5; // centre of mass
        const double ParasolidRoundTripBoundsToleranceMeters = 1e-4; // extreme points come from a numerical search
        readonly Action<string> log;
        internal GeometryValidationReport Report { get; private set; }

        internal GeometryValidationService(Action<string> logger)
        {
            log = logger ?? delegate { };
            Report = new GeometryValidationReport();
        }

        internal void Reset(string scope)
        {
            Report = new GeometryValidationReport { Scope = scope };
        }

        internal void ValidateSketch(Feature sketchFeature, int expectedContours, int expectedSegments)
        {
            try
            {
                if (sketchFeature == null) throw new InvalidOperationException("Sketch feature is null.");
                bool warning;
                int featureError = sketchFeature.GetErrorCode2(out warning);
                if (featureError != 0 && !warning)
                    throw new InvalidOperationException("Sketch feature error code " + featureError + ".");

                Sketch sketch = sketchFeature.GetSpecificFeature2() as Sketch;
                if (sketch == null) throw new InvalidOperationException("SolidWorks did not return a sketch object.");
                object[] rawContours = sketch.GetSketchContours() as object[];
                object[] rawSegments = sketch.GetSketchSegments() as object[];
                if (rawContours == null || rawContours.Length != expectedContours)
                    throw new InvalidOperationException("Expected " + expectedContours + " closed contours; SolidWorks returned " + (rawContours == null ? 0 : rawContours.Length) + ".");
                if (rawSegments == null || rawSegments.Length != expectedSegments)
                    throw new InvalidOperationException("Expected " + expectedSegments + " sketch entities; SolidWorks returned " + (rawSegments == null ? 0 : rawSegments.Length) + ".");
                foreach (object item in rawContours)
                {
                    SketchContour contour = item as SketchContour;
                    if (contour == null || !contour.IsClosed())
                        throw new InvalidOperationException("An open or unreadable sketch contour was found.");
                }
                Report.Add("sketch_profile", "PASS", true,
                    sketchFeature.Name + ": " + rawContours.Length + " closed contour(s), " + rawSegments.Length + " expected entities.");
            }
            catch (Exception ex)
            {
                Report.Add("sketch_profile", "FAIL", true, sketchFeature == null ? ex.Message : sketchFeature.Name + ": " + ex.Message);
                log("Geometry validation failed: sketch profile check: " + ex.Message);
                throw new InvalidOperationException("Geometry validation blocked the build at sketch " + (sketchFeature == null ? "(unknown)" : sketchFeature.Name) + ".", ex);
            }
        }

        internal void ValidateFeature(Feature feature, string label)
        {
            if (feature == null) throw new InvalidOperationException("SolidWorks did not create " + label + ".");
            bool warning;
            int error = feature.GetErrorCode2(out warning);
            if (error != 0 && !warning)
            {
                Report.Add("feature_status", "FAIL", true, label + " error code " + error + ".");
                throw new InvalidOperationException("Feature " + label + " failed rebuild with error code " + error + ".");
            }
            Report.Add("feature_status", warning ? "WARN" : "PASS", !warning,
                label + (warning ? " rebuilt with SolidWorks warning code " + error : " rebuilt without feature errors"));
        }

        internal void ValidateBasicSolids(ModelDoc2 document, string label)
        {
            Body2[] bodies = GetBodies(document, (int)swBodyType_e.swSolidBody);
            if (bodies.Length == 0)
            {
                Report.Add("solid_body_validity", "FAIL", true, label + " has no solid bodies after rebuild.");
                throw new InvalidOperationException(label + " has no solid bodies after rebuild.");
            }
            foreach (Body2 body in bodies)
            {
                try
                {
                    GeometryBodySnapshot snapshot = ReadSnapshot(body, true);
                    Report.Add("solid_body_validity", "PASS", true, label + ": " + snapshot.Name + " has valid topology and positive volume.");
                }
                catch (Exception ex)
                {
                    Report.Add("solid_body_validity", "FAIL", true, label + ": " + (body.Name ?? "unnamed body") + ": " + ex.Message);
                    throw;
                }
            }
        }

        internal List<GeometryBodySnapshot> ValidateDocument(ModelDoc2 document, string label,
            string[] expectedNames, bool requireSingleSolid)
        {
            var snapshots = new List<GeometryBodySnapshot>();
            Body2[] bodies = GetBodies(document, (int)swBodyType_e.swSolidBody);
            Report.ExpectedBodyCount = requireSingleSolid ? 1 : (expectedNames == null ? -1 : expectedNames.Length);
            Report.ActualBodyCount = bodies.Length;
            Report.Bodies.Clear();
            if (bodies.Length == 0)
            {
                Report.Add("body_count", "FAIL", true, label + " contains no solid bodies.");
                return snapshots;
            }

            bool bodyChecksPassed = true;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Body2 body in bodies)
            {
                if (body == null) { bodyChecksPassed = false; continue; }
                if (String.IsNullOrWhiteSpace(body.Name) || !names.Add(body.Name))
                {
                    bodyChecksPassed = false;
                    Report.Add("body_name_uniqueness", "FAIL", true, "Duplicate or empty body name: " + (body.Name ?? "(empty)"));
                }
                try
                {
                    GeometryBodySnapshot snapshot = ReadSnapshot(body, true);
                    snapshots.Add(snapshot);
                    Report.Bodies.Add(snapshot);
                    Report.Add("positive_volume", "PASS", true, snapshot.Name + " volume=" + snapshot.Volume.ToString("G6", CultureInfo.InvariantCulture) + " m³.");
                    Report.Add("finite_bounding_box", "PASS", true, snapshot.Name + " has finite, positive bounding-box dimensions.");
                }
                catch (Exception ex)
                {
                    bodyChecksPassed = false;
                    Report.Add("solid_body_validity", "FAIL", true, (body.Name ?? "unnamed body") + ": " + ex.Message);
                    if (ex.Message.IndexOf("volume", StringComparison.OrdinalIgnoreCase) >= 0)
                        Report.Add("positive_volume", "FAIL", true, (body.Name ?? "unnamed body") + ": " + ex.Message);
                }
            }
            if (bodyChecksPassed) Report.Add("solid_body_validity", "PASS", true, label + ": " + bodies.Length + " valid solid body/bodies.");

            bool countPassed = !requireSingleSolid || bodies.Length == 1;
            if (!requireSingleSolid) countPassed = expectedNames == null || bodies.Length == expectedNames.Length;
            string expected = requireSingleSolid ? "1 connected solid" : (expectedNames == null ? "configured count" : expectedNames.Length.ToString(CultureInfo.InvariantCulture) + " named solids");
            Report.Add("body_count", countPassed ? "PASS" : "FAIL", true,
                label + ": expected " + expected + ", found " + bodies.Length + ".");

            bool expectedBodiesPassed = true;
            if (expectedNames != null)
            {
                foreach (string expectedName in expectedNames)
                    if (!names.Contains(expectedName))
                    {
                        expectedBodiesPassed = false;
                        Report.Add("required_body", "FAIL", true, "Missing required solid body " + expectedName + ".");
                    }
                if (names.Count != expectedNames.Length)
                {
                    expectedBodiesPassed = false;
                    Report.Add("required_body", "FAIL", true, "Unexpected solid body name(s) are present.");
                }
                if (expectedBodiesPassed) Report.Add("required_body", "PASS", true, "All expected body names are present exactly once.");
            }

            Body2[] surfaceBodies = GetBodies(document, (int)swBodyType_e.swSheetBody);
            Report.Add("surface_body_check", surfaceBodies.Length == 0 ? "PASS" : "FAIL", true,
                surfaceBodies.Length == 0 ? "No unexpected surface bodies." : surfaceBodies.Length + " sheet/surface bodies remain.");
            Body2[] wireBodies = GetBodies(document, (int)swBodyType_e.swWireBody);
            Report.Add("wire_body_check", wireBodies.Length == 0 ? "PASS" : "FAIL", true,
                wireBodies.Length == 0 ? "No unexpected wire bodies." : wireBodies.Length + " wire bodies remain.");
            Report.Add("zero_thickness", "NOT VERIFIED", false, "SolidWorks body validity and pairwise volume intersection checks ran; zero-thickness contacts need engineering review.");
            Report.Add("sketch_self_intersection", "NOT VERIFIED", false, "Closed contour and feature rebuild checks do not prove every sketch is free of self-intersection.");

            AnalyzeSmallFeatures(bodies, snapshots);
            if (snapshots.Count == bodies.Length)
                AnalyzeBodyRelationships(bodies, snapshots);
            else
                Report.Add("body_relationships", "NOT VERIFIED", true, "Relationship screening was skipped because one or more bodies failed snapshot validation.");
            Report.Add("body_relationship_policy", "PASS", true, requireSingleSolid
                ? "Rotor geometry must be one unioned solid; any multiple-body result is rejected."
                : "Named rotor and fluid solids are separate; volumetric overlap is forbidden, and shared zone interface faces are intentional contact.");
            if (Report.Bodies.Count == 0) Report.Bodies.AddRange(snapshots);
            return snapshots;
        }

        internal void ValidateExportRoundTrip(ModelDoc2 source, string path, List<GeometryBodySnapshot> sourceBodies,
            SldWorks application)
        {
            int errors = 0;
            ModelDoc2 imported = null;
            string importedTitle = null;
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length < 128)
                {
                    Report.Add("export_file", "FAIL", true, "Parasolid file is missing or implausibly small.");
                    return;
                }
                Report.ExportFile = path;
                // Parasolid is a neutral/foreign format; SolidWorks directs these files through LoadFile4.
                imported = application.LoadFile4(path, "r", null, ref errors) as ModelDoc2;
                if (imported == null)
                {
                    Report.Add("export_reimport", "FAIL", true, "SolidWorks LoadFile4 could not import the Parasolid (error code " + errors + ").");
                    return;
                }
                importedTitle = imported.GetTitle();

                Body2[] importedBodies = GetBodies(imported, (int)swBodyType_e.swSolidBody);
                bool countMatches = sourceBodies != null && importedBodies.Length == sourceBodies.Count;
                Report.Add("export_body_count", countMatches ? "PASS" : "FAIL", true,
                    "Source had " + (sourceBodies == null ? 0 : sourceBodies.Count) + " solid bodies; re-import has " + importedBodies.Length + ".");

                var importedSnapshots = new List<GeometryBodySnapshot>();
                bool allValid = importedBodies.Length > 0;
                foreach (Body2 body in importedBodies)
                {
                    try { importedSnapshots.Add(ReadSnapshot(body, true)); }
                    catch (Exception ex) { allValid = false; Report.Add("export_reimport_body", "FAIL", true, ex.Message); }
                }
                Report.Add("export_reimport", allValid && countMatches ? "PASS" : "FAIL", true,
                    allValid ? "Exported Parasolid reopened as valid solid bodies." : "One or more imported bodies failed solid validity checks.");

                string volumeDetail = null;
                bool volumesMatch = countMatches && CompareVolumes(sourceBodies, importedSnapshots, out volumeDetail);
                if (!countMatches) volumeDetail = "Body counts differ, so per-body volumes cannot be compared.";
                Report.Add("export_volume_comparison", volumesMatch ? "PASS" : "FAIL", true,
                    volumesMatch ? "Per-body volumes match within configured tolerance. " + volumeDetail : volumeDetail);
                Report.ExportReimportPassed = allValid && countMatches && volumesMatch;
            }
            catch (Exception ex)
            {
                Report.Add("export_reimport", "FAIL", true, ex.Message);
                log("Parasolid re-import verification failed: " + ex.Message);
            }
            finally
            {
                if (imported != null)
                {
                    try { application.CloseDoc(importedTitle ?? Path.GetFileName(path)); } catch { }
                    try { Marshal.FinalReleaseComObject(imported); } catch { }
                }
                // Closing the imported file returns SolidWorks to the source model.
            }
        }

        internal void Write(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Report.ToText(), new UTF8Encoding(false));
        }

        static Body2[] GetBodies(ModelDoc2 document, int type)
        {
            object[] raw = (object[])((PartDoc)document).GetBodies2(type, false);
            if (raw == null) return new Body2[0];
            var bodies = new Body2[raw.Length];
            for (int i = 0; i < raw.Length; i++) bodies[i] = raw[i] as Body2;
            return bodies;
        }

        // GetBodyBox is only approximate on twisted surfaces and can change by millimetres after re-import,
        // so the bounds come from the true extreme points. Returns null if SolidWorks cannot find them.
        static double[] ExactBox(Body2 body)
        {
            var box = new double[6];
            for (int axis = 0; axis < 3; axis++)
                for (int side = -1; side <= 1; side += 2)
                {
                    double x, y, z;
                    if (!body.GetExtremePoint(axis == 0 ? side : 0, axis == 1 ? side : 0, axis == 2 ? side : 0, out x, out y, out z)) return null;
                    box[axis + (side > 0 ? 3 : 0)] = axis == 0 ? x : axis == 1 ? y : z;
                }
            return box;
        }

        GeometryBodySnapshot ReadSnapshot(Body2 body, bool checkValidity)
        {
            if (body == null) throw new InvalidOperationException("Body object is null.");
            if (checkValidity)
            {
                FaultEntity faults = body.Check3;
                if (faults != null)
                {
                    int faultCount = faults.Count;
                    if (faultCount > 0)
                    {
                        var codes = new string[faultCount];
                        for (int i = 0; i < faultCount; i++)
                            codes[i] = faults.ErrorCode[i].ToString(CultureInfo.InvariantCulture);
                        throw new InvalidOperationException("IBody2.Check3 found " + faultCount + " geometry fault(s); fault code(s): " + String.Join(", ", codes) + ".");
                    }
                }
            }
                double[] properties = ToDoubleArray(body.GetMassProperties(1.0));
                if (properties == null || properties.Length < 5) throw new InvalidOperationException("SolidWorks did not return complete mass properties.");
                double volume = properties[3];
                double area = properties[4];
            if (!Finite(volume) || volume <= 0) throw new InvalidOperationException("Body has non-positive or non-finite volume.");
            if (!Finite(area) || area <= 0) throw new InvalidOperationException("Body has non-positive or non-finite surface area.");
            double[] center = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    center[i] = properties[i];
                    if (!Finite(center[i])) throw new InvalidOperationException("Body centre of mass contains a non-finite coordinate.");
                }
            double[] box = ExactBox(body) ?? body.GetBodyBox() as double[];
            if (box == null || box.Length < 6) throw new InvalidOperationException("SolidWorks did not return a six-value bounding box.");
            for (int i = 0; i < 6; i++) if (!Finite(box[i])) throw new InvalidOperationException("Body bounding box contains a non-finite coordinate.");
            if (box[3] <= box[0] || box[4] <= box[1] || box[5] <= box[2])
                throw new InvalidOperationException("Body bounding box has a zero or negative dimension.");
            return new GeometryBodySnapshot { Name = body.Name ?? "", Volume = volume, Area = area, Center = center, Box = box };
        }

        void AnalyzeSmallFeatures(Body2[] bodies, List<GeometryBodySnapshot> snapshots)
        {
            if (snapshots.Count == 0) return;
            double length = 0;
            foreach (GeometryBodySnapshot snapshot in snapshots)
            {
                double dx = snapshot.Box[3] - snapshot.Box[0], dy = snapshot.Box[4] - snapshot.Box[1], dz = snapshot.Box[5] - snapshot.Box[2];
                length = Math.Max(length, Math.Sqrt(dx * dx + dy * dy + dz * dz));
            }
            double minEdge = Math.Max(10 * ModelToleranceMeters, 0.001 * length);
            double minFaceArea = Math.Max(100 * ModelToleranceMeters * ModelToleranceMeters, 1e-6 * length * length);
            int tinyEdges = 0, tinyFaces = 0;
            foreach (Body2 body in bodies)
            {
                object[] edges = body.GetEdges() as object[];
                if (edges != null)
                    foreach (object edgeObject in edges)
                    {
                        Edge edge = edgeObject as Edge;
                        if (edge == null) continue;
                        Curve curve = edge.GetCurve() as Curve;
                        double start, end; bool closed, periodic;
                        if (curve != null && curve.GetEndParams(out start, out end, out closed, out periodic))
                        {
                            double edgeLength = curve.GetLength3(start, end);
                            if (Finite(edgeLength) && edgeLength > 0 && edgeLength < minEdge) tinyEdges++;
                        }
                    }
                object[] faces = body.GetFaces() as object[];
                if (faces != null)
                    foreach (object faceObject in faces)
                    {
                        Face2 face = faceObject as Face2;
                        if (face == null) continue;
                        double area = face.GetArea();
                        if (Finite(area) && area >= 0 && area < minFaceArea) tinyFaces++;
                    }
            }
            Report.Add("tiny_edges", tinyEdges == 0 ? "PASS" : "WARN", false,
                tinyEdges.ToString(CultureInfo.InvariantCulture) + " edges below " + (minEdge * 1000).ToString("0.###", CultureInfo.InvariantCulture) + " mm screening threshold.");
            Report.Add("tiny_faces", tinyFaces == 0 ? "PASS" : "WARN", false,
                tinyFaces.ToString(CultureInfo.InvariantCulture) + " faces below " + (minFaceArea * 1e6).ToString("0.######", CultureInfo.InvariantCulture) + " mm² screening threshold.");
            log("Geometry screening: " + tinyEdges + " tiny edge(s), " + tinyFaces + " small face(s). These are review warnings, not automatic deletions.");
        }

        void AnalyzeBodyRelationships(Body2[] bodies, List<GeometryBodySnapshot> snapshots)
        {
            bool overlapCheckPassed = true, duplicateFound = false, overlapFound = false;
            for (int i = 0; i < bodies.Length; i++)
            {
                for (int j = i + 1; j < bodies.Length; j++)
                {
                    if (!BoxesOverlap(snapshots[i].Box, snapshots[j].Box, ModelToleranceMeters)) continue;
                    Body2 target = null, tool = null;
                    try
                    {
                        target = bodies[i].Copy() as Body2;
                        tool = bodies[j].Copy() as Body2;
                        if (target == null || tool == null) throw new InvalidOperationException("Could not copy bodies for temporary intersection validation.");
                        int error;
                        object raw = target.Operations2((int)swBodyOperationType_e.SWBODYINTERSECT, tool, out error);
                        if (error != 0) throw new InvalidOperationException("SolidWorks temporary body intersection returned error " + error + ".");

                        var intersectionVolumes = new List<double>();
                        object[] intersectionBodies = raw as object[];
                        if (intersectionBodies != null)
                            foreach (object result in intersectionBodies)
                            {
                                Body2 intersection = result as Body2;
                                if (intersection == null) continue;
                                try
                                {
                                    double[] mp = ToDoubleArray(intersection.GetMassProperties(1.0));
                                    if (mp != null && mp.Length > 3) intersectionVolumes.Add(mp[3]);
                                }
                                finally { ReleaseCom(intersection); }
                            }

                        double intersectionVolume = 0;
                        foreach (double value in intersectionVolumes) if (Finite(value) && value > 0) intersectionVolume += value;
                        double largerVolume = Math.Max(snapshots[i].Volume, snapshots[j].Volume);
                        double volumeTolerance = Math.Max(1e-18, largerVolume * 1e-9);
                        if (intersectionVolume > volumeTolerance)
                        {
                            if (Math.Abs(intersectionVolume - snapshots[i].Volume) <= volumeTolerance &&
                                Math.Abs(intersectionVolume - snapshots[j].Volume) <= volumeTolerance)
                            {
                                duplicateFound = true;
                                Report.Add("duplicate_body_check", "FAIL", true,
                                    snapshots[i].Name + " and " + snapshots[j].Name + " have matching full-volume intersection.");
                            }
                            else
                            {
                                overlapFound = true;
                                Report.Add("body_relationships", "FAIL", true,
                                    snapshots[i].Name + " and " + snapshots[j].Name + " overlap by " + intersectionVolume.ToString("G6", CultureInfo.InvariantCulture) + " m³.");
                            }
                        }
                        else if ((intersectionBodies == null || intersectionBodies.Length == 0) && SimilarBodySignature(snapshots[i], snapshots[j]))
                        {
                            // SolidWorks can return no temporary body for identical inputs.
                            duplicateFound = true;
                            Report.Add("duplicate_body_check", "FAIL", true,
                                snapshots[i].Name + " and " + snapshots[j].Name + " are geometrically indistinguishable and their identical-body intersection returned no result.");
                        }
                    }
                    catch (Exception ex)
                    {
                        overlapCheckPassed = false;
                        Report.Add("body_relationships", "NOT VERIFIED", true,
                            snapshots[i].Name + " / " + snapshots[j].Name + ": " + ex.Message);
                        log("Could not verify body relationship " + snapshots[i].Name + " / " + snapshots[j].Name + ": " + ex.Message);
                    }
                    finally
                    {
                        ReleaseCom(target);
                        ReleaseCom(tool);
                    }
                }
            }
            if (!duplicateFound && overlapCheckPassed)
                Report.Add("duplicate_body_check", "PASS", true, "No coincident duplicate solid bodies found by exact temporary intersection.");
            if (!overlapFound && overlapCheckPassed)
                Report.Add("body_relationships", "PASS", true, "No unintended volumetric intersections found between solid bodies.");
        }

        static bool CompareVolumes(List<GeometryBodySnapshot> source, List<GeometryBodySnapshot> imported, out string detail)
        {
            if (source == null || imported == null || source.Count != imported.Count)
            {
                detail = "Source and imported body lists are unavailable or have different lengths.";
                return false;
            }
            var a = new List<GeometryBodySnapshot>(source);
            var b = new List<GeometryBodySnapshot>(imported);
            a.Sort((left, right) => left.Volume.CompareTo(right.Volume));
            b.Sort((left, right) => left.Volume.CompareTo(right.Volume));
            var differences = new List<string>();
            double maxRelativeVolumeDelta = 0;
            double maxRelativeAreaDelta = 0;
            double maxLinearDelta = 0;
            for (int i = 0; i < a.Count; i++)
            {
                GeometryBodySnapshot original = a[i];
                GeometryBodySnapshot roundTrip = b[i];
                double volumeDelta = Math.Abs(original.Volume - roundTrip.Volume);
                double relativeVolumeDelta = original.Volume == 0 ? Double.PositiveInfinity : volumeDelta / Math.Abs(original.Volume);
                double areaDelta = Math.Abs(original.Area - roundTrip.Area);
                double relativeAreaDelta = original.Area == 0 ? Double.PositiveInfinity : areaDelta / Math.Abs(original.Area);
                double bodyLinearDelta = 0;
                for (int coordinate = 0; coordinate < 6; coordinate++)
                    bodyLinearDelta = Math.Max(bodyLinearDelta, Math.Abs(original.Box[coordinate] - roundTrip.Box[coordinate]));
                bool boundsDiffer = bodyLinearDelta > ParasolidRoundTripBoundsToleranceMeters;
                double centerDelta = 0;
                for (int coordinate = 0; coordinate < 3; coordinate++)
                    centerDelta = Math.Max(centerDelta, Math.Abs(original.Center[coordinate] - roundTrip.Center[coordinate]));
                bodyLinearDelta = Math.Max(bodyLinearDelta, centerDelta);
                maxRelativeVolumeDelta = Math.Max(maxRelativeVolumeDelta, relativeVolumeDelta);
                maxRelativeAreaDelta = Math.Max(maxRelativeAreaDelta, relativeAreaDelta);
                maxLinearDelta = Math.Max(maxLinearDelta, bodyLinearDelta);

                if (!Finite(roundTrip.Volume) || !Finite(roundTrip.Area) ||
                    relativeVolumeDelta > ParasolidRoundTripRelativeTolerance ||
                    relativeAreaDelta > ParasolidRoundTripRelativeTolerance ||
                    boundsDiffer || centerDelta > ParasolidRoundTripLinearToleranceMeters)
                {
                    differences.Add("body pair " + (i + 1).ToString(CultureInfo.InvariantCulture) +
                        " ('" + (original.Name ?? "<unnamed>") + "'/'" + (roundTrip.Name ?? "<unnamed>") +
                        "'): relative volume delta=" + relativeVolumeDelta.ToString("G6", CultureInfo.InvariantCulture) +
                        ", relative area delta=" + relativeAreaDelta.ToString("G6", CultureInfo.InvariantCulture) +
                        ", max bounds/centroid delta=" + bodyLinearDelta.ToString("G6", CultureInfo.InvariantCulture) + " m");
                }
            }
            string summary = "Compared " + a.Count.ToString(CultureInfo.InvariantCulture) +
                " bodies by ascending volume; max relative volume delta=" + maxRelativeVolumeDelta.ToString("G6", CultureInfo.InvariantCulture) +
                ", max relative area delta=" + maxRelativeAreaDelta.ToString("G6", CultureInfo.InvariantCulture) +
                ", max bounds/centroid delta=" + maxLinearDelta.ToString("G6", CultureInfo.InvariantCulture) +
                " m. Limits: volume/area 1e-4, bounds 1e-4 m, centroid 1e-5 m.";
            detail = differences.Count == 0 ? summary : summary + " Exceeded: " + String.Join("; ", differences) + ".";
            return differences.Count == 0;
        }

        static bool SimilarBodySignature(GeometryBodySnapshot a, GeometryBodySnapshot b)
        {
            double volumeTolerance = Math.Max(1e-15, Math.Max(Math.Abs(a.Volume), Math.Abs(b.Volume)) * 1e-8);
            double areaTolerance = Math.Max(1e-12, Math.Max(Math.Abs(a.Area), Math.Abs(b.Area)) * 1e-8);
            if (Math.Abs(a.Volume - b.Volume) > volumeTolerance || Math.Abs(a.Area - b.Area) > areaTolerance) return false;
            for (int i = 0; i < 6; i++) if (Math.Abs(a.Box[i] - b.Box[i]) > 1e-7) return false;
            for (int i = 0; i < 3; i++) if (Math.Abs(a.Center[i] - b.Center[i]) > 1e-7) return false;
            return true;
        }

        static bool BoxesOverlap(double[] a, double[] b, double tolerance)
        {
            return a[0] <= b[3] + tolerance && a[3] + tolerance >= b[0] &&
                   a[1] <= b[4] + tolerance && a[4] + tolerance >= b[1] &&
                   a[2] <= b[5] + tolerance && a[5] + tolerance >= b[2];
        }

        static double[] ToDoubleArray(object value)
        {
            double[] values = value as double[];
            if (values != null) return values;
            object[] objects = value as object[];
            if (objects == null) return null;
            values = new double[objects.Length];
            for (int i = 0; i < objects.Length; i++) values[i] = Convert.ToDouble(objects[i], CultureInfo.InvariantCulture);
            return values;
        }

        static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }

        static void ReleaseCom(object value)
        {
            try { if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value); } catch { }
        }
    }
}
