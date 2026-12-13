using System;
public static class CloneCases {
 class Leaf {public int Value;public Leaf(int value){Value=value;}}
 struct State {public long Wide;public object Link;public double Value;}
 class Base {readonly int tag;public static int Calls;public Base(){tag=17;Calls++;}public int Tag=>tag;public Base Copy()=>(Base)MemberwiseClone();}
 class Derived:Base {public static int Created;public State State;public Leaf Leaf;public Base Self;public int[] Values;public Action Action;public Derived(){Created++;}}
 public static int Run(){
  Base.Calls=Derived.Created=0;var original=new Derived();var leaf=new Leaf(19);var linked=new Leaf(31);int calls=0;
  original.State=new State{Wide=0x1234567890L,Link=linked,Value=2.5};original.Leaf=leaf;original.Values=new[]{3,5,7};original.Self=original;original.Action=()=>calls++;
  var clone=(Derived)original.Copy();
  if(ReferenceEquals(clone,original) || clone.Tag!=17 || Base.Calls!=1 || Derived.Created!=1)return 1;
  if(clone.State.Wide!=0x1234567890L || clone.State.Value!=2.5 || !ReferenceEquals(clone.State.Link,linked) || !ReferenceEquals(clone.Leaf,leaf) || !ReferenceEquals(clone.Self,original) || !ReferenceEquals(clone.Values,original.Values))return 2;
  clone.State.Wide=37;if(original.State.Wide==37)return 3;clone.Values[1]=41;if(original.Values[1]!=41)return 4;
  clone.Action();if(calls!=1)return 5;clone.Self=null;original=null;leaf=null;linked=null;GC.Collect();
  if(clone.Leaf.Value!=19 || ((Leaf)clone.State.Link).Value!=31 || clone.Values[1]!=41)return 6;
  object[] keep=new object[512];int count=0;
  try{while(count<keep.Length)keep[count++]=new byte[2048];}catch(OutOfMemoryException){count--;}
  try{while(count<keep.Length)keep[count++]=new byte[1];}catch(OutOfMemoryException){count--;}
  bool failed=false;try{clone.Copy();}catch(OutOfMemoryException){failed=true;}
  if(!failed || keep[0]==null)return 7;keep=null;GC.Collect();var retry=(Derived)clone.Copy();
  if(ReferenceEquals(retry,clone) || retry.Leaf.Value!=19 || Base.Calls!=1 || Derived.Created!=1)return 8;
  return 255;
 }
}
