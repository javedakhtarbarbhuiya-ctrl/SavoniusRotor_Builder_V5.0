using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace SavoniusRotor
{
    // ---------- runs ansys\mesh.py and ansys\solve.py in the background and passes its progress to the dashboard ----------
    class AnsysRunner
    {
        // Ansys works in a fixed folder without spaces; only the finished mesh goes to the chosen output folder.
        readonly string workDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SavoniusRotorBuilder", "AnsysWork");
        readonly object gate = new object();
        bool busy;
        public Action<string> OnLog = delegate { };
        public Action<bool, bool> OnState = delegate { };
        public Action<string> OnResult = delegate { }; // one JSON object

        public bool Busy { get { lock (gate) return busy; } }

        // Makes the next mesh prepare its geometry again.
        public void ForgetProgress() { File.Delete(Path.Combine(workDir, "prepared.txt")); }

        string CancelFlag { get { return Path.Combine(workDir, "cancel.flag"); } }

        // Returns a message when the run cannot start, otherwise null.
        public string StartMesh(Dictionary<string, string> options, string outputFolder)
        {
            string quality, wallText;
            if (!options.TryGetValue("quality", out quality) || Array.IndexOf(new[] { "coarse", "medium", "fine" }, quality) < 0) return "Choose a mesh quality.";
            double wall;
            if (!options.TryGetValue("t", out wallText) || !Double.TryParse(wallText, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out wall) || !(wall > 0)) return "Bucket thickness is not valid.";
            string source = Path.Combine(outputFolder, "SavoniusRotor.CFD.x_t");
            if (!File.Exists(source)) return "No CFD model found. First build with the scope \"Rotor + fluid and rotating zones\".";
            return Start("mesh.py", source, Quote(source) + " " + Quote(workDir) + " " + Quote(Path.Combine(outputFolder, "SavoniusRotor.msh.h5")) + " " +
                wall.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " " + quality);
        }

        // Returns a message when the run cannot start, otherwise null.
        public string StartSolve(Dictionary<string, string> options, string outputFolder)
        {
            string mesh = Path.Combine(outputFolder, "SavoniusRotor.msh.h5");
            if (!File.Exists(mesh)) return "No mesh found in the output folder. Create the mesh first.";
            var json = new StringBuilder("{");
            foreach (string key in new[] { "V", "D", "H", "plate", "total", "iterations", "tsr" })
            {
                string text;
                if (!options.TryGetValue(key, out text)) return "Missing value: " + key;
                string[] parts = key == "tsr" ? text.Split(',') : new[] { text };
                for (int i = 0; i < parts.Length; i++)
                {
                    double value;
                    if (!Double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) ||
                        !(value > 0) || Double.IsInfinity(value)) return "Not a valid value for " + key + ": " + parts[i];
                    parts[i] = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                }
                string list = String.Join(",", parts);
                json.Append(json.Length > 1 ? "," : "").Append("\"" + key + "\":").Append(key == "tsr" ? "[" + list + "]" : list);
            }
            json.Append(",").Append(Parameters(options));
            string optionsFile = Path.Combine(workDir, "solve_options.json");
            if (Busy) return "Ansys is already running.";
            try { Directory.CreateDirectory(workDir); File.WriteAllText(optionsFile, json.Append("}").ToString()); }
            catch (Exception ex) { return "Could not write the analysis settings: " + ex.Message; }
            return Start("solve.py", mesh, Quote(mesh) + " " + Quote(workDir) + " " + Quote(outputFolder) + " " + Quote(optionsFile));
        }

        // Figures and Markdown file from the finished analyses. Does not use Ansys.
        public string StartReport(Dictionary<string, string> options, string outputFolder)
        {
            if (Busy) return "Wait until the running Ansys job has finished.";
            string optionsFile = Path.Combine(workDir, "report_options.json");
            try { Directory.CreateDirectory(workDir); File.WriteAllText(optionsFile, "{" + Parameters(options) + "}"); }
            catch (Exception ex) { return "Could not write the report settings: " + ex.Message; }
            return Start("report.py", null, Quote(outputFolder) + " " + Quote(optionsFile));
        }

        // The dashboard inputs (sent as p.NAME=number) as a JSON member.
        static string Parameters(Dictionary<string, string> options)
        {
            var items = new List<string>();
            foreach (KeyValuePair<string, string> option in options)
            {
                double value;
                if (option.Key.StartsWith("p.", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(option.Key, @"^p\.\w+$") &&
                    Double.TryParse(option.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) &&
                    !Double.IsNaN(value) && !Double.IsInfinity(value))
                    items.Add("\"" + option.Key.Substring(2) + "\":" + value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }
            return "\"parameters\":{" + String.Join(",", items) + "}";
        }

        string Start(string scriptName, string source, string arguments)
        {
            string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ansys", scriptName);
            if (!File.Exists(script)) return "ansys\\" + scriptName + " is missing next to the program.";
            lock (gate)
            {
                if (busy) return "Ansys is already running.";
                busy = true;
            }
            OnState(true, false);
            if (source != null) OnLog("Using " + source + " from " + File.GetLastWriteTime(source).ToString("dd MMM HH:mm") + ".");
            var thread = new Thread(delegate () { Run(script, arguments, source != null); });
            thread.IsBackground = true;
            thread.Start();
            return null;
        }

        public void Cancel()
        {
            lock (gate) if (!busy) return;
            try { Directory.CreateDirectory(workDir); File.WriteAllText(CancelFlag, ""); } catch { }
        }

        // Programs of this Windows user that run from the Ansys install folder. Background services of other sessions are left alone.
        static List<Process> AnsysPrograms()
        {
            var found = new List<Process>();
            int session;
            using (Process self = Process.GetCurrentProcess()) session = self.SessionId;
            foreach (Process process in Process.GetProcesses())
            {
                bool keep = false;
                try { keep = process.SessionId == session && IsAnsysPath(process.MainModule.FileName); }
                catch (Exception) { } // protected system programs, or it has just ended
                if (keep) found.Add(process); else process.Dispose();
            }
            return found;
        }

        // Ansys starts some of its own programs by the short name of its folder (ANSYSI~1).
        internal static bool IsAnsysPath(string path)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(path, @"\\ANSYS( Inc|I~\d+)\\", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        // Titles of Ansys windows the user has open; closing them could lose unsaved work.
        public static List<string> OpenWindows()
        {
            var titles = new List<string>();
            foreach (Process process in AnsysPrograms())
                using (process)
                    try { if (process.MainWindowTitle.Length > 0) titles.Add(process.MainWindowTitle); } catch (InvalidOperationException) { }
            return titles;
        }

        // The Student licence allows one Ansys session, so everything else from Ansys is closed first.
        void CloseAnsys()
        {
            List<Process> programs = AnsysPrograms();
            if (programs.Count == 0) return;
            OnLog("Closing other Ansys programs (" + programs.Count + " processes) to free the licence...");
            foreach (Process process in programs) try { process.Kill(); } catch (Exception) { } // may have ended together with its parent
            int left = 0;
            foreach (Process process in programs)
                using (process)
                    try { if (!process.WaitForExit(10000)) left++; } catch (Exception) { left++; }
            if (left > 0) OnLog("Warning: " + left + " Ansys processes could not be closed. Close them in Task Manager if Fluent does not start.");
            Thread.Sleep(5000); // gives the licence time to be released
        }

        void Run(string script, string arguments, bool usesAnsys)
        {
            bool succeeded = false, reported = false;
            string lastError = "";
            try
            {
                Directory.CreateDirectory(workDir);
                if (usesAnsys) CloseAnsys();
                var start = new ProcessStartInfo("python", "-u " + Quote(script) + " " + arguments)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = workDir
                };
                start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                using (Process process = Process.Start(start))
                {
                    process.ErrorDataReceived += (s, e) => { if (!String.IsNullOrWhiteSpace(e.Data)) lastError = e.Data.Trim(); };
                    process.BeginErrorReadLine();
                    string line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        if (line.StartsWith("LOG ", StringComparison.Ordinal)) OnLog(line.Substring(4));
                        else if (line.StartsWith("ERROR ", StringComparison.Ordinal)) { reported = true; OnLog("Error: " + line.Substring(6)); }
                        else if (line.StartsWith("RESULT ", StringComparison.Ordinal)) { succeeded = true; OnResult(line.Substring(7)); }
                    }
                    process.WaitForExit();
                    succeeded &= process.ExitCode == 0;
                    if (!succeeded && !reported) OnLog("Error: the script stopped (code " + process.ExitCode + "). " + lastError);
                }
            }
            catch (System.ComponentModel.Win32Exception) { OnLog("Error: Python was not found. Install Python, then run: python -m pip install ansys-fluent-core"); }
            catch (Exception ex) { OnLog("Error: " + ex.Message); }
            finally
            {
                lock (gate) busy = false;
                OnState(false, succeeded);
            }
        }

        // Runs a short script that does not use Ansys and waits for it. Returns the "file" of its RESULT line.
        public static string RunReport(string scriptName, string folder, Action<string> log)
        {
            var start = new ProcessStartInfo("python", "-u " + Quote(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ansys", scriptName)) + " " + Quote(folder))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using (Process process = Process.Start(start))
            {
                string file = null, error = "", last = "";
                process.ErrorDataReceived += (s, e) => { if (!String.IsNullOrWhiteSpace(e.Data)) last = e.Data.Trim(); };
                process.BeginErrorReadLine();
                for (string line; (line = process.StandardOutput.ReadLine()) != null;)
                {
                    if (line.StartsWith("LOG ", StringComparison.Ordinal)) log(line.Substring(4));
                    else if (line.StartsWith("ERROR ", StringComparison.Ordinal)) error = line.Substring(6);
                    var m = System.Text.RegularExpressions.Regex.Match(line, @"^RESULT .*""file"": ""((?:[^""\\]|\\.)*)""");
                    if (m.Success) file = System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value);
                }
                process.WaitForExit();
                if (file == null) throw new Exception(error.Length > 0 ? error : "the report script stopped. " + last);
                return file;
            }
        }

        static string Quote(string path) { return "\"" + path + "\""; }
    }
}
