using System.Collections.Generic;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace FrameworkConsumer;
public static class Program
{
    public static int Run()
    {
        int bits=0;var values=First.Values();if(Second.Sum(values)==30)bits|=1;
        IList<int> editable=values;editable.Add(7);if(Second.Sum(values)==37)bits|=2;
        if(Second.Map(First.Map()))bits|=4;
        IReading<long> sensor=new Sensor{Value=9000000000L};if(sensor.Read()==9000000001L)bits|=8;
        var task=Second.Async();for(int i=0;i<30 && !task.IsCompleted;i++)Scheduler.RunOnce();if(task.Result==50)bits|=16;
        if(Second.Time()==70000)bits|=32;
        if(Second.Fail())bits|=64;
        var set=new HashSet<int>();set.Add(11);set.Add(11);if(set.Count==1 && Second.InterfaceReferences())bits|=128;
        return bits;
    }
}
