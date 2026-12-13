using System;
namespace NilFramework.Samples.Metadata;
public enum Lamp:byte{Off=0,On=1,Alarm=128,Реле=129}
public static class Example
{
    public static int Run()
    {
        int checks=0;
        if(double.Parse("1.25e2")==125)checks|=1;
        if(float.TryParse("0.625",out float ratio) && ratio==0.625f)checks|=2;
        Type type=typeof(Lamp);
        string[] names=Enum.GetNames(type);
        if(names.Length==4 && names[0]=="Off" && Enum.GetName(type,(ushort)128)=="Alarm")checks|=4;
        var values=(Lamp[])Enum.GetValues(type);
        if(values[2]==Lamp.Alarm && values.GetType()==typeof(Lamp[]))checks|=8;
        if(Enum.GetUnderlyingType(type)==typeof(byte) && Enum.IsDefined(type,(byte)128))checks|=16;
        object parsed=Enum.Parse(type,"on",true);
        if(Nullable.GetUnderlyingType(typeof(double?))==typeof(double) && parsed.GetType()==type && (Lamp)parsed==Lamp.On)checks|=32;
        if(type.IsEnum && type.Name=="Lamp" && ReferenceEquals(type,Type.GetTypeFromHandle(type.TypeHandle)))checks|=64;
        values[0]=Lamp.On;
        if(((Lamp[])type.GetEnumValues())[0]==Lamp.Off && Enum.TryParse(type,"рЕЛЕ",true,out object? relay) && relay!.GetType()==type && (Lamp)relay==Lamp.Реле && !Enum.TryParse(type,"missing",out relay) && relay==null)checks|=128;
        return checks;
    }
}
