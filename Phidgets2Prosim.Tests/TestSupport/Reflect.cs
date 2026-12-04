using System;
using System.Reflection;

namespace Phidgets2Prosim.Tests
{
    /// <summary>Reflection helpers for reaching the private state / handlers of the device classes (they have no public seams).</summary>
    internal static class R
    {
        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static FieldInfo FindField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, All | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        private static PropertyInfo FindProp(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var p = t.GetProperty(name, All | BindingFlags.DeclaredOnly);
                if (p != null) return p;
            }
            return null;
        }

        public static T Get<T>(object o, string name)
        {
            var f = FindField(o.GetType(), name);
            if (f != null) return (T)f.GetValue(o);
            var p = FindProp(o.GetType(), name);
            if (p != null) return (T)p.GetValue(o);
            throw new MissingMemberException(o.GetType().Name, name);
        }

        public static void Set(object o, string name, object value)
        {
            var f = FindField(o.GetType(), name);
            if (f != null) { f.SetValue(o, value); return; }
            var p = FindProp(o.GetType(), name);
            if (p != null) { p.SetValue(o, value); return; }
            throw new MissingMemberException(o.GetType().Name, name);
        }

        /// <summary>Invokes a (private) instance method; the real exception is rethrown instead of a TargetInvocationException.</summary>
        public static object Call(object o, string name, params object[] args)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var m = FindMethod(t, name, args);
                if (m == null) continue;
                try { return m.Invoke(m.IsStatic ? null : o, args); }
                catch (TargetInvocationException ex)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                }
            }
            throw new MissingMethodException(o.GetType().Name, name);
        }

        public static object CallStatic(Type type, string name, params object[] args)
        {
            var m = FindMethod(type, name, args);
            if (m == null) throw new MissingMethodException(type.Name, name);
            try { return m.Invoke(null, args); }
            catch (TargetInvocationException ex)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            }
            return null;
        }

        private static MethodInfo FindMethod(Type t, string name, object[] args)
        {
            foreach (var m in t.GetMethods(All | BindingFlags.DeclaredOnly))
            {
                if (m.Name != name) continue;
                var ps = m.GetParameters();
                if (ps.Length != args.Length) continue;
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++)
                    ok = args[i] == null ? !ps[i].ParameterType.IsValueType : ps[i].ParameterType.IsInstanceOfType(args[i]);
                if (ok) return m;
            }
            return null;
        }

        /// <summary>Creates an instance without running its constructor (so no hardware / ProSim is touched). Field initialisers do NOT run.</summary>
        public static T Bare<T>() => (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
    }
}
