using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SavoniusRotor
{
    // One design of the queue. The three option texts are the same ones the Build, Create mesh and Run analysis buttons send.
    class BatchDesign
    {
        public string Name, Build, Mesh, Solve, Status = "Waiting", Kind = "";
        public bool HasResults; // at least one analysis finished with the inputs of this design

        public static List<BatchDesign> Read(string text)
        {
            var list = new List<BatchDesign>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in text.Split('\n'))
            {
                if (line.Length == 0) continue;
                string[] p = line.Split('|');
                if (p.Length != 4) throw new Exception("The batch list is not valid.");
                string name = Uri.UnescapeDataString(p[0]);
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9_.+-]{0,79}$") || name.EndsWith(".", StringComparison.Ordinal)) throw new Exception("Not a valid design name: " + name);
                if (!names.Add(name)) throw new Exception("Two designs have the same name: " + name);
                list.Add(new BatchDesign { Name = name, Build = p[1], Mesh = p[2], Solve = p[3] });
            }
            if (list.Count == 0) throw new Exception("Add at least one design to the batch.");
            return list;
        }
    }

    // ---------- builds, meshes and analyses several designs one after another, then reports and emails ----------
    class BatchRunner
    {
        // Each returns a message when the step cannot start, otherwise null. StepEnded must be called when a started step ends.
        public Func<string, string, string> StartBuild;                                  // options, folder
        public Func<Dictionary<string, string>, string, string> StartMesh, StartSolve;   // options, folder
        public Action StopBuild = delegate { }, StopAnsys = delegate { };
        public Func<string, Action<string>, string> MakeReport;                          // batch folder, log; returns the report path
        public Action<string, string, string[]> SendMail;                                // subject, text, files; throws on failure
        public Action<string> OnLog = delegate { };
        public Action<string> OnState = delegate { };                                    // JSON for the page
        public int RetryPause = 60000;

        readonly object gate = new object();
        readonly AutoResetEvent ended = new AutoResetEvent(false);
        bool busy, waiting, lastSucceeded;
        volatile bool stop;
        volatile string lastError = "";
        string note = "";
        List<BatchDesign> designs = new List<BatchDesign>();
        Action<string> tsrFinished;
        public bool Busy { get { lock (gate) return busy; } }

        public void StepEnded(bool succeeded)
        {
            lock (gate) { if (!waiting) return; waiting = false; lastSucceeded = succeeded; }
            ended.Set();
        }

        // Log lines of the running step; the last error explains a failed design.
        public void StepLog(string line) { if (line.StartsWith("Error: ", StringComparison.Ordinal) && Busy) lastError = line.Substring(7); }

        public void StepResult(string json)
        {
            Action<string> f = tsrFinished;
            var m = System.Text.RegularExpressions.Regex.Match(json, "\"kind\": \"solve\", \"tsr\": ([0-9.eE+-]+)");
            if (f != null && m.Success) f(m.Groups[1].Value);
        }

        public string Start(string text, string root)
        {
            List<BatchDesign> list;
            try { list = BatchDesign.Read(text); } catch (Exception ex) { return ex.Message; }
            lock (gate)
            {
                if (busy) return "The batch is already running.";
                busy = true; stop = false; designs = list; note = "";
            }
            var thread = new Thread(delegate () { Run(root); });
            thread.IsBackground = true;
            thread.Start();
            return null;
        }

        public void Stop()
        {
            if (!Busy) return;
            stop = true;
            Log("Stopping the batch...");
            StopBuild(); StopAnsys();
        }

        void Log(string s) { OnLog(DateTime.Now.ToString("HH:mm:ss") + "  " + s); }

        static string Json(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < ' ') b.Append(' '); else b.Append(c);
            return b.Append('"').ToString();
        }

        void Report()
        {
            var items = new List<string>();
            foreach (BatchDesign d in designs) items.Add("{\"name\":" + Json(d.Name) + ",\"status\":" + Json(d.Status) + ",\"kind\":" + Json(d.Kind) + "}");
            OnState("{\"busy\":" + (Busy ? "true" : "false") + ",\"note\":" + Json(note) + ",\"items\":[" + String.Join(",", items) + "]}");
        }

        void Set(BatchDesign d, string status, string kind) { d.Status = status; d.Kind = kind; Report(); }

        // Starts one step and waits for its end. Throws with the reason when it fails.
        void Step(string what, Func<string> start, double hours, Action cancel)
        {
            if (stop) throw new OperationCanceledException();
            lastError = "";
            ended.Reset();
            lock (gate) waiting = true;
            string problem = start();
            if (problem != null) { lock (gate) waiting = false; throw new Exception(what + ": " + problem); }
            if (stop) cancel(); // Stop was pressed while the step was starting
            string limit = hours.ToString("0.#", CultureInfo.InvariantCulture) + " hours";
            if (!ended.WaitOne(TimeSpan.FromHours(hours)))
            {
                cancel();
                if (!ended.WaitOne(TimeSpan.FromMinutes(5))) throw new TimeoutException(what + " did not end within " + limit + " and could not be stopped.");
                if (stop) throw new OperationCanceledException();
                throw new Exception(what + " took longer than " + limit + " and was stopped.");
            }
            if (stop) throw new OperationCanceledException();
            if (!lastSucceeded) throw new Exception(what + ": " + (lastError.Length > 0 ? lastError : "failed. See the log."));
        }

        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

        void Run(string root)
        {
            SetThreadExecutionState(0x80000001); // keep the PC awake; the screen may turn off
            var clock = Stopwatch.StartNew();
            int failed = 0, done = 0;
            string fatal = null;
            try
            {
                Report();
                Directory.CreateDirectory(root);
                Log("Batch of " + designs.Count + " design(s) in " + root);
                foreach (BatchDesign d in designs)
                {
                    if (stop) break;
                    try { RunDesign(d, Path.Combine(root, d.Name)); done++; Set(d, "Finished", "good"); Log(d.Name + " finished."); }
                    catch (OperationCanceledException) { Set(d, "Stopped", "warn"); break; }
                    catch (Exception ex)
                    {
                        failed++;
                        Set(d, "Failed: " + ex.Message, "bad");
                        Log(d.Name + " failed. " + ex.Message);
                        if (ex is TimeoutException) { fatal = ex.Message; break; }
                        bool last = d == designs[designs.Count - 1];
                        Mail("Savonius batch: " + d.Name + " failed", d.Name + " failed.\r\n\r\nReason: " + ex.Message + "\r\n\r\n" + (last ? "It was the last design. The report follows." : "The batch continues with the next design."), new string[0]);
                    }
                }
                if (stop) { note = "Stopped. Press Start to continue from the last finished step."; Log(note); return; }
                FinishBatch(root, done, failed, fatal, clock.Elapsed);
            }
            catch (Exception ex) { note = "The batch ended with an error: " + ex.Message; Log(note); }
            finally
            {
                SetThreadExecutionState(0x80000000);
                lock (gate) busy = false;
                Report();
            }
        }

        void FinishBatch(string root, int done, int failed, string fatal, TimeSpan time)
        {
            string report = null;
            var names = new List<string>();
            foreach (BatchDesign d in designs) names.Add((d.HasResults ? "+" : "-") + d.Name);
            File.WriteAllLines(Path.Combine(root, "batch_designs.txt"), names); // the report covers this queue only and ignores older results of failed designs
            try { report = MakeReport(root, Log); } catch (Exception ex) { Log("The comparison report could not be made: " + ex.Message); }
            var text = new StringBuilder();
            text.AppendLine("The Savonius batch has ended: " + done + " finished, " + failed + " failed, " + (designs.Count - done - failed) + " not run.");
            text.AppendLine("Time: " + (int)time.TotalHours + " h " + time.Minutes + " min.");
            if (fatal != null) text.AppendLine("It ended early: " + fatal);
            text.AppendLine();
            foreach (BatchDesign d in designs) text.AppendLine(d.Name + ": " + d.Status);
            text.AppendLine().AppendLine(report == null ? "The comparison report could not be made. See the log in the app. The batch folder is:" : "The comparison is in the attached Batch_report.md. Full-size images stay on the PC in:");
            text.AppendLine(root);
            var files = new List<string>();
            if (report != null)
            {
                files.Add(report);
                files.AddRange(Directory.GetFiles(Path.GetDirectoryName(report), "Batch_*.png"));
                foreach (BatchDesign d in designs)
                {
                    string own = Path.Combine(root, d.Name, "Report", "SavoniusRotor_results.md");
                    if (d.Kind == "good" && File.Exists(own)) files.Add(own);
                }
            }
            string mail = Mail("Savonius batch ended: " + done + " finished, " + failed + " failed", text.ToString(), files.ToArray());
            note = done + " finished, " + failed + " failed." + (report == null ? " No comparison report." : " Report: " + report + ".") + " " + mail;
            Log(note);
        }

        string Mail(string subject, string body, string[] files)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { SendMail(subject, body, files); Log("Email sent: " + subject); return "Email sent."; }
                catch (InvalidOperationException ex) { Log("No email sent: " + ex.Message); return "No email sent: " + ex.Message; } // not set up
                catch (Exception ex)
                {
                    string why = ex.InnerException == null ? ex.Message : ex.Message + " " + ex.InnerException.Message;
                    Log("The email could not be sent (try " + attempt + " of 3): " + why);
                    if (attempt == 3 || stop) return "The email could not be sent: " + why;
                    Thread.Sleep(RetryPause);
                }
            }
        }

        void RunDesign(BatchDesign d, string folder)
        {
            Directory.CreateDirectory(folder);
            var steps = new BatchSteps(Path.Combine(folder, "batch_steps.txt"));
            Log("---- " + d.Name + " ----");

            string build = d.Build;
            if (steps.Has("build", build) && File.Exists(Path.Combine(folder, "SavoniusRotor.CFD.x_t"))) Log("SolidWorks model already finished.");
            else
            {
                Set(d, "Building in SolidWorks", "run");
                Step("SolidWorks build", () => StartBuild(build, folder), 1.5, StopBuild);
                steps.Add("build", build);
            }

            string mesh = build + "|" + d.Mesh;
            if (steps.Has("mesh", mesh) && File.Exists(Path.Combine(folder, "SavoniusRotor.msh.h5"))) Log("Mesh already finished.");
            else
            {
                Set(d, "Meshing", "run");
                Step("Mesh", () => StartMesh(Host.Parse(d.Mesh), folder), 3, StopAnsys);
                steps.Add("mesh", mesh);
            }

            Dictionary<string, string> solve = Host.Parse(d.Solve);
            string[] all = solve["tsr"].Split(',');
            solve.Remove("tsr");
            var parts = new List<string>();
            foreach (KeyValuePair<string, string> kv in solve) parts.Add(kv.Key + "=" + kv.Value);
            string run = mesh + "|" + String.Join("&", parts);
            var left = new List<string>();
            foreach (string t in all) if (!steps.Has("tsr" + Number(t), run) || !File.Exists(Path.Combine(folder, "SavoniusRotor_TSR" + Number(t) + ".json"))) left.Add(t);
            d.HasResults = left.Count < all.Length;
            if (left.Count == 0) { Log("Analysis already finished."); return; }
            Set(d, "Analysing, " + left.Count + " tip speed ratio(s) left", "run");
            solve["tsr"] = String.Join(",", left);
            int remaining = left.Count;
            tsrFinished = t =>
            {
                steps.Add("tsr" + Number(t), run);
                d.HasResults = true;
                if (--remaining > 0) Set(d, "Analysing, " + remaining + " tip speed ratio(s) left", "run");
            };
            double iterations = Host.Num(solve, "iterations");
            try { Step("Analysis", () => StartSolve(solve, folder), 1 + left.Count * iterations * 40 / 3600, StopAnsys); }
            finally { tsrFinished = null; }
        }

        static string Number(string t) { return Double.Parse(t, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture); }
    }

    // Finished steps of one design, each with the inputs it was made from.
    class BatchSteps
    {
        readonly string path;
        readonly Dictionary<string, string> done = new Dictionary<string, string>();
        public BatchSteps(string file)
        {
            path = file;
            if (File.Exists(path)) foreach (string line in File.ReadAllLines(path)) { int i = line.IndexOf('\t'); if (i > 0) done[line.Substring(0, i)] = line.Substring(i + 1); }
        }
        public bool Has(string step, string inputs) { string v; return done.TryGetValue(step, out v) && v == inputs; }
        public void Add(string step, string inputs)
        {
            done[step] = inputs;
            var lines = new List<string>();
            foreach (KeyValuePair<string, string> kv in done) lines.Add(kv.Key + "\t" + kv.Value);
            File.WriteAllLines(path, lines);
        }
    }
}
