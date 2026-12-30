using System.Collections.Generic;
using System.Linq;
using Phidget22;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>USB Phidgets in the Phidgets list: finding them, storing them, and their port ("USB", never a number).</summary>
    public class UsbPhidgetTests
    {
        private readonly HubWorkflowService _workflow = new HubWorkflowService();

        private static DiscoveredHubInfo Usb(int serial, string model = "PhidgetBridge 4-Input")
            => HubWorkflowService.Describe(DeviceClass.Bridge, serial, model, true, null);

        // ── Search ────────────────────────────────────────────────────────────

        [Fact]
        public void A_usb_phidget_is_found_with_usb_as_its_connection()
        {
            var d = Usb(514032);

            Assert.True(d.Usb);
            Assert.False(d.HasPorts);
            Assert.Equal("USB", d.Connection);
        }

        [Fact]
        public void A_network_hub_is_found_with_its_host()
        {
            var d = HubWorkflowService.Describe(DeviceClass.Hub, 618534, "VINT Hub Phidget", false, "hub-mip");

            Assert.False(d.Usb);
            Assert.Equal("hub-mip", d.Connection);
            Assert.Equal("VINT Hub", d.DeviceName);
        }

        [Theory]
        [InlineData(DeviceClass.Dictionary, 5, false)]    // served by a network hub
        [InlineData(DeviceClass.Bridge, 5, false)]        // a USB device of another PC
        [InlineData(DeviceClass.VINT, 5, true)]           // a module on a USB hub: the hub is listed
        [InlineData(DeviceClass.Bridge, 0, true)]
        public void What_does_not_belong_in_the_list_is_skipped(DeviceClass cls, int serial, bool local)
            => Assert.Null(HubWorkflowService.Describe(cls, serial, "x", local, local ? null : "host"));

        // ── The list ──────────────────────────────────────────────────────────

        [Fact]
        public void An_added_usb_phidget_goes_by_its_model_and_is_a_usb_device()
        {
            var hubs = new List<PhidgetsHubInst>();

            Assert.True(_workflow.TryAddDiscoveredHub(hubs, Usb(514032)));
            Assert.False(_workflow.TryAddDiscoveredHub(hubs, Usb(514032)));

            var h = hubs.Single();
            Assert.Equal(("PhidgetBridge 4-Input", 514032, true), (h.Name, h.Serial, h.IsUsbDevice));
        }

        [Fact]
        public void A_vint_hub_on_usb_keeps_its_numbered_ports()
        {
            var hubs = new List<PhidgetsHubInst>();
            _workflow.TryAddDiscoveredHub(hubs, HubWorkflowService.Describe(DeviceClass.Hub, 9, "VINT Hub Phidget", true, null));

            Assert.True(hubs.Single().Usb);
            Assert.False(hubs.Single().IsUsbDevice);
        }

        [Fact]
        public void An_entry_from_an_older_version_is_marked_once_the_search_finds_it_on_usb()
        {
            var hubs = new List<PhidgetsHubInst>
            {
                new PhidgetsHubInst { Name = "My bridge", Serial = 1 },
                new PhidgetsHubInst { Name = "local", Serial = 2 },
                new PhidgetsHubInst { Name = "hub-mip", Serial = 3 },
            };
            var found = new[] { Usb(1), Usb(2), HubWorkflowService.Describe(DeviceClass.Hub, 3, "VINT Hub", false, "hub-mip") };

            Assert.True(_workflow.MarkUsb(hubs, found));
            Assert.False(_workflow.MarkUsb(hubs, found));   // nothing left to write

            Assert.Equal(new[] { "My bridge", "PhidgetBridge 4-Input", "hub-mip" }, hubs.Select(h => h.Name));
            Assert.Equal(new[] { true, true, false }, hubs.Select(h => h.IsUsbDevice));
        }

        // ── Added by hand ─────────────────────────────────────────────────────

        [Theory]
        [InlineData(false, " hub5000-MIP-1 ", "hub5000-MIP-1")]
        [InlineData(false, "192.168.1.50", "192.168.1.50")]
        [InlineData(true, "My bridge", "My bridge")]
        [InlineData(true, "", "USB Phidget")]
        public void A_phidget_can_be_added_by_hand(bool usb, string name, string stored)
        {
            var hubs = new List<PhidgetsHubInst>();

            Assert.Null(_workflow.TryAddManual(hubs, usb, name, " 618534 ", out var added));

            Assert.Same(added, hubs.Single());
            Assert.Equal((stored, 618534, true, usb), (added.Name, added.Serial, added.Enabled, added.IsUsbDevice));
        }

        [Theory]
        [InlineData(false, "", "5", "server name")]
        [InlineData(false, "192.168.1.50:5661", "5", "server name")]
        [InlineData(false, "http://hub-mip/", "5", "server name")]
        [InlineData(false, "hub-mip", "", "serial number")]
        [InlineData(false, "hub-mip", "12a", "serial number")]
        [InlineData(true, "", "0", "serial number")]
        [InlineData(true, "", "-4", "serial number")]
        [InlineData(false, "hub-mip", "7", "already in your list (hub-oh)")]
        public void Wrong_input_is_explained_and_adds_nothing(bool usb, string name, string serial, string reason)
        {
            var hubs = new List<PhidgetsHubInst> { new PhidgetsHubInst { Name = "hub-oh", Serial = 7 } };

            Assert.Contains(reason, _workflow.TryAddManual(hubs, usb, name, serial, out var added));

            Assert.Null(added);
            Assert.Single(hubs);
        }

        // ── Port ──────────────────────────────────────────────────────────────

        [Fact]
        public void The_port_of_a_usb_device_is_always_usb()
        {
            using (var port = new HubPortComboBox { Value = 3 })
            {
                port.UsbOnly = true;
                Assert.Equal(-1, port.Value);
                Assert.Equal("USB", port.SelectedItem.ToString());
                Assert.Single(port.Items);

                port.Value = 2;   // a mapping stored with a wrong port
                Assert.Equal(-1, port.Value);
                Assert.Equal("USB", port.SelectedItem.ToString());
            }
        }

        [Fact]
        public void Going_back_to_a_hub_brings_its_port_back()
        {
            using (var port = new HubPortComboBox { Value = 3 })
            {
                port.UsbOnly = true;
                port.UsbOnly = false;
                Assert.Equal(3, port.Value);
                Assert.Equal(10, port.Items.Count);
            }
        }

        [Fact]
        public void Going_from_a_usb_mapping_to_a_hub_asks_for_a_port()
        {
            using (var port = new HubPortComboBox())
            {
                port.UsbOnly = true;
                port.Value = -1;   // the stored USB mapping
                port.UsbOnly = false;
                Assert.Equal("-- Select --", port.SelectedItem.ToString());
            }
        }
    }
}
