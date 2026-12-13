namespace System;

public readonly ref struct SpanByte
{
    private static readonly byte[] empty=new byte[0];
    private readonly byte[]? buffer;
    private readonly int offset,length;
    public SpanByte(byte[]? array) : this(array,0,array==null ? 0 : array.Length) { }
    public SpanByte(byte[]? array,int start,int length)
    {
        int available=array==null ? 0 : array.Length;
        if (start<0 || length<0 || start>available || length>available-start) throw new ArgumentOutOfRangeException("length");
        buffer=array; offset=start; this.length=length;
    }
    public static SpanByte Empty => default;
    public int Length => length;
    public bool IsEmpty => length==0;
    internal byte[] Data => buffer==null ? empty : buffer;
    internal int Offset => offset;
    public byte this[int index]
    {
        get { Validate(index); return Data[offset+index]; }
        set { Validate(index); Data[offset+index]=value; }
    }
    private void Validate(int index) { if (index<0 || index>=length) throw new ArgumentOutOfRangeException("index"); }
    public SpanByte Slice(int start) => Slice(start,length-start);
    public SpanByte Slice(int start,int count)
    {
        if (start<0 || count<0 || start>length || count>length-start) throw new ArgumentOutOfRangeException("start");
        return new SpanByte(buffer,offset+start,count);
    }
    public void CopyTo(SpanByte destination)
    {
        if (destination.length<length) throw new ArgumentException("Destination is too short.","destination");
        if (buffer==destination.buffer && destination.offset>offset && destination.offset-offset<length)
            for (int i=length-1;i>=0;i--) destination[i]=this[i];
        else for (int i=0;i<length;i++) destination[i]=this[i];
    }
    public byte[] ToArray() { var result=new byte[length]; CopyTo(new SpanByte(result)); return result; }
    public static implicit operator SpanByte(byte[]? array) => new SpanByte(array);
}
