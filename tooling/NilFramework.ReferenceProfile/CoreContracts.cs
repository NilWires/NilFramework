using Mono.Cecil;

internal static class CoreContracts
{
    internal static bool IsContract(string name) =>
        name
            is "System.Reflection.MemberInfo"
                or "System.Reflection.MethodBase"
                or "System.Reflection.MethodInfo"
                or "System.Type"
                or "System.RuntimeTypeHandle"
                or "System.Nullable`1"
                or "System.Nullable"
                or "System.StringSplitOptions"
                or "System.TypeCode"
                or "System.EventArgs"
                or "System.Action`1"
                or "System.Action`2"
                or "System.Action`3"
                or "System.Action`4"
                or "System.Func`1"
                or "System.Func`2"
                or "System.Func`3"
                or "System.Func`4"
                or "System.Func`5"
                or "System.Comparison`1"
                or "System.Predicate`1"
                or "System.Converter`2"
                or "System.EventHandler`1"
                or "System.EventHandler"
                or "System.IEquatable`1"
                or "System.Collections.IEqualityComparer"
                or "System.Collections.Generic.IEqualityComparer`1"
                or "System.Collections.IEnumerable"
                or "System.Collections.IEnumerator"
                or "System.Collections.ICollection"
                or "System.Collections.IList"
                or "System.Collections.IComparer"
                or "System.Collections.Generic.IEnumerable`1"
                or "System.Collections.Generic.IEnumerator`1"
                or "System.Collections.Generic.ICollection`1"
                or "System.Collections.Generic.IList`1"
                or "System.Collections.Generic.IReadOnlyCollection`1"
                or "System.Collections.Generic.IReadOnlyList`1"
                or "System.Collections.Generic.IComparer`1";

    internal static void Canonicalize(AssemblyDefinition assembly, string destination)
    {
        var module = assembly.MainModule;
        var core = module.AssemblyReferences.Single(a => a.Name == "System.Runtime");
        TypeReference Map(TypeReference t)
        {
            if (t is GenericParameter)
                return t;
            if (t is GenericInstanceType g)
            {
                var r = new GenericInstanceType(Map(g.ElementType));
                foreach (var argument in g.GenericArguments)
                    r.GenericArguments.Add(Map(argument));
                return r;
            }
            if (t is ArrayType a)
                return new ArrayType(Map(a.ElementType), a.Rank);
            if (t is ByReferenceType b)
                return new ByReferenceType(Map(b.ElementType));
            if (IsContract(t.FullName))
            {
                var r = new TypeReference(t.Namespace, t.Name, module, core, t.IsValueType);
                foreach (var p in t.GenericParameters)
                    r.GenericParameters.Add(new GenericParameter(p.Name, r));
                return r;
            }
            return t;
        }
        MethodReference Method(MethodReference m)
        {
            var r = new MethodReference(m.Name, Map(m.ReturnType), Map(m.DeclaringType))
            {
                HasThis = m.HasThis,
                CallingConvention = m.CallingConvention,
            };
            foreach (var p in m.Parameters)
                r.Parameters.Add(new ParameterDefinition(Map(p.ParameterType)));
            return r;
        }
        foreach (var t in module.Types.ToArray())
            if (IsContract(t.FullName))
                module.Types.Remove(t);
        foreach (var t in module.GetTypes())
        {
            if (t.BaseType != null)
                t.BaseType = Map(t.BaseType);
            foreach (var i in t.Interfaces)
                i.InterfaceType = Map(i.InterfaceType);
            foreach (var f in t.Fields)
                f.FieldType = Map(f.FieldType);
            foreach (var p in t.Properties)
            {
                p.PropertyType = Map(p.PropertyType);
                foreach (var a in p.Parameters)
                    a.ParameterType = Map(a.ParameterType);
            }
            foreach (var e in t.Events)
                e.EventType = Map(e.EventType);
            foreach (var m in t.Methods)
            {
                m.ReturnType = Map(m.ReturnType);
                foreach (var p in m.Parameters)
                    p.ParameterType = Map(p.ParameterType);
                for (int i = 0; i < m.Overrides.Count; i++)
                    m.Overrides[i] = Method(m.Overrides[i]);
                foreach (var g in m.GenericParameters)
                foreach (var c in g.Constraints)
                    c.ConstraintType = Map(c.ConstraintType);
            }
            foreach (var g in t.GenericParameters)
            foreach (var c in g.Constraints)
                c.ConstraintType = Map(c.ConstraintType);
        }
        assembly.Write(destination);
    }
}
