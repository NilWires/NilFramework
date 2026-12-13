# NilFramework documentation

This manual describes how to use NilFramework and the contracts applications
can rely on.

## Start here

[Examples](../samples/README.md) · [Hardware coverage](reference/hardware-coverage.md)

1. [Getting started](guides/getting-started.md): prerequisites, installation and the first project.
2. [Projects and builds](guides/projects-and-builds.md): profiles, toolchains and build outputs.
   [Boards](guides/boards.md) tells which cable to use, how the first image is loaded and where the console is.
   [Board pinouts](guides/board-pinout.md) describes physical connectors and the VS Code viewer.
3. [Device APIs](guides/device-apis.md): peripheral ownership and asynchronous operations.
   [Combined qualification](guides/hardware-qualification.md) describes the prepared G491 soak and its wiring.
   [Physical GPIO names](guides/pin-names.md) explains the platform-selected `Pins` constants.
4. [Native interop](guides/native-interop.md): calls, callbacks, strings and structs.
5. [Debugging](guides/debugging.md): C# breakpoints, native code and transport limits.
6. [Coming from .NET nanoFramework](guides/from-nanoframework.md): what is the same, what differs, the project properties and the steps to bring a program over.
7. [Libraries and compatibility](guides/libraries-and-compatibility.md): references, nanoFramework API compatibility and the execution model.

## Reference

- [Architecture](reference/architecture.md)
- [Language and runtime profile](reference/language-and-runtime.md)
- [Status and known limits](reference/status.md)
- [Peripheral release gates](reference/peripheral-readiness.md)
- [Validation levels](reference/validation.md)
