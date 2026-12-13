namespace ManagedDelegates;
public static class Negative
{
    private delegate void ByReference(ref int value);
    private delegate ref int RefResult();
    private delegate int Five(int a,int b,int c,int d,int e);
    private static int field;
    private static void Mutate(ref int value){value++;}
    private static ref int Get()=>ref field;
    private static int Sum(int a,int b,int c,int d,int e)=>a+b+c+d+e;
    public static int RefArgument(){ByReference callback=Mutate;int value=0;callback(ref value);return value;}
    public static int RefReturn(){RefResult callback=Get;return callback();}
    public static int TooMany(){Five callback=Sum;return callback(1,2,3,4,5);}
}
