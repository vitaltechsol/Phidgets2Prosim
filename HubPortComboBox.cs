using System;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Hub port drop-down: "-- Select --", "USB" (-1), "0".."7"; only "USB" while <see cref="UsbOnly"/>.
    /// Exposes Value/Minimum/Maximum so it can replace a NumericUpDown.
    /// </summary>
    public class HubPortComboBox : ModernComboBox
    {
        private sealed class Item
        {
            public readonly string Text;
            public readonly int Port;
            public Item(string text, int port) { Text = text; Port = port; }
            public override string ToString() => Text;
        }

        public const int Usb = -1;

        public decimal Minimum => Usb;
        public decimal Maximum => 7;

        private bool _usbOnly;
        private int? _portBefore;   // what to go back to when UsbOnly ends; null = "-- Select --"

        public HubPortComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            FillPorts();
            SelectedIndex = 0;
        }

        private void FillPorts()
        {
            Items.Add(new Item("-- Select --", 0));
            Items.Add(new Item("USB", Usb));
            for (int i = 0; i <= 7; i++) Items.Add(new Item(i.ToString(), i));
        }

        /// <summary>
        /// True while the selected Phidget is known to be plugged straight into the PC: it has no hub port, so "USB" is
        /// selected and the only choice. Switching it off brings back the port that was selected before.
        /// </summary>
        public bool UsbOnly
        {
            get => _usbOnly;
            set
            {
                if (_usbOnly == value) return;
                if (value) _portBefore = SelectedIndex > 0 ? ((Item)SelectedItem).Port : (int?)null;
                _usbOnly = value;

                BeginUpdate();
                Items.Clear();
                if (value) Items.Add(new Item("USB", Usb));
                else FillPorts();
                EndUpdate();

                if (value || _portBefore == null) SelectedIndex = 0;
                else Value = _portBefore.Value;
            }
        }

        /// <summary>Selected port (-1 = USB). "-- Select --" reads as 0. Always USB while <see cref="UsbOnly"/>.</summary>
        public decimal Value
        {
            get => _usbOnly ? Usb : SelectedItem is Item it ? it.Port : 0;
            set
            {
                int port = (int)value;
                if (_usbOnly)
                {
                    // A USB mapping leaves no port to go back to
                    _portBefore = port >= 0 ? port : (int?)null;
                    return;
                }
                for (int i = 1; i < Items.Count; i++)
                    if (((Item)Items[i]).Port == port) { SelectedIndex = i; return; }
                SelectedIndex = 0;
            }
        }
    }
}
