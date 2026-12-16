using System;

namespace NilFramework.Json;

// Explicit closed JSON schemas. No assembly scan, private access, runtime code
// generation or arbitrary reflection lookup is provided by this adapter.
public sealed class JsonMember
{
    public string Name { get; }
    public Type FieldType { get; }
    public bool IsField { get; }
    internal readonly Func<object, object> Getter;
    internal readonly Action<object, object> Setter;

    public JsonMember(string name, Type type, bool isField, Func<object, object> getter, Action<object, object> setter)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("A member name is required.", nameof(name));
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        if (getter == null && setter == null)
            throw new ArgumentException("A getter or setter is required.");
        Name = name;
        FieldType = type;
        IsField = isField;
        Getter = getter;
        Setter = setter;
    }

    public object GetValue(object target)
    {
        if (Getter == null)
            throw new NotSupportedException("No getter was registered.");
        return Getter(target);
    }

    public void SetValue(object target, object value)
    {
        if (Setter == null)
            throw new NotSupportedException("No setter was registered.");
        Setter(target, value);
    }
}

public sealed class JsonConstructor
{
    readonly Func<object> create;

    internal JsonConstructor(Func<object> create)
    {
        this.create = create;
    }

    public object Invoke(object[] arguments)
    {
        if (arguments != null && arguments.Length != 0)
            throw new System.Reflection.TargetParameterCountException();
        try
        {
            return create();
        }
        catch (Exception error)
        {
            throw new System.Reflection.TargetInvocationException(error);
        }
    }
}

public sealed class JsonMethod
{
    readonly JsonMember member;
    readonly bool setter;

    internal JsonMethod(JsonMember member, bool setter)
    {
        this.member = member;
        this.setter = setter;
    }

    public Type ReturnType => member.FieldType;

    public object Invoke(object target, object[] arguments)
    {
        int count = arguments == null ? 0 : arguments.Length;
        if (count != (setter ? 1 : 0))
            throw new System.Reflection.TargetParameterCountException();
        try
        {
            if (setter)
            {
                member.SetValue(target, arguments[0]);
                return null;
            }
            return member.GetValue(target);
        }
        catch (Exception error)
        {
            throw new System.Reflection.TargetInvocationException(error);
        }
    }
}

public static class JsonContracts
{
    sealed class Contract
    {
        internal readonly Type Type;
        internal readonly JsonConstructor Constructor;
        internal readonly JsonMember[] Members;

        internal Contract(Type type, Func<object> factory, JsonMember[] members)
        {
            Type = type;
            Constructor = factory == null ? null : new JsonConstructor(factory);
            Members = members;
        }
    }

    static Contract[] contracts = new Contract[32];
    static int count;
    static Type[] arrayTypes = new Type[32];
    static Func<int, Array>[] arrayFactories = new Func<int, Array>[32];
    static int arrayCount;

    public static void RegisterArray(Type elementType, Func<int, Array> factory)
    {
        if (elementType == null)
            throw new ArgumentNullException(nameof(elementType));
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));
        for (int i = 0; i < arrayCount; i++)
            if (arrayTypes[i] == elementType)
                throw new InvalidOperationException("An array factory is already registered.");
        if (arrayCount == arrayTypes.Length)
            throw new InvalidOperationException("The 32-array JSON schema limit was reached.");
        arrayTypes[arrayCount] = elementType;
        arrayFactories[arrayCount++] = factory;
    }

    public static Array CreateArray(Type elementType, int length)
    {
        if (elementType == null)
            throw new ArgumentNullException(nameof(elementType));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        for (int i = 0; i < arrayCount; i++)
            if (arrayTypes[i] == elementType)
            {
                var result = arrayFactories[i](length);
                if (result == null || result.Length != length || result.GetType().GetElementType() != elementType)
                    throw new InvalidOperationException("A JSON array factory returned an incompatible array.");
                return result;
            }
        throw new NotSupportedException("No closed JSON array factory was registered for this element type.");
    }

    public static void Register(Type type, Func<object> factory, JsonMember[] members)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        if (members == null)
            throw new ArgumentNullException(nameof(members));
        if (!type.IsClass || type.IsArray || type == typeof(string) || members.Length > 128)
            throw new ArgumentException("Only explicit bounded class schemas are supported.");
        if (Find(type) != null)
            throw new InvalidOperationException("A JSON schema for this type is already registered.");
        if (count == contracts.Length)
            throw new InvalidOperationException("The 32-type JSON schema limit was reached.");
        var copy = new JsonMember[members.Length];
        for (int i = 0; i < copy.Length; i++)
        {
            if (members[i] == null)
                throw new ArgumentException("A JSON member is null.");
            for (int j = 0; j < i; j++)
                if (members[j].Name == members[i].Name)
                    throw new ArgumentException("Duplicate JSON member name.");
            copy[i] = members[i];
        }
        contracts[count++] = new Contract(type, factory, copy);
    }

    static Contract Find(Type type)
    {
        for (int i = 0; i < count; i++)
            if (contracts[i].Type == type)
                return contracts[i];
        return null;
    }

    static Contract Required(Type type)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        return Find(type) ?? throw new NotSupportedException("No closed JSON schema was registered for this type.");
    }

    public static JsonConstructor Constructor(Type type) => Required(type).Constructor;

    public static object ReadProperty(JsonMember member, object target) =>
        new JsonMethod(member, false).Invoke(target, null);

    public static JsonMember[] Properties(Type type)
    {
        var contract = Required(type);
        int n = 0;
        for (int i = 0; i < contract.Members.Length; i++)
            if (!contract.Members[i].IsField && contract.Members[i].Getter != null)
                n++;
        var result = new JsonMember[n];
        n = 0;
        for (int i = 0; i < contract.Members.Length; i++)
            if (!contract.Members[i].IsField && contract.Members[i].Getter != null)
                result[n++] = contract.Members[i];
        return result;
    }

    public static JsonMember[] GetFields(Type type)
    {
        var contract = Required(type);
        int n = 0;
        for (int i = 0; i < contract.Members.Length; i++)
            if (contract.Members[i].IsField)
                n++;
        var result = new JsonMember[n];
        n = 0;
        for (int i = 0; i < contract.Members.Length; i++)
            if (contract.Members[i].IsField)
                result[n++] = contract.Members[i];
        return result;
    }

    static JsonMember Member(Type type, string name, bool field, bool insensitive)
    {
        var contract = Required(type);
        for (int i = 0; i < contract.Members.Length; i++)
        {
            var member = contract.Members[i];
            if (
                member.IsField == field
                && (insensitive ? member.Name.ToLower() == name.ToLower() : member.Name == name)
            )
                return member;
        }
        return null;
    }

    public static JsonMember GetField(Type type, string name) => Member(type, name, true, false);

    public static JsonMethod GetGetter(Type type, string name, bool insensitive)
    {
        var member = Member(type, name, false, insensitive);
        return member == null || member.Getter == null ? null : new JsonMethod(member, false);
    }

    public static JsonMethod GetSetter(Type type, string name, bool insensitive)
    {
        var member = Member(type, name, false, insensitive);
        return member == null || member.Setter == null ? null : new JsonMethod(member, true);
    }

    public static JsonMethod GetMethod(Type type, string name, bool insensitive)
    {
        if (name == null)
            throw new ArgumentNullException(nameof(name));
        if (name.StartsWith("get_"))
            return GetGetter(type, name.Substring(4), insensitive);
        if (name.StartsWith("set_"))
            return GetSetter(type, name.Substring(4), insensitive);
        return null;
    }
}
