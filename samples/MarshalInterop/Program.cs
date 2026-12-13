using System;
using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace NilFramework.Samples.MarshalInterop;
[StructLayout(LayoutKind.Sequential)]
public struct Point { public int X;public long Y;public bool Enabled;public byte Marker;public short Delta;public char Letter;public double Voltage;public sbyte Small;public ushort Count;public uint Flags;public ulong Wide;public float Gain; }
[StructLayout(LayoutKind.Sequential)]
public struct Message { public int Id;public Point Position;public string? Label;public string? Tail; }
public delegate Message Rewrite(Message value,string? suffix);
public delegate string? RewriteText(string? value);
public delegate long Compute(long value,double factor,string? text);
public delegate void Notify(Message value,string? text,int count,ulong wide);
public delegate void Report(int code,string? text);
public delegate void Triple(string a,string b,string c);
public sealed class Receiver {
    public int Calls;
    public Message Apply(Message value,string? suffix) {
        Calls++;value.Id+=10;value.Label=value.Label+suffix;value.Tail=value.Label+"/callback";
        value.Position.X+=3;value.Position.Voltage*=2;
        Program.Collect();return value; // BREAK_MARSHAL_CALLBACK
    }
    public string? Text(string? value) {Calls++;Program.Collect();return value==null ? null : value+"/managed";}
    public Message Fail(Message value,string? suffix) {try {throw new InvalidOperationException("marshal callback");}finally {Calls++;}}
    public string? Huge(string? value) => new string('x',4096);
    public string? Invalid(string? value) => new string('\ud800',1);
    public long Compute(long value,double factor,string? text) {Program.Collect();return value+(long)factor+text!.Length;}
    public void Notice(Message value,string? text,int count,ulong wide) {
        if(value.Id!=7 || text!="μ" || count!=3 || wide!=18446744073709551614ul)throw new InvalidOperationException("notice");
        Calls++;Program.Collect();
    }
    public void Report(int code,string? text) {if(code!=7 || text!="μ")throw new InvalidOperationException("report");Calls++;Program.Collect();}
    public void Triple(string a,string b,string c) {if(a+b+c!="abc")throw new InvalidOperationException("triple");Calls++;Program.Collect();}
}
public static class Program
{
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_echo",CallingConvention=CallingConvention.Cdecl)]
    private static extern Message Echo(Message value,string? suffix);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_update",CallingConvention=CallingConvention.Cdecl)]
    private static extern string? Update(ref Message value,ref string? text,out Message other);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_text",CallingConvention=CallingConvention.Cdecl)]
    private static extern string? Text(string? value,int mode);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_callback",CallingConvention=CallingConvention.Cdecl)]
    private static extern Message ThroughCallback(int token,Message value,string? suffix);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_text_callback",CallingConvention=CallingConvention.Cdecl)]
    private static extern string? ThroughTextCallback(int token,string? value);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_failed_copyback",CallingConvention=CallingConvention.Cdecl)]
    private static extern void FailedCopyback(ref Message value,ref string? text);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_contracts",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Contracts(int textToken);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_alias",CallingConvention=CallingConvention.Cdecl)]
    private static extern void Aliased(ref Message a,ref Message b);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_export_bridge",CallingConvention=CallingConvention.Cdecl)]
    private static extern Message ExportBridge(Message value,string? suffix,int mode);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_compute",CallingConvention=CallingConvention.Cdecl)]
    private static extern long NativeCompute(int token,long value,double factor,string? text);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_notify",CallingConvention=CallingConvention.Cdecl)]
    private static extern void NativeNotify(int token,Message value,string? text,int count,ulong wide);
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_marshal_numbers",CallingConvention=CallingConvention.Cdecl)]
    private static extern void Numbers(ref long x,ref double y,out int z);
    [NativeExport("hex_managed_transform")]
    public static Message ExportTransform(Message value,string? suffix) {
        value.Id+=100;value.Label=value.Label+suffix+"/export";value.Position.X+=9;
        Collect();return value;
    }
    [NativeExport("hex_managed_text")]
    public static string? ExportText(string? value) {Collect();return value==null ? null : value+"/export";}
    [NativeExport("hex_managed_fail")]
    public static Message ExportFail(Message value) {try {throw new InvalidOperationException("marshal export");}finally {Collect();}}
    [NativeExport("hex_managed_huge")]
    public static string ExportHuge() => new string('x',4096);
    [NativeExport("hex_managed_invalid")]
    public static string ExportInvalid() => new string('\ud800',1);
    [NativeExport("hex_managed_scalar")]
    public static long ExportScalar(long value,double factor) => value+(long)factor;
    [NativeExport("hex_managed_void")]
    public static void ExportVoid() {Collect();}
    [DllImport("nilframework",EntryPoint="hex_marshal_collect",CallingConvention=CallingConvention.Cdecl)] public static extern int Collect();
    [DllImport("nilframework",EntryPoint="hex_marshal_cleanups",CallingConvention=CallingConvention.Cdecl)] private static extern int Cleanups();
    private static void SetSmall(ref sbyte value,sbyte next){value=next;}
    private static void SetShort(ref short value,short next){value=next;}
    public static int Main()
    {
        int checks=0;
        var input=new Message {Id=7,Position=new Point {X=5,Y=1234567890123L,Enabled=true,Marker=250,Delta=-1234,Letter='Ж',Voltage=1.25,Small=-120,Count=60000,Flags=4294967294u,Wide=18446744073709551614ul,Gain=1.25f},Label="Привет\0🌍",Tail="tail"};
        var result=Echo(input,"!"); // BREAK_MARSHAL_IMPORT
        if(result.Id==8 && result.Label=="Привет\0🌍!" && result.Tail=="tail" && result.Position.Y==1234567890124L && result.Position.Marker==251 && result.Position.Delta==-1235 && result.Position.Letter=='Ω' && !result.Position.Enabled)checks|=1;
        if(result.Position.Small!=-121 || result.Position.Count!=60001 || result.Position.Flags!=4294967295u || result.Position.Wide!=18446744073709551615ul || result.Position.Gain!=2.5f)return 400;
        string? text="start";var changed=input;
        SetSmall(ref changed.Position.Small,9);SetShort(ref changed.Position.Delta,321);
        string? returned=Update(ref changed,ref text,out Message other);
        if(changed.Position.Small!=9 || changed.Position.Delta!=321 || other.Position.Small!=9 || other.Position.Delta!=321)return 407;
        Collect();
        if(changed.Id==17 && changed.Label=="updated" && text=="copied" && other.Label=="other" && other.Tail=="rooted" && returned=="returned")checks|=2;
        if(Text(null,0)==null && Text("",0)=="" && Text(input.Label,0)==input.Label)checks|=4;
        var receiver=new Receiver();
        using(var callback=NativeCallback.RegisterMarshalled<Rewrite>(new Rewrite(receiver.Apply))) {
            result=ThroughCallback(callback.Token,input,"!");
            if(result.Id==17 && result.Label=="Привет\0🌍!" && result.Tail=="Привет\0🌍!/callback" && result.Position.X==8 && result.Position.Voltage==2.5)checks|=8;
        }
        using(var callback=NativeCallback.RegisterMarshalled<RewriteText>(new RewriteText(receiver.Text))) {
            if(ThroughTextCallback(callback.Token,"тест")=="тест/managed" && ThroughTextCallback(callback.Token,null)==null)checks|=16;
        }
        RewriteText direct=new RewriteText(receiver.Text);if(direct("direct")=="direct/managed")checks|=32;
        int before=Cleanups();
        using(var callback=NativeCallback.RegisterMarshalled<Rewrite>(new Rewrite(receiver.Fail))) {
            try {ThroughCallback(callback.Token,input,null);}
            catch(InvalidOperationException e) {if(e.Message=="marshal callback" && Cleanups()==before+1)checks|=64;}
        }
        changed=input;text="original";
        try {FailedCopyback(ref changed,ref text);}
        catch(FormatException) {if(changed.Id==input.Id && changed.Label==input.Label && text=="original")checks|=128;}
        int errors=Errors();if(errors!=0)return 300+errors;
        result=ExportBridge(input,"!",0);
        if(result.Id!=107 || result.Label!="Привет\0🌍!/export" || result.Position.X!=14)return 401;
        before=Cleanups();
        try {ExportBridge(input,null,1);return 402;}
        catch(InvalidOperationException e) when (Cleanups()==before+1) {if(e.Message!="marshal export")return 403;}
        if(ExportBridge(input,"x",2).Id!=700)return 404;
        try {ExportBridge(input,null,3);return 405;}catch(OutOfMemoryException) { }
        try {ExportBridge(input,null,4);return 406;}catch(FormatException) { }
        return checks; // expected 255
    }
    private static int Errors() {
        int caught=0;
        try {Text("\ud800",0);}catch(FormatException){caught++;}
        try {Text("\udfff",0);}catch(FormatException){caught++;}
        try {Text("test",1);}catch(FormatException){caught++;}
        try {Text("test",2);}catch(ArgumentException){caught++;}
        try {Text("test",3);}catch(OutOfMemoryException){caught++;}
        try {Text(new string('x',3000),0);}catch(OutOfMemoryException){caught++;}
        if(caught!=6)return 1;
        var receiver=new Receiver();
        using(var callback=NativeCallback.RegisterMarshalled<RewriteText>(new RewriteText(receiver.Text)))if(Contracts(callback.Token)!=0)return 2;
        using(var callback=NativeCallback.RegisterMarshalled<RewriteText>(new RewriteText(receiver.Huge))) {
            try {ThroughTextCallback(callback.Token,"x");return 3;}catch(OutOfMemoryException) { }
        }
        using(var callback=NativeCallback.RegisterMarshalled<RewriteText>(new RewriteText(receiver.Invalid))) {
            try {ThroughTextCallback(callback.Token,"x");return 4;}catch(FormatException) { }
        }
        var input=new Message {Id=7,Label="μ",Tail=null};
        Rewrite first=new Rewrite(receiver.Apply),both=first+first;
        using(var callback=NativeCallback.RegisterMarshalled<Rewrite>(both)) {
            var result=ThroughCallback(callback.Token,input,"x");if(result.Id!=17 || result.Label!="μx")return 5;
        }
        try {Aliased(ref input,ref input);return 6;}catch(ArgumentException) { }
        using(var callback=NativeCallback.RegisterMarshalled<Compute>(new Compute(receiver.Compute)))
            if(NativeCompute(callback.Token,1234567890123L,3.0,"🌍")!=1234567890128L)return 7;
        int calls=receiver.Calls;
        using(var callback=NativeCallback.RegisterMarshalled<Notify>(new Notify(receiver.Notice)))
            NativeNotify(callback.Token,input,"μ",3,18446744073709551614ul);
        if(receiver.Calls!=calls+1)return 8;
        long x=1234567890123L;double y=1.25;Numbers(ref x,ref y,out int z);
        if(x!=1234567890124L || y!=2.5 || z!=42)return 9;
        Report report=new Report(receiver.Report);Triple triple=new Triple(receiver.Triple);
        calls=receiver.Calls;report(7,"μ");triple("a","b","c");if(receiver.Calls!=calls+2)return 10;
        Collect();return 0;
    }
}
