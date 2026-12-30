using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Settings page: "Check for updates" asks GitHub for a newer release and, when the user wants it, downloads it, closes
    // the app and leaves the rest to UpdateInstaller, which starts it again.
    public partial class Form1
    {
        private ModernButton btnCheckUpdates;
        private Label lblUpdateStatus;
        private readonly CancellationTokenSource _updateCancel = new CancellationTokenSource();

        // Tests replace these: no message boxes, and no installer
        private Func<string, bool> _askToUpdate;
        private Action<string> _installUpdate;

        private void InitUpdates()
        {
            _askToUpdate = text => MessageBox.Show(this, text, "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            _installUpdate = work =>
            {
                Updater.StartInstaller(work, AppDomain.CurrentDomain.BaseDirectory)?.Dispose();
                Close();
            };
            ShowUpdateStatus($"You have version {Updater.Current}.", Theme.Muted);
            btnCheckUpdates.Click += async (s, e) => await CheckForUpdatesAsync();
            FormClosing += (s, e) => { if (!e.Cancel) _updateCancel.Cancel(); };     // stops a download
        }

        private void ShowUpdateStatus(string text, Color color)
        {
            lblUpdateStatus.Text = text;
            lblUpdateStatus.ForeColor = color;
        }

        private async Task CheckForUpdatesAsync()
        {
            btnCheckUpdates.Enabled = false;
            string work = null;
            bool downloading = false;
            try
            {
                ShowUpdateStatus("Checking…", Theme.Muted);
                var latest = await Updater.GetLatestAsync();
                if (_closing || IsDisposed) return;
                if (latest.Version <= Updater.Current)
                {
                    ShowUpdateStatus($"You have the latest version ({Updater.Current}).", Theme.Success);
                    return;
                }

                ShowUpdateStatus($"Version {latest.Version} is available. You have {Updater.Current}.", Theme.Accent);
                string notes = Updater.ShortNotes(latest.Notes);
                if (!_askToUpdate($"Version {latest.Version} is available. You have {Updater.Current}." +
                    (notes == "" ? "" : "\n\n" + notes) +
                    "\n\nInstall it now? The application closes, all devices stop, and it starts again by itself. " +
                    "Your config is kept. Changes you did not save are lost.")) return;

                if (!Updater.CanWrite(AppDomain.CurrentDomain.BaseDirectory))
                    throw new UpdateException("The application may not change files in its own folder. Move it to another folder (not under Program Files), or install the new version by hand.");

                ShowUpdateStatus("Downloading…", Theme.Muted);
                downloading = true;      // (a report can still arrive after the end)
                var progress = new Progress<int>(p => { if (downloading && !_closing) ShowUpdateStatus($"Downloading… {p} %", Theme.Muted); });
                work = await Updater.DownloadAsync(latest, progress, _updateCancel.Token);
                downloading = false;
                ShowUpdateStatus("Installing…", Theme.Muted);
                DisplayInfoLog($"Installing version {latest.Version}");
                _installUpdate(work);
            }
            catch (OperationCanceledException) { }      // the app is closing
            catch (Exception ex)
            {
                downloading = false;
                if (work != null) Updater.Delete(work);
                if (_closing || IsDisposed) return;
                ShowUpdateStatus(ex.Message, Theme.Danger);
                DisplayInfoLog("Update: " + ex.Message);
            }
            finally { if (!IsDisposed) btnCheckUpdates.Enabled = true; }
        }
    }
}
