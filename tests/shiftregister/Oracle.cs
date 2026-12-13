using System;
if(ShiftTests.WaitCases.Run()!=255)throw new Exception("CLR cancellation wait mismatch");
Console.WriteLine("PASS CLR cancellation wait contracts");
