# Validation levels

Every support statement should identify what ran and what was substituted.

| Level | What it establishes | What it does not establish |
| --- | --- | --- |
| API/source build | Names, signatures and host compiler acceptance | AOT support or runtime behavior |
| AOT emission | Reachability/verifier/lowering acceptance | Correct execution or working hardware |
| CPU model | Generated code and runtime behavior under that harness | Real SDK startup, electrical behavior or physical timing |
| SDK build/link | Compatibility with actual vendor headers/libraries and linker budgets | Successful boot or peripheral execution |
| Hardware scenario | The recorded image, board, wiring and observed behavior | Every device mode, board variant or long-term reliability |

SDK doubles exercise production adapter logic while replacing SDK calls. They
are useful, but differ from running the complete vendor SDK in an emulator.
A debugger test can likewise use real GDB while its target/transport is modeled.

## Resource measurements

Distinguish Flash load size, ELF/UF2 container size, static RAM, reserved heap,
reserved stacks and observed live peaks. A fixed arena's capacity is not live
object consumption. A CPU-model stack peak excludes unmodeled SDK, IRQ, startup
and USB code unless the report explicitly includes them. An observed peak is not
automatically a worst-case bound.

## Reliability and performance

Record duration, iterations, GC modes, ownership/cleanup checks and failure
injection. Repeated successful cancellation/restart with stable handles does
not prove absence of every possible leak. CPU cycle measurements do not directly
measure electrical signal frequency. Compare native and managed paths with
equivalent validation/ownership contracts.

## Reproduction

Preserve pinned upstream revisions, compiler/tool versions, build/profile hashes,
image/debug-map pairing, board identity and wiring. Keep raw logs alongside
summaries. Historical reports preserve their original paths and assumptions;
follow the current [user guides](../README.md) for normal project creation.
