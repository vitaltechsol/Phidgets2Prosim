using System;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Hub port drop-down: "-- Select --", "USB" (-1), "0".."7".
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

        public decimal Minimum => -1;
        public decimal Maximum => 7;

        public HubPortComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            Items.Add(new Item("-- Select --", 0));
            Items.Add(new Item("USB", -1));
            for (int i = 0; i <= 7; i++) Items.Add(new Item(i.ToString(), i));
            SelectedIndex = 0;
        }

        /// <summary>Selected port (-1 = USB). "-- Select --" reads as 0.</summary>
        public decimal Value
        {
            get => SelectedIndex > 0 && SelectedItem is Item it ? it.Port : 0;
            set
            {
                int port = (int)value;
                for (int i = 1; i < Items.Count; i++)
                    if (((Item)Items[i]).Port == port) { SelectedIndex = i; return; }
                SelectedIndex = 0;
            }
        }
    }
}
