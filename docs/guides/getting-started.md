# Getting started

NilFramework compiles a C# application into native firmware. You can build
it and run it on a CPU model on the PC before you connect a board.

## What you need

- Windows x64 (developed and tested on Windows 11). Other hosts have not
  been tried.
- [Visual Studio Code](https://code.visualstudio.com/) 1.90 or later.
- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0),
  x64. The tools of the extension are .NET programs.
- [Python](https://www.python.org/downloads/windows/) 3.13 x64 and
  [Git](https://git-scm.com/download/win). The extension runs its build
  tools with Python and fetches board catalogs with Git.
- For a board: its USB cable, and the driver of its debug probe if it has
  one (ST-LINK, J-Link). [Boards](boards.md) says what each board needs.

LLVM and the compiler of the chip are not prerequisites: **Prepare Tools**
(below) installs the pinned versions into your user profile. It does not install USB drivers and does not accept the licence of
a vendor tool for you.

## Install

1. Open the [releases](https://github.com/NilWires/NilFramework/releases) of
   the repository and download `nilframework-debug-<version>.vsix` and
   `SHA256SUMS.txt` of the newest release. Compare the checksum of the file
   with the one in `SHA256SUMS.txt`.
2. In VS Code run **Extensions: Install from VSIX...** from the Command
   Palette (`Ctrl+Shift+P`) and choose the file. From a terminal:
   `code --install-extension nilframework-debug-<version>.vsix`.

The extension contains the SDK: the compiler, the runtime, the framework
sources and the board profiles. You do not need a checkout of this
repository. To update, install the VSIX of a newer release the same way.

## Create and build a project

1. Open a folder you trust in VS Code. Builds and device operations are not
   available in an untrusted workspace.
2. Run **NilFramework: New Project**, choose a board, then a name and a
   folder. Open the folder that was created.
3. Run **NilFramework: Check Tools**. If something is missing, run
   **NilFramework: Prepare Tools** and wait for it; the first time it
   downloads LLVM and the compiler of the chip.
4. Run **NilFramework: Build C# Project**.

The new project allocates an object, runs the garbage collector and returns
a value:

```csharp
namespace DeviceApp;

public static class Program
{
    private sealed class Cell { public int Value; }

    public static int Main()
    {
        var cell = new Cell { Value = 42 };
        System.GC.Collect();
        return cell.Value;
    }
}
```

The namespace is the project name you chose. The entry point is a static
`Main` that returns `int` or `void`; `Main(string[] args)` is accepted and
receives `null`.

## Run without a board

Set `nilframework.buildTarget` to `model` in the settings of the workspace
and build. The project is compiled for the CPU of its board and executed on
a model of that CPU on the PC.

The model checks the generated code and the runtime. It does not start the
vendor's SDK and has no pins, so it says nothing about a peripheral, timing
or wiring.

## Load it into a board

1. Connect the board as [boards](boards.md) describes; for some boards the
   first load needs a button held.
2. Set `nilframework.buildTarget` back to `auto`.
3. Run **NilFramework: Detect Connected Devices**, and **NilFramework:
   Select Device** if more than one is listed. Check the serial number: a
   USB name alone does not tell which board it is.
4. Run **NilFramework: Load Project**.
5. Run **NilFramework: Device Logs** to see what the program prints with
   `Console.WriteLine`.

**NilFramework: Debug Project** builds a Debug image, loads it and starts a
debug session with breakpoints in C#. Read [debugging](debugging.md) for
what each connection can do.

## When something is refused

NilFramework refuses at build time what it cannot run, and names the method.
The usual first cases:

- `new Thread(...)`: there are no managed threads. Use a timer, an event or
  `async`/`await`; see
  [blocking and the scheduler](libraries-and-compatibility.md#blocking-and-the-cooperative-scheduler).
- `Reachable method instance budget exceeded`: the program is larger than
  the default limit of compiled methods. Raise it in the project:
  `<NilFrameworkMaxMethods>1024</NilFrameworkMaxMethods>`.
- `List<T>`, `Dictionary<,>` or `Task` reported as outside the profile: the
  project lacks `<NilFrameworkCollections>true</NilFrameworkCollections>` or
  `<NilFrameworkTasks>true</NilFrameworkTasks>`. New projects have both; see
  [project properties](from-nanoframework.md#project-properties-you-are-likely-to-need).
- An API that exists in .NET but not here: see
  [unsupported features](libraries-and-compatibility.md#unsupported-features).
- A pin that cannot be opened (`ArgumentException`): the board profile lists
  the pins a program may use; see [board pinouts](board-pinout.md).

## Next

- [Projects and builds](projects-and-builds.md): project properties, the
  managed heap, the command line.
- [Device APIs](device-apis.md): GPIO, buses, events, asynchronous
  operations, displays.
- [Native interop](native-interop.md): C and C++ in the same firmware.
- [Status and limits](../reference/status.md) before you bring over an
  existing library.
