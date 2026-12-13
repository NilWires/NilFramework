# Native interop

NilFramework uses static native linking. A managed import names a native export;
it does not load an operating-system DLL on the microcontroller.

```csharp
using System.Runtime.InteropServices;

public static class NativeMath
{
    [DllImport("nilframework", EntryPoint = "my_add",
        CallingConvention = CallingConvention.Cdecl)]
    public static extern int Add(int left, int right);
}
```

```c
#include <stdint.h>

int32_t my_add(int32_t left, int32_t right)
{
    return left + right;
}
```

This example assumes the mathematical result fits Int32; C signed overflow has
different rules from unchecked managed arithmetic.

Include the source through the project SDK:

```xml
<ItemGroup>
  <NilFrameworkNativeSource Include="native/math.c" />
  <NilFrameworkNativeInclude Include="native/include" />
</ItemGroup>
```

Build C++ exports with `extern "C"`. Native libraries must match CPU, calling
convention, floating-point mode and available runtime dependencies. A prebuilt
archive for another platform is not automatically portable. Do not let C++
exceptions cross a managed/native boundary.

## Types and marshalling

Fixed-width numeric types use the supported scalar ABI. Strings and sequential
structs use explicit `NativeMarshalling`, not the in-memory managed object layout.
Use the generated `.interop.h` as the wire-contract authority for your build.
It defines signatures, padding and any required boundary helpers.

UTF-8 wire strings carry explicit lengths; managed strings remain UTF-16. Null,
empty and embedded NUL are distinct. Sequential structs may contain supported
nested fields. Ref/out copyback follows the marshalling contract and must not
partially update managed state after a failed conversion. Arbitrary reference
graphs, unrestricted unsafe pointers and desktop marshalling behavior are not implied.

The [MarshalInterop sample](https://github.com/NilWires/NilFramework/blob/main/samples/MarshalInterop/Program.cs) demonstrates
imports, exports, ref/out, strings, structs and callbacks. Match its generated
header to the same ELF and compiler version rather than copying a stale header.

## Callbacks and lifetime

Register numeric delegates with `NativeCallback.Register<T>` or supported
marshalled signatures with `NativeCallback.RegisterMarshalled<T>`. Registration
retains the delegate/target against GC. Pass the registration token through the
generated/native adapter contract; a managed delegate is not a general C function
pointer. Dispose registration when unsubscribing. Stale tokens must not call a
new handler by accident.

Direct callbacks require the authorized managed owner context. Native ISR/worker
producers deliver through the bounded SPSC queue; the owner drains messages,
executes managed handlers and performs completion cleanup. Stop producers before
clearing or destroying queue storage. Multiple producers need separate queues
or explicit external serialization.

Managed exceptions do not unwind arbitrary native stacks. Adapters return a
defined status and retain the exception for explicit retrieval/rethrow. Always
perform native cleanup on failure. A strong handle protects an object from
collection but does not transfer ownership of the runtime.
