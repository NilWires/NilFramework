using System.Collections.Generic;

namespace NilFramework.Samples.CoreCollections;

public sealed class Reading
{
    public int Value;
    public Reading(int value) { Value = value; }
}

public static class Program
{
    public static int Main()
    {
        var history = new List<Reading>();
        var pending = new Queue<Reading>();
        var recent = new Stack<Reading>();
        for (int i = 1; i <= 16; i++)
        {
            var reading = new Reading(i);
            history.Add(reading); pending.Enqueue(reading);
        }
        int sum = 0;
        foreach (Reading reading in history) sum += reading.Value;
        while (pending.TryDequeue(out Reading reading)) recent.Push(reading);
        bool order = recent.Pop().Value == 16 && recent.Peek().Value == 15;
        history.RemoveRange(0, 8);
        bool remaining = history.Count == 8 && history[0].Value == 9;
        history.Clear(); pending.Clear(); recent.Clear();
        return sum == 136 && order && remaining ? 255 : 1;
    }
}
