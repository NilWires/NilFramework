# Language and runtime profile

NilFramework consumes Roslyn-produced IL, but that does not imply support for
every C# construct or desktop runtime API. Some features lower to ordinary IL;
others require explicit framework/runtime contracts. Verification is based on
reachable code and the selected profile.

## Implemented areas

- Integer and floating-point arithmetic, control flow and method calls.
- Managed objects, constructors, fields, references, arrays and UTF-16 strings.
- Value types, owner-tracked byref operations, byref returns and boxing.
- Inheritance, virtual/interface dispatch and concrete generic specialization.
- Static initialization and bounded framework/reference assemblies.
- Exceptions, catch/finally, user exception types and two-pass cross-frame filters.
- Managed delegates, native callback registration and explicit marshalling.
- Cooperative Task/await, joins, cancellation, timers and event delivery within
  the supported API contracts.
- Bounded Type/enum metadata and selected parsing/formatting APIs.

This list identifies implementation areas, not universal coverage of all
overloads, layouts, generic constructions or platform backends. In particular,
an API type being present does not prove all of its methods are callable.

## Memory and errors

The runtime uses caller-owned contexts and configured arenas. GC roots must be
published before collection; native-held managed references need strong handles.
Buffers used asynchronously must remain retained until terminal cleanup. Dispose
is deterministic resource management; applications must not depend on a desktop
finalizer thread to release native resources.

OOM has an allocation-independent emergency path. Invalid internal root/ABI
state may trap rather than become a normal managed exception. Stack reservations
and arena limits are configured budgets, not proof that a workload fits them.

## Explicit exclusions

Full reflection, dynamic IL/assembly loading, Reflection.Emit and a runtime JIT
are outside the compact profile. Bounded `System.Type` functionality does not
permit arbitrary reflection/invocation. Managed multithreading, unrestricted
unsafe code and arbitrary desktop BCL implementations are not implied.

Native-sized integers and supported unsafe operations follow bounded verifier
rules. A pointer must not be used to bypass GC ownership or reinterpret arbitrary
managed layouts as vendor structs. Check exact signatures and rejection cases
when designing a new interop surface.

Runtime ABI is currently **5**. Rebuild compatible managed/native artifacts and
their debug maps together; identical ABI numbers do not override changed input
hashes or incompatible platform calling conventions.
