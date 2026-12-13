# Architecture

NilFramework separates host compilation, portable execution and hardware services.

```mermaid
flowchart LR
    A[C# sources and libraries] --> B[Roslyn IL and portable PDB]
    B --> C[Host identity checks and closed-world analysis]
    C --> D[Typed verification and LLVM IR]
    D --> E[Native object code]
    E --> F[Linker]
    R[Portable C runtime] --> F
    P[Platform adapters and vendor SDK] --> F
    F --> G[Firmware image]
    D --> H[Host debug metadata]
```

## Responsibilities

The compiler reads managed metadata/IL, validates the selected subset, determines
reachable methods/types and emits native code through LLVM. Existing upstream
.NET type-system components are host dependencies, not an MCU CLR.

The portable runtime provides explicit contexts, arenas, precise GC roots,
exceptions and native-lifetime contracts. It does not depend on a particular
vendor namespace, board or SDK. Framework code supplies managed APIs; platform
adapters connect narrow native contracts to Pico SDK, ESP-IDF, STM32 HAL or Zephyr.

Compatibility facades preserve selected upstream public behavior. Platform file
selection/macros choose implementations without teaching the compiler GPIO/SPI
class names or adding application-specific board abstractions.

## Program and memory model

Programs are closed-world AOT images. Entry points and explicit exports seed
reachability; unsupported reachable functionality produces diagnostics. Concrete
generic specialization has finite budgets to prevent unbounded compilation.

Each managed execution context owns an explicitly configured arena. The GC is
precise, non-moving mark-and-sweep. Compiler-generated roots protect references
across allocations/calls; byrefs retain owners. Native handles, buffers, callbacks
and operations have explicit cleanup rules. Non-moving does not mean leak-free,
fragmentation-free or allocation-free.

Managed exceptions use an explicit pending/search/unwind protocol rather than
crossing arbitrary C/C++ frames. Cooperative scheduling and queued callbacks keep
managed work on the authorized owner context. IRQs do not freely enter the heap.

## Execution model

There is one managed context and no managed threads. Application logic is
driven by events and Task/await: a cooperative scheduler delivers timers, GPIO
and serial events and continuations, one at a time. Waiting for a peripheral
or for the network — a connection, data, a TLS handshake — releases the
scheduler instead of blocking the application. Native SDK tasks and workers
exist only inside platform adapters and never run managed code.

This is a deliberate choice, not a missing feature: sensors, actuators and
networking can work together without the application managing threads and
locks. Peripheral APIs stay close to nanoFramework to ease migration, but an
application that creates threads or parks `Main` in an infinite sleep has to
be adapted to this model.

## Complexity boundaries

Runtime ABI changes are explicit and versioned. Tool versions and profile inputs
are pinned; reports bind binaries and debug metadata by hash. Device services use
one ownership authority rather than independent facade registries. New layers
must solve a concrete problem, not prebuild a universal plugin or RTOS system.
