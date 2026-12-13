using System;using System.Device.Wifi;using System.Threading;using System.Runtime.InteropServices;using System.Net.Sockets;using NilFramework.Scheduling;
namespace WifiSdkTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="wifi_sdk_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int n);
 [DllImport("nilframework",EntryPoint="wifi_sdk_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int n);
 private static int calls;
 private static void Changed(WifiAdapter sender,object e){calls++;var all=sender.NetworkReport.AvailableNetworks;if(all.Length!=2 || all[0].Ssid!="model" || all[0].Bsid!="02-00-00-00-00-01" || all[0].SignalBars!=4 || all[1].SignalBars!=0)throw new Exception("SDK scan copy");}
 private static void Pump(){for(int i=0;i<4;i++){Thread.Sleep(1);Scheduler.RunOnce();}}
 public static int Connect(){using var wifi=WifiAdapter.FindAllAdapters()[0];if(wifi.NetworkInterface!=0)return 1;wifi.SetDeviceName("node");if(wifi.Connect("model",WifiReconnectionKind.Automatic,"12345678").ConnectionStatus!=WifiConnectionStatus.Success || State(2)!=1)return 2;
  wifi.Disconnect();if(State(2)!=0)return 3;
  Fault(3);if(wifi.Connect("model",WifiReconnectionKind.Manual,"12345678").ConnectionStatus!=WifiConnectionStatus.Timeout)return 4;
  Fault(6);if(wifi.Connect("model",WifiReconnectionKind.Automatic,"12345678").ConnectionStatus!=WifiConnectionStatus.Timeout)return 5;
  Fault(4);try{wifi.Connect("model",WifiReconnectionKind.Automatic,"12345678");return 6;}catch(SocketException e){if(e.ErrorCode!=10055)return 7;}
  Fault(0);if(wifi.Connect(new string('a',32),WifiReconnectionKind.Manual,"12345678").ConnectionStatus!=WifiConnectionStatus.Success)return 8;wifi.Disconnect();return 255;}
 public static int Scan(){calls=0;using var wifi=WifiAdapter.FindAllAdapters()[0];wifi.AvailableNetworksChanged+=Changed;wifi.ScanAsync();if(State(0)!=1 || calls!=0)return 1;Scheduler.RunOnce();if(calls!=0)return 2;Pump();if(calls!=1 || State(0)!=0 || State(1)!=0)return 3;var report=wifi.NetworkReport;GC.Collect();wifi.ScanAsync();Pump();if(calls!=2 || report.AvailableNetworks[0].Ssid!="model")return 4;return 255;}
 public static int Cleanup(){var wifi=WifiAdapter.FindAllAdapters()[0];Fault(1);wifi.ScanAsync();try{wifi.Dispose();return 1;}catch(SocketException e){if(e.ErrorCode!=10060)return 2;}if(State(0)!=1)return 3;
  Fault(0);using var next=WifiAdapter.FindAllAdapters()[0];next.ScanAsync();wifi.Dispose();Pump();if(State(0)!=0 || State(1)!=0)return 4;
  Fault(2);next.ScanAsync();try{Pump();return 5;}catch(SocketException e){if(e.ErrorCode!=10055)return 6;}if(State(1)!=1)return 7;
  Fault(0);using var retry=WifiAdapter.FindAllAdapters()[0];retry.ScanAsync();next.Dispose();Pump();if(State(1)!=0)return 8;
  for(int i=0;i<20;i++){Fault(5);try{retry.ScanAsync();return 9;}catch(SocketException e){if(e.ErrorCode!=10055)return 10;}}
  Fault(0);retry.ScanAsync();Pump();return State(0)==0 && State(1)==0?255:11;}
 public static int Unavailable(){try{WifiAdapter.FindAllAdapters();return 1;}catch(NotSupportedException){}return 255;}
}
