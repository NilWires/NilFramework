using System;using NilFramework.Scheduling;
public static class SsdpWrapper {public static int Run(){Scheduler.SetUtcNow(new DateTime(2025,1,1));DumpSSDPRequests.Program.Main();return 1;}}
