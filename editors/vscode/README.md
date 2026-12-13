# NilFramework for Visual Studio Code

Create, build, load and debug C# applications for microcontrollers. The extension
includes the NilFramework SDK and uses a pinned board catalog to select the
build profile and compatible device connection.

## Getting started
Run **NilFramework: Show Board Pinout** to view and search the selected project's
connector map without accessing hardware. NUCLEO-G491RE includes all CN7/CN10
and Arduino contacts, aliases, configured roles and solder-bridge notes.
See [Board pinouts](../../docs/guides/board-pinout.md).


1. Install the VSIX with **Extensions: Install from VSIX**.
2. Open a trusted workspace and run **NilFramework: New Project**.
3. Choose the board profile and create the project.
4. Run **NilFramework: Build C# Project** to build for a model or the selected board.
5. Use **NilFramework: Load Project**, **NilFramework: Debug Project** and
   **NilFramework: Device Logs** as needed.

See [getting started](../../docs/guides/getting-started.md) for prerequisites and
[projects and builds](../../docs/guides/projects-and-builds.md) for catalog,
configuration and output details. Device discovery identifies candidates;
compatibility checks and available transports depend on the board profile.
Loading firmware is an explicit action.

## Debugging

C# source breakpoints, stepping, call stacks and bounded variable views are
available through the debug adapter. Hardware debugging uses the transport
selected by the profile. Instrumented RP2350 Debug firmware also supports
cooperative USB debugging without a probe. Native C USB debugging requires
explicit instrumentation points; it is not arbitrary instruction-level debugging.

Read the [debugging guide](../../docs/guides/debugging.md) for setup, supported
views and transport limits. Optimized-out locals cannot be reconstructed;
arbitrary C# expression evaluation, property execution and hot reload are not
implemented. Models do not establish hardware timing or peripheral correctness.

## Advanced configuration

For an existing ELF, use a `nilframework` launch configuration. A successful
`buildReport` can select its ELF and compiler map and reject stale artifacts.
With explicit paths, supply the ELF-bound `.nilframework.json` map when it cannot
be found beside the ELF. Configure the GDB target or USB port for hardware;
a firmware build alone does not imply that a USB agent is present.

```json
{
  "type": "nilframework",
  "request": "launch",
  "name": "NilFramework: model",
  "program": "${workspaceFolder}/artifacts/app.elf",
  "debugMap": "${workspaceFolder}/artifacts/app.nilframework.json",
  "model": true,
  "modelArguments": [7, 5],
  "stopOnEntry": true
}
```

This low-level model configuration is for a computation-only entry with matching
arguments. Managed-object entries require a native harness that initializes the
runtime context. Prefer the project commands for normal application work.

## Development

The extension has no npm runtime dependencies. Build an offline VSIX with
`python tooling/package-vscode.py --output <external-directory>` from the
repository root. The default package includes the SDK; `--without-sdk` is only a
developer contract package. Packaging does not publish or install the extension.

The [manual](../../docs/README.md) describes current usage.
