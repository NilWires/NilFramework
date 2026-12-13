# C# → C → C# callback

`Program.cs` registers a delegate with `NativeCallback.Register<Transform>`.
Its token crosses the C ABI; C invokes the registered managed target through
the runtime bridge. The registration roots both delegate and receiver across
GC, including after the registering method returns.

Dispose the registration to unsubscribe. A saved token must then be rejected.
An exception from the callback is retained for the managed caller; call
`ThrowIfFailed(status)` to rethrow it after native cleanup. Do not unwind a
managed exception through arbitrary C frames.

The sample requires its native callback fixture and returns 31 when all checks
pass: result, stale-token rejection, exception propagation and native cleanup.
`tooling/test-native-callbacks.py` exercises host and ARM models plus mixed
debugging. No physical wiring is needed for this computation fixture.

Supported string/struct marshaling and ownership are described in
[native interop](../../docs/guides/native-interop.md).
