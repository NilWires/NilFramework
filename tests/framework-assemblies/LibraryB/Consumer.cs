using System;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace FrameworkConsumer;
public sealed class Sensor : Reading<long> { public override long Read()=>Value+1; }
public static class Second
{
    private struct ProfileEnumerator : System.Collections.IEnumerator, IDisposable
    {
        private int position;
        object System.Collections.IEnumerator.Current => position;
        public bool MoveNext(){position++;return position<=2;}
        public void Reset(){position=0;}
        public void Dispose(){position=99;}
    }
    private sealed class ProfileEnumerable : System.Collections.IEnumerable
    {
        public System.Collections.IEnumerator GetEnumerator()=>new ProfileEnumerator();
    }
    public static bool InterfaceReferences()
    {
        // Profile interface TypeRefs survive normalization of a separate DLL.
        System.Collections.IEnumerable source=new ProfileEnumerable();int sum=0;
        foreach(object item in source)sum+=(int)item;
        if(sum!=3)return false;
        object boxed=new ProfileEnumerator();
        var reader=(System.Collections.IEnumerator)boxed;
        ((IDisposable)boxed).Dispose();
        if((int)reader.Current!=99)return false;
        try{var wrong=(System.Collections.IEnumerator)(object)42;wrong.MoveNext();return false;}
        catch(InvalidCastException){return true;}
    }
    public static int Sum(IEnumerable<int> items) {int total=0;foreach(int item in items)total+=item;return total;}
    public static bool Map(IDictionary<string,long> map)=>map["answer"]==9000000000L;
    public static async Task<int> Async() {int result=await First.Async();return result+3;}
    public static long Time()=>TimeSpan.FromMilliseconds(7).Ticks;
    public static bool Fail() {try {throw new InvalidOperationException("cross-library");} catch(InvalidOperationException error){return error.Message=="cross-library";} }
}
