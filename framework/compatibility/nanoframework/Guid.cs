using System.Runtime.InteropServices;
namespace System;

/// <summary>Selected 16-byte Guid value API. NewGuid requires an explicitly configured entropy provider.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct Guid : IEquatable<Guid>, IComparable<Guid>, IComparable
{
    private readonly uint a,b,c,d;
    public static readonly Guid Empty;
    private Guid(uint a,uint b,uint c,uint d){this.a=a;this.b=b;this.c=c;this.d=d;}
    public Guid(int a,short b,short c,byte d,byte e,byte f,byte g,byte h,byte i,byte j,byte k)
        :this(unchecked((uint)a),unchecked((ushort)b),unchecked((ushort)c),d,e,f,g,h,i,j,k) { }
    public Guid(uint a,ushort b,ushort c,byte d,byte e,byte f,byte g,byte h,byte i,byte j,byte k)
    {
        this.a=a;this.b=(uint)b|((uint)c<<16);
        this.c=(uint)d|((uint)e<<8)|((uint)f<<16)|((uint)g<<24);
        this.d=(uint)h|((uint)i<<8)|((uint)j<<16)|((uint)k<<24);
    }
    public Guid(byte[] b)
    {
        if(b==null)throw new ArgumentNullException(nameof(b));
        if(b.Length!=16)throw new ArgumentException("Guid byte array must contain 16 bytes.",nameof(b));
        a=Word(b,0);this.b=Word(b,4);c=Word(b,8);d=Word(b,12);
    }
    public Guid(string g){if(g==null)throw new ArgumentNullException(nameof(g));this=Parse(g);}
    private static uint Word(byte[] bytes,int offset)=>(uint)bytes[offset]|(uint)bytes[offset+1]<<8|(uint)bytes[offset+2]<<16|(uint)bytes[offset+3]<<24;
    private static void Write(byte[] bytes,int offset,uint word){for(int i=0;i<4;i++)bytes[offset+i]=unchecked((byte)(word>>(i*8)));}
    public byte[] ToByteArray(){var result=new byte[16];Write(result,0,a);Write(result,4,b);Write(result,8,c);Write(result,12,d);return result;}
    public static Guid NewGuid()
    {
        int e=Words(out uint a,out uint b,out uint c,out uint d);
        if(e==-6)throw new NotSupportedException("Guid.NewGuid requires a configured entropy provider.");
        if(e!=0)throw new InvalidOperationException("Guid entropy provider failed.");
        return new Guid(a,(b&0x0fffffffU)|0x40000000U,(c&0xffffff3fU)|0x80U,d);
    }
    [DllImport("nilframework",EntryPoint="hex_entropy_words",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Words(out uint a,out uint b,out uint c,out uint d);
    public bool Equals(Guid value)=>a==value.a && b==value.b && c==value.c && d==value.d;
    public override bool Equals(object? value)=>value is Guid guid && Equals(guid);
    public override int GetHashCode()=>unchecked((int)(a^b^c^d));
    public static bool operator ==(Guid left,Guid right)=>left.Equals(right);
    public static bool operator !=(Guid left,Guid right)=>!left.Equals(right);
    private static int Compare(uint left,uint right)=>left<right?-1:left>right?1:0;
    public int CompareTo(object? value)
    {
        if(value==null)return 1;
        if(value is Guid other)return CompareTo(other);
        throw new ArgumentException("Object must be a Guid.",nameof(value));
    }
    public int CompareTo(Guid value)
    {
        int n=Compare(a,value.a);if(n!=0)return n;
        n=Compare(b&65535,value.b&65535);if(n!=0)return n;
        n=Compare(b>>16,value.b>>16);if(n!=0)return n;
        for(int i=0;i<8;i++){uint left=i<4?c:d,right=i<4?value.c:value.d;int shift=(i%4)*8;n=Compare((left>>shift)&255,(right>>shift)&255);if(n!=0)return n;}
        return 0;
    }
    public override string ToString()=>ToString("D");
    public string ToString(string? format)
    {
        char f=string.IsNullOrEmpty(format)?'d':format.Length==1?(char)(format[0]|32):'\0';
        if(f!='d' && f!='n' && f!='b' && f!='p')throw new FormatException("Supported Guid formats are D, N, B and P.");
        bool wrapper=f=='b'||f=='p',dash=f!='n';var text=new char[wrapper?38:dash?36:32];int at=0;
        if(wrapper)text[at++]=f=='b'?'{':'(';
        byte[] bytes=ToByteArray();const string hex="0123456789abcdef";
        for(int i=0;i<16;i++)
        {
            if(dash && (i==4||i==6||i==8||i==10))text[at++]='-';
            int wire=i<4?3-i:i<6?9-i:i<8?13-i:i;byte v=bytes[wire];text[at++]=hex[v>>4];text[at++]=hex[v&15];
        }
        if(wrapper)text[at]=f=='b'?'}':')';return new string(text);
    }
    private static bool White(char value)=>value==' '||value>='\t'&&value<='\r'||value=='\u0085'||value=='\u00a0'||value=='\u1680'||value>='\u2000'&&value<='\u200a'||value=='\u2028'||value=='\u2029'||value=='\u202f'||value=='\u205f'||value=='\u3000';
    private static int Hex(char c)=>c>='0'&&c<='9'?c-'0':c>='a'&&c<='f'?c-'a'+10:c>='A'&&c<='F'?c-'A'+10:-1;
    public static Guid Parse(string input)
    {
        if(input==null)throw new ArgumentNullException(nameof(input));
        if(!TryParse(input,out Guid value))throw new FormatException("Invalid Guid value.");return value;
    }
    public static bool TryParse(string? input,out Guid result)
    {
        result=default;string? text=input;if(text==null)return false;int first=0,last=text.Length;
        while(first<last && White(text[first]))first++;while(last>first && White(text[last-1]))last--;
        bool wrapped=false;
        if(last-first>=2 && (text[first]=='{'&&text[last-1]=='}'||text[first]=='('&&text[last-1]==')')){first++;last--;wrapped=true;}
        int size=last-first;if(size!=32 && size!=36 || wrapped && size!=36)return false;
        bool dash=size==36;var bytes=new byte[16];int at=first;
        for(int i=0;i<16;i++)
        {
            if(dash && (i==4||i==6||i==8||i==10) && text[at++]!='-')return false;
            int high=Hex(text[at++]),low=Hex(text[at++]);if(high<0||low<0)return false;
            int wire=i<4?3-i:i<6?9-i:i<8?13-i:i;bytes[wire]=(byte)((high<<4)|low);
        }
        result=new Guid(bytes);return true;
    }
    [Obsolete("Use TryParse instead.")]
    public static bool TryParseGuidWithDashes(string? input,out Guid result)
    {
        result=default;
        // The pinned implementation accepts only D and brace-wrapped D.
        // Reject malformed input without exposing its indexing/partial-result bugs.
        if(input==null || !(input.Length==36 || input.Length==38 && input[0]=='{' && input[37]=='}'))return false;
        return TryParse(input,out result);
    }
}
