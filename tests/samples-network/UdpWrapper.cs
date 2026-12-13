using System;using NilFramework.Scheduling;
public static class UdpWrapper {public static int Run(){Scheduler.SetUtcNow(new DateTime(2025,1,1));UdpEchoServer.Program.Main();return 1;}}
