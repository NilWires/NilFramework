// Debugging without a hardware probe (the usbDebug option).
//
// The firmware then contains a debug agent (debugger/agent/agent.c) that talks to the debugger over a serial
// transport such as USB. The agent does not patch code to set breakpoints, so the program cooperates: for every
// IL instruction of every method the emitter (LlvmEmitter.cs) calls UsbPointAt, which emits a call of the agent's
// ha_usb_debug_point and puts a global label on that call. The agent takes the address of the call from its
// return address (minus the 4 bytes of the call instruction) and looks it up in a table of all points,
// ha_usb_points, which this file also emits; from the entry it knows the source line and the method and decides
// whether to stop there. The layout of a table entry is HaUsbPoint in debugger/agent/usb_debug.h. The debug map
// lists the same points with their file names (DebugMap.cs).
//
// The option is accepted only for the unoptimized 32-bit ARM object profile (the constructor checks this).
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>One place in the generated code where the debug agent is called.</summary>
    /// <param name="Symbol">The global label on the call instruction, <c>ha_usb_point_N</c>.</param>
    /// <param name="Method">The symbol of the generated function that contains the point.</param>
    /// <param name="File">The source file of the instruction the point precedes.</param>
    /// <param name="Line">The source line of that instruction.</param>
    /// <param name="MethodId">
    /// A number shared by all points of one function: the position of the function among the functions that
    /// have points, in the order in which they were first seen.
    /// </param>
    private sealed record UsbPoint(string Symbol, string Method, string File, int Line, int MethodId);

    /// <summary>All debug points emitted so far, in order of emission.</summary>
    private readonly List<UsbPoint> usbPoints = [];

    /// <summary>
    /// The LLVM linkage of the type descriptor constants. Both keep the symbol local to the module; an
    /// <c>internal</c> symbol is listed in the object file's symbol table and a <c>private</c> one is not.
    /// With USB debugging the descriptors are emitted as <c>internal</c>.
    /// </summary>
    private string DescriptorLinkage => usbDebug ? "internal" : "private";

    /// <summary>
    /// Emits a debug point at the current position of the function being written and records it. The emitter
    /// calls this once per IL instruction, before the code of the instruction. Does nothing unless USB
    /// debugging is on.
    /// </summary>
    /// <param name="output">The LLVM text of the function body.</param>
    /// <param name="method">The symbol of the function.</param>
    /// <param name="file">The source file of the point.</param>
    /// <param name="line">The source line of the point.</param>
    /// <param name="location">The number of the !DILocation metadata node to attach to the emitted calls.</param>
    private void UsbPointAt(StringBuilder output, string method, string file, int line, int location)
    {
        if (!usbDebug)
            return;
        string symbol = "ha_usb_point_" + usbPoints.Count;
        // Reuse the number of an earlier point of the same function; a function seen for the first time gets
        // the next number, which is the count of distinct functions so far.
        int methodId = usbPoints.Select(point => point.Method).Distinct().ToList().IndexOf(method);
        if (methodId < 0)
            methodId = usbPoints.Select(point => point.Method).Distinct().Count();
        usbPoints.Add(new(symbol, method, file, line, methodId));
        // An inline assembly fragment that defines the global label here in the code (\0A is a line break in
        // an LLVM string). It is declared as having side effects and clobbering memory. The call of the agent
        // follows it directly, so the label is the address of that call instruction.
        output.AppendLine(
            $"  call void asm sideeffect \".global {symbol}\\0A{symbol}:\", \"~{{memory}}\"(), !dbg !{location}"
        );
        output.AppendLine($"  call void @ha_usb_debug_point(), !dbg !{location}");
    }

    /// <summary>
    /// Emits the declaration of the agent's function and the table of debug points that the agent searches:
    /// <c>ha_usb_points_count</c> and <c>ha_usb_points</c>. Called after all functions have been emitted.
    /// </summary>
    private void EmitUsbPoints(StringBuilder output)
    {
        if (!usbDebug)
            return;
        // A table entry (HaUsbPoint) is three 32-bit words: code address, source line, method id.
        output.AppendLine("declare void @ha_usb_debug_point()\n%ha_usb_point = type { i32, i32, i32 }");
        // The labels were defined in inline assembly, which LLVM does not see as definitions. Declaring each
        // as an external constant lets the table refer to its address; the assembler resolves it.
        foreach (var point in usbPoints)
            output.AppendLine($"@{point.Symbol} = external constant i8");
        output.AppendLine($"@ha_usb_points_count = constant i32 {usbPoints.Count}");
        output.AppendLine(
            $"@ha_usb_points = constant [{usbPoints.Count} x %ha_usb_point] ["
                + string.Join(
                    ", ",
                    usbPoints.Select(point =>
                        $"%ha_usb_point {{ i32 ptrtoint (ptr @{point.Symbol} to i32), i32 {point.Line}, i32 {point.MethodId} }}"
                    )
                )
                + "]"
        );
    }
}
