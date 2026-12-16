using System;

namespace NilFramework.Interop;

/// <summary>Opt in to generated frame-based UTF-8/struct C ABI. See generated .interop.h.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeMarshallingAttribute : Attribute { }

/// <summary>Export a static managed method using the generated frame-based C ABI.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeExportAttribute : Attribute
{
    public NativeExportAttribute(string entryPoint) { }
}
