// Source-profile lowering for modern Roslyn interpolation without desktop BCL.
// Selected invariant number, enum and object formatting.
namespace System.Runtime.CompilerServices;

[InterpolatedStringHandler]
public struct DefaultInterpolatedStringHandler
{
    private string text;
    public DefaultInterpolatedStringHandler(int literalLength, int formattedCount) { text = string.Empty; }
    public void AppendLiteral(string value) { text = string.Concat(text, value); }
    public void AppendFormatted(int value) { text = string.Concat(text, value.ToString()); }
    public void AppendFormatted(long value) { text=string.Concat(text,value.ToString()); }
    public void AppendFormatted(ulong value) { text=string.Concat(text,value.ToString()); }
    public void AppendFormatted(double value) { text=string.Concat(text,value.ToString()); }
    public void AppendFormatted(float value) { text=string.Concat(text,value.ToString()); }
    public void AppendFormatted(double value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(float value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(int value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(uint value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(long value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(ulong value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(byte value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(sbyte value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(short value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(ushort value,string? format) { text=string.Concat(text,value.ToString(format)); }
    public void AppendFormatted(string value) { text = string.Concat(text, value); }
    public void AppendFormatted<T>(T value) { object? boxed=value; text=string.Concat(text,boxed==null?string.Empty:boxed.ToString()); }
    public void AppendFormatted<T>(T value,string? format) { text=string.Concat(text,NilFramework.CompilerServices.EnumFormatting<T>.FormatValue(value,format)); }
    public string ToStringAndClear() { string result = text; text = string.Empty; return result; }
}
