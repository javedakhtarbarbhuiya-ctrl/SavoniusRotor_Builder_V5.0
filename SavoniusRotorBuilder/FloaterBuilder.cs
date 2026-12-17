using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SavoniusRotor
{
    // ---------- sizes of the floating unit, worked out on the Floater tab (floater.js). Millimetres; Y = 0 is the underside of the base ring ----------
    class FloaterLayout
    {
        public double R, H, Edge, Tube, Wall, YFloat;                 // floater: radius, height, edge radius, centre tube outside radius, wall, underside
        public double RodDia, RodCircle, RodHole, HousingBottom, Top; // rods: diameter, circle radius, hole radius; housing underside; top of rods and housing
        public double RingOut, RingIn, Hub, Spoke, RingT, TopRing;    // rings: radii, spoke width, thickness, underside of the top ring
        public double RotorBottom, RotorTop, PlateRadius, Gap, RodGap, Shaft;
        public double WaterLevel, Depth, PumpRadius, GearRatio, Scale; // Scale: rotor diameter
        public int Rods, Generators;
        public bool Pump;

        public static FloaterLayout Read(Dictionary<string, string> d)
        {
            Func<string, double> n = k => Host.Num(d, "f." + k);
            var f = new FloaterLayout
            {
                R = n("R"), H = n("H"), Edge = n("r"), Tube = n("rt"), Wall = n("wall"), YFloat = n("yF"),
                RodDia = n("dr"), RodCircle = n("Rc"), RodHole = n("rh"), HousingBottom = n("hb"), Top = n("ht"),
                RingOut = n("ro"), RingIn = n("ri"), Hub = n("hub"), Spoke = n("wS"), RingT = n("tr"), TopRing = n("c0"),
                RotorBottom = n("rb"), RotorTop = n("rtop"), PlateRadius = n("plate"), Gap = n("gap"), RodGap = n("clr"), Shaft = n("shaft"),
                WaterLevel = n("water"), Depth = n("depth"), PumpRadius = n("rp"), GearRatio = n("ratio"), Scale = n("D"),
                Rods = (int)n("n"), Generators = (int)n("gen"), Pump = n("pump") > 0
            };
            if (f.Rods < 3 || f.Rods > 6 || f.Generators < 1 || f.Generators > 8) throw new Exception("The number of rods or generators is not valid.");
            if (!(f.RingIn > f.PlateRadius - f.RodDia * 2 && f.RotorTop > f.RotorBottom && f.TopRing > f.RotorTop && f.YFloat >= f.TopRing + f.RingT && f.Top > f.HousingBottom))
                throw new Exception("The floater sizes do not fit together. Check the Floater tab.");
            if (f.WaterLevel <= f.YFloat || f.WaterLevel >= f.YFloat + f.H) throw new Exception("The floater must float before it can be built.");
            if (f.Depth <= f.WaterLevel) throw new Exception("The unit does not fit in this water depth.");
            return f;
        }
    }

    // ---------- floating unit around the finished rotor, and the two water models (turbine only, with floater) ----------
    class FloaterBuilder
    {
        const double MM = 0.001;
        readonly Config c;
        readonly FloaterLayout f;
        readonly Action<string> log;
        readonly Func<bool> stopRequested;
        readonly bool reuse;
        SldWorks swApp;
        Modeler modeler;
        MathUtility math;
        ModelDoc2 unsaved; // new part that has no file yet

        public FloaterBuilder(Config config, FloaterLayout layout, Action<string> logger, Func<bool> stopCheck, bool reuseFinished)
        { c = config; f = layout; log = logger; stopRequested = stopCheck; reuse = reuseFinished; }

        void Step(string text) { if (stopRequested()) throw new OperationCanceledException("The build was stopped."); if (text != null) log(text); }

        public void Run(string basePath)
        {
            string rotorPath = basePath + ".SLDPRT";
            c.BuildScope = "ROTOR_ONLY";
            if (!reuse || new BuildProgress(basePath).FinishedVolume("rotor", c.RotorKey) == null || !File.Exists(rotorPath))
            {
                log("The rotor for these inputs is not built yet, so it is built first.");
                new Builder(c, log, stopRequested, reuse).Run(basePath, true, true, true);
            }
            Step("Connecting to SolidWorks...");
            Type type = Type.GetTypeFromProgID("SldWorks.Application");
            if (type == null) throw new Exception("SolidWorks is not installed or not registered.");
            swApp = (SldWorks)Activator.CreateInstance(type);
            swApp.Visible = true;
            modeler = (Modeler)swApp.GetModeler();
            math = (MathUtility)swApp.GetMathUtility();

            Step("Reading the finished rotor...");
            bool wasOpen = swApp.GetOpenDocumentByName(rotorPath) != null;
            int errors = 0, warnings = 0;
            var rotorDoc = swApp.OpenDoc6(rotorPath, (int)swDocumentTypes_e.swDocPART, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings) as ModelDoc2;
            if (rotorDoc == null) throw new Exception("Could not open " + rotorPath + " (code " + errors + ").");
            Body2 rotor;
            try
            {
                object[] bodies = (object[])((PartDoc)rotorDoc).GetBodies2((int)swBodyType_e.swSolidBody, false);
                if (bodies == null || bodies.Length != 1) throw new Exception("The rotor part must contain one solid body.");
                rotor = (Body2)((Body2)bodies[0]).Copy();
            }
            finally { if (!wasOpen) swApp.CloseDoc(rotorDoc.GetTitle()); }

            try
            {
                BuildUnit(basePath + ".FLOATING_UNIT", Moved(rotor, f.RotorBottom));
                BuildWater(basePath + ".TURBINE_ONLY", rotor, false);
                BuildWater(basePath + ".WITH_FLOATER", rotor, true);
            }
            catch
            {   // do not leave a half-built part open
                if (unsaved != null) try { swApp.CloseDoc(unsaved.GetTitle()); } catch { }
                throw;
            }
        }

        // ----- solids made in memory (positions in mm) -----
        Body2 Cylinder(double x, double y0, double z, double radius, double y1)
        {
            if (!(radius > 0 && y1 > y0)) throw new Exception("A cylinder of the floating unit has no size.");
            var body = modeler.CreateBodyFromCyl(new double[] { x * MM, y0 * MM, z * MM, 0, 1, 0, radius * MM, (y1 - y0) * MM }) as Body2;
            if (body == null) throw new Exception("SolidWorks could not create a cylinder.");
            return body;
        }

        // Box standing on y0; its length runs outwards from the axis at the given angle (from +X towards -Z).
        Body2 RadialBar(double r0, double r1, double width, double y0, double y1, double angle)
        {
            var body = modeler.CreateBodyFromBox3(new double[] { (r0 + r1) / 2 * MM, y0 * MM, 0, 0, 1, 0, width * MM, (r1 - r0) * MM, (y1 - y0) * MM }) as Body2;
            if (body == null) throw new Exception("SolidWorks could not create a bar.");
            double[] box = (double[])body.GetBodyBox();
            bool alongX = Math.Abs(box[3] - box[0] - (r1 - r0) * MM) < 1e-6;
            if (!alongX)
            {   // width and length were taken the other way round
                body = modeler.CreateBodyFromBox3(new double[] { (r0 + r1) / 2 * MM, y0 * MM, 0, 0, 1, 0, (r1 - r0) * MM, width * MM, (y1 - y0) * MM }) as Body2;
            }
            double s = Math.Sin(angle), k = Math.Cos(angle);
            return Placed(body, new double[] { k, 0, -s, 0, 1, 0, s, 0, k, 0, 0, 0, 1, 0, 0, 0 });
        }

        Body2 Placed(Body2 body, double[] matrix)
        {
            if (!body.ApplyTransform((MathTransform)math.CreateTransform(matrix))) throw new Exception("SolidWorks could not move a body.");
            return body;
        }

        Body2 Moved(Body2 body, double y) { return Placed((Body2)body.Copy(), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, y * MM, 0, 1, 0, 0, 0 }); }

        Body2 Combine(Body2 main, Body2 tool, swBodyOperationType_e operation, string what)
        {
            int error;
            object[] result = main.Operations2((int)operation, tool, out error) as object[];
            if (result == null || result.Length != 1)
                throw new Exception("SolidWorks could not combine the solids for the " + what + " (code " + error + ", " + (result == null ? 0 : result.Length) + " bodies).");
            return (Body2)result[0];
        }
        Body2 Join(Body2 main, Body2 tool, string what) { return Combine(main, tool, swBodyOperationType_e.SWBODYADD, what); }
        Body2 Cut(Body2 main, Body2 tool, string what) { return Combine(main, tool, swBodyOperationType_e.SWBODYCUT, what); }

        // Cylinder on the rotor axis with its top and bottom edges rounded.
        Body2 RoundedCylinder(double radius, double y0, double y1, double edge)
        {
            Body2 body = Cylinder(0, y0, 0, radius, y1);
            if (edge > 0.01 && body.AddConstantFillets(edge * MM, Array.ConvertAll((object[])body.GetEdges(), e => new System.Runtime.InteropServices.DispatchWrapper(e))) == null) throw new Exception("SolidWorks could not round the floater edges.");
            return body;
        }

        double[] RodAt(int i) { double t = (i + 0.5) * 2 * Math.PI / f.Rods; return new[] { f.RodCircle * Math.Cos(t), -f.RodCircle * Math.Sin(t) }; }

        // One ring with its hub and spokes. The hub is closed unless a hole is given.
        Body2 Ring(double y0, double hole)
        {
            double y1 = y0 + f.RingT;
            Body2 ring = Cut(Cylinder(0, y0, 0, f.RingOut, y1), Cylinder(0, y0 - 1, 0, f.RingIn, y1 + 1), "cage ring");
            Body2 middle = Cylinder(0, y0, 0, f.Hub, y1);
            for (int i = 0; i < f.Rods; i++) middle = Join(middle, RadialBar(f.Hub * 0.5, (f.RingIn + f.RingOut) / 2, f.Spoke, y0, y1, (i + 0.5) * 2 * Math.PI / f.Rods), "cage spokes");
            ring = Join(ring, middle, "cage ring");
            return hole > 0 ? Cut(ring, Cylinder(0, y0 - 1, 0, hole, y1 + 1), "cage bearing hole") : ring;
        }

        static double Volume(Body2 body)
        {
            double[] v = body.GetMassProperties(1.0) as double[];
            if (v == null || v.Length < 4 || !(v[3] > 0)) throw new Exception("SolidWorks did not return the volume of a body.");
            return v[3];
        }

        // ----- documents -----
        ModelDoc2 NewPart()
        {
            string template = swApp.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
            var doc = swApp.NewDocument(template, 0, 0, 0) as ModelDoc2;
            if (doc == null) throw new Exception("No default part template. Set one in Options > Default Templates.");
            doc.Extension.SetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitSystem, 0, (int)swUnitSystem_e.swUnitSystem_MMGS);
            return unsaved = doc;
        }

        void AddBody(ModelDoc2 doc, Body2 body, string name, int colour)
        {
            Step(null);
            double expected = Volume(body);
            var before = new HashSet<string>();
            foreach (Body2 b in Bodies(doc)) before.Add(b.Name);
            var feature = ((PartDoc)doc).CreateFeatureFromBody3(body, false, (int)swCreateFeatureBodyOpts_e.swCreateFeatureBodyCheck) as Feature;
            if (feature == null) throw new Exception("SolidWorks rejected the solid for " + name + ".");
            feature.Name = name + "_FEATURE";
            Body2 added = null;
            foreach (Body2 b in Bodies(doc)) if (!before.Contains(b.Name)) { if (added != null) throw new Exception(name + " became more than one body."); added = b; }
            if (added == null || Math.Abs(Volume(added) - expected) > 1e-6 * expected) throw new Exception(name + " changed while it was added to the part.");
            added.Name = name;
            if (colour >= 0) feature.SetMaterialPropertyValues2(new double[] { (colour >> 16 & 255) / 255.0, (colour >> 8 & 255) / 255.0, (colour & 255) / 255.0, 1, 1, 0.5, 0.3, 0, 0 },
                (int)swInConfigurationOpts_e.swAllConfiguration, null);
        }

        static Body2[] Bodies(ModelDoc2 doc)
        {
            object[] raw = ((PartDoc)doc).GetBodies2((int)swBodyType_e.swSolidBody, false) as object[];
            return raw == null ? new Body2[0] : Array.ConvertAll(raw, b => (Body2)b);
        }

        void CloseOld(string path) { if (swApp.GetOpenDocumentByName(path) != null) swApp.CloseDoc(path); }

        void Save(ModelDoc2 doc, string path)
        {
            Step(null);
            try { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } }
            catch (Exception ex) { throw new Exception("Cannot replace " + path + ". Close it in other programs, then try again. (" + ex.Message + ")"); }
            int errors = 0, warnings = 0;
            if (!doc.Extension.SaveAs(path, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref errors, ref warnings) || errors != 0 || !File.Exists(path))
                throw new Exception("Could not save " + path + " (code " + errors + ").");
            unsaved = null;
            log("Saved " + path);
        }

        // The whole floating unit, as separate solid bodies in one part. Gears, pump and the housing (which stands for the generators too) are simple blocks.
        void BuildUnit(string path, Body2 rotor)
        {
            Step("Building the floating unit...");
            CloseOld(path + ".SLDPRT");
            ModelDoc2 doc = NewPart();
            double shaft = f.Shaft / 2, clear = 0.2, gear = f.Scale / 16;
            AddBody(doc, rotor, "TURBINE_ROTOR", 0x3f8fe0);
            AddBody(doc, Cylinder(0, 0, 0, shaft, f.Top + 1.5 * gear + 10), "SHAFT", 0xb6c2ca);

            Step("Cage...");
            Body2 cage = Join(Ring(0, shaft + clear), Rod(0, 0, f.Top), "cage");
            for (int i = 1; i < f.Rods; i++) cage = Join(cage, Rod(i, 0, f.Top), "cage");
            cage = Join(cage, Ring(f.TopRing, shaft + clear), "cage");
            AddBody(doc, cage, "CAGE", 0x6f8391);

            Step("Floater...");
            double w = f.Wall, yt = f.YFloat + f.H;
            Body2 floater = RoundedCylinder(f.R, f.YFloat, yt, f.Edge);
            Body2 hollow = RoundedCylinder(f.R - w, f.YFloat + w, yt - w, f.Edge - w);
            hollow = Cut(hollow, Cylinder(0, f.YFloat, 0, f.Tube, yt), "floater");
            for (int i = 0; i < f.Rods; i++) hollow = Cut(hollow, Cylinder(RodAt(i)[0], f.YFloat, RodAt(i)[1], f.RodHole + w, yt), "floater");
            floater = Cut(floater, hollow, "floater");
            floater = Cut(floater, Cylinder(0, f.YFloat - 1, 0, f.Tube - w, yt + 1), "floater tube");
            for (int i = 0; i < f.Rods; i++) floater = Cut(floater, Cylinder(RodAt(i)[0], f.YFloat - 1, RodAt(i)[1], f.RodHole, yt + 1), "floater rod holes");
            AddBody(doc, floater, "FLOATER", 0xf2b632);

            Step("Housing and gears as simple blocks...");
            double housingR = f.RodCircle + f.RodDia, big = f.RodCircle * 0.82 / (1 + 1 / f.GearRatio), small = big / f.GearRatio;
            Body2 housing = Cut(Cylinder(0, f.HousingBottom, 0, housingR, f.Top), Cylinder(0, f.HousingBottom - 1, 0, shaft + clear, f.Top + 1), "housing");
            for (int i = 0; i < f.Rods; i++) housing = Cut(housing, Cylinder(RodAt(i)[0], f.HousingBottom - 1, RodAt(i)[1], f.RodDia / 2, f.Top + 1), "housing rod holes");
            AddBody(doc, housing, "HOUSING", 0x51626e);
            AddBody(doc, Cut(Cylinder(0, f.Top + gear / 2, 0, big, f.Top + 1.5 * gear), Cylinder(0, f.Top, 0, shaft, f.Top + 2 * gear), "main gear"), "MAIN_GEAR", 0xc9d3da);
            for (int i = 0; i < f.Generators; i++)
            {
                double t = 2 * Math.PI * i / f.Generators, x = (big + small) * Math.Cos(t), z = (big + small) * Math.Sin(t);
                AddBody(doc, Cylinder(x, f.Top + gear / 2, z, small, f.Top + 1.5 * gear), "PINION_" + (i + 1), 0xe0e7ec);
            }
            if (f.Pump) AddBody(doc, Cylinder(f.PumpRadius + 18, 0, 0, 18, 60), "PUMP", 0x3aa0b0);

            doc.ShowNamedView2("*Isometric", 7);
            doc.ViewZoomtofit2();
            Save(doc, path + ".SLDPRT");
            Save(doc, path + ".step");
        }

        Body2 Rod(int i, double y0, double y1) { double[] p = RodAt(i); return Cylinder(p[0], y0, p[1], f.RodDia / 2, y1); }

        // Water for Ansys. Both cases share the channel, the rotating zone and the water level, so only the floater, cage and shaft differ.
        // The water surface is the flat top of the channel. Y = 0 is the bed.
        void BuildWater(string path, Body2 rotorPart, bool withFloater)
        {
            Step(withFloater ? "Water model 2 of 2: with floater and cage..." : "Water model 1 of 2: turbine only...");
            CloseOld(path + ".SLDPRT");
            double up = f.Depth - f.WaterLevel;                                           // bed to the underside of the base ring
            double side = Math.Max(5 * f.Scale, 3 * f.R), x0 = -side, x1 = 15 * f.Scale + f.PlateRadius;
            double zone = f.PlateRadius + f.RodGap / 2, z0 = f.RotorBottom - f.Gap / 2, z1 = f.RotorTop + f.Gap / 2;
            Func<double, double> at = y => y + up;

            Body2 rotor = Moved(rotorPart, at(f.RotorBottom));
            double rotorVolume = Volume(rotor);
            if (withFloater) rotor = Join(rotor, Cylinder(0, at(z0), 0, f.Shaft / 2, at(z1)), "rotor and shaft");
            double solid = Volume(rotor);
            Body2 zoneSolid = Cylinder(0, at(z0), 0, zone, at(z1));
            double zoneVolume = Volume(zoneSolid);
            Body2 rotating = Cut((Body2)zoneSolid.Copy(), (Body2)rotor.Copy(), "rotating water");
            Check("rotating water", Volume(rotating), zoneVolume - solid);

            var channel = modeler.CreateBodyFromBox3(new double[] { (x0 + x1) / 2 * MM, 0, 0, 0, 1, 0, 2 * side * MM, (x1 - x0) * MM, f.Depth * MM }) as Body2;
            if (channel == null) throw new Exception("SolidWorks could not create the channel.");
            double[] box = (double[])channel.GetBodyBox();
            if (Math.Abs(box[3] - x1 * MM) > 1e-6)
                channel = modeler.CreateBodyFromBox3(new double[] { (x0 + x1) / 2 * MM, 0, 0, 0, 1, 0, (x1 - x0) * MM, 2 * side * MM, f.Depth * MM }) as Body2;
            box = (double[])channel.GetBodyBox();
            if (Math.Abs(box[0] - x0 * MM) > 1e-6 || Math.Abs(box[3] - x1 * MM) > 1e-6 || Math.Abs(box[1]) > 1e-6 || Math.Abs(box[4] - f.Depth * MM) > 1e-6)
                throw new Exception("The channel was not built on the planned axes (flow +X, up +Y).");
            double boxVolume = Volume(channel);
            Body2 still = Cut(channel, zoneSolid, "still water");
            Check("water around the rotor", Volume(still), boxVolume - zoneVolume);
            if (withFloater)
            {
                // The floater is solid here: the water trapped in its centre tube and rod holes is left out.
                Body2 wet = RoundedCylinder(f.R, at(f.YFloat), at(f.YFloat + f.H), f.Edge);
                for (int i = 0; i < f.Rods; i++) wet = Join(wet, Rod(i, at(0), at(f.YFloat + f.H / 2)), "floater and rods");
                wet = Join(wet, Ring(at(f.TopRing), 0), "floater and cage");
                wet = Join(wet, Ring(at(0), 0), "floater and cage");
                wet = Join(wet, Cylinder(0, at(z1), 0, f.Shaft / 2, at(f.YFloat + f.H / 2)), "shaft above the rotor");
                wet = Join(wet, Cylinder(0, at(f.RingT / 2), 0, f.Shaft / 2, at(z0)), "shaft below the rotor");
                double before = Volume(still), total = Volume(wet);
                still = Cut(still, wet, "water around the floater");
                double removed = before - Volume(still);
                if (!(removed > 0 && removed < total)) throw new Exception("The floater was not removed from the water correctly.");
                log("Floater, cage and shaft under water: " + (removed * 1e6).ToString("F0", CultureInfo.InvariantCulture) + " cm3.");
            }

            ModelDoc2 doc = NewPart();
            AddBody(doc, rotor, "TURBINE_ROTOR_BODY", 0x3f8fe0);
            AddBody(doc, rotating, "ROTATING_FLUID_BODY", -1);
            AddBody(doc, still, "STATIONARY_FLUID_BODY", -1);
            doc.ShowNamedView2("*Isometric", 7);
            doc.ViewZoomtofit2();

            var validation = new GeometryValidationService(log);
            validation.Reset(withFloater ? "WITH_FLOATER" : "TURBINE_ONLY");
            string[] names = { "TURBINE_ROTOR_BODY", "ROTATING_FLUID_BODY", "STATIONARY_FLUID_BODY" };
            string reportPath = path + ".geometry_validation.txt";
            List<GeometryBodySnapshot> snapshot = validation.ValidateDocument(doc, "Water model", names, false);
            if (!validation.Report.ReadyForExport) { validation.Write(reportPath); throw new Exception("The water model did not pass the geometry checks. See " + reportPath); }
            Save(doc, path + ".SLDPRT");
            string stage = path + ".checking.x_t";
            Save(doc, stage);
            validation.ValidateExportRoundTrip(doc, stage, snapshot, swApp);
            validation.Write(reportPath);
            if (!validation.Report.ReadyForExport || !validation.Report.ExportReimportPassed) throw new Exception("The exported water model differs from the original. See " + reportPath);
            if (File.Exists(path + ".x_t")) File.Delete(path + ".x_t");
            File.Move(stage, path + ".x_t");
            log("Ready for Ansys: " + path + ".x_t");
        }

        static void Check(string what, double found, double expected)
        {
            if (Math.Abs(found - expected) > 1e-5 * expected)
                throw new Exception(String.Format(CultureInfo.InvariantCulture, "The volume of the {0} is {1:G8} m3 but should be {2:G8} m3.", what, found, expected));
        }
    }
}
