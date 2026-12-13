# Libraries and compatibility

nanoFramework is NilFramework's primary ecosystem reference. Compatibility is
there to ease migration: peripheral and driver APIs follow nanoFramework, and
selected upstream driver sources compile and preserve tested behavior against a
defined profile. The execution model is NilFramework's own. Applications and
network libraries that create threads, or rely on a handler running while
`Main` is in a finite sleep, have to be adapted to events and Task/await. None of this means binary
compatibility with nanoFramework firmware, its CLR or arbitrary prebuilt
assemblies.

GHI TinyCLR is a secondary direction. Its APIs and ownership rules differ; a
complete TinyCLR facade is not currently implemented. Namespace aliases alone
cannot resolve conflicting return types, partial-transfer semantics or resource
ownership contracts.

## Shared framework references

Build libraries against the framework reference package appropriate to the
platform/profile. Applications link the corresponding implementation assembly.
One framework owns `System.*` types across the dependency closure; do not compile
copies of framework sources into each library and then combine the results.

Separate C# projects use ordinary `ProjectReference` dependencies. The host linker
checks assembly identities, closure and portable PDBs before normalizing IL for
closed-world AOT. DLL loading, ILRepack and source-assembly metadata are not added
to the MCU. Dependencies must contain profile-compatible IL and reachable APIs.

## Adapting an existing driver

1. Pin the upstream revision and retain its license.
2. Build against the selected reference profile and resolve compile-time gaps.
3. Run AOT verification; successful Roslyn compilation is not sufficient.
4. Execute behavior checks against an independent model/oracle where possible.
5. Validate the actual adapter, wiring and device on hardware separately.

Record necessary upstream patches explicitly. A patched driver is not an
unchanged-source compatibility result. Keep application wiring/bootstrap separate
from driver logic. Passing a modeled sensor scenario does not establish every
mode, error path or timing requirement of that device.

## Blocking and the cooperative scheduler

There are no managed threads. Event handlers, timers and Task continuations run
only while the scheduler is serviced. A finite `Thread.Sleep` blocks the single
managed context without servicing it, so no handler runs during the delay.
To wait and let handlers run, use a `WaitHandle.WaitOne` or a loop around
`Scheduler.RunOnce()`.

`Thread.Sleep(Timeout.Infinite)`, the way a nanoFramework program parks
`Main`, depends on the project:

- With `<NilFrameworkParkOnInfiniteSleep>true</NilFrameworkParkOnInfiniteSleep>`,
  which the project wizard writes into new projects, `Main` stays in that
  call and the scheduler is serviced from it: handlers, timers and
  continuations go on running. This applies to a call written with the
  constant; a timeout computed at run time that turns out to be infinite, and
  a call from inside a handler, are refused as below.
- Without the property the call is rejected with `NotSupportedException`
  ("Infinite thread suspension is outside this profile."). The sample test
  suites rely on this refusal to get control back from a sample's `Main`.

## Unsupported features

Unsupported reachable APIs and IL should fail explicitly rather than become
silent no-ops. Full desktop reflection, runtime assembly loading, arbitrary
managed threading and desktop BCL/NuGet compatibility are not provided by the
compact profile. See the [language/runtime reference](../reference/language-and-runtime.md)
and [status](../reference/status.md) before selecting dependencies.
