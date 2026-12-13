"""Unmodified pinned WeatherHelper/UnitsNet evaluated by the real desktop CLR."""
import json,xml.etree.ElementTree as ET
from interop_models import run

def generate(dotnet,sources,out):
    out.mkdir(parents=True,exist_ok=True)
    code='''using System;using UnitsNet;using Iot.Device.Common;
public static class Program {public static void Main(){
var t=Temperature.FromDegreesCelsius(20);var h=RelativeHumidity.FromPercent(50);var sea=Pressure.FromPascals(101325);
Console.Write(System.Text.Json.JsonSerializer.Serialize(new double[]{
WeatherHelper.CalculateSaturatedVaporPressureOverWater(t).Pascals,
WeatherHelper.CalculateDewPoint(t,h).DegreesCelsius,
WeatherHelper.CalculatePressure(sea,Length.FromMeters(500),t).Pascals,
WeatherHelper.CalculateAltitude(Pressure.FromPascals(95000),sea,t).Meters,
WeatherHelper.CalculateHeatIndex(Temperature.FromDegreesCelsius(30),RelativeHumidity.FromPercent(70)).DegreesCelsius,
WeatherHelper.CalculateSaturatedVaporPressureOverIce(Temperature.FromDegreesCelsius(-10)).Pascals}));}}
'''
    (out/'Program.cs').write_text(code)
    root=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(root,'PropertyGroup')
    for k,v in {'TargetFramework':'net10.0','OutputType':'Exe','EnableDefaultCompileItems':'false','Nullable':'enable'}.items():ET.SubElement(props,k).text=v
    items=ET.SubElement(root,'ItemGroup')
    for file in [out/'Program.cs',*[s for s in sources if s.name=='WeatherHelper.cs' or 'units' in s.parts]]:ET.SubElement(items,'Compile',Include=str(file))
    ET.ElementTree(root).write(out/'Oracle.csproj',encoding='utf-8',xml_declaration=True)
    run([dotnet,'build',out/'Oracle.csproj','-c','Release','--nologo'],out/'build.log')
    values=json.loads(run([dotnet,out/'bin/Release/net10.0/Oracle.dll'],out/'golden.json'))
    if len(values)!=6:raise ValueError('Weather oracle vector count')
    generated=out/'WeatherGolden.cs';generated.write_text('namespace Bmp280Tests; public static class WeatherGolden { public static double At(int index) => index switch {'+','.join(str(i)+'=>'+repr(v)+'D' for i,v in enumerate(values))+',_=>throw new System.ArgumentOutOfRangeException("index")};}\n')
    return generated,values
