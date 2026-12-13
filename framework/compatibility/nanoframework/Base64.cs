namespace System;
public enum Base64FormattingOptions {None=0,InsertLineBreaks=1}
public static partial class Convert
{
    private const string Base64Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    public static string ToBase64String(byte[] inArray)=>ToBase64String(inArray,Base64FormattingOptions.None);
    public static string ToBase64String(byte[] inArray,Base64FormattingOptions options)
    {
        if(inArray==null)throw new ArgumentNullException(nameof(inArray));
        return ToBase64String(inArray,0,inArray.Length,options);
    }
    public static string ToBase64String(byte[] inArray,int offset,int length)=>ToBase64String(inArray,offset,length,Base64FormattingOptions.None);
    public static string ToBase64String(byte[] inArray,int offset,int length,Base64FormattingOptions options)
    {
        if(inArray==null)throw new ArgumentNullException(nameof(inArray));
        if(offset<0||length<0||offset>inArray.Length-length)throw new ArgumentOutOfRangeException();
        if(options!=Base64FormattingOptions.None&&options!=Base64FormattingOptions.InsertLineBreaks)throw new ArgumentException("Invalid Base64 formatting option.",nameof(options));
        long count=((long)length+2)/3*4;
        if(options==Base64FormattingOptions.InsertLineBreaks&&count!=0)count+=(count-1)/76*2;
        if(count>int.MaxValue)throw new OutOfMemoryException();
        if(count==0)return string.Empty;
        var text=new char[(int)count];int at=0,column=0,used=0;
        while(used<length)
        {
            if(options==Base64FormattingOptions.InsertLineBreaks&&column==76){text[at++]='\r';text[at++]='\n';column=0;}
            int remaining=length-used;int a=inArray[offset+used++],b=remaining>1?inArray[offset+used++]:0,c=remaining>2?inArray[offset+used++]:0;
            text[at++]=Base64Alphabet[a>>2];text[at++]=Base64Alphabet[((a&3)<<4)|(b>>4)];
            text[at++]=remaining>1?Base64Alphabet[((b&15)<<2)|(c>>6)]:'=';
            text[at++]=remaining>2?Base64Alphabet[c&63]:'=';column+=4;
        }
        return new string(text);
    }
    private static bool Base64White(char c)=>c==' '||c=='\t'||c=='\r'||c=='\n';
    private static int Base64Digit(char c)=>c>='A'&&c<='Z'?c-'A':c>='a'&&c<='z'?c-'a'+26:c>='0'&&c<='9'?c-'0'+52:c=='+'?62:c=='/'?63:-1;
    public static byte[] FromBase64CharArray(char[] inArray,int offset,int length)
    {
        if(inArray==null)throw new ArgumentNullException(nameof(inArray));
        if(offset<0 || length<0 || offset>inArray.Length-length)throw new ArgumentOutOfRangeException();
        return FromBase64String(new string(inArray,offset,length));
    }
    public static byte[] FromBase64String(string s)
    {
        if(s==null)throw new ArgumentNullException(nameof(s));
        int count=0,padding=0;bool padded=false;
        for(int i=0;i<s.Length;i++)
        {
            char c=s[i];if(Base64White(c))continue;count++;
            if(c=='='){padded=true;padding++;if(padding>2)throw new FormatException("Invalid Base64 padding.");}
            else if(padded||Base64Digit(c)<0)throw new FormatException("Invalid Base64 text.");
        }
        if(count==0)return Array.Empty<byte>();
        if(count%4!=0)throw new FormatException("Invalid Base64 length.");
        int length=count/4*3-padding;if(length<0)throw new FormatException("Invalid Base64 padding.");
        var result=new byte[length];uint block=0;int digits=0,at=0;
        for(int i=0;i<s.Length;i++)
        {
            char c=s[i];if(Base64White(c))continue;
            block=(block<<6)|(uint)(c=='='?0:Base64Digit(c));digits++;
            if(digits==4)
            {
                if(at<length)result[at++]=unchecked((byte)(block>>16));
                if(at<length)result[at++]=unchecked((byte)(block>>8));
                if(at<length)result[at++]=unchecked((byte)block);
                block=0;digits=0;
            }
        }
        return result;
    }
}
