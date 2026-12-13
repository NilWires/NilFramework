using System;using NilFramework.Diagnostics;
namespace Base64SamplePort;
public static class Check {
 public static bool Compared,Same;
 public static bool Equal(byte[] left,byte[] right){Compared=true;Same=false;if(left.Length!=right.Length)return false;for(int i=0;i<left.Length;i++)if(left[i]!=right[i])return false;Same=true;return true;}
 public static int Run(){DebugLog.Clear();Compared=Same=false;Base64TestingShared.TestCode.Output();return Compared&&Same?255:1;}
 public static int Original(){DebugLog.Clear();Base64TestingShared.TestCode.Output();char[] data=new char[512];int n=DebugLog.Read(data,0,data.Length);for(int i=0;i+5<n;i++)if(data[i]=='f'&&data[i+1]=='a'&&data[i+2]=='i'&&data[i+3]=='l'&&data[i+4]=='e'&&data[i+5]=='d')return 255;return 1;}
}
