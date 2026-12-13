using System;
namespace System.Text;

/// <summary>Single-owner character builder; storage is limited by MaxCapacity and the managed heap.</summary>
public sealed class StringBuilder
{
    private char[] buffer;
    private int length;
    private readonly int maxCapacity;
    public StringBuilder() : this(16, int.MaxValue) { }
    public StringBuilder(int capacity) : this(capacity, int.MaxValue) { }
    public StringBuilder(string? value) : this(value == null ? 16 : value.Length, int.MaxValue) { Append(value); }
    public StringBuilder(int capacity, int maxCapacity)
    {
        if (maxCapacity < 1 || capacity < 0 || capacity > maxCapacity) throw new ArgumentOutOfRangeException();
        this.maxCapacity = maxCapacity;
        if (capacity == 0) capacity = maxCapacity < 16 ? maxCapacity : 16;
        buffer = new char[capacity];
    }
    public int MaxCapacity => maxCapacity;
    public int Capacity
    {
        get => buffer.Length;
        set
        {
            if (value < length || value > maxCapacity || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == buffer.Length) return;
            var replacement = new char[value];
            for (int i = 0; i < length; i++) replacement[i] = buffer[i];
            buffer = replacement;
        }
    }
    public int Length
    {
        get => length;
        set
        {
            if (value < 0 || value > maxCapacity) throw new ArgumentOutOfRangeException(nameof(value));
            Ensure(value);
            for (int i = length; i < value; i++) buffer[i] = '\0';
            length = value;
        }
    }
    public char this[int index]
    {
        get { if (index < 0 || index >= length) throw new IndexOutOfRangeException(); return buffer[index]; }
        set { if (index < 0 || index >= length) throw new ArgumentOutOfRangeException(nameof(index)); buffer[index] = value; }
    }
    private void Ensure(int required)
    {
        if (required > maxCapacity || required < 0) throw new ArgumentOutOfRangeException();
        if (required <= buffer.Length) return;
        int doubled = buffer.Length <= maxCapacity / 2 ? buffer.Length * 2 : maxCapacity;
        Capacity = doubled < required ? required : doubled;
    }
    public StringBuilder Append(string? value)
    {
        if (value == null) return this;
        if (value.Length > maxCapacity - length) throw new ArgumentOutOfRangeException();
        Ensure(length + value.Length);
        for (int i = 0; i < value.Length; i++) buffer[length + i] = value[i];
        length += value.Length; return this;
    }
    public StringBuilder Append(char value) { if (length == maxCapacity) throw new ArgumentOutOfRangeException(); Ensure(length + 1); buffer[length++] = value; return this; }
    public StringBuilder Append(string? value,int startIndex,int count)
    {
        if(value==null){if(startIndex==0&&count==0)return this;throw new ArgumentNullException(nameof(value));}
        if(startIndex<0||count<0||startIndex>value.Length-count)throw new ArgumentOutOfRangeException();
        if(count>maxCapacity-length)throw new ArgumentOutOfRangeException();Ensure(length+count);
        for(int i=0;i<count;i++)buffer[length+i]=value[startIndex+i];length+=count;return this;
    }
    public StringBuilder Append(object? value) => Append(value?.ToString());
    public StringBuilder Append(int value) => Append(value.ToString());
    public StringBuilder Append(long value) => Append(value.ToString());
    public StringBuilder Append(double value) => Append(value.ToString());
    public StringBuilder Append(bool value) => Append(value.ToString());
    public StringBuilder Insert(int index,string? value)
    {
        if(index<0 || index>length)throw new ArgumentOutOfRangeException(nameof(index));
        if(value!=null && value.Length>maxCapacity-length)throw new ArgumentOutOfRangeException("requiredLength");
        return Insert(index,value,1);
    }
    public StringBuilder Insert(int index,char value)=>Insert(index,value.ToString());
    public StringBuilder Insert(int index,object? value)=>Insert(index,value?.ToString());
    public StringBuilder Insert(int index,string? value,int count)
    {
        if(count<0)throw new ArgumentOutOfRangeException(nameof(count));
        if(index<0 || index>length)throw new ArgumentOutOfRangeException(nameof(index));
        if(count==0 || string.IsNullOrEmpty(value))return this;
        if(count>(maxCapacity-length)/value.Length)throw new OutOfMemoryException();
        int added=value.Length*count;Ensure(length+added);
        for(int i=length-1;i>=index;i--)buffer[i+added]=buffer[i];
        int at=index;for(int repeat=0;repeat<count;repeat++)for(int i=0;i<value.Length;i++)buffer[at++]=value[i];
        length+=added;return this;
    }
    public StringBuilder AppendLine() => Append("\r\n");
    public StringBuilder AppendLine(string? value) => Append(value).AppendLine();
    public StringBuilder Clear() { length = 0; return this; }
    public override string ToString() => new string(buffer, 0, length);
    public string ToString(int startIndex, int length)
    {
        if (startIndex < 0 || length < 0 || startIndex > this.length - length) throw new ArgumentOutOfRangeException();
        return new string(buffer, startIndex, length);
    }
}
