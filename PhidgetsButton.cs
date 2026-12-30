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

        /// <summary>The type a Button mapping works as: a Link switch is only ever on or off, so it can't be SendOnce.</summary>
        public static ButtonType TypeOf(PhidgetsButtonInst inst)
            => inst.Type == ButtonType.SendOnce && LinkNames.IsVariableMode(inst) ? ButtonType.Momentary : inst.Type;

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

    /// <summary>What a sidebar button does when it is pressed and let go, by its <see cref="ButtonType"/> (UI thread).</summary>
    internal sealed class ButtonPress
    {
        private readonly Action _on, _off;
        private bool _down;

        /// <param name="isOn">Starts on without sending anything (a toggle that was already on).</param>
        public ButtonPress(ButtonType type, Action on, Action off, bool isOn = false)
        {
            Type = type; _on = on; _off = off; IsOn = isOn;
        }

        public ButtonType Type { get; }
        /// <summary>Momentary: held down. Toggle: turned on. SendOnce: never.</summary>
        public bool IsOn { get; private set; }
        /// <summary>Raised when <see cref="IsOn"/> changed.</summary>
        public event Action Changed;

        public void Press()
        {
            if (_down) return;
            _down = true;
            if (Type == ButtonType.SendOnce) _on();
            else if (IsOn) TurnOff();   // a toggle's second click
            else { Set(true); _on(); }
        }

        /// <summary>The press ended, in whatever way. Only a momentary button does something then.</summary>
        public void Release()
        {
            if (!_down) return;
            _down = false;
            if (Type == ButtonType.Momentary) TurnOff();
        }

        /// <summary>Turns it off if it is on, sending the off value.</summary>
        public void TurnOff()
        {
            if (!IsOn) return;
            Set(false);
            _off();
        }

        /// <summary>Off again without sending anything.</summary>
        public void Forget() => Set(false);

        private void Set(bool on)
        {
            if (IsOn == on) return;
            IsOn = on;
            Changed?.Invoke();
        }
    }
}
