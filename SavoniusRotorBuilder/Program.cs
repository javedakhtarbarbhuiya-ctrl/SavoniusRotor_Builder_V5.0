using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace SavoniusRotor
{
    // ---------- what the user picks in the window ----------
    class Config
    {
        public int Buckets = 2;
        public double RotorDia = 500;      // mm
        public double OverlapRatio = 0.15; // e/d, negative = gap
        public double Height = 750;        // blade height = hub length, mm
        public double Twist = 90;          // degrees
        public double Wall = 3;            // bucket thickness, mm
        public double Bore = 20;           // shaft bore in hub, mm
        public double HubDia = 40;
        public double BottomDia = 550, BottomT = 8, BottomHole = 20;
        public double TopDia = 550, TopT = 5, TopHole = 20;
        public string BuildScope = "ROTOR_ONLY";
        public string ModelConfiguration = "SINGLE_PHASE_WATER";
        public double UpstreamClearance = 2500, DownstreamClearance = 7500;
        public double LeftClearance = 2250, RightClearance = 2250;
        public double BottomClearance = 1500, TopClearance = 1500;
        public double RotatingRadialClearance = 70, RotatingAxialClearance = 20;
        public double WaterDepth = 2000;
        public bool FluidGeometryBuilt;

        public double BucketDia { get { return RotorDia / (2 - OverlapRatio); } }
        public double Overlap { get { return OverlapRatio * BucketDia; } }
        public double HubUsed { get { return Math.Max(HubDia, Math.Max(Bore, Math.Max(BottomHole, TopHole)) + 4); } }
        // Radius inside the hub wall, clear of the bore and of both plate holes.
        public double RootRadius { get { return (Math.Max(Bore, Math.Max(BottomHole, TopHole)) + HubUsed) / 4; } }
        // Angle on a bucket arc (0 = outer tip, pi = inner end) where it reaches RootRadius; NaN if it never does.
        public double RootAngle(double arcRadius)
        {
            double cc = (BucketDia - Overlap) / 2;
            return Math.Acos((RootRadius * RootRadius - cc * cc - arcRadius * arcRadius) / (2 * cc * arcRadius));
        }
        // Buckets that would enter the bore or a plate hole start inside the hub wall instead. At zero overlap their inner
        // edges would otherwise all meet on the rotor axis, which SolidWorks cannot merge into one solid.
        public bool TrimsRoot
        {
            get { return Math.Max(Bore, Math.Max(BottomHole, TopHole)) / 2 > RootClearance + 1e-9 && !Double.IsNaN(RootAngle(BucketDia / 2)) && !Double.IsNaN(RootAngle(BucketDia / 2 - Wall)); }
        }
        // bore is cut again after the buckets only when they cross it and could not be started in the hub wall
        public bool NeedsBoreCut { get { return BucketsCrossBore && !TrimsRoot; } }
        public bool BucketsCrossBore { get { return Bore / 2 > RootClearance + 1e-9; } }
        // distance from the axis to the nearest bucket material
        double RootClearance { get { return Overlap < 0 ? -Overlap / 2 : Math.Max(0, Overlap / 2 - Wall); } }

        // Inputs that shape each saved part. Raise GeometryVersion when the way the geometry is built changes.
        const int GeometryVersion = 1;
        static string Key(params double[] values)
        {
            return GeometryVersion + ";" + String.Join(";", Array.ConvertAll(values, v => v.ToString("R", CultureInfo.InvariantCulture)));
        }
        public string RotorKey { get { return Key(Buckets, RotorDia, OverlapRatio, Height, Twist, Wall, Bore, HubDia, BottomDia, BottomT, BottomHole, TopDia, TopT, TopHole); } }
        public string CfdKey
        {
            get
            {
                return RotorKey + "|" + BuildScope + "|" + Key(UpstreamClearance, DownstreamClearance, LeftClearance, RightClearance, BottomClearance, TopClearance) +
                    (BuildScope == "FULL_CFD_DOMAIN" ? "|" + Key(RotatingRadialClearance, RotatingAxialClearance) : "");
            }
        }

        public string Validate()
        {
            double[] dimensions = { RotorDia, OverlapRatio, Height, Twist, Wall, Bore, HubDia, BottomDia, BottomT,
                BottomHole, TopDia, TopT, TopHole, UpstreamClearance, DownstreamClearance, LeftClearance,
                RightClearance, BottomClearance, TopClearance, RotatingRadialClearance,
                RotatingAxialClearance, WaterDepth };
            foreach (double value in dimensions)
                if (Double.IsNaN(value) || Double.IsInfinity(value)) return "Every dimension must be a finite number.";
            if (Buckets < 2 || Buckets > 4) return "Buckets must be 2 to 4.";
            if (OverlapRatio < -0.5 || OverlapRatio >= 0.6) return "Overlap e/d must be from -0.5 to 0.6.";
            if (RotorDia <= 0 || Height <= 0 || Wall <= 0 || Bore <= 0) return "Diameter, height, wall and bore must be above 0.";
            if (Twist < 0 || Twist > 90) return "Twist must be 0 to 90 degrees.";
            if (Wall >= BucketDia / 4) return "Bucket wall is too thick for this bucket diameter.";
            if (BottomDia < RotorDia || TopDia < RotorDia) return "Plate diameters must be at least the rotor diameter.";
            if (BottomT <= 0 || TopT <= 0) return "Plate thicknesses must be above 0.";
            if (BottomHole < 0 || TopHole < 0) return "Plate holes cannot be negative (0 = closed).";
            if (BottomHole >= BottomDia || TopHole >= TopDia) return "Each open plate hole must be smaller than its plate diameter.";
            if (HubUsed >= RotorDia / 2) return "Hub is too large for the rotor diameter.";
            if (BuildScope != "ROTOR_ONLY" && BuildScope != "ROTOR_PLUS_FLUID" && BuildScope != "FULL_CFD_DOMAIN")
                return "Unknown build scope.";
            if (ModelConfiguration != "SINGLE_PHASE_WATER" && ModelConfiguration != "TWO_PHASE_WATER_AIR_VOF")
                return "Unknown fluid model configuration.";
            if (UpstreamClearance <= 0 || DownstreamClearance <= 0 || LeftClearance <= 0 || RightClearance <= 0 ||
                BottomClearance <= 0 || TopClearance <= 0 || RotatingRadialClearance <= 0 || RotatingAxialClearance <= 0)
                return "Fluid-domain clearances and rotating-zone margins must be positive.";
            if (RotatingRadialClearance >= Math.Min(Math.Min(UpstreamClearance, DownstreamClearance), Math.Min(LeftClearance, RightClearance)) ||
                RotatingAxialClearance >= Math.Min(BottomClearance, TopClearance))
                return "The rotating-zone clearance must fit inside all channel clearances.";
            if (ModelConfiguration == "TWO_PHASE_WATER_AIR_VOF" &&
                (WaterDepth <= 0 || WaterDepth >= BottomClearance + Height + BottomT + TopT + TopClearance))
                return "For VOF, the initial water depth must lie inside the channel height.";
            return null;
        }
    }


    // ---------- direct desktop bridge between the dashboard and SolidWorks ----------
    class Host
    {
        public readonly OutputFolder Folder = new OutputFolder();
        public volatile string BatchFolder; // set while a batch works in its own folder
        public string OutDir { get { return BatchFolder ?? Folder.Current; } }
        public Action<string> OnLog = delegate { };
        public Action<bool, bool> OnBuildState = delegate { };
        readonly object gate = new object();
        bool busy;
        volatile bool stopRequested;
        public bool Busy { get { lock (gate) return busy; } }

        // SolidWorks cannot be interrupted inside one operation, so the build stops before the next one.
        public void Stop()
        {
            if (!Busy || stopRequested) return;
            stopRequested = true;
            Add("Stopping after the current SolidWorks step...");
        }

        // Makes the next build start from the beginning. Saved models are not deleted.
        public void ForgetProgress() { File.Delete(BuildProgress.FileFor(Path.Combine(OutDir, "SavoniusRotor"))); }

        void Add(string s)
        {
            OnLog(s);
            try { Directory.CreateDirectory(OutDir); File.AppendAllText(Path.Combine(OutDir, "build_log.txt"), DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n"); } catch { }
        }

        internal static Dictionary<string, string> Parse(string body)
        {
            var d = new Dictionary<string, string>();
            foreach (string kv in body.Split('&'))
            {
                int i = kv.IndexOf('=');
                if (i > 0) d[kv.Substring(0, i)] = Uri.UnescapeDataString(kv.Substring(i + 1));
            }
            return d;
        }

        internal static double Num(Dictionary<string, string> d, string k)
        {
            string v; double x;
            if (!d.TryGetValue(k, out v) || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out x) ||
                Double.IsNaN(x) || Double.IsInfinity(x))
                throw new Exception("Missing or bad value: " + k);
            return x;
        }

        public string StartBuild(string body, bool floater)
        {
            Dictionary<string, string> d = Parse(body);
            Config c;
            FloaterLayout layout = null;
            try
            {
                double bucketCount = Num(d, "N");
                if (bucketCount != Math.Truncate(bucketCount) || bucketCount < Int32.MinValue || bucketCount > Int32.MaxValue)
                    return "Bucket count must be an integer.";
                c = new Config
                {
                    Buckets = (int)bucketCount, RotorDia = Num(d, "Dmm"), OverlapRatio = Num(d, "ov"), Height = Num(d, "H"),
                    Twist = Num(d, "tw"), Wall = Num(d, "t"), Bore = Num(d, "bore"), HubDia = Num(d, "hd"),
                    BottomDia = Num(d, "bd"), BottomT = Num(d, "bt"), BottomHole = Num(d, "bb"),
                    TopDia = Num(d, "td"), TopT = Num(d, "tt"), TopHole = Num(d, "tb"),
                    BuildScope = d.ContainsKey("scope") ? d["scope"] : "ROTOR_ONLY",
                    ModelConfiguration = d.ContainsKey("cfg") ? d["cfg"] : "SINGLE_PHASE_WATER",
                    UpstreamClearance = Num(d, "UP"), DownstreamClearance = Num(d, "DN"),
                    LeftClearance = Num(d, "SL"), RightClearance = Num(d, "SR"),
                    BottomClearance = Num(d, "BC"), TopClearance = Num(d, "TC"),
                    RotatingRadialClearance = Num(d, "RZC"), RotatingAxialClearance = Num(d, "RZA"),
                    WaterDepth = Num(d, "WD")
                };
                if (floater) layout = FloaterLayout.Read(d);
            }
            catch (Exception ex) { return ex.Message; }
            string err = c.Validate();
            if (err != null) return err;
            lock (gate)
            {
                if (busy) return "A build is already running.";
                busy = true;
                stopRequested = false;
            }
            bool reuse = !d.ContainsKey("reuse") || d["reuse"] != "0";
            OnBuildState(true, false);
            // SolidWorks automation needs a single-threaded apartment
            var t = new Thread(delegate ()
            {
                bool succeeded = false;
                try
                {
                    Directory.CreateDirectory(OutDir);
                    string basePath = Path.Combine(OutDir, "SavoniusRotor");
                    if (floater) new FloaterBuilder(c, layout, Add, () => stopRequested, reuse).Run(basePath);
                    else new Builder(c, Add, () => stopRequested, reuse).Run(basePath, true, true, true);
                    Add("Done. Files are in " + OutDir);
                    succeeded = true;
                }
                catch (OperationCanceledException) { Add("Stopped. Finished parts are kept, so Build continues from there."); }
                catch (Exception ex) { Add("Error: " + ex.Message); Add("Details: " + ex.GetType().Name + " at " + (ex.StackTrace ?? "").Split('\n')[0].Trim()); }
                finally
                {
                    lock (gate) busy = false;
                    OnBuildState(false, succeeded);
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return null;
        }
    }

    // ---------- dashboard window with an in-process WebView2 API bridge ----------
    class MainForm : Form
    {
        readonly Host host;
        readonly AnsysRunner ansys;
        readonly BatchRunner batch = new BatchRunner();
        readonly MailSettings mail = new MailSettings();
        readonly WebView2 dashboard = new WebView2();
        readonly string page;

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            try { Application.Run(new MainForm()); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Savonius Rotor Builder V5.0"); }
        }

        MainForm()
        {
            page = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dashboard.html");
            if (!File.Exists(page)) throw new Exception("Dashboard.html not found next to the program.");
            host = new Host();
            host.OnLog = s => RunOnUiThread(() => RunScript("window.savoniusHostLog&&window.savoniusHostLog(" + JsString(s) + ")"));
            host.OnBuildState = (busy, succeeded) => RunOnUiThread(() =>
                RunScript("window.savoniusHostState&&window.savoniusHostState(" + (busy ? "true" : "false") + "," + (succeeded ? "true" : "false") + ")"));

            ansys = new AnsysRunner();
            ansys.OnLog = s => RunOnUiThread(() => RunScript("window.savoniusMeshLog&&window.savoniusMeshLog(" + JsString(s) + ")"));
            ansys.OnResult = s => RunOnUiThread(() => RunScript("window.savoniusMeshResult&&window.savoniusMeshResult(" + JsString(s) + ")"));
            ansys.OnState = (busy, succeeded) => RunOnUiThread(() =>
                RunScript("window.savoniusMeshState&&window.savoniusMeshState(" + (busy ? "true" : "false") + "," + (succeeded ? "true" : "false") + ")"));
            batch.StartBuild = (options, folder) => { host.BatchFolder = folder; return host.StartBuild(options, false); };
            batch.StartMesh = (options, folder) => ansys.StartMesh(options, folder);
            batch.StartSolve = (options, folder) => ansys.StartSolve(options, folder);
            batch.StopBuild = host.Stop;
            batch.StopAnsys = ansys.Cancel;
            batch.MakeReport = (folder, log) => AnsysRunner.RunReport("batch_report.py", folder, log);
            batch.SendMail = mail.Send;
            host.OnLog += batch.StepLog;
            ansys.OnLog += batch.StepLog;
            ansys.OnResult += batch.StepResult;
            host.OnBuildState += (busy, succeeded) => { if (!busy) batch.StepEnded(succeeded); };
            ansys.OnState += (busy, succeeded) => { if (!busy) batch.StepEnded(succeeded); };
            batch.OnLog = s =>
            {
                RunOnUiThread(() => RunScript("window.savoniusBatchLog&&window.savoniusBatchLog(" + JsString(s) + ")"));
                try { Directory.CreateDirectory(BatchRoot); File.AppendAllText(Path.Combine(BatchRoot, "batch_log.txt"), DateTime.Now.ToString("yyyy-MM-dd ") + s + "\r\n"); } catch (Exception) { }
            };
            batch.OnState = s =>
            {
                if (!batch.Busy) host.BatchFolder = null;
                RunOnUiThread(() => RunScript("window.savoniusBatch&&window.savoniusBatch(" + JsString(s) + ")"));
            };
            FormClosing += (s, e) =>
            {
                if (batch.Busy && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, "A batch is running. Close the builder and stop the batch? Finished steps are kept.",
                    "Savonius Rotor Builder", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { e.Cancel = true; return; }
                batch.Stop();
                ansys.Cancel();
            }; // do not leave Fluent running without the dashboard

            Text = "Savonius Rotor Builder V5.0";
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(1250, 900);
            MinimumSize = new Size(820, 620);
            BackColor = Color.FromArgb(14, 21, 26); // same dark background as the dashboard, so it never flashes white
            dashboard.DefaultBackgroundColor = BackColor;
            dashboard.Dock = DockStyle.Fill;
            Controls.Add(dashboard);
            Shown += async delegate { await InitializeDashboard(); };
        }

        async System.Threading.Tasks.Task InitializeDashboard()
        {
            try
            {
                await dashboard.EnsureCoreWebView2Async();
                dashboard.CoreWebView2.WebMessageReceived += DashboardWebMessageReceived;
                dashboard.CoreWebView2.Navigate(new Uri(page).AbsoluteUri);
            }
            catch (Exception ex)
            {
                MessageBox.Show("The embedded dashboard could not start. Install the Microsoft Edge WebView2 Runtime and try again.\r\n\r\n" + ex.Message,
                    "Savonius Rotor Builder V5.0", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }

        void DashboardWebMessageReceived(object sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
        {
            Uri source;
            if (!Uri.TryCreate(e.Source, UriKind.Absolute, out source) || !source.IsFile ||
                !String.Equals(Path.GetFullPath(source.LocalPath), Path.GetFullPath(page), StringComparison.OrdinalIgnoreCase)) return;
            string message = e.TryGetWebMessageAsString();
            if (String.IsNullOrEmpty(message)) return;
            if (message == "batchget" || message == "batchmail" || message == "batchopen" || message == "batchstop" || message.StartsWith("batch\n", StringComparison.Ordinal))
            { BeginInvoke((Action)(() => HandleBatch(message))); return; }
            if (batch.Busy && message != "folder\nget" && message != "folder\nopen")
            {
                if (message == "meshcancel" || message == "buildstop") batch.Stop();
                else MessageBox.Show(this, "A batch is running. Stop it in the Batch tab first.", "Savonius Rotor Builder", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (message == "meshcancel") { ansys.Cancel(); return; }
            if (message == "buildstop") { host.Stop(); return; }
            if (message == "resetprogress" || message.StartsWith("folder\n", StringComparison.Ordinal)) { BeginInvoke((Action)(() => HandleFolder(message))); return; } // a dialog must not open inside a WebView2 event
            if (message.StartsWith("report\n", StringComparison.Ordinal))
            {
                string failure = ansys.StartReport(Host.Parse(message.Substring(7)), host.OutDir);
                if (failure != null) RunScript("window.savoniusMeshError&&window.savoniusMeshError(" + JsString(failure) + ")");
                return;
            }
            bool solve = message.StartsWith("solve\n", StringComparison.Ordinal);
            if (solve || message.StartsWith("mesh\n", StringComparison.Ordinal))
            {
                Dictionary<string, string> options = Host.Parse(message.Substring(message.IndexOf('\n') + 1));
                BeginInvoke((Action)delegate () // after this event, because a question may be shown
                {
                    string problem;
                    List<string> windows = ansys.Busy ? new List<string>() : AnsysRunner.OpenWindows();
                    if (windows.Count > 0 && MessageBox.Show(this, "These Ansys windows will be closed to free the licence. Unsaved work in them will be lost:\n\n" +
                        String.Join("\n", windows) + "\n\nClose them and continue?", "Savonius Rotor Builder", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                        problem = "Not started. Save your work in the open Ansys windows first.";
                    else problem = solve ? ansys.StartSolve(options, host.OutDir) : ansys.StartMesh(options, host.OutDir);
                    if (problem != null) RunScript("window.savoniusMeshError&&window.savoniusMeshError(" + JsString(problem) + ")");
                });
                return;
            }
            bool floater = message.StartsWith("floater\n", StringComparison.Ordinal);
            if (!floater && !message.StartsWith("build\n", StringComparison.Ordinal)) return;
            string error = host.StartBuild(message.Substring(message.IndexOf('\n') + 1), floater);
            if (error != null) RunScript("window.savoniusHostResult&&window.savoniusHostResult(" + JsString(error) + ")");
        }

        string BatchRoot { get { return Path.Combine(host.Folder.Current, "Batch"); } }

        void HandleBatch(string message)
        {
            string problem = null;
            if (message == "batchstop") batch.Stop();
            else if (message == "batchmail") using (var form = new MailForm(mail)) form.ShowDialog(this);
            else if (message == "batchopen") { Directory.CreateDirectory(BatchRoot); System.Diagnostics.Process.Start("explorer.exe", "\"" + BatchRoot + "\""); }
            else if (message != "batchget")
            {
                List<string> windows = AnsysRunner.OpenWindows();
                if (host.Busy || ansys.Busy) problem = "Wait until the current run ends, or stop it first.";
                else if (!mail.Ready && MessageBox.Show(this, "Email is not set up, so no report will be sent. Start anyway?", "Savonius Rotor Builder", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    problem = "Not started. Press Email settings to set up the email.";
                else if (windows.Count > 0 && MessageBox.Show(this, "These Ansys windows will be closed to free the licence. Unsaved work in them will be lost:\n\n" + String.Join("\n", windows) + "\n\nClose them and continue?",
                    "Savonius Rotor Builder", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) problem = "Not started. Save your work in the open Ansys windows first.";
                else problem = batch.Start(message.Substring(6), BatchRoot);
            }
            if (problem != null) RunScript("window.savoniusBatchError&&window.savoniusBatchError(" + JsString(problem) + ")");
            RunScript("window.savoniusMail&&window.savoniusMail(" + JsString(mail.Ready ? "Reports go to " + mail.To + "." : "Email is not set up.") + ")");
        }

        // Output folder buttons and Reset progress. The page always gets the current folder back, plus a message if something failed.
        void HandleFolder(string message)
        {
            string note = "", command = message.StartsWith("folder\n", StringComparison.Ordinal) ? message.Substring(7) : message;
            bool failed = false;
            try
            {
                if (command != "get" && command != "open" && (host.Busy || ansys.Busy)) throw new Exception("Wait until the current run ends, or stop it first.");
                if (command == "resetprogress") { host.ForgetProgress(); ansys.ForgetProgress(); note = "Progress cleared. The next build starts from the beginning."; }
                else if (command == "open") { Directory.CreateDirectory(host.OutDir); System.Diagnostics.Process.Start("explorer.exe", "\"" + host.OutDir + "\""); }
                else if (command.StartsWith("new=", StringComparison.Ordinal)) { host.Folder.Create(command.Substring(4)); note = "Folder created and selected."; }
                else if (command == "browse")
                    using (var dialog = new FolderBrowserDialog { Description = "Choose where to save the models, reports and meshes", ShowNewFolderButton = true })
                    {
                        if (Directory.Exists(host.OutDir)) dialog.SelectedPath = host.OutDir;
                        if (dialog.ShowDialog(this) == DialogResult.OK) { host.Folder.Select(dialog.SelectedPath); note = "Folder selected."; }
                    }
            }
            catch (Exception ex) { note = ex.Message; failed = true; }
            RunScript("window.savoniusFolder&&window.savoniusFolder(" + JsString(host.OutDir) + "," + JsString(note) + "," + (failed ? "true" : "false") + ")");
        }

        void RunOnUiThread(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }

        void RunScript(string script)
        {
            if (dashboard.CoreWebView2 != null) dashboard.CoreWebView2.ExecuteScriptAsync(script);
        }

        static string JsString(string value)
        {
            var b = new StringBuilder("\"");
            foreach (char c in value ?? "")
            {
                switch (c)
                {
                    case '\\': b.Append("\\\\"); break;
                    case '"': b.Append("\\\""); break;
                    case '\r': b.Append("\\r"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (Char.IsControl(c)) b.Append("\\u" + ((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            return b.Append('"').ToString();
        }
    }

    // ---------- builds the model through the SolidWorks API ----------
    class Builder
    {
        const double MM = 0.001; // the API works in metres
        readonly Config c;
        readonly Action<string> log;
        SldWorks swApp;
        ModelDoc2 doc;
        Feature axisPlane;
        readonly CFDNamingManager naming = new CFDNamingManager();
        readonly GeometryValidationService validation;
        int sectionPlaneIndex;
        string namingScope = "ROTOR_DOCUMENT";
        ModelDoc2 rotorDocument;

        readonly Func<bool> stopRequested;
        readonly bool reuse;

        public Builder(Config cfg, Action<string> logger, Func<bool> stopCheck, bool reuseFinishedParts)
        {
            c = cfg; log = logger; stopRequested = stopCheck; reuse = reuseFinishedParts;
            validation = new GeometryValidationService(logger);
        }

        void StopIfRequested() { if (stopRequested()) throw new OperationCanceledException("The build was stopped."); }

        // Reopens a part that an earlier build finished with the same inputs. Returns null if it has to be built again.
        ModelDoc2 OpenFinished(BuildProgress progress, string stage, string inputs, string path)
        {
            double? volume = reuse ? progress.FinishedVolume(stage, inputs) : null;
            if (volume == null || !File.Exists(path)) return null;
            int errors = 0, warnings = 0;
            ModelDoc2 opened = swApp.OpenDoc6(path, (int)swDocumentTypes_e.swDocPART, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings) as ModelDoc2;
            if (opened == null) { log("Could not reopen " + Path.GetFileName(path) + " (code " + errors + "), so it is built again."); return null; }
            doc = opened;
            double found = TotalVolume();
            if (Math.Abs(found - volume.Value) <= 1e-4 * volume.Value) return opened;
            log(Path.GetFileName(path) + " was changed since it was built, so it is built again.");
            doc = null;
            swApp.CloseDoc(opened.GetTitle());
            return null;
        }

        double TotalVolume()
        {
            double total = 0;
            foreach (Body2 body in GetSolidBodies()) total += GetBodyVolume(body);
            return total;
        }

        public void Run(string basePath, bool part, bool step, bool stl)
        {
            Type type = Type.GetTypeFromProgID("SldWorks.Application");
            if (type == null) throw new Exception("SolidWorks is not installed or not registered.");
            log("Connecting to SolidWorks...");
            swApp = (SldWorks)Activator.CreateInstance(type);
            swApp.Visible = true;
            try { validation.Report.SolidWorksVersion = swApp.RevisionNumber(); } catch { validation.Report.SolidWorksVersion = "API version unavailable"; }
            // A failed feature normally opens a modal "What's wrong" dialog, which freezes API calls.
            // Switch it off for the build so a failure comes back as an error message instead.
            bool prevShowErrors = swApp.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swShowErrorsEveryRebuild);
            swApp.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swShowErrorsEveryRebuild, false);
            try { RunInner(basePath, part, step, stl); }
            catch (Exception ex)
            {
                validation.Report.Add("build_status", "FAIL", true, ex.Message);
                try { validation.Write(basePath + ".geometry_validation.txt"); } catch { }
                throw;
            }
            finally { try { swApp.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swShowErrorsEveryRebuild, prevShowErrors); } catch { } }
        }

        void RunInner(string basePath, bool part, bool step, bool stl)
        {
            string swVersion = validation.Report.SolidWorksVersion;
            validation.Reset(c.BuildScope);
            validation.Report.SolidWorksVersion = swVersion;
            string partName = Path.GetFileName(basePath) + ".SLDPRT";
            try
            {
                swApp.CloseDoc(partName);
                swApp.CloseDoc(basePath + ".SLDPRT");
                swApp.CloseDoc(Path.GetFileName(basePath) + ".CFD.SLDPRT");
            }
            catch { }

            var progress = new BuildProgress(basePath);
            if (c.BuildScope != "ROTOR_ONLY" && OpenFinished(progress, "cfd", c.CfdKey, basePath + ".CFD.SLDPRT") != null)
            {
                log("Continuing from the finished CFD model. Only the checks and exports are left.");
                namingScope = "CFD_DOCUMENT";
                naming.AddWarning("This export continued from a saved CFD model, so the list of SolidWorks features is not repeated here.");
                foreach (Body2 body in GetSolidBodies()) naming.Add("BODY", body.Name, namingScope, "CLOSED_SOLID_BODY_BUILT", Guid.NewGuid().ToString("D"));
                c.FluidGeometryBuilt = true;
                RegisterFluidGeometry();
                FinishCfd(basePath, false, step, progress);
                return;
            }

            string tpl = swApp.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
            bool rotorReady = OpenFinished(progress, "rotor", c.RotorKey, basePath + ".SLDPRT") != null;
            if (rotorReady) log("Continuing from the finished rotor model.");
            else
            {
                progress.Forget("rotor");
                doc = swApp.NewDocument(tpl, 0, 0, 0) as ModelDoc2;
                if (doc == null) throw new Exception("No default part template. Set one in Options > Default Templates.");
                doc.Extension.SetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitSystem, 0,
                    (int)swUnitSystem_e.swUnitSystem_MMGS);
            }
            if (c.BuildScope != "ROTOR_ONLY") progress.Forget("cfd");
            axisPlane = PositiveYPlane();
            try
            {
                if (!rotorReady)
                {
                double bt = c.BottomT * MM, tt = c.TopT * MM, h = c.Height * MM;
                double yOffset = 0; // rotor part: Y = 0 is the bottom face; every plane offset is positive
                log("Bottom plate...");
                Disc(bt / 2 + yOffset, c.BottomDia * MM, bt, "BOTTOM_PLATE_EXTRUDE", c.BottomHole * MM);
                log("Mounting hub...");
                Disc(bt + h / 2 + yOffset, c.HubUsed * MM, h, "ROTOR_HUB_EXTRUDE", c.Bore * MM);
                for (int k = 0; k < c.Buckets; k++) { log("Twisted bucket " + (k + 1) + " of " + c.Buckets + "..."); TwistedBucket(k); }
                log("Top plate...");
                Disc(bt + h + tt / 2 + yOffset, c.TopDia * MM, tt, "TOP_PLATE_EXTRUDE", c.TopHole * MM);
                if (c.NeedsBoreCut) { log("Clearing the shaft bore..."); CutBore(bt + h / 2 + yOffset, c.Bore * MM, h); }
                }
                Body2 rotorBody = GetSingleSolidBody();
                rotorBody.Name = "TURBINE_ROTOR_BODY";
                naming.Add("COMPONENT", "TURBINE_ROTOR", "", "PART_DOCUMENT", Guid.NewGuid().ToString("D"));
                naming.Add("BODY", rotorBody.Name, "TURBINE_ROTOR", "SOLID_BODY_BUILT", Guid.NewGuid().ToString("D"));
                naming.AddWarning("ANSYS Named Selections and exchange-format name preservation require downstream verification.");
                if (c.BuildScope == "ROTOR_ONLY") RegisterRotorOnlyCfdScope();
                rotorDocument = doc;
                doc.ClearSelection2(true);
                HideSectionPlanes();
                doc.ShowNamedView2("*Isometric", 7);
                doc.ViewZoomtofit2();
                string[] rotorBodies = { "TURBINE_ROTOR_BODY" };
                string rotorReportPath = basePath + ".rotor.geometry_validation.txt";
                List<GeometryBodySnapshot> rotorSnapshot = ValidateAnalysisDocument("Rotor analysis geometry", rotorBodies, true,
                    rotorReportPath);
                validation.Write(rotorReportPath);
                naming.SetGeometryReport(validation.Report);
                if (part && !rotorReady)
                {
                    Save(basePath + ".SLDPRT");
                    progress.Finish("rotor", c.RotorKey, TotalVolume());
                }
                if (stl) Save(basePath + ".STL");
                if (c.BuildScope == "ROTOR_ONLY")
                {
                    ExportValidatedParasolid(basePath + ".x_t", rotorSnapshot, rotorReportPath);
                    if (step) Save(basePath + ".step");
                    validation.Write(basePath + ".geometry_validation.txt");
                    naming.SetGeometryReport(validation.Report);
                }
                else
                {
                    validation.Reset(c.BuildScope + " CFD analysis geometry");
                    validation.Report.SolidWorksVersion = swVersion;
                    BuildFluidGeometry(rotorBody, tpl);
                    c.FluidGeometryBuilt = true;
                    RegisterFluidGeometry();
                    FinishCfd(basePath, part, step, progress);
                }
            }
            finally { if (doc != null) doc.SketchManager.AddToDB = false; }
        }

        // Checks and exports the CFD part that is open in doc.
        void FinishCfd(string basePath, bool savePart, bool step, BuildProgress progress)
        {
                    string[] expected = c.BuildScope == "FULL_CFD_DOMAIN"
                        ? new[] { "TURBINE_ROTOR_BODY", "ROTATING_FLUID_BODY", "STATIONARY_FLUID_BODY" }
                        : new[] { "TURBINE_ROTOR_BODY", "WATER_DOMAIN_BODY" };
                    List<GeometryBodySnapshot> cfdSnapshot = ValidateAnalysisDocument("ANSYS CFD analysis geometry", expected, false,
                        basePath + ".cfd.geometry_validation.txt");
                    doc.ClearSelection2(true);
                    HideSectionPlanes();
                    doc.ShowNamedView2("*Isometric", 7);
                    doc.ViewZoomtofit2();
                    // Save the complete fluid-domain part before the neutral-file gate, so a
                    // Parasolid translation problem does not discard the generated CFD geometry.
                    naming.SetGeometryReport(validation.Report);
                    if (savePart)
                    {
                        Save(basePath + ".CFD.SLDPRT");
                        progress.Finish("cfd", c.CfdKey, TotalVolume());
                    }
                    ExportValidatedParasolid(basePath + ".CFD.x_t", cfdSnapshot, basePath + ".cfd.geometry_validation.txt");
                    if (step) Save(basePath + ".step");
                    validation.Write(basePath + ".cfd.geometry_validation.txt");
                    naming.SetGeometryReport(validation.Report);
        }

        List<GeometryBodySnapshot> ValidateAnalysisDocument(string label, string[] expectedNames, bool oneSolid, string reportPath)
        {
            bool rebuilt = doc.EditRebuild3();
            if (!rebuilt)
            {
                validation.Report.Add("model_rebuild", "FAIL", true, label + " failed the final SolidWorks rebuild.");
                validation.Write(reportPath);
                throw new Exception(label + " failed the final SolidWorks rebuild.");
            }
            validation.Report.Add("model_rebuild", "PASS", true, label + " rebuilt successfully.");
            List<GeometryBodySnapshot> bodies = validation.ValidateDocument(doc, label, expectedNames, oneSolid);
            if (!validation.Report.ReadyForExport)
            {
                validation.Write(reportPath);
                log("Pre-export quality gate: BLOCKED. Critical geometry checks failed; no ANSYS exchange file was exported.");
                throw new Exception("Geometry validation blocked export. Review the geometry validation report and build log.");
            }
            log("Pre-export quality gate: " + validation.Report.FinalStatus + ". Critical geometry checks passed.");
            return bodies;
        }

        void ExportValidatedParasolid(string path, List<GeometryBodySnapshot> sourceBodies, string reportPath)
        {
            if (!validation.Report.ReadyForExport)
                throw new Exception("ANSYS export is blocked because a critical geometry check failed.");
            naming.SetGeometryReport(validation.Report);
            string stagePath = Path.Combine(Path.GetDirectoryName(path),
                Path.GetFileNameWithoutExtension(path) + ".validation-stage-" + Guid.NewGuid().ToString("N") + ".x_t");
            string stageManifest = stagePath + ".manifest.json";
            Save(stagePath);
            validation.ValidateExportRoundTrip(doc, stagePath, sourceBodies, swApp);
            if (!validation.Report.ReadyForExport || !validation.Report.ExportReimportPassed)
            {
                validation.Write(reportPath);
                naming.SetGeometryReport(validation.Report);
                string diagnostic = "";
                for (int i = validation.Report.Checks.Count - 1; i >= 0; i--)
                    if (validation.Report.Checks[i].Name == "export_volume_comparison")
                    { diagnostic = " " + validation.Report.Checks[i].Detail; break; }
                throw new Exception("Parasolid re-import validation failed. The export is not marked ready for ANSYS." + diagnostic + " Staged file retained: " + stagePath);
            }
            validation.Report.ExportFile = path;
            if (File.Exists(path)) File.Replace(stagePath, path, null);
            else File.Move(stagePath, path);
            string finalManifest = path + ".manifest.json";
            if (File.Exists(finalManifest)) File.Delete(finalManifest);
            if (File.Exists(stageManifest)) File.Move(stageManifest, finalManifest);
            validation.Write(reportPath);
            naming.SetGeometryReport(validation.Report);
            naming.WriteManifest(finalManifest, path, c);
            log("Parasolid export re-import check passed: " + path);
        }

        Body2 GetSingleSolidBody()
        {
            object[] bodies = (object[])((PartDoc)doc).GetBodies2((int)swBodyType_e.swSolidBody, false);
            if (bodies == null || bodies.Length != 1)
                throw new Exception("Rotor validation failed: expected one connected solid body, found " + (bodies == null ? 0 : bodies.Length) + ".");
            return (Body2)bodies[0];
        }

        Body2[] GetSolidBodies()
        {
            object[] raw = (object[])((PartDoc)doc).GetBodies2((int)swBodyType_e.swSolidBody, false);
            if (raw == null) return new Body2[0];
            var bodies = new Body2[raw.Length];
            for (int i = 0; i < raw.Length; i++) bodies[i] = (Body2)raw[i];
            return bodies;
        }

        HashSet<string> BodyNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Body2 body in GetSolidBodies()) names.Add(body.Name ?? "");
            return names;
        }

        Body2 FindNewBody(HashSet<string> before, string description)
        {
            Body2 found = null;
            foreach (Body2 body in GetSolidBodies())
            {
                if (before.Contains(body.Name ?? "")) continue;
                if (found != null) throw new Exception("Could not identify the new " + description + " body unambiguously.");
                found = body;
            }
            if (found == null) throw new Exception("SolidWorks did not create the " + description + " solid body.");
            return found;
        }

        // Body2 handles go stale after later features are added, so bodies are looked up by name each time.
        Body2 FindBody(string name)
        {
            foreach (Body2 body in GetSolidBodies())
                if (String.Equals(body.Name, name, StringComparison.OrdinalIgnoreCase)) return body;
            throw new Exception("Could not find solid body " + name + ".");
        }

        Body2 CopyBody(string sourceName, string featureName, string bodyName)
        {
            Body2 source = FindBody(sourceName);
            HashSet<string> before = BodyNames();
            Body2 temporary = (Body2)source.Copy();
            Feature imported = (Feature)((PartDoc)doc).CreateFeatureFromBody3(temporary, false,
                (int)swCreateFeatureBodyOpts_e.swCreateFeatureBodyCheck);
            if (imported == null) throw new Exception("Could not copy a body for the CFD subtraction: " + featureName);
            imported.Name = featureName;
            Body2 result = FindNewBody(before, featureName);
            result.Name = bodyName;
            naming.Add("FEATURE", imported.Name, namingScope, "BOOLEAN_TOOL_COPY", Guid.NewGuid().ToString("D"));
            return result;
        }

        Body2 CreateFluidBox(string featureName, string bodyName, double x0, double y0, double z0,
            double x1, double y1, double z1)
        {
            if (x1 <= x0 || y1 <= y0 || z1 <= z0) throw new Exception("Invalid channel envelope dimensions.");
            HashSet<string> before = BodyNames();
            OpenSketchAt((y0 + y1) * MM / 2.0);
            // On the SolidWorks Top Plane, sketch direction 1 is global +X and direction 2 is global -Z.
            object rectangle = doc.SketchManager.CreateCornerRectangle(x0 * MM, -z0 * MM, 0, x1 * MM, -z1 * MM, 0);
            if (rectangle == null) throw new Exception("Could not sketch the channel envelope.");
            string sketchName = CloseSketch(featureName + "_SKETCH", 1, 4);
            doc.ClearSelection2(true);
            if (!doc.Extension.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 0, null, 0))
                throw new Exception("Could not select " + sketchName + ".");
            Feature extrusion = doc.FeatureManager.FeatureExtrusion2(true, false, false,
                (int)swEndConditions_e.swEndCondMidPlane, 0, (y1 - y0) * MM, 0,
                false, false, false, false, 0, 0, false, false, false, false,
                false, true, true, 0, 0, false);
            if (extrusion == null) throw new Exception("Could not extrude " + featureName + ".");
            extrusion.Name = featureName;
            naming.Add("FEATURE", extrusion.Name, namingScope, "CAD_FEATURE", Guid.NewGuid().ToString("D"));
            RebuildAndCheck(extrusion, featureName);
            Body2 body = FindNewBody(before, featureName);
            body.Name = bodyName;
            return body;
        }

        Body2 CreateFluidCylinder(string featureName, string bodyName, double radius, double y0, double y1)
        {
            if (radius <= 0 || y1 <= y0) throw new Exception("Invalid rotating-zone envelope dimensions.");
            HashSet<string> before = BodyNames();
            OpenSketchAt((y0 + y1) * MM / 2.0);
            SketchSegment circle = doc.SketchManager.CreateCircleByRadius(0, 0, 0, radius * MM);
            if (circle == null) throw new Exception("Could not sketch the rotating-zone envelope.");
            string sketchName = CloseSketch(featureName + "_SKETCH", 1, 1);
            doc.ClearSelection2(true);
            if (!doc.Extension.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 0, null, 0))
                throw new Exception("Could not select " + sketchName + ".");
            Feature extrusion = doc.FeatureManager.FeatureExtrusion2(true, false, false,
                (int)swEndConditions_e.swEndCondMidPlane, 0, (y1 - y0) * MM, 0,
                false, false, false, false, 0, 0, false, false, false, false,
                false, true, true, 0, 0, false);
            if (extrusion == null) throw new Exception("Could not extrude " + featureName + ".");
            extrusion.Name = featureName;
            naming.Add("FEATURE", extrusion.Name, namingScope, "CAD_FEATURE", Guid.NewGuid().ToString("D"));
            RebuildAndCheck(extrusion, featureName);
            Body2 body = FindNewBody(before, featureName);
            body.Name = bodyName;
            return body;
        }

        Body2 SubtractBody(string mainName, string toolName, string featureName, string resultBodyName)
        {
            log("Subtracting " + toolName + " from " + mainName + "...");
            Body2 main = FindBody(mainName);
            Body2 tool = FindBody(toolName);
            double[] expectedBox = (double[])main.GetBodyBox();
            double mainVolume = GetBodyVolume(main);
            // Do not reserve the output name on the input body. Combine features
            // replace that body and SolidWorks retains its historical name, which
            // can make the output name unavailable when assigned after the cut.
            Feature subtract = doc.FeatureManager.InsertCombineFeature(
                (int)swBodyOperationType_e.SWBODYCUT, main,
                new System.Runtime.InteropServices.DispatchWrapper[] { new System.Runtime.InteropServices.DispatchWrapper(tool) });
            if (subtract == null) throw new Exception("SolidWorks could not create the subtraction feature " + featureName + ".");
            subtract.Name = featureName;
            RebuildAndCheck(subtract, featureName);
            Body2 result = null;
            Body2 namedResult = null;
            foreach (Body2 body in GetSolidBodies())
            {
                if (!String.Equals(body.Name, resultBodyName, StringComparison.OrdinalIgnoreCase)) continue;
                if (namedResult != null) throw new Exception("More than one body is named " + resultBodyName + " after " + featureName + ".");
                namedResult = body;
            }
            double volumeTolerance = Math.Max(1e-15, Math.Abs(mainVolume) * 1e-9);
            if (namedResult != null && GetBodyVolume(namedResult) < mainVolume - volumeTolerance)
                result = namedResult;
            if (result == null)
            {
                foreach (Body2 body in GetSolidBodies())
                {
                    if (!BoxesMatch((double[])body.GetBodyBox(), expectedBox)) continue;
                    double volume = GetBodyVolume(body);
                    // The tool-copy has the same envelope bounds as the target, but retains
                    // its original volume. The Boolean result must be the reduced-volume body.
                    if (volume >= mainVolume - volumeTolerance) continue;
                    if (result != null)
                        throw new Exception("The subtraction result is still ambiguous for " + featureName + ": multiple bodies match the target bounds and have reduced volume.");
                    result = body;
                }
            }
            if (result == null)
                throw new Exception("Could not identify a reduced-volume subtraction result for " + featureName + " (target " + mainName + ", expected body " + resultBodyName + ").");
            SetBodyName(result, resultBodyName);
            naming.Add("FEATURE", subtract.Name, namingScope, "SOLID_BOOLEAN_SUBTRACTION", Guid.NewGuid().ToString("D"));
            naming.Add("BODY", result.Name, namingScope, "CLOSED_SOLID_BODY_BUILT", Guid.NewGuid().ToString("D"));
            return result;
        }

        static double GetBodyVolume(Body2 body)
        {
            object raw = body.GetMassProperties(1.0);
            double[] values = raw as double[];
            if (values == null)
            {
                object[] boxed = raw as object[];
                if (boxed != null)
                {
                    values = new double[boxed.Length];
                    for (int i = 0; i < boxed.Length; i++) values[i] = Convert.ToDouble(boxed[i], CultureInfo.InvariantCulture);
                }
            }
            if (values == null || values.Length < 4 || Double.IsNaN(values[3]) || Double.IsInfinity(values[3]) || values[3] <= 0)
                throw new Exception("SolidWorks did not return a valid volume for Boolean body identification.");
            return values[3];
        }

        static bool BoxesMatch(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length < 6 || b.Length < 6) return false;
            for (int i = 0; i < 6; i++) if (Math.Abs(a[i] - b[i]) > 0.0001) return false;
            return true;
        }

        void BuildFluidGeometry(Body2 sourceRotor, string template)
        {
            log("Creating CFD part and copying the rotor solid...");
            Body2 copiedRotor = (Body2)sourceRotor.Copy();
            // In the CFD part Y = 0 is the channel floor, so every plane offset stays positive.
            // Lift the rotor copy up by the bottom clearance.
            MathUtility mu = (MathUtility)swApp.GetMathUtility();
            MathTransform lift = (MathTransform)mu.CreateTransform(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, c.BottomClearance * MM, 0, 1, 0, 0, 0 });
            if (!copiedRotor.ApplyTransform(lift)) throw new Exception("Could not position the rotor inside the channel.");
            ModelDoc2 cfdDocument = swApp.NewDocument(template, 0, 0, 0) as ModelDoc2;
            if (cfdDocument == null) throw new Exception("Could not create the CFD part document.");
            doc = cfdDocument;
            doc.Extension.SetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitSystem, 0,
                (int)swUnitSystem_e.swUnitSystem_MMGS);
            namingScope = "CFD_DOCUMENT";
            axisPlane = PositiveYPlane();
            Feature rotorImport = (Feature)((PartDoc)doc).CreateFeatureFromBody3(copiedRotor, false,
                (int)swCreateFeatureBodyOpts_e.swCreateFeatureBodyCheck);
            if (rotorImport == null) throw new Exception("Could not import the rotor solid into the CFD part.");
            rotorImport.Name = "ROTOR_BODY_IMPORT";
            RebuildAndCheck(rotorImport, "ROTOR_BODY_IMPORT");
            Body2 rotor = GetSingleSolidBody();
            rotor.Name = "TURBINE_ROTOR_BODY";
            double[] rotorBox = (double[])rotor.GetBodyBox();
            naming.Add("FEATURE", rotorImport.Name, namingScope, "IMPORTED_ROTOR_GEOMETRY", Guid.NewGuid().ToString("D"));
            naming.Add("BODY", rotor.Name, "CFD_DOCUMENT/TURBINE_ROTOR", "SOLID_BODY_BUILT", Guid.NewGuid().ToString("D"));

            double rotorRadius = Math.Max(c.BottomDia, c.TopDia) / 2.0;
            double yBottom = c.BottomClearance;                       // rotor bottom face above the channel floor
            double yTop = yBottom + c.BottomT + c.Height + c.TopT;
            double x0 = -rotorRadius - c.UpstreamClearance, x1 = rotorRadius + c.DownstreamClearance;
            double z0 = -rotorRadius - c.RightClearance, z1 = rotorRadius + c.LeftClearance;
            double y0 = 0, y1 = yTop + c.TopClearance;
            CreateFluidBox("CHANNEL_ENVELOPE", "CHANNEL_ENVELOPE_BODY", x0, y0, z0, x1, y1, z1);
            double[] channelBox = (double[])FindBody("CHANNEL_ENVELOPE_BODY").GetBodyBox();
            // The manifest promises flow along +X, so stop if the channel was built on other axes.
            if (!BoxesMatch(channelBox, new double[] { x0 * MM, y0 * MM, z0 * MM, x1 * MM, y1 * MM, z1 * MM }))
                throw new Exception("The channel was not built on the planned axes (flow +X, up +Y). " + DescribeBodies(GetSolidBodies()));
            double[] rotatingBox = null;

            if (c.BuildScope == "ROTOR_PLUS_FLUID")
            {
                CopyBody("TURBINE_ROTOR_BODY", "ROTOR_CUTTER_COPY", "ROTOR_CUTTER_BODY");
                SubtractBody("CHANNEL_ENVELOPE_BODY", "ROTOR_CUTTER_BODY", "FLUID_VOLUME_SUBTRACTION", "WATER_DOMAIN_BODY");
            }
            else
            {
                double rz = rotorRadius + c.RotatingRadialClearance;
                double rz0 = yBottom - c.RotatingAxialClearance, rz1 = yTop + c.RotatingAxialClearance;
                CreateFluidCylinder("ROTATING_ZONE_ENVELOPE", "ROTATING_ZONE_ENVELOPE_BODY", rz, rz0, rz1);
                rotatingBox = (double[])FindBody("ROTATING_ZONE_ENVELOPE_BODY").GetBodyBox();
                CopyBody("ROTATING_ZONE_ENVELOPE_BODY", "STATIONARY_ZONE_CUTTER_COPY", "STATIONARY_ZONE_CUTTER_BODY");
                CopyBody("TURBINE_ROTOR_BODY", "ROTOR_CUTTER_COPY", "ROTOR_CUTTER_BODY");
                SubtractBody("ROTATING_ZONE_ENVELOPE_BODY", "ROTOR_CUTTER_BODY", "ROTOR_VOLUME_SUBTRACTION", "ROTATING_FLUID_BODY");
                SubtractBody("CHANNEL_ENVELOPE_BODY", "STATIONARY_ZONE_CUTTER_BODY", "STATIONARY_VOLUME_SUBTRACTION", "STATIONARY_FLUID_BODY");
            }

            var expected = c.BuildScope == "FULL_CFD_DOMAIN"
                ? new[] { "TURBINE_ROTOR_BODY", "ROTATING_FLUID_BODY", "STATIONARY_FLUID_BODY" }
                : new[] { "TURBINE_ROTOR_BODY", "WATER_DOMAIN_BODY" };
            Body2[] finalBodies = GetSolidBodies();
            if (finalBodies.Length != expected.Length)
                throw new Exception("CFD body validation failed: expected " + expected.Length + " final solid bodies, found " + finalBodies.Length + ". Bodies: " + DescribeBodies(finalBodies));
            // Reacquire Body2 handles for every rename. SolidWorks can invalidate the
            // collection returned by GetBodies2 after a body name change.
            AssignBodyNameByBox(rotorBox, "TURBINE_ROTOR_BODY");
            if (c.BuildScope == "ROTOR_PLUS_FLUID")
                AssignBodyNameByBox(channelBox, "WATER_DOMAIN_BODY");
            else
            {
                AssignBodyNameByBox(rotatingBox, "ROTATING_FLUID_BODY");
                AssignBodyNameByBox(channelBox, "STATIONARY_FLUID_BODY");
            }
            // Validate names against a fresh SolidWorks enumeration, never the
            // handles used while renaming.
            finalBodies = GetSolidBodies();
            log("CFD body inventory after naming: " + DescribeBodies(finalBodies));
            foreach (string name in expected)
            {
                bool found = false;
                foreach (Body2 body in finalBodies) if (String.Equals(body.Name, name, StringComparison.OrdinalIgnoreCase)) found = true;
                if (!found) throw new Exception("CFD body validation failed: missing " + name + ". Current bodies: " + DescribeBodies(finalBodies));
            }
            c.FluidGeometryBuilt = true;
            log("Built and checked CFD solid bodies: " + String.Join(", ", expected) + ".");
        }

        void AssignBodyNameByBox(double[] expectedBox, string name)
        {
            Body2 match = null;
            Body2[] bodies = GetSolidBodies();
            foreach (Body2 body in bodies)
            {
                if (!BoxesMatch((double[])body.GetBodyBox(), expectedBox)) continue;
                if (match != null) throw new Exception("CFD body identification is ambiguous for " + name + " (matching envelope bounds).");
                match = body;
            }
            if (match == null) throw new Exception("CFD body identification could not find the expected envelope for " + name + ".");
            SetBodyName(match, name);
        }

        void SetBodyName(Body2 body, string name)
        {
            if (String.Equals(body.Name, name, StringComparison.OrdinalIgnoreCase)) return;
            if (doc.FeatureManager.IsNameUsed((int)swNameType_e.swBodyName, name))
                throw new Exception("SolidWorks reports the body name '" + name + "' is already in use; current body is '" + (body.Name ?? "<unnamed>") + "'.");
            body.Name = name;
            doc.FeatureManager.UpdateFeatureTree();
            if (!String.Equals(body.Name, name, StringComparison.OrdinalIgnoreCase))
                throw new Exception("SolidWorks did not apply body name '" + name + "'; current body name is '" + (body.Name ?? "<unnamed>") + "'.");
        }

        static string DescribeBodies(Body2[] bodies)
        {
            if (bodies == null || bodies.Length == 0) return "<none>";
            var descriptions = new List<string>();
            foreach (Body2 body in bodies)
            {
                double[] box = (double[])body.GetBodyBox();
                string bounds = box == null || box.Length < 6
                    ? "bounds unavailable"
                    : String.Format(CultureInfo.InvariantCulture,
                        "bounds=[{0:G6},{1:G6},{2:G6}..{3:G6},{4:G6},{5:G6}] m",
                        box[0], box[1], box[2], box[3], box[4], box[5]);
                descriptions.Add("'" + (body.Name ?? "<unnamed>") + "' " + bounds);
            }
            return String.Join("; ", descriptions);
        }

        void RegisterFluidGeometry()
        {
            if (c.BuildScope == "ROTOR_PLUS_FLUID")
            {
                naming.Add("CFD_ZONE", "WATER_DOMAIN_BODY", "", "CLOSED_FLUID_SOLID_BUILT", Guid.NewGuid().ToString("D"));
            }
            else
            {
                naming.Add("CFD_ZONE", "ROTATING_FLUID_BODY", "", "CLOSED_FLUID_SOLID_BUILT", Guid.NewGuid().ToString("D"));
                naming.Add("CFD_ZONE", "STATIONARY_FLUID_BODY", "", "CLOSED_FLUID_SOLID_BUILT", Guid.NewGuid().ToString("D"));
                naming.Add("CFD_BOUNDARY", "ROTOR_INTERFACE_INNER", "", "MATCHING_INTERFACE_GEOMETRY_NEEDS_ANSYS_SELECTION", Guid.NewGuid().ToString("D"));
                naming.Add("CFD_BOUNDARY", "ROTOR_INTERFACE_OUTER", "", "MATCHING_INTERFACE_GEOMETRY_NEEDS_ANSYS_SELECTION", Guid.NewGuid().ToString("D"));
            }
            string[] boundaries = c.ModelConfiguration == "TWO_PHASE_WATER_AIR_VOF"
                ? new[] { "WATER_INLET", "AIR_INLET", "WATER_OUTLET", "AIR_OUTLET", "CHANNEL_BOTTOM",
                    "CHANNEL_SIDE_LEFT", "CHANNEL_SIDE_RIGHT", "WATER_AIR_INITIAL_INTERFACE", "ROTOR_WALLS" }
                : new[] { "WATER_INLET", "WATER_OUTLET", "WATER_TOP", "CHANNEL_BOTTOM",
                    "CHANNEL_SIDE_LEFT", "CHANNEL_SIDE_RIGHT", "ROTOR_WALLS" };
            foreach (string boundary in boundaries)
                naming.Add("CFD_BOUNDARY", boundary, "", boundary == "WATER_AIR_INITIAL_INTERFACE"
                    ? "VOF_INITIALIZATION_PLANE_NOT_WALL" : "FLUID_FACE_CANDIDATE_NEEDS_ANSYS_NAMED_SELECTION",
                    Guid.NewGuid().ToString("D"));
            naming.AddWarning("SolidWorks built the fluid volumes and zone interface geometry. Create and verify boundary and interface Named Selections in ANSYS; exchange-format name preservation is not certified.");
            if (c.ModelConfiguration == "TWO_PHASE_WATER_AIR_VOF")
                naming.AddWarning("The VOF initial water level is a Fluent region initialisation, not a CAD face. Inlet and outlet end faces are not split at the water level; partition or configure them in ANSYS.");
        }

        void RegisterRotorOnlyCfdScope()
        {
            naming.Add("CFD_ZONE", "WATER_DOMAIN_BODY", "", "NOT_MODELED", "");
            naming.Add("CFD_ZONE", "ROTATING_FLUID_BODY", "", "NOT_MODELED", "");
            naming.Add("CFD_ZONE", "STATIONARY_FLUID_BODY", "", "NOT_MODELED", "");
            string[] boundaries = c.ModelConfiguration == "TWO_PHASE_WATER_AIR_VOF"
                ? new[] { "WATER_INLET", "AIR_INLET", "WATER_OUTLET", "AIR_OUTLET", "CHANNEL_BOTTOM",
                    "CHANNEL_SIDE_LEFT", "CHANNEL_SIDE_RIGHT", "WATER_AIR_INITIAL_INTERFACE",
                    "ROTOR_INTERFACE_INNER", "ROTOR_INTERFACE_OUTER", "ROTOR_WALLS" }
                : new[] { "WATER_INLET", "WATER_OUTLET", "WATER_TOP", "CHANNEL_BOTTOM",
                    "CHANNEL_SIDE_LEFT", "CHANNEL_SIDE_RIGHT", "ROTOR_INTERFACE_INNER", "ROTOR_INTERFACE_OUTER", "ROTOR_WALLS" };
            foreach (string boundary in boundaries)
                naming.Add("CFD_BOUNDARY", boundary, "", "NOT_MODELED_OR_MAPPED", "");
            naming.AddWarning("Rotor-only export has no fluid-domain bodies or CFD boundary face mappings.");
        }

        // Top Plane sketch point (global X, -global Z) on a bucket arc; theta 0 = outer tip, pi = inner end.
        static double[] SectionPoint(double centre, double radius, double theta, double ux, double uz)
        {
            double along = centre + radius * Math.Cos(theta), across = radius * Math.Sin(theta);
            return new double[] { along * ux - across * uz, -(along * uz + across * ux) };
        }

        void TwistedBucket(int k)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(c.Twist / 15.0));
            string[] names = new string[steps + 1];
            double[][] pick = new double[steps + 1][];
            double cc = (c.BucketDia - c.Overlap) / 2 * MM;
            double ro = c.BucketDia / 2 * MM;
            double ri = ro - c.Wall * MM;
            double h = c.Height * MM;
            double rootOuter = c.TrimsRoot ? c.RootAngle(c.BucketDia / 2) : Math.PI;
            double rootInner = c.TrimsRoot ? c.RootAngle(c.BucketDia / 2 - c.Wall) : Math.PI;
            // Extend each blade slightly into the end plates. Coincident-only contact
            // between a loft and a plate can make SolidWorks reject the merge.
            double endOverlap = Math.Min(0.5, Math.Min(c.Wall * 0.1,
                Math.Min(c.BottomT, c.TopT) * 0.1)) * MM;

            for (int i = 0; i <= steps; i++)
            {
                double y = c.BottomT * MM - endOverlap + (h + 2 * endOverlap) * i / steps;
                double a = c.Twist * i / steps * Math.PI / 180 + 2 * Math.PI * k / c.Buckets;
                double ux = Math.Cos(a), uz = Math.Sin(a);
                double cx = cc * ux, cz = cc * uz;

                OpenSketchAt(y);
                // Top Plane sketch coordinates are (global X, -global Z).
                // Section corners: outer/inner arc at the tip, then outer/inner arc at the root.
                double[] ot = SectionPoint(cc, ro, 0, ux, uz), it = SectionPoint(cc, ri, 0, ux, uz);
                double[] rt = SectionPoint(cc, ro, rootOuter, ux, uz), ir = SectionPoint(cc, ri, rootInner, ux, uz);
                SketchSegment outer = doc.SketchManager.CreateArc(cx, -cz, 0, ot[0], ot[1], 0, rt[0], rt[1], 0, -1);
                SketchSegment inner = doc.SketchManager.CreateArc(cx, -cz, 0, it[0], it[1], 0, ir[0], ir[1], 0, -1);
                SketchSegment tip = doc.SketchManager.CreateLine(ot[0], ot[1], 0, it[0], it[1], 0);
                SketchSegment root = doc.SketchManager.CreateLine(rt[0], rt[1], 0, ir[0], ir[1], 0);
                if (outer == null || inner == null || tip == null || root == null)
                    throw new Exception("Could not draw a bucket section.");

                Merge(((SketchArc)outer).GetStartPoint2(), ((SketchLine)tip).GetStartPoint2());
                Merge(((SketchArc)inner).GetStartPoint2(), ((SketchLine)tip).GetEndPoint2());
                Merge(((SketchArc)outer).GetEndPoint2(), ((SketchLine)root).GetStartPoint2());
                Merge(((SketchArc)inner).GetEndPoint2(), ((SketchLine)root).GetEndPoint2());

                names[i] = CloseSketch("BLADE_" + (k + 1).ToString("00") + "_SECTION_" + (i + 1).ToString("00"), 1, 4);
                pick[i] = new double[] { cx + ro * ux, y, cz + ro * uz };
            }

            doc.ClearSelection2(true);
            for (int i = 0; i <= steps; i++)
            {
                bool append = i > 0;
                if (!doc.Extension.SelectByID2(names[i], "SKETCH", pick[i][0], pick[i][1], pick[i][2], append, 1, null, 0))
                    throw new Exception("Could not select " + names[i]);
            }
            int selectedProfiles = ((SelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(1);
            if (selectedProfiles != names.Length)
                throw new Exception("Bucket " + (k + 1) + " loft needs " + names.Length +
                    " section profiles, but SolidWorks selected " + selectedProfiles + ".");
            log("Lofting bucket " + (k + 1) + " through " + names.Length + " sections...");
            Feature loft = doc.FeatureManager.InsertProtrusionBlend2(false, true, false, 1, 0, 0, 1, 1,
                true, true, false, 0, 0, 0, true, true, true, 0);
            if (loft == null) throw new Exception("Bucket " + (k + 1) + " loft failed with " +
                selectedProfiles + " selected section profiles. Check the generated BLADE_" +
                (k + 1).ToString("00") + "_SECTION sketches for closed contours.");
            string bladeName = CFDNamingManager.GenerateName("BLADE", k + 1);
            loft.Name = bladeName + "_LOFT";
            naming.Add("FEATURE", loft.Name, namingScope, "CAD_FEATURE", Guid.NewGuid().ToString("D"));
            RebuildAndCheck(loft, loft.Name);
        }

        void Disc(double y, double dia, double thickness, string name, double hole)
        {
            OpenSketchAt(y);
            if (doc.SketchManager.CreateCircleByRadius(0, 0, 0, dia / 2) == null) throw new Exception(name + " outer circle could not be created.");
            if (hole > 0 && doc.SketchManager.CreateCircleByRadius(0, 0, 0, hole / 2) == null) throw new Exception(name + " bore circle could not be created.");
            string sk = CloseSketch(name + "_SKETCH", hole > 0 ? 2 : 1, hole > 0 ? 2 : 1);
            doc.ClearSelection2(true);
            doc.Extension.SelectByID2(sk, "SKETCH", 0, 0, 0, false, 0, null, 0);
            Feature f = doc.FeatureManager.FeatureExtrusion2(true, false, false,
                (int)swEndConditions_e.swEndCondMidPlane, 0, thickness, 0,
                false, false, false, false, 0, 0, false, false, false, false,
                true, true, true, 0, 0, false);
            if (f == null) throw new Exception(name + " extrusion failed.");
            f.Name = name;
            naming.Add("FEATURE", f.Name, namingScope, "CAD_FEATURE", Guid.NewGuid().ToString("D"));
            RebuildAndCheck(f, name);
        }

        void CutBore(double y, double dia, double length)
        {
            OpenSketchAt(y);
            if (doc.SketchManager.CreateCircleByRadius(0, 0, 0, dia / 2) == null) throw new Exception("Shaft bore circle could not be created.");
            string sk = CloseSketch("SHAFT_BORE_CUT_SKETCH", 1, 1);
            doc.ClearSelection2(true);
            doc.Extension.SelectByID2(sk, "SKETCH", 0, 0, 0, false, 0, null, 0);
            Feature f = doc.FeatureManager.FeatureCut3(true, false, false,
                (int)swEndConditions_e.swEndCondMidPlane, 0, length, 0,
                false, false, false, false, 0, 0, false, false, false, false,
                false, true, true, false, false, false, 0, 0, false);
            if (f == null) throw new Exception("Bore cut failed.");
            f.Name = "SHAFT_BORE_CUT";
            naming.Add("FEATURE", f.Name, namingScope, "CAD_FEATURE", Guid.NewGuid().ToString("D"));
            RebuildAndCheck(f, f.Name);
        }

        void OpenSketchAt(double y)
        {
            StopIfRequested();
            doc.ClearSelection2(true);
            if (axisPlane == null) throw new Exception("Could not find the SolidWorks Top Plane normal to global +Y.");
            axisPlane.Select2(false, 0);
            Feature createdPlane = (Feature)doc.FeatureManager.InsertRefPlane(8, y, 0, 0, 0, 0);
            Feature plane = (Feature)doc.FeatureByPositionReverse(0);
            if (plane == null || createdPlane == null) throw new Exception("Could not create a Y-offset sketch plane at " + y.ToString("G6", CultureInfo.InvariantCulture) + " m.");
            plane.Name = CFDNamingManager.GenerateName("SECTION_PLANE", ++sectionPlaneIndex);
            naming.Add("REFERENCE_GEOMETRY", plane.Name, namingScope, "Y_OFFSET_SECTION_SKETCH", Guid.NewGuid().ToString("D"));
            doc.ClearSelection2(true);
            plane.Select2(false, 0);
            doc.SketchManager.InsertSketch(true);
            doc.SketchManager.AddToDB = true;
        }

        string CloseSketch(string name, int expectedContours, int expectedSegments)
        {
            doc.SketchManager.AddToDB = false;
            doc.SketchManager.InsertSketch(true);
            Feature f = (Feature)doc.FeatureByPositionReverse(0);
            if (f == null) throw new Exception("SolidWorks did not create sketch " + name + ".");
            f.Name = name;
            if (!doc.EditRebuild3()) throw new Exception("SolidWorks rebuild failed after sketch " + name + ".");
            validation.ValidateFeature(f, name);
            validation.ValidateSketch(f, expectedContours, expectedSegments);
            naming.Add("FEATURE", f.Name, namingScope, "CAD_SKETCH", Guid.NewGuid().ToString("D"));
            return name;
        }

        void Merge(object a, object b)
        {
            doc.ClearSelection2(true);
            ((SketchPoint)a).Select4(false, null);
            ((SketchPoint)b).Select4(true, null);
            doc.SketchAddConstraints("sgMERGEPOINTS");
        }

        // The SolidWorks Top Plane is the XZ horizontal plane with its normal along global +Y.
        // This project intentionally keeps Y as the vertical / rotor axis.
        Feature PositiveYPlane()
        {
            Feature f = (Feature)doc.FirstFeature();
            while (f != null)
            {
                if (f.GetTypeName2() == "RefPlane" && String.Equals(f.Name, "Top Plane", StringComparison.OrdinalIgnoreCase)) return f;
                f = (Feature)f.GetNextFeature();
            }
            throw new Exception("Could not find the SolidWorks Top Plane. Use a standard Y-up part template with Top Plane normal to global +Y.");
        }

        // Hides the construction planes in the finished part. They stay in the feature tree because the sketches need them.
        void HideSectionPlanes()
        {
            doc.ClearSelection2(true);
            int count = 0;
            for (Feature f = (Feature)doc.FirstFeature(); f != null; f = (Feature)f.GetNextFeature())
                if (f.GetTypeName2() == "RefPlane" && (f.Name ?? "").StartsWith("SECTION_PLANE", StringComparison.OrdinalIgnoreCase)
                    && f.Select2(count > 0, 0)) count++;
            if (count > 0) doc.BlankRefGeom();
            doc.ClearSelection2(true);
            log("Hid " + count + " section plane(s).");
        }

        void RebuildAndCheck(Feature feature, string label)
        {
            StopIfRequested();
            if (feature == null) throw new Exception("SolidWorks did not create feature " + label + ".");
            if (!doc.EditRebuild3()) throw new Exception("SolidWorks rebuild failed after feature " + label + ".");
            validation.ValidateFeature(feature, label);
            validation.ValidateBasicSolids(doc, label);
            log("Rebuilt and checked " + label + ".");
        }

        void Save(string path)
        {
            StopIfRequested();
            // an older copy that is open in SolidWorks or read-only blocks the save, so clear it first
            try { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } }
            catch (Exception ex) { throw new Exception("Cannot replace " + path + ". Close it in SolidWorks and Explorer, then try again. (" + ex.Message + ")"); }
            int err = 0, warn = 0;
            bool ok = doc.Extension.SaveAs(path, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref err, ref warn);
            if (!ok || err != 0)
            {
                string why = (err & 2) != 0 ? "file is read-only" : (err & 8) != 0 ? "file is locked by another program" :
                    (err & 16) != 0 ? "this format is not available" : (err & 4) != 0 ? "name contains @" : "generic save error";
                throw new Exception("Could not save " + path + " (code " + err + ", " + why + "). Folder: " + Path.GetDirectoryName(path));
            }
            if (!File.Exists(path) || new FileInfo(path).Length < 128)
                throw new Exception("SolidWorks reported a successful save, but the file is missing or implausibly small: " + path);
            log("Saved " + path);
            string manifestPath = path + ".manifest.json";
            naming.WriteManifest(manifestPath, path, c);
            log("Saved naming manifest " + manifestPath);
        }
    }
}
