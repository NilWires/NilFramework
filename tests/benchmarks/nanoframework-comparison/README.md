# One benchmark source for .NET nanoFramework and NilFramework

`Bench.cs` is compiled unchanged for both runtimes; the symbol `NANOFRAMEWORK`
selects the output (a UART for nanoFramework, `Console` for NilFramework).
Every test runs its body `count` times and returns a checksum. The harness
doubles `count` until a run takes at least 300 ms and prints nanoseconds per
iteration; it does that for ten rounds. Time comes from `DateTime.UtcNow`.

The results of the run
are in `results/`. `summarize.py <nanoFramework log> <NilFramework log>`
prints medians, ranges and ratios.

## NilFramework

Create a project for the board, use `Bench.cs` as its `Program.cs`, and set
in the project file:

```xml
<NilFrameworkEntryPoint>Program.Main</NilFrameworkEntryPoint>
<NilFrameworkHeapBytes>65536</NilFrameworkHeapBytes>
<NilFrameworkCollections>true</NilFrameworkCollections>
```

Build with `--configuration Release`, load, and read the console. The GPIO
pin of the last test (2) must be one that the board profile gives to the
application.

`interop/` is a second program for the same kind of project: calls into a C
file of the project (`native/interop.c`, added with `NilFrameworkNativeSource`)
and a callback from C into C#.

## .NET nanoFramework, without Visual Studio

1. Install the firmware flasher (`dotnet tool install -g nanoff`) and flash
   the firmware: `nanoff --platform esp32 --target ESP32_C6_THREAD --serialport <port> --update --masserase`.
2. Download the NuGet packages whose native versions the firmware reports
   (`nanoff --nanodevice --serialport <port> --devicedetails`) and unpack them.
   The recorded run used nanoFramework.CoreLibrary 1.17.12, Runtime.Events
   1.11.39, Runtime.Native 1.7.11, System.Collections 1.5.75, System.Text
   1.3.42, System.Device.Gpio 1.1.64, System.IO.Ports 1.1.142,
   System.IO.Streams 1.1.96, Hardware.Esp32 1.6.42 and
   Tools.MetadataProcessor.MsBuildTask 3.0.104.
3. Compile with the C# compiler of a .NET SDK against those libraries:
   `csc -nostdlib -noconfig -optimize+ -target:exe -define:NANOFRAMEWORK -r:<each library .dll> -out:Bench.exe Bench.cs`.
4. Turn the assembly into a `.pe` file with the metadata processor task:
   write the library paths into `refs.props` as `<Hint Include="..."/>` items
   and run `dotnet msbuild mdp.proj -p:Mdp=<folder of the task's net6.0 build> -p:In=Bench.exe -p:Out=Bench.pe`.
5. Join the `.pe` files of the libraries and of the program into a deployment
   image, `python mkimage.py Bench.bin <library .pe files> Bench.pe`, and
   deploy it: `nanoff --platform esp32 --target ESP32_C6_THREAD --serialport <port> --deploy --image Bench.bin`.
6. Read the results from the board's UART bridge (GPIO16 and GPIO17 of an
   ESP32-C6-DevKitC-1), 115200 8N1. `Debug.WriteLine` does not reach a plain
   serial reader on this firmware, which is why the program opens a UART.
