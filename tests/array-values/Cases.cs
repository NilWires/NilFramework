using System;
namespace ArrayValueTests;
public enum Code:ulong {Max=ulong.MaxValue}
public enum SignedCode:int {Minus=-1}
public enum SmallCode:byte {One=1}
public struct Record {public string Text;public long Number;}
public static class Cases {
 public static int Setters(){Array longs=new long[1];longs.SetValue((byte)255,0);if((long)longs.GetValue(0)!=255)return 1;longs.SetValue(uint.MaxValue,0);if((long)longs.GetValue(0)!=uint.MaxValue)return 2;longs.SetValue(null,0);if((long)longs.GetValue(0)!=0)return 3;Array wide=new double[1];wide.SetValue(ulong.MaxValue,0);if((double)wide.GetValue(0)!=(double)ulong.MaxValue)return 4;wide.SetValue(-1.25f,0);if((double)wide.GetValue(0)!=-1.25)return 5;
  Array refs=new string[1];refs.SetValue("rooted",0);GC.Collect();if((string)refs.GetValue(0)!="rooted")return 6;try{refs.SetValue(new object(),0);return 7;}catch(InvalidCastException){}if((string)refs.GetValue(0)!="rooted")return 8;
  Array records=new Record[1];object boxed=new Record{Text=new string(new[]{'G','C'}),Number=long.MinValue};records.SetValue(boxed,0);boxed=null;GC.Collect();if(((Record)records.GetValue(0)).Text!="GC")return 9;records.SetValue(null,0);var cleared=(Record)records.GetValue(0);if(cleared.Text!=null || cleared.Number!=0)return 10;
  Array optional=new long?[1];optional.SetValue(17L,0);if((long)optional.GetValue(0)!=17)return 11;optional.SetValue(null,0);if(optional.GetValue(0)!=null)return 12;try{optional.SetValue(1,0);return 13;}catch(InvalidCastException){}
  Array chars=new char[1];chars.SetValue((ushort)1046,0);if((char)chars.GetValue(0)!='Ж')return 14;Array enums=new SmallCode[1];try{enums.SetValue((byte)1,0);return 15;}catch(InvalidCastException){}enums.SetValue(SmallCode.One,0);if((SmallCode)enums.GetValue(0)!=SmallCode.One)return 16;
  try{longs.SetValue("bad",-1);return 17;}catch(IndexOutOfRangeException){}try{longs.SetValue("bad",1);return 18;}catch(IndexOutOfRangeException){}Array missing=null;try{missing.SetValue("bad",-1);return 19;}catch(NullReferenceException){}return 255;
 }
 public static int Matrix(){object[] values={(sbyte)-1,(byte)255,(short)-1,(ushort)65535,'Ж',-1,uint.MaxValue,-1L,ulong.MaxValue,1.25f,1.25,true,SignedCode.Minus,SmallCode.One,Code.Max};Array[] targets={new sbyte[1],new byte[1],new short[1],new ushort[1],new char[1],new int[1],new uint[1],new long[1],new ulong[1],new float[1],new double[1],new bool[1],new SignedCode[1],new SmallCode[1],new Code[1]};int hash=17;foreach(object value in values)foreach(Array target in targets){int result;try{target.SetValue(value,0);result=1;}catch(InvalidCastException){result=0;}catch(ArgumentException){result=2;}hash=unchecked(hash*31+result);}return hash;}
 public static int MixedMatrix(){object[] values={null,1,1L,(byte)1,SignedCode.Minus,SmallCode.One,Code.Max,new IntPtr(1),new UIntPtr(1),"text",new object(),new Record{Text="GC",Number=17}};Array[] targets={new int[1],new long[1],new byte[1],new SignedCode[1],new SmallCode[1],new Code[1],new int?[1],new long?[1],new SignedCode?[1],new SmallCode?[1],new IntPtr[1],new UIntPtr[1],new IntPtr?[1],new string[1],new object[1],new ValueType[1],new Record[1],new Record?[1]};int hash=17;foreach(object value in values)foreach(Array target in targets){int result;try{target.SetValue(value,0);result=1;}catch(InvalidCastException){result=0;}catch(ArgumentException){result=2;}hash=unchecked(hash*31+result);}return hash;}
 public static int Shape(){Array[] arrays={new byte[0],new int[]{1,2,3},new Record[2],new string[]{null},new int?[4]};foreach(Array array in arrays){if(array.Rank!=1 || array.LongLength!=array.Length || array.GetLength(0)!=array.Length || array.GetLongLength(0)!=array.Length || array.GetLowerBound(0)!=0 || array.GetUpperBound(0)!=array.Length-1)return 1;for(int dim=-1;dim<=1;dim+=2){try{array.GetLength(dim);return 2;}catch(IndexOutOfRangeException){}try{array.GetLongLength(dim);return 3;}catch(IndexOutOfRangeException){}try{array.GetLowerBound(dim);return 4;}catch(IndexOutOfRangeException){}try{array.GetUpperBound(dim);return 5;}catch(IndexOutOfRangeException){}}}
  Array missing=null;try{int n=missing.Rank;return 6;}catch(NullReferenceException){}try{long n=missing.LongLength;return 7;}catch(NullReferenceException){}try{missing.GetUpperBound(1);return 8;}catch(NullReferenceException){}return 255;
 }
#if !ARRAY_ORACLE
 [System.Runtime.InteropServices.DllImport("nilframework",EntryPoint="array_pressure",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]static extern void Pressure();
 [System.Runtime.InteropServices.DllImport("nilframework",EntryPoint="array_unpressure",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]static extern void Unpressure();
#endif
 public static int Oom(){
#if !ARRAY_ORACLE
  Array numbers=new int[]{17};Array refs=new string[]{null,"retained"};object source=(byte)7;long[] destination=new long[1];Pressure();try{if(refs.GetValue(0)!=null || (string)refs.GetValue(1)!="retained")return 1;
#if ARRAY_SET_OOM
  ((Array)destination).SetValue(source,0);if(destination[0]!=7)return 4;refs.SetValue("retained",0);
#endif
  try{numbers.GetValue(0);return 2;}catch(OutOfMemoryException){}}finally{Unpressure();}if((int)numbers.GetValue(0)!=17)return 3;
#endif
  return 255;
 }
 public static int Values(){Array[] arrays={new byte[]{255},new sbyte[]{-128},new short[]{-32768},new ushort[]{65535},new int[]{int.MinValue},new uint[]{uint.MaxValue},new long[]{long.MinValue},new ulong[]{ulong.MaxValue},new char[]{'Ж'},new bool[]{true},new float[]{-1.25f},new double[]{double.NaN},new Code[]{Code.Max}};
  if((byte)arrays[0].GetValue(0)!=255 || (sbyte)arrays[1].GetValue(0)!=-128 || (short)arrays[2].GetValue(0)!=-32768 || (ushort)arrays[3].GetValue(0)!=65535 || (int)arrays[4].GetValue(0)!=int.MinValue || (uint)arrays[5].GetValue(0)!=uint.MaxValue || (long)arrays[6].GetValue(0)!=long.MinValue || (ulong)arrays[7].GetValue(0)!=ulong.MaxValue || (char)arrays[8].GetValue(0)!='Ж' || !(bool)arrays[9].GetValue(0) || (float)arrays[10].GetValue(0)!=-1.25f || !double.IsNaN((double)arrays[11].GetValue(0)) || (Code)arrays[12].GetValue(0)!=Code.Max)return 1;
  if(arrays[0].GetValue(0).GetType()!=typeof(byte) || arrays[12].GetValue(0).GetType()!=typeof(Code))return 2;
  Array refs=new string[]{"text",null};if((string)refs.GetValue(0)!="text" || refs.GetValue(1)!=null)return 3;
  Array optional=new int?[]{null,17};if(optional.GetValue(0)!=null || (int)optional.GetValue(1)!=17 || optional.GetValue(1).GetType()!=typeof(int))return 4;
  var records=new Record[]{new Record{Text=new string(new[]{'G','C'}),Number=long.MinValue}};object boxed=((Array)records).GetValue(0);records[0]=default;GC.Collect();Record value=(Record)boxed;if(value.Text!="GC" || value.Number!=long.MinValue)return 5;
  return 255;
 }
 public static int Errors(){Array array=new int[]{1};try{array.GetValue(-1);return 1;}catch(IndexOutOfRangeException){}try{array.GetValue(1);return 2;}catch(IndexOutOfRangeException){}try{((Array)new string[0]).GetValue(0);return 3;}catch(IndexOutOfRangeException){}array=null;try{array.GetValue(0);return 4;}catch(NullReferenceException){}return 255;}
 public static int Library(){Array[] left={new int[]{1,2},new byte[]{1,2},new long[]{-1,long.MinValue},new ulong[]{1,ulong.MaxValue},new char[]{'Ж','\0'},new double[]{1.25,2.5},new bool[]{true,false},new float[]{-1.25f,2.5f}};
  Array[] right={new int[]{1,2},new byte[]{1,2},new long[]{-1,long.MinValue},new ulong[]{1,ulong.MaxValue},new char[]{'Ж','\0'},new double[]{1.25,2.5},new bool[]{true,false},new float[]{-1.25f,2.5f}};
  for(int i=0;i<left.Length;i++)if(!nanoFramework.TestFramework.TestExtensions.SequenceEqual(left[i],right[i]))return i+1;
  if(nanoFramework.TestFramework.TestExtensions.SequenceEqual(new int[]{1,2},new int[]{1,3}) || nanoFramework.TestFramework.TestExtensions.SequenceEqual(new int[]{1},new uint[]{1}) || nanoFramework.TestFramework.TestExtensions.SequenceEqual(null,new byte[0]))return 9;
  try{nanoFramework.TestFramework.TestExtensions.SequenceEqual(new string[]{null},new string[]{null});return 10;}catch(NullReferenceException){}return 255;
 }
}
