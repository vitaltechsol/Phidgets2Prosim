using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    /// <summary>Something about an update went wrong; the message is for the user.</summary>
    internal sealed class UpdateException : Exception
    {
        public UpdateException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>A release on GitHub: its version, its zip and what is new in it.</summary>
    internal sealed class UpdateInfo
    {
        public Version Version { get; set; }
        public string Url { get; set; }
        public long Size { get; set; }
        /// <summary>SHA-256 of the zip in hex, null when GitHub does not give one.</summary>
        public string Sha256 { get; set; }
        public string Notes { get; set; }
    }

    /// <summary>
    /// Finds the latest release on GitHub, downloads its zip and unpacks it to a work folder in %TEMP%, checked. Nothing in
    /// the app's own folder changes here: that is <see cref="UpdateInstaller"/>, which runs once the app has closed.
    /// </summary>
    internal static class Updater
    {
        internal const string AppExe = "Phidgets2Prosim.exe";
        private const string LatestUrl = "https://api.github.com/repos/vitaltechsol/Phidgets2Prosim/releases/latest";
        private const string DownloadPrefix = "https://github.com/vitaltechsol/Phidgets2Prosim/releases/download/";
        private const long MaxUnpacked = 500L * 1024 * 1024;

        /// <summary>Where every update gets a work folder of its own.</summary>
        internal static string WorkRoot => Path.Combine(Path.GetTempPath(), "Phidgets2Prosim_update");

        /// <summary>Tests replace it: no network.</summary>
        internal static Func<HttpMessageHandler> NewHandler = () => new HttpClientHandler();

        public static Version Current => Short(typeof(Updater).Assembly.GetName().Version);

        internal static Version Short(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        // ── Check ────────────────────────────────────────────────────────────────

        [DataContract]
        private sealed class ReleaseJson
        {
            [DataMember] public string tag_name = null;
            [DataMember] public string body = null;
            [DataMember] public AssetJson[] assets = null;
        }

        [DataContract]
        private sealed class AssetJson
        {
            [DataMember] public string name = null;
            [DataMember] public long size = 0;
            [DataMember] public string digest = null;
            [DataMember] public string browser_download_url = null;
        }

        /// <summary>The latest release (drafts and pre-releases don't count). Compare its version with <see cref="Current"/>.</summary>
        public static async Task<UpdateInfo> GetLatestAsync()
        {
            try
            {
                using (var http = NewClient(TimeSpan.FromSeconds(20)))
                using (var response = await http.GetAsync(LatestUrl).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                        throw new UpdateException("GitHub does not answer more checks for now. Try again in an hour.");
                    if (!response.IsSuccessStatusCode)
                        throw new UpdateException($"GitHub answered with an error (HTTP {(int)response.StatusCode}).");
                    using (var json = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        return Read(json);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException)
            {
                throw new UpdateException("Could not reach GitHub. Check the internet connection of this PC.", ex);
            }
        }

        internal static UpdateInfo Read(Stream json)
        {
            ReleaseJson r;
            try { r = (ReleaseJson)new DataContractJsonSerializer(typeof(ReleaseJson)).ReadObject(json); }
            catch (SerializationException ex) { throw new UpdateException("GitHub's answer could not be read.", ex); }

            var version = ParseTag(r?.tag_name) ?? throw new UpdateException($"The latest release has no version this app can read ('{r?.tag_name}').");
            var zip = (r.assets ?? new AssetJson[0]).FirstOrDefault(a => a?.name != null && a.browser_download_url != null
                && a.name.StartsWith("Phidgets2Prosim", StringComparison.OrdinalIgnoreCase) && a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && a.browser_download_url.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase));
            const string sha = "sha256:";
            return new UpdateInfo
            {
                Version = version,
                Url = zip?.browser_download_url,      // (none yet: only matters when it is newer)
                Size = zip?.size ?? 0,
                Sha256 = zip?.digest != null && zip.digest.StartsWith(sha, StringComparison.OrdinalIgnoreCase) ? zip.digest.Substring(sha.Length) : null,
                Notes = r.body ?? "",
            };
        }

        /// <summary>"v2.1.0" or "2.1"; null for anything else.</summary>
        internal static Version ParseTag(string tag)
        {
            var m = Regex.Match(tag ?? "", @"^\s*[vV]?(\d{1,6})\.(\d{1,6})(?:\.(\d{1,6}))?\s*$");
            return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0) : null;
        }

        /// <summary>The release notes as plain text, cut to fit a message box.</summary>
        internal static string ShortNotes(string markdown, int maxLines = 12, int maxLength = 700)
        {
            string text = Regex.Replace(markdown ?? "", @"\[([^\]]*)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", "");
            var lines = text.Replace("\r", "").Split('\n').Select(l => l.TrimEnd().TrimStart('#').TrimStart(' ')).Where(l => l != "").ToList();
            string cut = string.Join("\n", lines.Take(maxLines));
            if (cut.Length > maxLength) return cut.Substring(0, maxLength).TrimEnd() + "…";
            return lines.Count > maxLines ? cut + "\n…" : cut;
        }

        private static HttpClient NewClient(TimeSpan timeout)
        {
            var http = new HttpClient(NewHandler()) { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Phidgets2Prosim-Updater");    // GitHub refuses requests without one
            return http;
        }

        // ── Download and unpack ──────────────────────────────────────────────────

        /// <summary>
        /// Downloads and unpacks <paramref name="update"/>; returns its work folder, ready for <see cref="StartInstaller"/>.
        /// Leaves nothing behind when it fails.
        /// </summary>
        public static async Task<string> DownloadAsync(UpdateInfo update, IProgress<int> percent, CancellationToken cancel)
        {
            if (update.Url == null) throw new UpdateException($"Version {update.Version} has no zip to download yet. Try again later.");
            string work = Path.Combine(WorkRoot, Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                string zip = Path.Combine(work, "update.zip");
                await DownloadFileAsync(update, zip, percent, cancel).ConfigureAwait(false);
                Verify(update, zip);
                Unpack(zip, PackageDir(work));
                var built = FileVersionInfo.GetVersionInfo(Path.Combine(PackageDir(work), AppExe)).FileVersion;
                if (!Version.TryParse(built ?? "", out var v) || Short(v) != update.Version)
                    throw new UpdateException($"The download is not version {update.Version} (it says '{built}').");
                cancel.ThrowIfCancellationRequested();
                return work;
            }
            catch (Exception ex)
            {
                Delete(work);
                if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                if (ex is UpdateException) throw;
                throw new UpdateException("The download failed: " + ex.GetBaseException().Message, ex);
            }
        }

        internal static string PackageDir(string work) => Path.Combine(work, "package");

        private static async Task DownloadFileAsync(UpdateInfo update, string to, IProgress<int> percent, CancellationToken cancel)
        {
            var stalled = TimeSpan.FromSeconds(30);
            using (var http = NewClient(Timeout.InfiniteTimeSpan))
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                stop.CancelAfter(stalled);
                try
                {
                    using (var response = await http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false))
                    using (stop.Token.Register(response.Dispose))      // a read that waits for data does not look at the token
                    {
                        response.EnsureSuccessStatusCode();
                        using (var from = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var file = File.Create(to))
                        {
                            var buffer = new byte[81920];
                            long done = 0;
                            int n;
                            while ((n = await from.ReadAsync(buffer, 0, buffer.Length, stop.Token).ConfigureAwait(false)) > 0)
                            {
                                stop.CancelAfter(stalled);
                                done += n;
                                if (update.Size > 0 && done > update.Size) throw new UpdateException("The download is bigger than it should be.");
                                file.Write(buffer, 0, n);
                                if (update.Size > 0) percent?.Report((int)(done * 100 / update.Size));
                            }
                        }
                    }
                }
                catch (Exception ex) when (stop.IsCancellationRequested && !cancel.IsCancellationRequested)
                {
                    throw new UpdateException("The download stopped: no answer for 30 seconds.", ex);
                }
            }
        }

        internal static void Verify(UpdateInfo update, string zip)
        {
            if (update.Size > 0 && new FileInfo(zip).Length != update.Size) throw new UpdateException("The download is not complete. Try again.");
            if (update.Sha256 == null) return;
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(zip))
            {
                string got = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (!string.Equals(got, update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new UpdateException("The download is damaged (its checksum is not the one on GitHub). Try again.");
            }
        }

        /// <summary>Unpacks the folder of the zip that has the app in it to <paramref name="to"/>.</summary>
        internal static void Unpack(string zip, string to)
        {
            string root = Path.GetFullPath(to).TrimEnd('\\') + "\\";
            using (var archive = ZipFile.OpenRead(zip))
            {
                var files = archive.Entries.Select(e => new { Entry = e, Name = e.FullName.Replace('\\', '/') }).Where(f => !f.Name.EndsWith("/")).ToList();
                var app = files.Where(f => ("/" + f.Name).EndsWith("/" + AppExe, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name.Length).FirstOrDefault();
                if (app == null) throw new UpdateException($"The download has no {AppExe} in it.");
                if (files.Sum(f => f.Entry.Length) > MaxUnpacked) throw new UpdateException("The download is bigger than it should be.");
                string folder = app.Name.Substring(0, app.Name.Length - AppExe.Length);

                foreach (var f in files.Where(f => f.Name.StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
                {
                    string path = Path.GetFullPath(Path.Combine(root, f.Name.Substring(folder.Length)));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new UpdateException("The download has a file that belongs outside the app's folder.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    f.Entry.ExtractToFile(path, true);
                }
            }
        }

        // ── Hand over to the installer ───────────────────────────────────────────

        /// <summary>Whether the app may change its own folder (not under Program Files, for example).</summary>
        public static bool CanWrite(string folder)
        {
            try
            {
                using (File.Create(Path.Combine(folder, "update_" + Guid.NewGuid().ToString("N") + ".tmp"), 1, FileOptions.DeleteOnClose)) return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// Starts a copy of this app, from the work folder, that waits for this process to end and then installs. (A running
        /// program can't replace its own files.) The caller closes the app next.
        /// </summary>
        public static Process StartInstaller(string work, string target)
        {
            string helper = Path.Combine(work, "installer", AppExe);
            Directory.CreateDirectory(Path.GetDirectoryName(helper));
            File.Copy(typeof(Updater).Assembly.Location, helper, true);
            return Process.Start(new ProcessStartInfo(helper, UpdateInstaller.Arguments(Process.GetCurrentProcess().Id, work, target, Environment.CurrentDirectory))
            {
                UseShellExecute = false, WorkingDirectory = work,
            });
        }

        /// <summary>After an update: deletes its work folder once the installer that started this app has ended.</summary>
        public static void CleanUpAfter(string work)
        {
            // Only ever a folder this class made
            string full = Path.GetFullPath(work);
            if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(WorkRoot), StringComparison.OrdinalIgnoreCase)) return;
            Task.Run(async () =>
            {
                for (int i = 0; i < 20 && Directory.Exists(full); i++)
                {
                    await Task.Delay(500).ConfigureAwait(false);
                    Delete(full);
                }
            });
        }

        internal static void Delete(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* in %TEMP%: Windows clears it */ }
        }
    }
}
