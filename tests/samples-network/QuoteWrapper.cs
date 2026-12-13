using System;using NilFramework.Scheduling;
public static class QuoteWrapper {public static int Run(){Scheduler.SetUtcNow(new DateTime(2025,1,1));QOTDClient.Program.Main();return 1;}}
