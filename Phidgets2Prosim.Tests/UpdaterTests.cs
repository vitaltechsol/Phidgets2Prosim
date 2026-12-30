using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    public class UpdaterTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "p2p_update_" + Guid.NewGuid().ToString("N"));
        private readonly Func<HttpMessageHandler> _handler = Updater.NewHandler;
        private readonly List<string> _log = new List<string>();

        public UpdaterTests() { Directory.CreateDirectory(_dir); }

        public void Dispose()
        {
            Updater.NewHandler = _handler;
            try { Directory.Delete(_dir, true); } catch { }
        }

        private sealed class FakeGitHub : HttpMessageHandler
        {
            public string Json = "{}";
            public byte[] Zip = new byte[0];
            public HttpStatusCode Status = HttpStatusCode.OK;
            public readonly List<string> Asked = new List<string>();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                lock (Asked) Asked.Add(request.RequestUri.ToString());
                bool api = request.RequestUri.Host == "api.github.com";
                return Task.FromResult(new HttpResponseMessage(Status) { Content = api ? new StringContent(Json) : (HttpContent)new ByteArrayContent(Zip) });
            }
        }

        private FakeGitHub GitHub(string tag = "v99.1.2", byte[] zip = null, string digest = null)
        {
            var hub = new FakeGitHub { Zip = zip ?? new byte[0], Json = Release(tag, zip?.Length ?? 0, digest) };
            Updater.NewHandler = () => hub;
            return hub;
        }

        private const string Url = "https://github.com/vitaltechsol/Phidgets2Prosim/releases/download/v9/Phidgets2Prosim_v9.zip";

        private static string Release(string tag, long size = 10, string digest = null, string url = Url, string name = "Phidgets2Prosim_v9.zip") =>
            "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"body\":\"- **New** thing\\r\\n- Caf\\u00e9\",\"assets\":[{\"name\":\"notes.txt\",\"size\":1,\"browser_download_url\":\"https:\\/\\/x\"}," +
            "{\"name\":\"" + name + "\",\"size\":" + size + ",\"digest\":" + (digest == null ? "null" : "\"" + digest + "\"") + ",\"browser_download_url\":\"" + url + "\"}]}";

        private static UpdateInfo Read(string json) => Updater.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        private static string AppPath => typeof(Updater).Assembly.Location;

        // A zip like the releases: everything in one folder
        private static byte[] Zip(params (string name, byte[] data)[] files)
        {
            var ms = new MemoryStream();
            using (var a = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var f in files)
                    using (var s = a.CreateEntry(f.name).Open()) s.Write(f.data, 0, f.data.Length);
            return ms.ToArray();
        }

        private static byte[] AppZip() => Zip(("App/Phidgets2Prosim.exe", File.ReadAllBytes(AppPath)), ("App/manual/README.md", new byte[] { 1 }), ("App/Logs/", new byte[0]));

        private static UpdateInfo Info(byte[] zip, string sha = null) => new UpdateInfo { Version = Updater.Current, Url = Url, Size = zip.Length, Sha256 = sha };

        // ── What GitHub says ─────────────────────────────────────────────────

        [Fact]
        public void A_release_is_read()
        {
            var u = Read(Release("v2.2.0", 123, "sha256:AB12"));
            Assert.Equal((new Version(2, 2, 0), Url, 123L, "AB12"), (u.Version, u.Url, u.Size, u.Sha256));
            Assert.Equal("- New thing\n- Café", Updater.ShortNotes(u.Notes));
        }

        [Theory]
        [InlineData("v2.1.0", "2.1.0")]
        [InlineData("2.10", "2.10.0")]
        [InlineData("v2.1.0b0", null)]
        [InlineData("latest", null)]
        [InlineData(null, null)]
        public void A_tag_is_a_version_or_nothing(string tag, string version) => Assert.Equal(version, Updater.ParseTag(tag)?.ToString());

        [Fact]
        public void Versions_compare_as_numbers()
        {
            Assert.True(Updater.ParseTag("v2.10.0") > Updater.ParseTag("v2.9.5"));
            Assert.Equal(Updater.ParseTag("v2.1.0"), Updater.Short(new Version("2.1.0.0")));      // the app's own has four parts
        }

        [Theory]
        [InlineData("https://evil.example/Phidgets2Prosim_v9.zip", "Phidgets2Prosim_v9.zip")]
        [InlineData("http://github.com/vitaltechsol/Phidgets2Prosim/releases/download/v9/Phidgets2Prosim_v9.zip", "Phidgets2Prosim_v9.zip")]
        [InlineData(Url, "source.zip")]
        public void Only_the_zip_of_this_repository_is_used(string url, string name) => Assert.Null(Read(Release("v9.0.0", url: url, name: name)).Url);

        [Fact]
        public async Task Errors_from_GitHub_are_told()
        {
            var hub = GitHub();
            hub.Status = HttpStatusCode.Forbidden;
            Assert.Contains("hour", (await Assert.ThrowsAsync<UpdateException>(() => Updater.GetLatestAsync())).Message);
            hub.Status = HttpStatusCode.InternalServerError;
            Assert.Contains("500", (await Assert.ThrowsAsync<UpdateException>(() => Updater.GetLatestAsync())).Message);
            hub.Status = HttpStatusCode.OK;
            hub.Json = "<html>";
            await Assert.ThrowsAsync<UpdateException>(() => Updater.GetLatestAsync());
        }

        [Fact]
        public void Long_notes_are_cut()
        {
            Assert.Equal("Title\na link\n…", Updater.ShortNotes("## Title\r\n\r\n[a link](https://x)\r\nmore", maxLines: 2));
            Assert.Equal(11, Updater.ShortNotes(new string('x', 50), maxLength: 10).Length);
        }

        // ── Download ─────────────────────────────────────────────────────────

        [Fact]
        public async Task A_good_download_is_unpacked_without_its_folder()
        {
            var zip = AppZip();
            GitHub(zip: zip);
            string sha = BitConverter.ToString(SHA256.Create().ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
            string work = await Updater.DownloadAsync(Info(zip, sha), null, CancellationToken.None);
            try
            {
                Assert.True(File.Exists(Path.Combine(Updater.PackageDir(work), Updater.AppExe)));
                Assert.True(File.Exists(Path.Combine(Updater.PackageDir(work), "manual", "README.md")));
            }
            finally { Updater.Delete(work); }
        }

        private static HashSet<string> WorkFolders() => new HashSet<string>(Directory.Exists(Updater.WorkRoot) ? Directory.GetDirectories(Updater.WorkRoot) : new string[0]);

        [Fact]
        public async Task A_bad_download_is_refused_and_removed()
        {
            var before = WorkFolders();
            async Task Refused(string says, byte[] zip, UpdateInfo info)
            {
                GitHub(zip: zip);
                var ex = await Assert.ThrowsAsync<UpdateException>(() => Updater.DownloadAsync(info, null, CancellationToken.None));
                Assert.Contains(says, ex.Message);
            }
            var good = AppZip();
            await Refused("checksum", good, Info(good, new string('0', 64)));
            await Refused("not complete", good, new UpdateInfo { Version = Updater.Current, Url = Url, Size = good.Length + 1 });
            await Refused("bigger", good, new UpdateInfo { Version = Updater.Current, Url = Url, Size = good.Length - 1 });
            await Refused("not version 99", good, new UpdateInfo { Version = new Version(99, 0, 0), Url = Url, Size = good.Length });
            await Refused("failed", new byte[] { 1, 2, 3 }, Info(new byte[3]));
            var none = Zip(("readme.txt", new byte[1]));
            await Refused("no Phidgets2Prosim.exe", none, Info(none));
            var outside = Zip(("App/Phidgets2Prosim.exe", new byte[1]), ("App/../../evil.dll", new byte[1]));
            await Refused("outside", outside, Info(outside));
            await Refused("no zip", good, new UpdateInfo { Version = Updater.Current });
            Assert.Subset(before, WorkFolders());
        }

        [Fact]
        public async Task Closing_the_app_cancels_the_download()
        {
            var zip = AppZip();
            GitHub(zip: zip);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Updater.DownloadAsync(Info(zip), null, new CancellationToken(true)));
        }

        // ── Install ──────────────────────────────────────────────────────────

        private string Put(string folder, string file, string text)
        {
            string path = Path.Combine(_dir, folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }

        private string Get(string file) => File.ReadAllText(Path.Combine(_dir, "app", file));

        private void Install(double seconds = 0.3) =>
            UpdateInstaller.Install(Path.Combine(_dir, "new"), Path.Combine(_dir, "app") + "\\", Path.Combine(_dir, "backup"), _log.Add, TimeSpan.FromSeconds(seconds));

        [Fact]
        public void New_files_replace_old_ones_and_the_users_files_stay()
        {
            string[] app = { "Phidgets2Prosim.exe", "Phidgets2Prosim.exe.config", "YamlDotNet.dll", "manual\\README.md", "config_sample.yaml", "runtimes\\win-x64\\native\\phidget22.dll" };
            string[] mine = { "config.yaml", "config.yaml.v1.bak", "window.yaml", "config2.yaml", "aircraft\\737.yaml", "prosim_refs.cache", "SimConnect.cfg", "Logs\\update.log" };
            foreach (var f in app.Concat(mine)) { Put("app", f, "old"); Put("new", f, "new"); }
            Put("app", "my notes.txt", "old");
            Put("new", "added\\new.dll", "new");
            File.SetAttributes(Path.Combine(_dir, "app", "YamlDotNet.dll"), FileAttributes.ReadOnly);

            Install();
            foreach (var f in app) Assert.Equal((f, "new"), (f, Get(f)));
            foreach (var f in mine) Assert.Equal((f, "old"), (f, Get(f)));
            Assert.Equal("old", Get("my notes.txt"));
            Assert.Equal("new", Get("added\\new.dll"));
        }

        [Fact]
        public void A_config_in_the_download_is_never_installed()
        {
            foreach (var f in new[] { "Phidgets2Prosim.exe", "config.yaml", "Config.YAML", "window.yaml", "Logs\\x.log", "aircraft\\new.yaml" }) Put("new", f, "new");
            Directory.CreateDirectory(Path.Combine(_dir, "app"));
            Install();
            Assert.Equal(new[] { "Phidgets2Prosim.exe", "aircraft\\new.yaml" },
                Directory.GetFiles(Path.Combine(_dir, "app"), "*", SearchOption.AllDirectories).Select(f => f.Substring(_dir.Length + 5)).OrderBy(f => f, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void When_a_file_is_in_use_the_old_version_is_put_back()
        {
            foreach (var f in new[] { "Phidgets2Prosim.exe", "a.dll", "z.dll" }) { Put("app", f, "old " + f); Put("new", f, "new"); }
            Put("new", "b_added.dll", "new");
            using (new FileStream(Path.Combine(_dir, "app", "z.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var ex = Assert.Throws<UpdateException>(() => Install());
                Assert.Contains("z.dll", ex.Message);
                Assert.Contains("put back", ex.Message);
                Assert.DoesNotContain("could not be put back", ex.Message);
            }
            foreach (var f in new[] { "Phidgets2Prosim.exe", "a.dll", "z.dll" }) Assert.Equal("old " + f, Get(f));
            Assert.False(File.Exists(Path.Combine(_dir, "app", "b_added.dll")));
        }

        [Fact]
        public async Task A_file_in_use_for_a_moment_is_waited_for()
        {
            string dll = Put("app", "a.dll", "old");
            Put("new", "a.dll", "new");
            var hold = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read);
            var free = Task.Delay(500).ContinueWith(_ => hold.Dispose());
            Install(10);
            await free;
            Assert.Equal("new", Get("a.dll"));
        }

        [Theory]
        [InlineData(@"C:\My Cockpit\App\", "\"C:\\My Cockpit\\App\\\\\"")]
        [InlineData(@"C:\App", "\"C:\\App\"")]
        public void Paths_survive_the_command_line(string path, string quoted) => Assert.Equal(quoted, UpdateInstaller.Quote(path));

        [Fact]
        public void Only_an_updates_own_folder_is_cleaned_up()
        {
            string other = Path.GetDirectoryName(Put("app", "config.yaml", "mine"));
            Updater.CleanUpAfter(other);
            Updater.CleanUpAfter(Updater.WorkRoot);
            Updater.CleanUpAfter(Path.Combine(Updater.WorkRoot, "..", Path.GetFileName(_dir)));
            Thread.Sleep(900);
            Assert.Equal("mine", Get("config.yaml"));
        }

        // ── The button ───────────────────────────────────────────────────────

        // Presses "Check for updates" and waits until it is done
        private static (string status, string asked, string installed) Press(bool yes)
        {
            string status = null, asked = null, installed = null;
            VoltageCurveUITests.WithForm(form =>
            {
                R.Set(form, "_askToUpdate", new Func<string, bool>(t => { asked = t; return yes; }));
                R.Set(form, "_installUpdate", new Action<string>(w => { installed = w; Updater.Delete(w); }));
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                var done = (Task)R.Call(form, "CheckForUpdatesAsync");
                var until = DateTime.UtcNow.AddSeconds(20);
                while (!done.IsCompleted && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(5); }
                Assert.True(done.IsCompleted);
                Assert.True(R.Get<Button>(form, "btnCheckUpdates").Enabled);
                status = R.Get<Label>(form, "lblUpdateStatus").Text;
            });
            return (status, asked, installed);
        }

        [Fact]
        public void Nothing_is_asked_when_it_is_up_to_date()
        {
            foreach (var tag in new[] { "v" + Updater.Current, "v0.9.0" })
            {
                GitHub(tag);
                var r = Press(true);
                Assert.Contains("latest version", r.status);
                Assert.Null(r.asked);
            }
        }

        [Fact]
        public void No_downloads_nothing()
        {
            var hub = GitHub();
            var r = Press(false);
            Assert.Contains("99.1.2", r.asked);
            Assert.Contains("New thing", r.asked);
            Assert.Null(r.installed);
            Assert.Single(hub.Asked);
        }

        [Fact]
        public void Yes_downloads_but_a_wrong_zip_is_not_installed()
        {
            var hub = GitHub(zip: AppZip());      // says 99.1.2, holds this version
            var r = Press(true);
            Assert.Equal(Url, hub.Asked.Last());
            Assert.Null(r.installed);
            Assert.Contains("not version 99.1.2", r.status);
        }
    }
}
