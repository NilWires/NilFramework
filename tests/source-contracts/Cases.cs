using System;
using System.Collections.Generic;
using System.Collections;
using System.Device.Gpio;
using System.Device.Spi;
namespace SourceContracts;
public static class Cases
{
    private sealed class EventSource
    {
        public event EventHandler? Changed;
        public int Seen;
        public void Raise(EventArgs args)=>Changed?.Invoke(this,args);
        public void Handler(object sender,EventArgs args){if(ReferenceEquals(sender,this) && args!=null)Seen++;}
    }
    private static bool PlainEvents()
    {
        if(!ReferenceEquals(EventArgs.Empty,EventArgs.Empty) || EventArgs.Empty.GetType()!=typeof(EventArgs) || new EventArgs().GetType()!=typeof(EventArgs))return false;
        object other=new object();if(other is EventArgs || new EventSource() is EventArgs)return false;
        if(typeof(List<EventArgs>).IsGenericType==false)return false;
        var source=new EventSource();EventHandler handler=source.Handler;
        source.Changed+=handler;source.Changed+=handler;GC.Collect();source.Raise(new EventArgs());
        if(source.Seen!=2)return false;source.Changed-=handler;GC.Collect();source.Raise(new EventArgs());
        if(source.Seen!=3)return false;source.Changed-=handler;source.Raise(new EventArgs());return source.Seen==3;
    }
    private struct RootedPair {public PinValuePair Pair;public string Text;}
    private sealed class SharedItem { public int Value; }
    private sealed class DerivedList:ArrayList
    {
        public int Adds,Copies,Reads;
        public override int Add(object? value){Adds++;return base.Add(value);}
        public override int Count {get{Reads++;return base.Count;}}
        public override void CopyTo(Array array,int index){Copies++;base.CopyTo(array,index);}
    }
    private sealed class CountView:ArrayList {public override int Count=>0;}
    private static bool ListCopies()
    {
        var item=new SharedItem{Value=7};var original=new ArrayList();
        original.Add(item);original.Add(null);original.Add("retained");
        var copy=(ArrayList)((ICloneable)original).Clone();GC.Collect();
        if(!ReferenceEquals(original.SyncRoot,original.SyncRoot) || ReferenceEquals(original.SyncRoot,copy.SyncRoot))return false;
#if !SOURCE_CONTRACT_ORACLE
        // Pinned nanoFramework uses a separate lazy root; desktop .NET uses this.
        if(ReferenceEquals(original.SyncRoot,original))return false;
#endif
        if(ReferenceEquals(copy,original) || !ReferenceEquals(copy[0],item) || copy.Count!=3 || copy[1]!=null)return false;
        original.RemoveAt(0);copy.Add(9);item.Value=17;
        if(original.Count!=2 || copy.Count!=4 || ((SharedItem)copy[0]).Value!=17)return false;
        Array destination=new object[5];copy.CopyTo(destination);
        var objects=(object[])destination;GC.Collect();
        if(!ReferenceEquals(objects[0],item) || objects[1]!=null || (string)objects[2]!="retained" || (int)objects[3]!=9 || objects[4]!=null)return false;
        var numbers=new ArrayList();numbers.Add(3);numbers.Add(8);
        Array integers=new int[2];numbers.CopyTo(integers);
        if(((int[])integers)[0]!=3 || ((int[])integers)[1]!=8)return false;
        int errors=0;try{copy.CopyTo((Array)null);}catch(ArgumentNullException){errors++;}
        try{copy.CopyTo((Array)new object[1]);}catch(ArgumentException){errors++;}
        if(errors!=2 || ((ArrayList)new ArrayList().Clone()).Count!=0)return false;
        var derived=new DerivedList();ArrayList polymorphic=derived;
        ((IList)derived).Add("derived");polymorphic.Add(3);GC.Collect();
        if(polymorphic.Count!=2 || derived.Adds!=2 || derived.Reads==0)return false;
        Array target=new object[2];polymorphic.CopyTo(target);
        if(derived.Copies!=1 || (string)((object[])target)[0]!="derived" || (int)((object[])target)[1]!=3)return false;
        // Upstream base operations read private storage size, not an override
        // that exposes a different logical Count to callers.
        var view=new CountView();view.Add(3);view.Add(8);
        var storageCopy=(ArrayList)view.Clone();Array storage=new object[2];view.CopyTo(storage);
        int expectedSearch=1;
#if SOURCE_CONTRACT_ORACLE
        // Desktop ArrayList.BinarySearch uses virtual Count; pinned nanoFramework
        // explicitly passes its private _size. Clone/CopyTo agree on both.
        expectedSearch=-1;
#endif
        return view.Count==0 && storageCopy.Count==2 && (int)((object[])storage)[0]==3 && (int)((object[])storage)[1]==8 && view.BinarySearch(8,null)==expectedSearch;
    }
    public static int Versions()
    {
        try{throw new PlatformNotSupportedException();}catch(PlatformNotSupportedException error){if(error is not NotSupportedException)return -1;GC.Collect();}
        int bits=0;var shortVersion=new Version(1,2);var full=new Version(1,2,3,4);
        if(shortVersion.Major==1 && shortVersion.Minor==2 && shortVersion.Build==-1 && shortVersion.Revision==-1)bits|=1;
        if(full.Major==1 && full.Minor==2 && full.Build==3 && full.Revision==4)bits|=2;
        if(shortVersion.ToString()=="1.2" && full.ToString()=="1.2.3.4")bits|=4;
        object boxed=full;GC.Collect();
        if(boxed.Equals(new Version(1,2,3,4)) && !boxed.Equals(shortVersion) && !boxed.Equals(null) && !boxed.Equals("1.2.3.4"))bits|=8;
        int expected=(1<<28)|(2<<20)|(3<<12)|4;if(full.GetHashCode()==expected && boxed.GetHashCode()==expected)bits|=16;
        if(new Version(0,0,0,0).ToString()=="0.0.0.0" && new Version(int.MaxValue,int.MaxValue).ToString()=="2147483647.2147483647")bits|=32;
        int errors=0;try{new Version(-1,0);}catch(ArgumentOutOfRangeException){errors++;}try{new Version(0,-1);}catch(ArgumentOutOfRangeException){errors++;}try{new Version(0,0,-1,0);}catch(ArgumentOutOfRangeException){errors++;}try{new Version(0,0,0,-1);}catch(ArgumentOutOfRangeException){errors++;}
        if(errors==4)bits|=64;
        if(!new Version(1,2).Equals(new Version(1,2,0,0)) && new Version(1,2).Equals(new Version(1,2)))bits|=128;
        return bits;
    }
    public static int HardwareValues()
    {
        if(!PlainEvents())return -20;
        if(!ListCopies())return -21;
        int bits=0;var pair=new PinValuePair(31,PinValue.High);var (number,value)=pair;
        if(number==31 && value==PinValue.High && pair.PinNumber==31 && pair.PinValue==PinValue.High)bits|=1;
        var zero=default(PinValuePair);if(zero.PinNumber==0 && zero.PinValue==PinValue.Low)bits|=2;
        var pairs=new[]{pair,new PinValuePair(-1,PinValue.Low)};object boxed=pairs[0];GC.Collect();
        var copy=(PinValuePair)boxed;if(copy.PinNumber==31 && copy.PinValue==PinValue.High && pairs[1].PinNumber==-1)bits|=4;
        var wait=new WaitForEventResult{EventTypes=PinEventTypes.Rising|PinEventTypes.Falling,TimedOut=false};
        if(wait.EventTypes==(PinEventTypes)3 && !wait.TimedOut)bits|=8;
        object saved=wait;wait.TimedOut=true;GC.Collect();var original=(WaitForEventResult)saved;
        if(!original.TimedOut && original.EventTypes==(PinEventTypes)3 && wait.TimedOut)bits|=16;
        if((int)SpiSharingMode.Exclusive==0 && (int)SpiSharingMode.Shared==1 && SpiSharingMode.Shared.ToString()=="Shared")bits|=32;
        var roots=new[]{new RootedPair{Pair=pair,Text="retained"}};GC.Collect();
        if(roots[0].Pair.PinValue==PinValue.High && roots[0].Text=="retained")bits|=64;
        var result=default(WaitForEventResult);if(result.EventTypes==PinEventTypes.None && !result.TimedOut)bits|=128;
        return bits;
    }
}
