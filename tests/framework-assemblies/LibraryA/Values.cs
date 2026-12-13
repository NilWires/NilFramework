using System.Collections.Generic;
using System.Threading.Tasks;
namespace FrameworkConsumer;
public interface IReading<T> { T Read(); }
public class Reading<T> : IReading<T> { public T Value=default!; public virtual T Read()=>Value; }
public static class First
{
    public static List<int> Values() { var list=new List<int>();list.Add(11);list.Add(19);return list; }
    public static Dictionary<string,long> Map() { var map=new Dictionary<string,long>();map.Add("answer",9000000000L);return map; }
    public static async Task<int> Async() { await Task.Delay(0);return 47; }
}
