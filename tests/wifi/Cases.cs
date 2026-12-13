using System;using System.Device.Wifi;using System.Threading;using System.Runtime.InteropServices;using System.Net.Sockets;using NilFramework.Scheduling;using nanoFramework.Networking;
namespace WifiTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="wifi_model_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int fault);
 [DllImport("nilframework",EntryPoint="wifi_model_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int field);
 private static int calls;
 private static void Changed(WifiAdapter sender,object args){calls++;var all=sender.NetworkReport.AvailableNetworks;if(all.Length!=2 || all[0].Ssid!="model" || all[0].Bsid!="02-00-00-00-00-01" || all[0].SignalBars!=4 || all[1].SignalBars!=0 || all[0].NetworkRssiInDecibelMilliwatts!= -54)throw new Exception("scan records");}
 private static void Throw(WifiAdapter sender,object args){throw new InvalidOperationException("subscriber");}
 private static void Pump(){for(int i=0;i<4;i++){Thread.Sleep(1);Scheduler.RunOnce();}}
 public static int Connect(){using var wifi=WifiAdapter.FindAllAdapters()[0];if(wifi.NetworkInterface!=1)return 1;wifi.SetDeviceName("node");if(wifi.Connect("model",WifiReconnectionKind.Automatic,"secret").ConnectionStatus!=WifiConnectionStatus.Success)return 2;if(wifi.Connect("model",WifiReconnectionKind.Manual,"wrong").ConnectionStatus!=WifiConnectionStatus.InvalidCredential)return 3;
  try{wifi.Connect("bad\0ssid",WifiReconnectionKind.Automatic,"secret");return 4;}catch(ArgumentException){}try{wifi.Connect(new string('a',33),WifiReconnectionKind.Automatic,"secret");return 5;}catch(ArgumentException){}
  Fault(1);try{wifi.Connect("model",WifiReconnectionKind.Automatic,"secret");return 6;}catch(SocketException e){if(e.ErrorCode!=10014)return 7;}
  wifi.Disconnect();return 255;
 }
 public static int Scan(){calls=0;using var wifi=WifiAdapter.FindAllAdapters()[0];wifi.AvailableNetworksChanged+=Changed;wifi.ScanAsync();try{wifi.ScanAsync();return 1;}catch(InvalidOperationException){}
  using(var other=WifiAdapter.FindAllAdapters()[0]){try{other.ScanAsync();return 7;}catch(SocketException e){if(e.ErrorCode!=10048)return 8;}try{other.Connect("model",WifiReconnectionKind.Automatic,"secret");return 9;}catch(SocketException e){if(e.ErrorCode!=10048)return 10;}}
  Pump();if(calls!=1 || State(0)!=0)return 2;var saved=wifi.NetworkReport;GC.Collect();wifi.AvailableNetworksChanged-=Changed;wifi.ScanAsync();Pump();if(calls!=1 || saved.AvailableNetworks[0].Ssid!="model")return 3;
  wifi.AvailableNetworksChanged+=Throw;wifi.ScanAsync();try{Pump();return 4;}catch(InvalidOperationException e){if(e.Message!="subscriber")return 5;}wifi.AvailableNetworksChanged-=Throw;wifi.ScanAsync();Pump();return State(0)==0?255:6;
 }
 public static int Failures(){using var wifi=WifiAdapter.FindAllAdapters()[0];Fault(2);wifi.ScanAsync();try{Pump();return 1;}catch(SocketException e){if(e.ErrorCode!=10014)return 2;}if(State(0)!=0)return 3;
  Fault(6);wifi.ScanAsync();try{Pump();return 4;}catch(SocketException e){if(e.ErrorCode!=10050)return 5;}if(State(0)!=0)return 6;
  for(int i=0;i<20;i++){Fault(5);try{wifi.ScanAsync();return 7;}catch(SocketException){}}
  wifi.ScanAsync();Fault(3);try{wifi.Dispose();return 8;}catch(SocketException e){if(e.ErrorCode!=10055)return 9;}
  using var next=WifiAdapter.FindAllAdapters()[0];next.ScanAsync();wifi.Dispose();Pump();next.Dispose();try{var report=next.NetworkReport;return 10;}catch(ObjectDisposedException){}return State(0)==0?255:11;
 }
 [DllImport("nilframework",EntryPoint="wifi_model_prepare",CallingConvention=CallingConvention.Cdecl)]static extern void Prepare(int state);
 public static int Helper(){WifiNetworkHelper.Reset();Prepare(1);int before=State(2);if(!WifiNetworkHelper.Reconnect() || State(2)!=before || !WifiNetworkHelper.NetworkReady.WaitOne(0))return 1;
  WifiNetworkHelper.Disconnect();if(WifiNetworkHelper.NetworkReady.WaitOne(0))return 2;
  if(!WifiNetworkHelper.ConnectDhcp("model","secret") || WifiNetworkHelper.Status!=NetworkHelperStatus.NetworkIsReady)return 3;
  if(WifiNetworkHelper.ConnectDhcp("model","wrong") || WifiNetworkHelper.HelperException==null)return 4;
  if(!WifiNetworkHelper.ScanAndConnectDhcp("model","secret"))return 5;
  if(WifiNetworkHelper.ScanAndConnectDhcp("absent","secret") || WifiNetworkHelper.Status!=NetworkHelperStatus.ErrorConnetingToWiFiWhileScanning)return 6;
  Prepare(0);using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(3);if(WifiNetworkHelper.Reconnect(token:cancel.Token) || WifiNetworkHelper.Status!=NetworkHelperStatus.TokenExpiredWaitingIPAddress)return 7;}
  Prepare(1);Scheduler.SetUtcNow(new DateTime(2020,1,1));using(var cancel=new CancellationTokenSource()){cancel.CancelAfter(3);if(WifiNetworkHelper.Reconnect(true,token:cancel.Token) || WifiNetworkHelper.Status!=NetworkHelperStatus.TokenExpiredWaitingDateTime)return 8;}
  Scheduler.SetUtcNow(new DateTime(2025,1,1));if(!WifiNetworkHelper.Reconnect(true))return 9;WifiNetworkHelper.Reset();return 255;
 }
 [DllImport("nilframework",EntryPoint="wifi_model_pressure",CallingConvention=CallingConvention.Cdecl)]static extern void Pressure(int bytes);
 [DllImport("nilframework",EntryPoint="wifi_model_unpressure",CallingConvention=CallingConvention.Cdecl)]static extern void Unpressure();
 public static int Oom(){Scheduler.RunOnce();using var wifi=WifiAdapter.FindAllAdapters()[0];wifi.ScanAsync();Thread.Sleep(1);Scheduler.RunOnce(1);Pressure(128);bool failed=false;try{Pump();}catch(OutOfMemoryException){failed=true;}finally{Unpressure();}if(!failed)return 1;if(State(0)!=0)return 3;wifi.ScanAsync();Pump();return State(0)==0 && wifi.NetworkReport.AvailableNetworks.Length==2?255:2;}
 public static int Unavailable(){try{WifiAdapter.FindAllAdapters();return 1;}catch(NotSupportedException){}return 255;}
}
