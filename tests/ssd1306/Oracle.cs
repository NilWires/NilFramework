using System;
using System.Reflection;
using SsdTests;
if(ArrayClearCases.Run()!=255)throw new Exception("CLR Array.Clear mismatch");
if(args.Length>1)Assembly.LoadFrom(System.IO.Path.GetFullPath(args[1]));
var assembly=Assembly.LoadFrom(System.IO.Path.GetFullPath(args[0]));
var shared=assembly.GetType("Iot.Device.Ssd13xx.Commands.ISharedCommand",true)!;
var owner=assembly.GetType("Iot.Device.Ssd13xx.Ssd1306",true)!;
var method=owner.GetMethod("SendCommand",new[]{shared})!;
var il=method.GetMethodBody()!.GetILAsByteArray()!;
int calls=0;
for(int i=0;i<il.Length;i++)
{
    byte code=il[i];
    if(code is 0x28 or 0x6f)
    {
        int token=BitConverter.ToInt32(il,i+1);i+=4;
        var target=(MethodInfo)method.Module.ResolveMethod(token)!;
        if(target==method || target.DeclaringType!=owner || target.Name!="SendCommand" || target.GetParameters()[0].ParameterType.FullName!="Iot.Device.Ssd13xx.Commands.ICommand")throw new Exception("Unexpected shared-command dispatch target");
        calls++;
        Console.WriteLine("Shared overload calls private ICommand overload; no self recursion.");
    }
    else if(code is not (0x00 or 0x02 or 0x03 or 0x2a))throw new Exception("Unexpected IL in selected forwarding method");
}
if(calls!=1)throw new Exception("Expected one forwarding call");
Console.WriteLine("PASS CLR Array.Clear contract and actual upstream forwarding IL");
