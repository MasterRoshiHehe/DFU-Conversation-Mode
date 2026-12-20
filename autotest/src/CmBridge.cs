// CM Auto Test: reflection bridge to Conversation Mode.
// CM is reached only by reflection (no compile-time reference): CM's assembly name changes between builds and DFU has no
// assembly resolver for mods, and a missing or renamed member must become a SKIP line in the report, never a crash.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CMAutoTest
{
    public static class Cm
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
        static Assembly asm;
        static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();

        public static Assembly Asm
        {
            get
            {
                if (asm != null) return asm;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    try { if (a.GetType("ConversationMode.ConversationModeMain", false) != null) { asm = a; break; } } catch { }
                return asm;
            }
        }

        public static bool Present { get { return Asm != null; } }

        // "Events" -> ConversationMode.Events; full names are accepted too.
        public static Type T(string name)
        {
            Type t;
            if (types.TryGetValue(name, out t)) return t;
            if (Asm != null)
            {
                t = Asm.GetType(name.Contains(".") ? name : "ConversationMode." + name, false);
                if (t == null && !name.Contains("."))
                    foreach (var x in SafeTypes()) if (x.Name == name) { t = x; break; }
            }
            types[name] = t;
            return t;
        }

        static Type[] SafeTypes()
        {
            try { return Asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { var l = new List<Type>(); foreach (var x in e.Types) if (x != null) l.Add(x); return l.ToArray(); }
        }

        public static MethodInfo M(string type, string method, int argCount = -1)
        {
            Type t = T(type);
            if (t == null) return null;
            foreach (var m in t.GetMethods(All))
                if (m.Name == method && (argCount < 0 || m.GetParameters().Length == argCount)) return m;
            return null;
        }

        public static bool Has(string type, string member)
        {
            Type t = T(type);
            if (t == null) return false;
            return t.GetMember(member, All).Length > 0;
        }

        // Static call. Throws MissingMemberException when the member is not there (callers turn that into SKIP).
        public static object Call(string type, string method, params object[] args)
        {
            MethodInfo m = M(type, method, args == null ? 0 : args.Length);
            if (m == null) throw new MissingMemberException(type + "." + method + "(" + (args == null ? 0 : args.Length) + " args) not found in CM");
            try { return m.Invoke(null, args); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        public static object CallOn(object inst, string method, params object[] args)
        {
            if (inst == null) throw new ArgumentNullException("instance for " + method);
            foreach (var m in inst.GetType().GetMethods(All))
                if (m.Name == method && m.GetParameters().Length == (args == null ? 0 : args.Length))
                {
                    try { return m.Invoke(inst, args); }
                    catch (TargetInvocationException e) { throw e.InnerException ?? e; }
                }
            throw new MissingMemberException(inst.GetType().Name + "." + method + " not found");
        }

        public static object Get(string type, string member) { return GetOn(null, T(type), member); }

        public static object GetOn(object inst, Type t, string member)
        {
            if (t == null) throw new MissingMemberException("type for " + member + " not found");
            var f = t.GetField(member, All);
            if (f != null) return f.GetValue(inst);
            var p = t.GetProperty(member, All);
            if (p != null) return p.GetValue(inst, null);
            throw new MissingMemberException(t.Name + "." + member + " not found");
        }

        public static object GetOn(object inst, string member) { return GetOn(inst, inst == null ? null : inst.GetType(), member); }

        public static void Set(string type, string member, object value)
        {
            Type t = T(type);
            if (t == null) throw new MissingMemberException(type + " not found");
            var f = t.GetField(member, All);
            if (f != null) { f.SetValue(null, value); return; }
            var p = t.GetProperty(member, All);
            if (p != null && p.CanWrite) { p.SetValue(null, value, null); return; }
            throw new MissingMemberException(type + "." + member + " not found or read-only");
        }

        public static void SetOn(object inst, string member, object value)
        {
            if (inst == null) throw new ArgumentNullException("instance for " + member);
            Type t = inst.GetType();
            var f = t.GetField(member, All);
            if (f != null) { f.SetValue(inst, value is IConvertible && f.FieldType.IsPrimitive ? Convert.ChangeType(value, f.FieldType) : value); return; }
            var p = t.GetProperty(member, All);
            if (p != null && p.CanWrite) { p.SetValue(inst, value, null); return; }
            throw new MissingMemberException(t.Name + "." + member + " not found or read-only");
        }

        // Static call with out/ref parameters: args are written back (out values readable afterwards).
        public static object CallArgs(string type, string method, object[] args)
        {
            MethodInfo m = M(type, method, args.Length);
            if (m == null) throw new MissingMemberException(type + "." + method + "(" + args.Length + " args) not found in CM");
            try { return m.Invoke(null, args); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        // A static call picking the overload whose parameter types match (by position, null = any reference type).
        public static object CallTyped(string type, string method, Type[] sig, params object[] args)
        {
            Type t = T(type);
            if (t == null) throw new MissingMemberException(type + " not found");
            foreach (var m in t.GetMethods(All))
            {
                if (m.Name != method) continue;
                var ps = m.GetParameters();
                if (ps.Length != sig.Length) continue;
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++) if (sig[i] != null && ps[i].ParameterType != sig[i]) ok = false;
                if (!ok) continue;
                try { return m.Invoke(null, args); }
                catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
            throw new MissingMemberException(type + "." + method + " with that signature not found");
        }

        public static T2 TryGet<T2>(string type, string member, T2 fallback)
        {
            try { object o = Get(type, member); return o is T2 ? (T2)o : fallback; } catch { return fallback; }
        }

        public static object Main { get { try { return Get("ConversationModeMain", "Instance"); } catch { return null; } } }

        // CMTest hook API version (0 = the CM build has no CMTest hooks).
        public static int ApiVersion
        {
            get
            {
                if (T("CMTest") == null) return 0;
                try { return Convert.ToInt32(Get("CMTest", "ApiVersion")); } catch { return 1; }
            }
        }
    }
}
