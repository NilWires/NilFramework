using System;using System.Threading;using NilFramework.Scheduling;using nanoFramework.Networking;
namespace NetifTests;
public static partial class HelperCases {
[System.Runtime.InteropServices.DllImport("nilframework",EntryPoint="netif_model_change",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]static extern void Change(int state);
public static int Blocking(){NetworkHelper.Reset();Change(0);if(!NetworkHelper.SetupAndConnectNetwork() || !NetworkHelper.NetworkReady.WaitOne(0))return 1;
 Change(1);using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(3);if(NetworkHelper.SetupAndConnectNetwork(cancel.Token) || NetworkHelper.Status!=NetworkHelperStatus.TokenExpiredWaitingIPAddress)return 2;}
 Change(0);using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(3);Scheduler.SetUtcNow(new DateTime(2020,1,1));if(NetworkHelper.SetupAndConnectNetwork(cancel.Token,true) || NetworkHelper.Status!=NetworkHelperStatus.TokenExpiredWaitingDateTime)return 3;}
 Scheduler.SetUtcNow(new DateTime(2025,1,1));if(!NetworkHelper.SetupAndConnectNetwork(requiresDateTime:true))return 4;
 Change(2);if(NetworkHelper.SetupAndConnectNetwork() || NetworkHelper.HelperException==null || NetworkHelper.Status!=NetworkHelperStatus.ExceptionOccurred)return 5;Change(0);if(!NetworkHelper.SetupAndConnectNetwork())return 6;NetworkHelper.Reset();Change(3);if(NetworkHelper.SetupAndConnectNetwork() || NetworkHelper.Status!=NetworkHelperStatus.FailedNoNetworkInterface)return 7;
 try{NetworkHelper.SetupNetworkHelper();return 8;}catch(NotSupportedException){}
 Change(0);NetworkHelper.SetupNetworkHelper();NetworkHelper.Reset();return 255;}
public static int Monitoring(){NetworkHelper.Reset();Change(0);NetworkHelper.SetupNetworkHelper();if(!NetworkHelper.NetworkReady.WaitOne(0))return 1;try{NetworkHelper.SetupNetworkHelper();return 2;}catch(InvalidOperationException){}
 Change(1);Thread.Sleep(250);Scheduler.RunOnce();if(NetworkHelper.NetworkReady.WaitOne(0) || NetworkHelper.Status!=NetworkHelperStatus.Reconnecting)return 3;
 Change(0);Thread.Sleep(250);Scheduler.RunOnce();if(!NetworkHelper.NetworkReady.WaitOne(0))return 4;
 Change(2);Thread.Sleep(250);Scheduler.RunOnce();if(NetworkHelper.Status!=NetworkHelperStatus.ExceptionOccurred || NetworkHelper.HelperException==null)return 5;
 Change(0);Thread.Sleep(250);Scheduler.RunOnce();if(!NetworkHelper.NetworkReady.WaitOne(0) || NetworkHelper.HelperException!=null)return 6;
 NetworkHelper.Reset();if(NetworkHelper.Status!=NetworkHelperStatus.None || NetworkHelper.NetworkReady.WaitOne(0))return 7;
 for(int i=0;i<20;i++){NetworkHelper.SetupNetworkHelper();NetworkHelper.Reset();}return 255;}
}