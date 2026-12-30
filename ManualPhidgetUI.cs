using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Phidgets page: "Add manually" swaps the search results on the right for a small form, for a hub (or USB Phidget) the
    // search does not find
    public partial class Form1
    {
        private Control pnlFoundPhidgets;
        private Control pnlManualPhidget;
        private FormGrid gridManual;
        private ComboBox cboManualConnection;
        private TextBox txtManualHost;
        private TextBox txtManualName;
        private TextBox txtManualSerial;
        private Label lblManualIntro;
        private Label lblManualHostHint;
        private Label lblManualNameHint;
        private Label lblManualSerialHint;
        private Label lblManualError;

        private bool ManualIsUsb => cboManualConnection.SelectedIndex == 1;

        private Control BuildManualPhidgetForm()
        {
            var layout = NewLayout(1, 3);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            layout.Controls.Add(NewCardTitle("Add a Phidget manually"), 0, 0);

            cboManualConnection = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cboManualConnection.Items.AddRange(new object[] { "Network hub", "USB Phidget" });
            txtManualHost = new ModernTextBox();
            txtManualName = new ModernTextBox();
            txtManualSerial = new ModernTextBox();

            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 6, 0, 6) };
            gridManual = new FormGrid(_tips);
            gridManual.Add("Connection", cboManualConnection, "How the Phidget is connected: over the network, or plugged straight into this PC by USB.", full: true);
            lblManualIntro = gridManual.AddHint("");
            gridManual.Add("Server name", txtManualHost, "What Phidget calls the hub's ServerName, or the hub's IP address.", full: true);
            lblManualHostHint = FieldHint("The hub's ServerName in Phidget's software, for example hub5000-MIP-1. Its IP address works too, for example 192.168.1.50.");
            gridManual.Add("Name (optional)", txtManualName, "Any name, to recognize it in your mappings.", full: true);
            lblManualNameHint = FieldHint("Any name you like, for example Throttle bridge. It is shown when you pick a Phidget for a mapping.");
            gridManual.Add("Serial number", txtManualSerial, "Printed on the Phidget's label.", full: true);
            lblManualSerialHint = FieldHint("");
            lblManualError = gridManual.AddHint("");
            lblManualError.ForeColor = Theme.Danger;
            body.Controls.Add(gridManual);
            layout.Controls.Add(body, 0, 1);

            var cancel = new ModernButton { Text = "Cancel", Kind = ButtonKind.Secondary, Size = new Size(100, 32) };
            var add = new ModernButton { Text = "Add", Kind = ButtonKind.Primary, Size = new Size(120, 32) };
            layout.Controls.Add(Theme.ActionBar(cancel, add), 0, 2);

            cancel.Click += (s, e) => ShowManualPhidgetForm(false);
            add.Click += (s, e) => AddManualPhidget();
            cboManualConnection.SelectedIndexChanged += (s, e) => ApplyManualConnection();
            foreach (var box in new[] { txtManualHost, txtManualName, txtManualSerial })
            {
                box.TextChanged += (s, e) => lblManualError.Text = "";
                box.KeyDown += (s, e) =>
                {
                    if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape) return;
                    e.SuppressKeyPress = true;   // (no beep)
                    if (e.KeyCode == Keys.Enter) AddManualPhidget(); else ShowManualPhidgetForm(false);
                };
            }
            cboManualConnection.SelectedIndex = 0;
            layout.Visible = false;
            return layout;
        }

        // Explanation right under a field, lined up with its text box
        private Label FieldHint(string text)
        {
            var l = gridManual.AddHint(text);
            l.Margin = new Padding(FormGrid.LabelWidth, 0, 0, 10);
            l.MaximumSize = new Size(280, 0);
            return l;
        }

        private void ApplyManualConnection()
        {
            gridManual.SetVisible(txtManualHost, !ManualIsUsb);
            gridManual.SetVisible(txtManualName, ManualIsUsb);
            lblManualHostHint.Visible = !ManualIsUsb;
            lblManualNameHint.Visible = ManualIsUsb;
            lblManualIntro.Text = ManualIsUsb
                ? "For a Phidget plugged straight into this PC."
                : "For a hub on your network. The Phidget Control Panel shows both values.";
            lblManualSerialHint.Text = ManualIsUsb
                ? "Digits only, for example 514032. It is on the Phidget's label and in the Phidget Control Panel."
                : "The hub's own serial number, digits only, for example 668522. Not that of a module plugged into it.";
            lblManualError.Text = "";
        }

        private void ShowManualPhidgetForm(bool show)
        {
            if (show)
            {
                txtManualHost.Text = txtManualName.Text = txtManualSerial.Text = "";
                cboManualConnection.SelectedIndex = 0;
                lblManualError.Text = "";
            }
            pnlFoundPhidgets.Visible = !show;
            pnlManualPhidget.Visible = show;
            if (show) txtManualHost.Focus();
        }

        private void AddManualPhidget()
        {
            var listed = _hubs.GetAll();
            string error = _hubWorkflow.TryAddManual(listed, ManualIsUsb, ManualIsUsb ? txtManualName.Text : txtManualHost.Text,
                txtManualSerial.Text, out var added);
            if (error != null) { lblManualError.Text = error; return; }

            _hubs.SaveAll(listed);
            DisplayInfoLog($"Added manually: {HubText(added)}");
            // Connect now: the hubs in the list are otherwise only connected at startup
            Task.Run(() => _hubs.RegisterHubs(new List<PhidgetsHubInst> { added }));

            LoadHubsGrid();
            ShowManualPhidgetForm(false);
            lblScanStatus.ForeColor = Theme.Muted;
            lblScanStatus.Text = $"Added {HubText(added)}. The Dashboard shows whether it is connected.";
        }
    }
}
