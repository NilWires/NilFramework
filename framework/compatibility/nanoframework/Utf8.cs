using System;
namespace System.Text;

public class DecoderFallbackException : ArgumentException {public DecoderFallbackException(string message):base(message){}}
public class EncoderFallbackException : ArgumentException {public EncoderFallbackException(string message):base(message){}}
public abstract class Encoding
{
    private static Encoding? utf8;
    public static Encoding UTF8=>utf8??(utf8=new UTF8Encoding(true,false));
    protected static void Range(int length,int index,int count,string indexName,string countName)
    {
        if(index<0 || index>length)throw new ArgumentOutOfRangeException(indexName);
        if(count<0 || count>length-index)throw new ArgumentOutOfRangeException(countName);
    }
    public abstract int GetByteCount(string s,int index,int count);
    public int GetByteCount(string s){if(s==null)throw new ArgumentNullException("s");return GetByteCount(s,0,s.Length);}
    public abstract int GetBytes(string s,int charIndex,int charCount,byte[] bytes,int byteIndex);
    public byte[] GetBytes(string s){if(s==null)throw new ArgumentNullException("s");var bytes=new byte[GetByteCount(s)];GetBytes(s,0,s.Length,bytes,0);return bytes;}
    public abstract int GetCharCount(byte[] bytes,int index,int count);
    public int GetCharCount(byte[] bytes){if(bytes==null)throw new ArgumentNullException("bytes");return GetCharCount(bytes,0,bytes.Length);}
    public abstract int GetChars(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex);
    public char[] GetChars(byte[] bytes,int index,int count){var chars=new char[GetCharCount(bytes,index,count)];GetChars(bytes,index,count,chars,0);return chars;}
    public char[] GetChars(byte[] bytes){if(bytes==null)throw new ArgumentNullException("bytes");return GetChars(bytes,0,bytes.Length);}
    public string GetString(byte[] bytes,int index,int count)=>new string(GetChars(bytes,index,count));
    public string GetString(byte[] bytes){if(bytes==null)throw new ArgumentNullException("bytes");return GetString(bytes,0,bytes.Length);}
    public virtual byte[] GetPreamble()=>new byte[0];
    public abstract Decoder GetDecoder();
}
public abstract class Decoder
{
    public abstract int GetCharCount(byte[] bytes,int index,int count);
    public abstract int GetCharCount(byte[] bytes,int index,int count,bool flush);
    public abstract int GetChars(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex);
    public abstract int GetChars(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex,bool flush);
    public abstract void Reset();
    public abstract void Convert(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex,int charCount,bool flush,out int bytesUsed,out int charsUsed,out bool completed);
}
public sealed class UTF8Encoding : Encoding
{
    private readonly bool bom,strict;
    public UTF8Encoding():this(false,false){}
    public UTF8Encoding(bool encoderShouldEmitUTF8Identifier):this(encoderShouldEmitUTF8Identifier,false){}
    public UTF8Encoding(bool encoderShouldEmitUTF8Identifier,bool throwOnInvalidBytes){bom=encoderShouldEmitUTF8Identifier;strict=throwOnInvalidBytes;}
    public override byte[] GetPreamble()=>bom?new byte[]{0xef,0xbb,0xbf}:new byte[0];
    public override Decoder GetDecoder()=>new Utf8Decoder(strict);
    private sealed class Utf8Decoder : Decoder
    {
        private readonly bool strict;
        private int value,first,seen,needed;
        public Utf8Decoder(bool strict){this.strict=strict;}
        public override void Reset(){value=first=seen=needed=0;}
        private static void Validate(byte[] bytes,int index,int count)
        {
            if(bytes==null)throw new ArgumentNullException("bytes");
            Range(bytes.Length,index,count,"index","count");
        }
        // Counting uses a local copy of the decoder state. Failed validation or
        // insufficient output space therefore cannot consume a pending prefix.
        private int Decode(byte[] bytes,int index,int count,bool flush,char[]? chars,int offset,bool commit)
        {
            int v=value,f=first,s=seen,n=needed,total=0,end=index+count;
            while(index<end || flush && n!=0)
            {
                int scalar=-1;bool invalid=false;
                if(index==end){scalar=0xfffd;invalid=true;n=s=v=f=0;}
                else
                {
                    int b=bytes[index];
                    if(n==0)
                    {
                        index++;
                        if(b<0x80)scalar=b;
                        else
                        {
                            n=b>=0xc2&&b<=0xdf?2:b>=0xe0&&b<=0xef?3:b>=0xf0&&b<=0xf4?4:0;
                            if(n==0){scalar=0xfffd;invalid=true;}
                            else{f=b;s=1;v=b&((1<<(7-n))-1);}
                        }
                    }
                    else if(b<0x80 || b>0xbf || s==1 && (f==0xe0&&b<0xa0 || f==0xed&&b>0x9f || f==0xf0&&b<0x90 || f==0xf4&&b>0x8f))
                    {scalar=0xfffd;invalid=true;n=s=v=f=0;}
                    else
                    {
                        index++;v=(v<<6)|(b&63);s++;
                        if(s==n){scalar=v;n=s=v=f=0;}
                    }
                }
                if(scalar<0)continue;
                if(invalid && strict)throw new DecoderFallbackException("Invalid UTF-8 sequence.");
                if(chars!=null)
                {
                    if(scalar<=0xffff)chars[offset+total]=(char)scalar;
                    else{int pair=scalar-0x10000;chars[offset+total]=(char)(0xd800+(pair>>10));chars[offset+total+1]=(char)(0xdc00+(pair&1023));}
                }
                total=checked(total+(scalar>0xffff?2:1));
            }
            if(commit){value=v;first=f;seen=s;needed=n;}
            return total;
        }
        public override int GetCharCount(byte[] bytes,int index,int count)=>GetCharCount(bytes,index,count,false);
        public override int GetCharCount(byte[] bytes,int index,int count,bool flush)
        {Validate(bytes,index,count);return Decode(bytes,index,count,flush,null,0,false);}
        public override int GetChars(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex)=>GetChars(bytes,byteIndex,byteCount,chars,charIndex,false);
        public override int GetChars(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex,bool flush)
        {
            Validate(bytes,byteIndex,byteCount);
            if(chars==null)throw new ArgumentNullException("chars");
            if(charIndex<0 || charIndex>chars.Length)throw new ArgumentOutOfRangeException("charIndex");
            int required=Decode(bytes,byteIndex,byteCount,flush,null,0,false);
            if(required>chars.Length-charIndex)throw new ArgumentException("Destination buffer is too small.","chars");
            return Decode(bytes,byteIndex,byteCount,flush,chars,charIndex,true);
        }
        public override void Convert(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex,int charCount,bool flush,out int bytesUsed,out int charsUsed,out bool completed)
        {
            Validate(bytes,byteIndex,byteCount);
            if(chars==null)throw new ArgumentNullException("chars");
            Range(chars.Length,charIndex,charCount,"charIndex","charCount");
            bytesUsed=charsUsed=0;completed=false;
            int savedValue=value,savedFirst=first,savedSeen=seen,savedNeeded=needed,savedBytes=0;
            while(bytesUsed<byteCount)
            {
                int next=bytes[byteIndex+bytesUsed];
                if(needed!=0 && (next<0x80 || next>0xbf || seen==1 && (first==0xe0&&next<0xa0 || first==0xed&&next>0x9f || first==0xf0&&next<0x90 || first==0xf4&&next>0x8f)))
                {
                    if(strict)throw new DecoderFallbackException("Invalid UTF-8 sequence.");
                    if(charsUsed==charCount)break;
                    chars[charIndex+charsUsed++]='\ufffd';Reset();
                    savedValue=savedFirst=savedSeen=savedNeeded=0;savedBytes=bytesUsed;
                    continue; // The invalid continuation belongs to the next scalar.
                }
                int required=Decode(bytes,byteIndex+bytesUsed,1,false,null,0,false);
                if(required>charCount-charsUsed)break;
                charsUsed+=Decode(bytes,byteIndex+bytesUsed,1,false,chars,charIndex+charsUsed,true);bytesUsed++;
                if(needed==0){savedValue=value;savedFirst=first;savedSeen=seen;savedNeeded=needed;savedBytes=bytesUsed;}
            }
            if(bytesUsed==byteCount && flush)
            {
                int required=Decode(bytes,byteIndex+bytesUsed,0,true,null,0,false);
                if(required<=charCount-charsUsed)charsUsed+=Decode(bytes,byteIndex+bytesUsed,0,true,chars,charIndex+charsUsed,true);
                else{value=savedValue;first=savedFirst;seen=savedSeen;needed=savedNeeded;bytesUsed=savedBytes;}
            }
            else if(bytesUsed<byteCount)
            {value=savedValue;first=savedFirst;seen=savedSeen;needed=savedNeeded;bytesUsed=savedBytes;}
            completed=bytesUsed==byteCount && (!flush || needed==0);
            if(!completed && bytesUsed==0 && charsUsed==0)throw new ArgumentException("Destination buffer is too small.","chars");
        }
    }
    private int EncodeScalar(string s,ref int index,int end)
    {
        int value=s[index++];
        if(value>=0xd800 && value<=0xdbff && index<end){int low=s[index];if(low>=0xdc00 && low<=0xdfff){index++;return 0x10000+((value-0xd800)<<10)+(low-0xdc00);}}
        if(value>=0xd800 && value<=0xdfff){if(strict)throw new EncoderFallbackException("Unpaired UTF-16 surrogate.");return 0xfffd;}
        return value;
    }
    public override int GetByteCount(string s,int index,int count)
    {
        if(s==null)throw new ArgumentNullException("s");Range(s.Length,index,count,"index","count");
        int end=index+count,total=0;
        while(index<end){int value=EncodeScalar(s,ref index,end);total=checked(total+(value<0x80?1:value<0x800?2:value<0x10000?3:4));}return total;
    }
    public override int GetBytes(string s,int charIndex,int charCount,byte[] bytes,int byteIndex)
    {
        if(s==null)throw new ArgumentNullException("s");if(bytes==null)throw new ArgumentNullException("bytes");
        Range(s.Length,charIndex,charCount,"charIndex","charCount");if(byteIndex<0 || byteIndex>bytes.Length)throw new ArgumentOutOfRangeException("byteIndex");
        int required=GetByteCount(s,charIndex,charCount);if(required>bytes.Length-byteIndex)throw new ArgumentException("Destination buffer is too small.","bytes");
        int start=byteIndex,end=charIndex+charCount;
        while(charIndex<end){int value=EncodeScalar(s,ref charIndex,end);
            if(value<0x80)bytes[byteIndex++]=(byte)value;
            else if(value<0x800){bytes[byteIndex++]=(byte)(0xc0|(value>>6));bytes[byteIndex++]=(byte)(0x80|(value&63));}
            else if(value<0x10000){bytes[byteIndex++]=(byte)(0xe0|(value>>12));bytes[byteIndex++]=(byte)(0x80|((value>>6)&63));bytes[byteIndex++]=(byte)(0x80|(value&63));}
            else{bytes[byteIndex++]=(byte)(0xf0|(value>>18));bytes[byteIndex++]=(byte)(0x80|((value>>12)&63));bytes[byteIndex++]=(byte)(0x80|((value>>6)&63));bytes[byteIndex++]=(byte)(0x80|(value&63));}
        }return byteIndex-start;
    }
    private int Invalid(){if(strict)throw new DecoderFallbackException("Invalid UTF-8 sequence.");return 0xfffd;}
    private int DecodeScalar(byte[] bytes,ref int index,int end)
    {
        int first=bytes[index++];if(first<0x80)return first;
        int length=first>=0xc2 && first<=0xdf?2:first>=0xe0 && first<=0xef?3:first>=0xf0 && first<=0xf4?4:0;
        if(length==0)return Invalid();int value=first&((1<<(7-length))-1);
        for(int i=1;i<length;i++){
            if(index==end)return Invalid();int next=bytes[index];
            if(next<0x80 || next>0xbf || i==1 && (first==0xe0 && next<0xa0 || first==0xed && next>0x9f || first==0xf0 && next<0x90 || first==0xf4 && next>0x8f))return Invalid();
            index++;value=(value<<6)|(next&63);
        }return value;
    }
    public override int GetCharCount(byte[] bytes,int index,int count)
    {
        if(bytes==null)throw new ArgumentNullException("bytes");Range(bytes.Length,index,count,"index","count");
        int end=index+count,total=0;while(index<end)total+=DecodeScalar(bytes,ref index,end)>0xffff?2:1;return total;
    }
    public override int GetChars(byte[] bytes,int byteIndex,int byteCount,char[] chars,int charIndex)
    {
        if(bytes==null)throw new ArgumentNullException("bytes");if(chars==null)throw new ArgumentNullException("chars");
        Range(bytes.Length,byteIndex,byteCount,"byteIndex","byteCount");if(charIndex<0 || charIndex>chars.Length)throw new ArgumentOutOfRangeException("charIndex");
        int required=GetCharCount(bytes,byteIndex,byteCount);if(required>chars.Length-charIndex)throw new ArgumentException("Destination buffer is too small.","chars");
        int start=charIndex,end=byteIndex+byteCount;
        while(byteIndex<end){int value=DecodeScalar(bytes,ref byteIndex,end);if(value<=0xffff)chars[charIndex++]=(char)value;else{value-=0x10000;chars[charIndex++]=(char)(0xd800+(value>>10));chars[charIndex++]=(char)(0xdc00+(value&1023));}}
        return charIndex-start;
    }
}
