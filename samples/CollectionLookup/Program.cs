using System.Collections.Generic;

namespace NilFramework.Samples.CollectionLookup;

public sealed class Reading { public int Sensor; public double Value; }

public static class Program
{
    public static int Main()
    {
        var latest = new Dictionary<int, Reading>();
        var pending = new Queue<int>();
        var active = new HashSet<int>();
        var history = new List<Reading>();
        for (int i = 0; i < 24; i++) {
            var reading = new Reading { Sensor = i % 4, Value = i * 0.5 };
            latest[reading.Sensor] = reading; history.Add(reading);
            if (active.Add(reading.Sensor)) pending.Enqueue(reading.Sensor);
        }
        int checks = latest.Count == 4 ? 1 : 0;
        if (history.Count == 24) checks |= 2;
        if (active.Count == 4 && pending.Count == 4) checks |= 4;
        IReadOnlyDictionary<int, Reading> view = latest;
        int sum = 0; foreach (int sensor in view.Keys) sum += sensor;
        if (sum == 6) checks |= 8;
        if (latest.TryGetValue(3, out Reading? last) && last.Value == 11.5) checks |= 16;
        while (pending.TryDequeue(out int sensor)) active.Remove(sensor);
        if (active.Count == 0) checks |= 32;
        history.Reverse(); if (history[0].Sensor == 3) checks |= 64;
        latest.Clear(); history.Clear(); if (view.Count == 0 && history.Count == 0) checks |= 128;
        return checks;
    }
}
