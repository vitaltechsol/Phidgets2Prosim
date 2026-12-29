using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The optional "API call" of an Input / Multi-Input: a plain HTTP GET to a URL when the input reaches a value.
    /// Fire and forget: the switch never waits for it, and a failure is only logged.
    /// </summary>
    internal static class ApiCaller
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        /// <summary>How long an input must keep a value before its API call is made (see <see cref="ApiCallHold"/>).</summary>
        internal static int HoldMs = 250;

        /// <summary>Does the GET and returns the HTTP status code. Tests replace it to record calls instead.</summary>
        internal static Func<string, Task<int>> Send = async url =>
        {
            using (var response = await Http.GetAsync(url).ConfigureAwait(false))
                return (int)response.StatusCode;
        };

        /// <summary>What the editors say when an API call field holds something else than an http(s) URL.</summary>
        public const string InvalidUrlMessage = "An API call must be a full http:// or https:// URL, or empty.";

        /// <summary>An absolute http:// or https:// URL (the only kind an API call can use).</summary>
        public static bool IsValidUrl(string url) =>
            Uri.TryCreate(url?.Trim() ?? "", UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

        /// <summary>Calls <paramref name="url"/> in the background (nothing when it is empty) and logs the outcome.</summary>
        public static void Call(string url, string what, Action<string> info, Action<string> error)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            url = url.Trim();
            if (!IsValidUrl(url)) { error?.Invoke($"[API] {what}: not an http(s) URL, not called: {url}"); return; }
            _ = CallAsync(url, what, info, error);
        }

        private static async Task CallAsync(string url, string what, Action<string> info, Action<string> error)
        {
            try
            {
                int status = await Send(url).ConfigureAwait(false);
                if (status >= 200 && status < 300) info?.Invoke($"[API] {what}: GET {url} -> {status}");
                else error?.Invoke($"[API] {what}: GET {url} -> HTTP {status}");
            }
            catch (Exception ex)
            {
                var root = ex is AggregateException ? ex.GetBaseException() : ex;
                string reason = root is TaskCanceledException ? "timed out" : root.Message;
                error?.Invoke($"[API] {what}: GET {url} failed: {reason}");
            }
        }
    }

    /// <summary>
    /// One per input: an API call waits until the input has kept its new value for <see cref="ApiCaller.HoldMs"/>.
    /// Any change in the meantime (a bounce, a rotary passing through a position) cancels it.
    /// </summary>
    internal sealed class ApiCallHold
    {
        private readonly object _lock = new object();
        private readonly Action<string> _log;
        private int _generation;
        private string _pendingWhat;                       // the call waiting for its hold time (null = none)
        private readonly System.Diagnostics.Stopwatch _pendingFor = new System.Diagnostics.Stopwatch();

        /// <param name="log">Told when a waiting call is dropped because the input changed too soon (so a URL
        /// that is never called is explained in the log).</param>
        public ApiCallHold(Action<string> log = null) { _log = log; }

        /// <summary>The input changed: cancels the pending call and makes <paramref name="call"/> once the value has held.</summary>
        /// <param name="what">Names the call in the log line written if it is dropped.</param>
        public void Schedule(string what, Action call)
        {
            int ms = ApiCaller.HoldMs;
            int generation;
            lock (_lock)
            {
                DropPending();
                generation = ++_generation;
                if (ms > 0) { _pendingWhat = what; _pendingFor.Restart(); }
            }
            if (ms <= 0) { call(); return; }
            Task.Delay(ms).ContinueWith(_ =>
            {
                lock (_lock)
                {
                    if (_generation != generation) return;
                    _pendingWhat = null;
                }
                call();
            }, TaskScheduler.Default);
        }

        /// <summary>Drops the pending call: the input changed to something that calls nothing, or (with a
        /// <paramref name="reason"/> for the log, e.g. "mapping closed") it stopped for another reason.</summary>
        public void Cancel(string reason = null)
        {
            lock (_lock) { DropPending(reason); _generation++; }
        }

        private void DropPending(string reason = null)
        {
            if (_pendingWhat == null) return;
            long ms = _pendingFor.ElapsedMilliseconds;
            _log?.Invoke(reason == null
                ? $"[API] {_pendingWhat}: changed again after {ms} ms (needs {ApiCaller.HoldMs} ms), not called"
                : $"[API] {_pendingWhat}: {reason} after {ms} ms, not called");
            _pendingWhat = null;
        }
    }

    /// <summary>
    /// The API calls of one digital Input channel: used by <see cref="PhidgetsInput"/>, and by a <see cref="PhidgetsLink"/>
    /// that opens the Input's channel itself. Calls the URLs configured for the value the input sends, once it has held.
    /// </summary>
    internal sealed class InputApiCalls
    {
        private readonly string _name;
        private readonly Action<string> _info, _error;
        private readonly ApiCallHold _hold;
        // Phidget22 reports the current state each time the channel (re)attaches: at every start and after a hub comes
        // back. That first report is not a switch movement, so it only sets the baseline and calls nothing.
        private volatile bool _baselineKnown;

        public List<ApiCallInst> Calls { get; set; }

        public InputApiCalls(string name, Action<string> info, Action<string> error, List<ApiCallInst> calls = null)
        {
            _name = name; _info = info; _error = error; Calls = calls;
            _hold = new ApiCallHold(info);
        }

        /// <summary>False until the channel has reported its state after (re)attaching: that report is not a switch movement.</summary>
        public bool BaselineKnown => _baselineKnown;

        /// <summary>The channel reported a state; <paramref name="value"/> is what the input sends for it.</summary>
        public void OnState(int value)
        {
            if (!_baselineKnown) { _baselineKnown = true; return; }
            var urls = Calls?.Where(c => c != null && c.Value == value && !string.IsNullOrWhiteSpace(c.Url)).Select(c => c.Url).ToList();
            if (urls == null || urls.Count == 0) { _hold.Cancel(); return; }
            string what = $"{_name} value {value}";
            _hold.Schedule(what, () => { foreach (var url in urls) ApiCaller.Call(url, what, _info, _error); });
        }

        /// <summary>The channel detached: its next state report (on reattach) is a baseline again.</summary>
        public void OnDetach() { _baselineKnown = false; _hold.Cancel("connection lost"); }

        public void OnClose() => _hold.Cancel("mapping closed");
    }
}
