using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SavoniusRotor
{
    // ---------- remembers which parts were finished, so a failed or stopped build can continue ----------
    // One line per finished part: stage, volume in m3, and the inputs it was built from.
    class BuildProgress
    {
        readonly string path;
        readonly Dictionary<string, string[]> done = new Dictionary<string, string[]>();

        public static string FileFor(string basePath) { return basePath + ".build_progress.txt"; }

        public BuildProgress(string basePath)
        {
            path = FileFor(basePath);
            try
            {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] f = line.Split('\t');
                    if (f.Length == 3) done[f[0]] = f;
                }
            }
            catch (IOException) { }
        }

        // Volume of the finished part if it was built from the same inputs, otherwise null.
        public double? FinishedVolume(string stage, string inputs)
        {
            string[] f; double volume;
            return done.TryGetValue(stage, out f) && f[2] == inputs &&
                Double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out volume) ? volume : (double?)null;
        }

        public void Finish(string stage, string inputs, double volume)
        {
            done[stage] = new[] { stage, volume.ToString("R", CultureInfo.InvariantCulture), inputs };
            Write();
        }

        public void Forget(string stage) { if (done.Remove(stage)) Write(); }

        void Write()
        {
            var lines = new List<string>();
            foreach (string[] f in done.Values) lines.Add(String.Join("\t", f));
            try { File.WriteAllLines(path, lines); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ---------- where results are saved; remembered between sessions ----------
    class OutputFolder
    {
        static readonly string Setting = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SavoniusRotorBuilder", "output_folder.txt");
        public string Current { get; private set; }
        string parent; // new folders are created here

        public OutputFolder()
        {
            Current = parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SavoniusRotor");
            try
            {
                if (!File.Exists(Setting)) return;
                string[] saved = File.ReadAllLines(Setting);
                if (saved.Length > 1 && Directory.Exists(saved[0]) && Directory.Exists(saved[1])) { Current = saved[0]; parent = saved[1]; }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Select(string folder) { CheckWritable(folder); parent = folder; Use(folder); }

        public void Create(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new Exception("Type a name for the new folder.");
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.').Length == 0 || name.EndsWith(".")) throw new Exception("A folder name cannot contain \\ / : * ? \" < > | or end with a dot.");
            string folder = Path.Combine(parent, name);
            if (Directory.Exists(folder)) throw new Exception("The folder \"" + name + "\" already exists. Use Browse to select it.");
            Directory.CreateDirectory(folder);
            CheckWritable(folder);
            Use(folder);
        }

        void Use(string folder)
        {
            Current = folder;
            try { Directory.CreateDirectory(Path.GetDirectoryName(Setting)); File.WriteAllLines(Setting, new[] { Current, parent }); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        static void CheckWritable(string folder)
        {
            string probe = Path.Combine(folder, "write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
            try { File.WriteAllText(probe, ""); File.Delete(probe); }
            catch (Exception ex) { throw new Exception("Files cannot be saved in " + folder + ". (" + ex.Message + ")"); }
        }
    }
}
