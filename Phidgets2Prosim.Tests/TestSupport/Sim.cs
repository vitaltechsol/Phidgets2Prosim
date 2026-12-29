using System;
using System.Reflection;
using ProSimSDK;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// Stand-in for ProSim. An unconnected <see cref="ProSimConnect"/> accepts DataRefs and writes without throwing, and
    /// DataRef.updateFromSystem is what the SDK itself calls when ProSim pushes a value, so tests can feed values into
    /// the handlers exactly like the simulator would.
    /// </summary>
    internal static class Sim
    {
        public static readonly ProSimConnect ProSim = new ProSimConnect();

        /// <summary>What the devices get, as in the app with ProSim selected.</summary>
        public static readonly ISimConnection Connection = new SimRouter(ProSim);

        /// <summary>The ProSim DataRef behind a device's ref.</summary>
        public static DataRef Under(SimRef r) => ((SimRouter.RoutedRef)r).DataRef;

        static Sim()
        {
            DisablePhysicalOpens();
        }

        /// <summary>
        /// PhidgetDevice.OpenWithRetry (used by PhidgetsInput, PhidgetsVoltageInput, PhidgetsMultiInput and PhidgetsEncoder)
        /// blocks a pool thread in channel.Open(5000) up to 4 times per device (~23 s) when no hardware exists, and closing
        /// a channel that is mid-open can block inside Phidget22. Tests never have hardware, so swap its private
        /// concurrency gate for one with no permits: the open attempts queue forever without touching Phidget22, and the
        /// logic that runs after Open (event handlers) is driven directly by the tests.
        /// </summary>
        private static void DisablePhysicalOpens()
        {
            var gate = typeof(PhidgetDevice).GetField("OpenGate", BindingFlags.Static | BindingFlags.NonPublic);
            gate.SetValue(null, new System.Threading.SemaphoreSlim(0));
        }

        private static int _serial = 900000000;

        /// <summary>A serial number no real Phidget has, so channels opened by tests never attach.</summary>
        public static int NextSerial() => System.Threading.Interlocked.Increment(ref _serial);

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Push(SimRef r, object value) => Push(Under(r), value);
        public static void Store(SimRef r, object value) => Store(Under(r), value);

        /// <summary>Delivers a value to the DataRef as ProSim would (stores it and raises onDataChange).</summary>
        public static void Push(DataRef d, object value)
        {
            MarkValid(d);       // reading DataRef.value throws DataRefNotReady until the state is Valid
            try { typeof(DataRef).GetMethod("updateFromSystem", Any).Invoke(d, new[] { value }); }
            catch (TargetInvocationException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); }
        }

        /// <summary>Stores a value on the DataRef without raising its change event.</summary>
        public static void Store(DataRef d, object value)
        {
            MarkValid(d);
            typeof(DataRef).GetField("_value", Any).SetValue(d, value);
        }

        private static void MarkValid(DataRef d)
        {
            typeof(DataRef).GetField("<DataRefState>k__BackingField", Any).SetValue(d, DataRefStateEnum.Valid);
        }

        /// <summary>Calls a private "DataRef_onXxx(SimRef)" handler with a ref that holds the value.</summary>
        public static void Deliver(object target, string handler, string refName, object value)
        {
            var d = Connection.CreateRef(refName, 10);
            Store(d, value);
            R.Call(target, handler, d);
        }

        public static string UniqueVar(string prefix = "TestVar") => prefix + "_" + Guid.NewGuid().ToString("N");

        /// <summary>
        /// Runs <paramref name="create"/> on a pool thread. Several device constructors start an "async void Open()" retry loop
        /// (up to ~23 s when the device never attaches); xUnit keeps a test open until every async void started under its
        /// synchronization context has finished, so devices are created outside of it.
        /// </summary>
        public static T Detached<T>(Func<T> create)
        {
            // A dedicated thread with no SynchronizationContext. (Task.Run(...).GetResult() is not enough: Wait() may run the
            // queued task inline on the calling test thread, where xUnit's AsyncTestSyncContext is current.)
            T result = default(T);
            Exception error = null;
            var t = new System.Threading.Thread(() =>
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(null);
                try { result = create(); } catch (Exception ex) { error = ex; }
            }) { IsBackground = true };
            t.Start();
            t.Join();
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            return result;
        }

        public static void Detached(Action action) => Detached<object>(() => { action(); return null; });
    }
}
