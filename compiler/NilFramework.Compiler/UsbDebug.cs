using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private sealed record UsbPoint(string Symbol,string Method,string File,int Line,int MethodId);
    private readonly List<UsbPoint> usbPoints=[];
    private string DescriptorLinkage => usbDebug ? "internal" : "private";
    private void UsbPointAt(StringBuilder output,string method,string file,int line,int location)
    {
        if(!usbDebug) return;
        string symbol="ha_usb_point_"+usbPoints.Count;
        int id=usbPoints.Select(p=>p.Method).Distinct().ToList().IndexOf(method);
        if(id<0) id=usbPoints.Select(p=>p.Method).Distinct().Count();
        usbPoints.Add(new(symbol,method,file,line,id));
        output.AppendLine($"  call void asm sideeffect \".global {symbol}\\0A{symbol}:\", \"~{{memory}}\"(), !dbg !{location}");
        output.AppendLine($"  call void @ha_usb_debug_point(), !dbg !{location}");
    }
    private void EmitUsbPoints(StringBuilder output)
    {
        if(!usbDebug) return;
        output.AppendLine("declare void @ha_usb_debug_point()\n%ha_usb_point = type { i32, i32, i32 }");
        foreach(var p in usbPoints) output.AppendLine($"@{p.Symbol} = external constant i8");
        output.AppendLine($"@ha_usb_points_count = constant i32 {usbPoints.Count}");
        output.AppendLine($"@ha_usb_points = constant [{usbPoints.Count} x %ha_usb_point] ["+
            string.Join(", ",usbPoints.Select(p=>$"%ha_usb_point {{ i32 ptrtoint (ptr @{p.Symbol} to i32), i32 {p.Line}, i32 {p.MethodId} }}"))+"]");
    }
}
