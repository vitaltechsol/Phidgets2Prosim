using Phidget22;
using ProSimSDK;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Phidgets2Prosim
{
    internal class PhidgetsButton : PhidgetDevice
    {
        public string Name { get; set; }
        public object InputValue { get; set; }
        public object OffInputValue { get; set; } = 0;

        public PhidgetsButton(int index, string name, ProSimConnect connection, string prosimDataRef, object inputValue, object offInputValue)
        {
            ProsimDataRef = prosimDataRef;
            Connection = connection;
            OffInputValue = offInputValue ?? 0;
            InputValue = inputValue;
            Name = name;

            SendInfoLog("->****Attached " + prosimDataRef + " to button: " + index);
        }

        /// <summary>
        /// The ProSim ref a Button mapping writes to: a full name ("system.…") is used as is, a short one is a switch
        /// ("S_GP" → "system.switches.S_GP").
        /// </summary>
        public static string FullRef(string prosimDataRef)
        {
            string r = (prosimDataRef ?? "").Trim();
            return r.StartsWith("system.", StringComparison.OrdinalIgnoreCase) ? r : ProsimRefCatalog.Switches + r;
        }

        /// <summary>Lets go of the ProSim ref this button writes to (when it is no longer used).</summary>
        public void Release() => ReleaseRefs();

        public void StateChangeOn(object sender, EventArgs e)
        {
            var dataRef = WriteRef(ProsimDataRef);   // one per button, kept: not one per press
            try
            {
                SendInfoLog($"--> Button Ref On: {ProsimDataRef} - inputValue: {InputValue}");
                dataRef.value = InputValue;
            }
            catch (System.Exception ex)
            {
                SendErrorLog("Error: Button " + ProsimDataRef + " - Value:" + InputValue);
                SendErrorLog(ex.ToString());
                Debug.WriteLine("Error: Button " + ProsimDataRef + " - Value:" + InputValue);
                Debug.WriteLine(ex.ToString());
            }
        }
        public void StateChangeOff(object sender, EventArgs e)
        {
            var dataRef = WriteRef(ProsimDataRef);   // one per button, kept: not one per press
            try
            {
                SendInfoLog($"--> Button Ref Off: {ProsimDataRef} - offInputValue {OffInputValue}");
                dataRef.value = OffInputValue;
            }
            catch (System.Exception ex)
            {
                SendErrorLog("Error: Button " + ProsimDataRef + " - Value:" + OffInputValue);
                SendErrorLog(ex.ToString());
                Debug.WriteLine("Error: Button " + ProsimDataRef + " - Value:" + OffInputValue);
                Debug.WriteLine(ex.ToString());
            }
        }

    }
}
