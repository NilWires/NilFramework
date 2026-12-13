using System;
using System.Reflection;
using System.Threading;
foreach(long ticks in new long[]{0,1,9999,10000,19999,-1,-9999})Thread.Sleep(TimeSpan.FromTicks(ticks));
foreach(long ticks in new long[]{-20000,long.MinValue,long.MaxValue})
{
    bool refused=false;try{Thread.Sleep(TimeSpan.FromTicks(ticks));}catch(ArgumentOutOfRangeException){refused=true;}
    if(!refused)throw new Exception("CLR sleep validation mismatch");
}
if(HcsrTests.StopwatchVectors.Run()!=255)throw new Exception("CLR Stopwatch mismatch");
var assembly=Assembly.LoadFrom(System.IO.Path.GetFullPath(args[0]));
var pin=assembly.GetType("System.Device.Gpio.PinValue",true)!;
var low=pin.GetProperty("Low")!.GetValue(null)!;
var high=pin.GetProperty("High")!.GetValue(null)!;
var convert=pin.GetMethod("op_Implicit",new[]{typeof(int)})!;
var eq=pin.GetMethod("op_Equality",new[]{pin,pin})!;
var neq=pin.GetMethod("op_Inequality",new[]{pin,pin})!;
foreach(int value in new int[]{0,1,-1,42,int.MinValue,int.MaxValue})
{
    var actual=convert.Invoke(null,new object[]{value})!;
    var expected=value==0?low:high;
    if(!(bool)eq.Invoke(null,new object[]{actual,expected})! || (bool)neq.Invoke(null,new object[]{actual,expected})! || !actual.Equals(expected) || actual.GetHashCode()!=expected.GetHashCode() || actual.ToString()!=(value==0?"Low":"High"))throw new Exception("PinValue oracle mismatch");
}
Console.WriteLine("PASS CLR finite-sleep validation and actual PinValue implementation contracts");
