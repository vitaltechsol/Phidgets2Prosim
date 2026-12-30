using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The second half of an update, in a process of its own (a copy of the app in the update's work folder, see
    /// <see cref="Updater.StartInstaller"/>): waits for the app to close, copies the new files over it and starts it again.
    /// The user's files are never replaced, and when a file can't be, everything already replaced is put back.
    /// Only uses .NET itself: the Phidgets and ProSim libraries are not next to this copy.
    /// </summary>
    internal static class UpdateInstaller
    {
        private const string InstallArg = "--install-update";
        internal const string UpdatedArg = "--updated";

        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(90);   // (closing the devices can take 20 s and more)

        internal static string Arguments(int processId, string work, string target, string startIn)
            => string.Join(" ", InstallArg, processId.ToString(), Quote(work), Quote(target), Quote(startIn));

        // A \ before the closing quote would escape it
        internal static string Quote(string path) => "\"" + path + (path.EndsWith("\\") ? "\\" : "") + "\"";

        public static bool IsInstall(string[] args) => args.Length == 5 && args[0] == InstallArg;

        /// <summary>Runs the installer, with a small window so the user sees that something happens.</summary>
        public static void Run(string[] args)
        {
            int processId = int.Parse(args[1]);
            string work = args[2], target = args[3], startIn = args[4];
            string problem = null;
            using (var window = new Form
            {
                Text = "Phidgets2Prosim", ClientSize = new Size(340, 90), FormBorderStyle = FormBorderStyle.FixedDialog, ControlBox = false,
                StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White, Font = new Font("Segoe UI", 9F),
            })
            {
                window.Controls.Add(new Label { Text = "Installing the update. The application starts again in a moment…", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(12) });
                window.Shown += async (s, e) =>
                {
                    problem = await Task.Run(() => InstallAndStart(processId, work, target, startIn));
                    window.Close();
                };
                Application.Run(window);
            }
            if (problem != null) MessageBox.Show(problem, "Phidgets2Prosim update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Returns what to tell the user, null when all went well
        private static string InstallAndStart(int processId, string work, string target, string startIn)
        {
            var log = new StringBuilder();
            void Log(string line) => log.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}");
            string problem = null;
            bool start = true;
            try
            {
                Log($"Updating {target}");
                if (!WaitForExit(processId, CloseTimeout))
                {
                    start = false;      // it is still there
                    throw new UpdateException("The application did not close, so the update was not installed. Close it and try again.");
                }
                Install(Updater.PackageDir(work), target, Path.Combine(work, "backup"), Log, TimeSpan.FromSeconds(10));
                Log("Installed.");
            }
            catch (Exception ex)
            {
                Log("Failed: " + ex);
                problem = ex is UpdateException ? ex.Message : "The update was not installed: " + ex.Message;
            }

            try
            {
                Directory.CreateDirectory(Path.Combine(target, "Logs"));
                File.WriteAllText(Path.Combine(target, "Logs", "update.log"), log.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }

            if (!start) return problem;
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(target, Updater.AppExe), problem == null ? UpdatedArg + " " + Quote(work) : "")
                {
                    UseShellExecute = false, WorkingDirectory = Directory.Exists(startIn) ? startIn : target,   // where it finds config.yaml
                });
            }
            catch (Exception ex) { problem = (problem == null ? "" : problem + "\n\n") + "The application could not be started again: " + ex.Message; }
            return problem;
        }

        private static bool WaitForExit(int processId, TimeSpan timeout)
        {
            try { using (var app = Process.GetProcessById(processId)) return app.WaitForExit((int)timeout.TotalMilliseconds); }
            catch (ArgumentException) { return true; }      // it has already ended
        }

        // ── Copying ──────────────────────────────────────────────────────────────

        /// <summary>
        /// A file of the user that an update leaves alone. The config and the logs always; other settings (a second
        /// config, a backup) when they are there. config_sample.yaml is an example that comes with the app: replaced.
        /// </summary>
        internal static bool IsUserFile(string relative, bool exists)
        {
            string path = relative.Replace('/', '\\').ToLowerInvariant();
            if (path == "config_sample.yaml") return false;
            if (path.StartsWith("logs\\") || path == "config.yaml" || path == WindowPlacement.FileName) return true;
            return exists && new[] { ".yaml", ".yml", ".bak", ".cfg", ".cache", ".log" }.Contains(Path.GetExtension(path));
        }

        /// <summary>Copies the files of <paramref name="package"/> over <paramref name="target"/>; all of them or, when one can't be, none.</summary>
        internal static void Install(string package, string target, string backup, Action<string> log, TimeSpan patience)
        {
            var files = Directory.GetFiles(package, "*", SearchOption.AllDirectories)
                .Select(f => f.Substring(package.TrimEnd('\\').Length + 1))
                .OrderByDescending(f => string.Equals(f, Updater.AppExe, StringComparison.OrdinalIgnoreCase))   // first: tells at once if the app still runs
                .ToList();
            var replaced = new List<string>();
            var added = new List<string>();
            string current = null;
            try
            {
                foreach (string file in files)
                {
                    current = file;
                    string to = Path.Combine(target, file);
                    bool exists = File.Exists(to);
                    if (IsUserFile(file, exists)) { log("Kept yours: " + file); continue; }
                    if (exists)
                    {
                        Copy(to, Path.Combine(backup, file), patience);
                        replaced.Add(file);
                    }
                    else added.Add(file);
                    Copy(Path.Combine(package, file), to, patience);
                    log((exists ? "Replaced: " : "Added: ") + file);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                log($"Could not write {current}: {ex.Message}. Putting the old files back.");
                var lost = new List<string>();
                foreach (string file in replaced)
                    try { Copy(Path.Combine(backup, file), Path.Combine(target, file), patience); }
                    catch (Exception undo) when (undo is IOException || undo is UnauthorizedAccessException)
                    {
                        // The one that could not be written may just be untouched
                        if (!SameContent(Path.Combine(backup, file), Path.Combine(target, file))) lost.Add(file);
                    }
                foreach (string file in added)
                    try { File.Delete(Path.Combine(target, file)); }
                    catch (Exception undo) when (undo is IOException || undo is UnauthorizedAccessException) { log("Could not delete " + file); }

                string why = $"The update was not installed: {current} could not be replaced ({ex.Message.Trim()})";
                throw new UpdateException(lost.Count == 0
                    ? why + "\n\nThe version you had was put back."
                    : why + $"\n\nThese files could not be put back: {string.Join(", ", lost)}. Copy them from {backup}, or download the application again. Your config was not touched.", ex);
            }
        }

        // Another program (a virus scanner, a second copy of the app that is closing) may hold a file for a moment
        private static void Copy(string from, string to, TimeSpan patience)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            var waited = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    if (File.Exists(to)) File.SetAttributes(to, FileAttributes.Normal);    // a read-only file can't be replaced
                    File.Copy(from, to, true);
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && waited.Elapsed < patience) { Thread.Sleep(200); }
            }
        }

        private static bool SameContent(string a, string b)
        {
            try
            {
                using (var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    return x.Length == y.Length && sha.ComputeHash(x).SequenceEqual(sha.ComputeHash(y));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }
    }
}
