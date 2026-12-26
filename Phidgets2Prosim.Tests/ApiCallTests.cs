using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Phidget22.Events;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The optional API call of Inputs and Multi-Inputs: an HTTP GET to a URL when the input reaches a value
    /// (Input) or a combination (Multi-Input). ApiCaller.Send is replaced so no request leaves the machine.
    /// </summary>
    public class ApiCallTests : IDisposable
    {
        private static readonly ConcurrentQueue<string> Sent = new ConcurrentQueue<string>();

        // Every URL is unique per test, so calls made by another test never match
        private readonly string _u = "http://test.local/" + Guid.NewGuid().ToString("N") + "/";

        public ApiCallTests()
        {
            ApiCaller.HoldMs = 0;   // calls are made at once unless a test is about the hold time
            ApiCaller.Send = url =>
            {
                Sent.Enqueue(url);
                if (url.Contains("/throw")) throw new InvalidOperationException("boom");
                return Task.FromResult(url.Contains("/404") ? 404 : 200);
            };
        }

        public void Dispose()
        {
            ApiCaller.HoldMs = 250;
            PhidgetDevice.CancelPendingOpens();
        }

        private async Task<List<string>> CallsAfter(int ms) { await Task.Delay(ms); return Calls(); }

        private List<string> Calls() => Sent.Where(u => u.StartsWith(_u, StringComparison.Ordinal)).Select(u => u.Substring(_u.Length)).ToList();

        // ── ApiCaller ────────────────────────────────────────────────────────

        [Theory]
        [InlineData("http://host/path?x=1", true)]
        [InlineData("https://host", true)]
        [InlineData(" http://host ", true)]
        [InlineData("host/path", false)]
        [InlineData("ftp://host", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Only_absolute_http_urls_are_valid(string url, bool valid) => Assert.Equal(valid, ApiCaller.IsValidUrl(url));

        [Fact]
        public void A_successful_call_is_logged_as_info()
        {
            var info = new List<string>(); var err = new List<string>();
            ApiCaller.Call(_u + "ok", "T", info.Add, err.Add);
            Assert.Equal(new[] { "ok" }, Calls());
            Assert.Contains(info, l => l.Contains("GET " + _u + "ok -> 200"));
            Assert.Empty(err);
        }

        [Fact]
        public void A_non_2xx_status_or_an_exception_is_logged_as_an_error()
        {
            var err = new List<string>();
            ApiCaller.Call(_u + "404", "T", null, err.Add);
            ApiCaller.Call(_u + "throw", "T", null, err.Add);
            Assert.Contains(err, l => l.Contains("HTTP 404"));
            Assert.Contains(err, l => l.Contains("failed: boom"));
        }

        [Fact]
        public void An_empty_url_does_nothing_and_an_invalid_one_is_not_called()
        {
            var err = new List<string>();
            ApiCaller.Call("  ", "T", null, err.Add);
            ApiCaller.Call("not a url", "T", null, err.Add);
            Assert.DoesNotContain(Sent, u => u == "not a url");
            Assert.Single(err);
        }

        // ── Input ────────────────────────────────────────────────────────────

        private static DigitalInputStateChangeEventArgs State(bool on)
            => (DigitalInputStateChangeEventArgs)Activator.CreateInstance(typeof(DigitalInputStateChangeEventArgs),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { on }, null);

        // An open input that already had its first state report (the baseline on attach), so the next one is a real change
        private PhidgetsInput MakeInput(int on, int off, params (int value, string path)[] calls)
        {
            var input = MakeFreshInput(on, off, calls);
            Toggle(input, false);   // the report Phidget22 makes on attach: calls nothing
            Assert.Empty(Calls());
            return input;
        }

        private PhidgetsInput MakeFreshInput(int on, int off, params (int value, string path)[] calls)
        {
            var input = Sim.Detached(() => new PhidgetsInput(Sim.NextSerial(), -1, 0, Sim.Connection, "test", on, off));
            input.ApiCalls = calls.Select(c => new ApiCallInst { Value = c.value, Url = _u + c.path }).ToList();
            return input;
        }

        private static void Toggle(PhidgetsInput input, bool on) => R.Call(input, "StateChange", new object(), State(on));

        [Fact]
        public void The_first_report_after_open_is_the_baseline_and_calls_nothing()
        {
            var input = MakeFreshInput(1, 0, (1, "on"), (0, "off"));

            Toggle(input, true);    // Phidget22's report of the current state on attach, e.g. at app start
            Toggle(input, false);   // a real change

            Assert.Equal(new[] { "off" }, Calls());
        }

        [Fact]
        public void After_a_detach_the_next_report_is_a_baseline_again()
        {
            var api = new InputApiCalls("T", null, null, new List<ApiCallInst> { new ApiCallInst { Value = 1, Url = _u + "on" } });

            api.OnState(0);   // baseline
            api.OnState(1);   // real: calls
            api.OnDetach();
            api.OnState(1);   // reattach report: baseline, no call

            Assert.Equal(new[] { "on" }, Calls());
        }

        [Fact]
        public void A_call_dropped_by_close_says_so_in_the_log()
        {
            ApiCaller.HoldMs = 150;
            var log = new List<string>();
            var hold = new ApiCallHold(log.Add);

            hold.Schedule("X", () => Sent.Enqueue(_u + "x"));
            hold.Cancel("mapping closed");

            Assert.Contains(log, l => l.Contains("X: mapping closed after") && l.Contains("not called"));
            Assert.DoesNotContain(log, l => l.Contains("changed again"));
        }

        [Fact]
        public void An_input_calls_the_url_of_the_value_it_sends()
        {
            var input = MakeInput(2, 0, (2, "on"), (0, "off"));

            Toggle(input, true);
            Toggle(input, false);
            Toggle(input, true);

            Assert.Equal(new[] { "on", "off", "on" }, Calls());
        }

        [Fact]
        public void An_input_calls_every_url_of_that_value_and_none_of_other_values()
        {
            var input = MakeInput(1, 0, (1, "a"), (1, "b"), (5, "never"));

            Toggle(input, true);
            Toggle(input, false);   // nothing configured for 0

            Assert.Equal(new[] { "a", "b" }, Calls());
        }

        [Fact]
        public async Task An_input_calls_only_after_holding_the_value_for_the_hold_time()
        {
            ApiCaller.HoldMs = 150;
            var input = MakeInput(1, 0, (1, "on"));

            Toggle(input, true);

            Assert.Empty(await CallsAfter(50));                 // not yet: still inside the hold time
            Assert.Equal(new[] { "on" }, await CallsAfter(400));
        }

        [Fact]
        public async Task A_bounce_shorter_than_the_hold_time_calls_only_the_value_that_stays()
        {
            ApiCaller.HoldMs = 150;
            var input = MakeInput(1, 0, (1, "on"), (0, "off"));

            Toggle(input, true);
            Toggle(input, false);   // back off at once: "on" never held

            Assert.Equal(new[] { "off" }, await CallsAfter(500));
        }

        [Fact]
        public async Task A_change_to_a_value_without_a_url_cancels_the_pending_call()
        {
            ApiCaller.HoldMs = 150;
            var input = MakeInput(1, 0, (1, "on"));

            Toggle(input, true);
            Toggle(input, false);   // nothing configured for 0, but "on" is dropped

            Assert.Empty(await CallsAfter(500));
        }

        [Fact]
        public void An_input_without_api_calls_calls_nothing()
        {
            var input = MakeInput(1, 0);
            input.ApiCalls = null;
            Toggle(input, true);
            Assert.Empty(Calls());
        }

        // ── Multi-Input ──────────────────────────────────────────────────────

        private PhidgetsMultiInput MakeMulti(Dictionary<string, int> mappings, Dictionary<string, string> paths)
            => Sim.Detached(() => new PhidgetsMultiInput(Sim.NextSerial(), -1, new[] { 14, 15 }, Sim.Connection, "system.switches.S_MULTI",
                   mappings, paths.ToDictionary(kv => kv.Key, kv => _u + kv.Value)));

        private static void Flip(PhidgetsMultiInput m, int index, bool on, bool resync = false)
            => R.Call(m, "HandleInputChanged", new object(), new InputChangedEventArgs(index, 14 + index, on, resync));

        [Fact]
        public void A_multi_input_calls_the_url_of_the_combination_it_reaches()
        {
            var m = MakeMulti(new Dictionary<string, int> { ["10"] = 0, ["00"] = 1, ["01"] = 2 },
                              new Dictionary<string, string> { ["10"] = "left", ["01"] = "right" });

            Flip(m, 0, true);    // 10
            Flip(m, 0, false);   // 00: no URL
            Flip(m, 1, true);    // 01

            Assert.Equal(new[] { "left", "right" }, Calls());
        }

        [Fact]
        public void A_combination_with_only_an_api_call_still_calls_it()
        {
            var m = MakeMulti(new Dictionary<string, int>(), new Dictionary<string, string> { ["11"] = "both" });
            var log = new LogCapture(m);

            Flip(m, 0, true);
            Flip(m, 1, true);    // 11

            Assert.Equal(new[] { "both" }, Calls());
            Assert.DoesNotContain(log.Info, l => l.Contains("--> Multi -"));   // nothing sent to ProSim
        }

        [Fact]
        public async Task A_combination_passed_through_quicker_than_the_hold_time_calls_nothing()
        {
            ApiCaller.HoldMs = 150;
            var m = MakeMulti(new Dictionary<string, int>(), new Dictionary<string, string> { ["10"] = "left", ["01"] = "right" });
            var log = new LogCapture(m);

            Flip(m, 0, true);    // 10 (passed through)
            Flip(m, 1, true);    // 11: no URL
            Flip(m, 0, false);   // 01: stays

            Assert.Equal(new[] { "right" }, await CallsAfter(500));
            // the skipped call is explained in the log, so a URL that is never called is not a mystery
            Assert.Contains(log.Info, l => l.Contains("channels 10: changed again after") && l.Contains("not called"));
        }

        [Fact]
        public async Task A_resync_that_changes_nothing_keeps_the_waiting_call()
        {
            ApiCaller.HoldMs = 150;
            var m = MakeMulti(new Dictionary<string, int>(), new Dictionary<string, string> { ["10"] = "left" });

            Flip(m, 0, true);                  // 10: real change, waiting
            Flip(m, 1, false, resync: true);   // the other channel reattaches, still off: combination unchanged

            Assert.Equal(new[] { "left" }, await CallsAfter(500));
        }

        [Fact]
        public void A_channels_first_report_after_open_is_a_resync()
        {
            var m = MakeMulti(new Dictionary<string, int>(), new Dictionary<string, string> { ["10"] = "left" });
            var item = R.Get<PhidgetsMultiInputItem[]>(m, "multiInputs")[0];

            R.Call(item, "StateChange", new object(), State(true));    // report on attach: "10" but no call
            R.Call(item, "StateChange", new object(), State(false));   // real: 00
            R.Call(item, "StateChange", new object(), State(true));    // real: 10

            Assert.Equal(new[] { "left" }, Calls());
        }

        [Fact]
        public void A_resync_on_attach_does_not_call_the_api()
        {
            var m = MakeMulti(new Dictionary<string, int> { ["10"] = 0 }, new Dictionary<string, string> { ["10"] = "left" });

            Flip(m, 0, true, resync: true);

            Assert.Empty(Calls());
        }
    }
}
