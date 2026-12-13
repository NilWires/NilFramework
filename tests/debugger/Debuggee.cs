namespace NilFramework.Debugging;
public static class Debuggee
{
    public static int Entry(int left, int right)
    {
        int sum = left + right;
        int doubled = Twice(sum);
        int result = doubled + 3;
        return result;
    }
    public static int Spin(int left,int right)
    {
        int value=left;
        while(true) value=unchecked(value+1);
    }
    private static int Twice(int value)
    {
        int doubled = value * 2;
        return doubled;
    }
}
