# Physical pin names model sample

Uses only `NilFramework.Hardware.Pins` and the existing GPIO API. The selected
platform's conditional block names the model output and a model-denied GPIO.
The native test double permits only that output; a real board may have different
permissions. Do not flash this fixture assuming the chosen pin is a built-in LED.

Run `tooling/test-pins.py` with external output, .NET and LLVM tool paths. It
checks all fields through binary/reference assemblies, rejects foreign names
and nonexistent alias classes, compares named/numeric IL and executes the sample
on host/Thumb CPU models in Debug and Release with forced GC.
