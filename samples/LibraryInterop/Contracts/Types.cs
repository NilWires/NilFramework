using System;
using System.Runtime.InteropServices;
namespace NilFramework.Samples.Libraries;
[StructLayout(LayoutKind.Sequential)]
public struct Reading {public int Id;public string? Name;public double Value;}
public delegate Reading Handler(Reading reading,string? suffix);
public interface ITransformer {Reading Transform(Reading reading,string suffix);}
public class BaseDevice {public virtual int Tag()=>4;}
public sealed class Box<T> {public T Value;public Box(T value){Value=value;}public T Read()=>Value;}
public sealed class DriverFault : Exception {public DriverFault(string message):base(message){}}
