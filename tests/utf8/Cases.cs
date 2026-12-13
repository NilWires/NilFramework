using System;
using System.Text;
namespace Utf8Tests;
public static class Cases
{
    public static int MatrixConvert()
    {
        int hash=17;
        byte[][] inputs={new byte[0],new byte[]{65,66},new byte[]{0xc2,0xa2,65},new byte[]{65,0xe2,0x82,0xac,66},new byte[]{0xf0,0x90,0x80,0x80},new byte[]{0xe2,0x82},new byte[]{0xe2,65,0x80},new byte[]{0xff,65}};
        foreach(byte[] bytes in inputs)for(int split=0;split<=bytes.Length;split++)for(int capacity=0;capacity<=4;capacity++)for(int mode=0;mode<2;mode++)for(int flushing=0;flushing<2;flushing++)
        {
            var decoder=new UTF8Encoding(false,mode!=0).GetDecoder();var chars=new char[6];
            try{
                decoder.GetChars(bytes,0,split,chars,0,false);
                decoder.Convert(bytes,split,bytes.Length-split,chars,1,capacity,flushing!=0,out int used,out int written,out bool completed);
                hash=unchecked(hash*31+used);hash=unchecked(hash*31+written);hash=unchecked(hash*31+(completed?1:0));hash=Mix(hash,new string(chars,1,written));
            }catch(DecoderFallbackException){hash=unchecked(hash*31+99);}catch(ArgumentException){hash=unchecked(hash*31+98);}
            GC.Collect();
        }
        return hash;
    }
    public static int MatrixDecoder()
    {
        int hash=17;
        byte[][] inputs={new byte[0],new byte[]{65,0,127},new byte[]{0xc2,0xa2},new byte[]{0xe2,0x82,0xac},new byte[]{0xf0,0x90,0x80,0x80},new byte[]{0xef,0xbf,0xbd},new byte[]{0xe2,0x82},new byte[]{0xe0,0x80,0x80},new byte[]{0xed,0xa0,0x80},new byte[]{0xf4,0x90,0x80,0x80},new byte[]{0xe2,65,0x80},new byte[]{0xff,0xc2,0xa2}};
        foreach(byte[] bytes in inputs)for(int split=0;split<=bytes.Length;split++)for(int mode=0;mode<2;mode++)
        {
            var decoder=new UTF8Encoding(false,mode!=0).GetDecoder();var chars=new char[20];
            try
            {
                int predicted=decoder.GetCharCount(bytes,0,split,false);
                // Repeated counting must leave the buffered prefix unchanged.
                if(predicted!=decoder.GetCharCount(bytes,0,split,false))return -1;
                int first=decoder.GetChars(bytes,0,split,chars,0,false);
                if(first!=predicted)return -2;
                predicted=decoder.GetCharCount(bytes,split,bytes.Length-split,true);
                int second=decoder.GetChars(bytes,split,bytes.Length-split,chars,first,true);
                if(second!=predicted)return -3;
                hash=Mix(hash,new string(chars,0,first+second));
            }
            catch(DecoderFallbackException){hash=unchecked(hash*31+99);}
            decoder.Reset();if(decoder.GetChars(new byte[]{65},0,1,chars,0,true)!=1 || chars[0]!='A')return -4;
            GC.Collect();
        }
        return hash;
    }
    public static int DecoderContracts()
    {
        int bits=0;var decoder=Encoding.UTF8.GetDecoder();var chars=new char[4];
        if(decoder.GetChars(new byte[]{0xf0,0x90},0,2,chars,0)==0)bits|=1;
        try{decoder.GetChars(new byte[]{0x80,0x80},0,2,new char[1],0);}catch(ArgumentException){bits|=2;}
        if(decoder.GetCharCount(new byte[]{0x80,0x80},0,2)==2)bits|=4;
        if(decoder.GetChars(new byte[]{0x80,0x80},0,2,chars,1,true)==2 && chars[1]=='\ud800' && chars[2]=='\udc00')bits|=8;
        decoder.GetChars(new byte[]{0xe2},0,1,chars,0);
        if(decoder.GetCharCount(new byte[0],0,0)==0 && decoder.GetCharCount(new byte[0],0,0,true)==1)bits|=16;
        if(decoder.GetChars(new byte[0],0,0,chars,0,true)==1 && chars[0]=='\ufffd')bits|=32;
        if(decoder.GetChars(new byte[0],0,0,chars,0,true)==0)bits|=64;
        try{decoder.GetCharCount(null!,0,0);}catch(ArgumentNullException){bits|=128;}
        return bits;
    }
    public static int RoundTrip()
    {
        int bits=0;string text="Hello, Реле — 世界! \U0001f600";var bytes=Encoding.UTF8.GetBytes(text);
        if(Encoding.UTF8.GetString(bytes)==text)bits|=1;
        if(Encoding.UTF8.GetByteCount(text)==bytes.Length && Encoding.UTF8.GetCharCount(bytes)==text.Length)bits|=2;
        var bom=Encoding.UTF8.GetPreamble();if(bom.Length==3 && bom[0]==0xef && bom[1]==0xbb && bom[2]==0xbf)bits|=4;
        if(new UTF8Encoding().GetPreamble().Length==0 && Encoding.UTF8.GetString(bom)=="\ufeff")bits|=8;
        if(Encoding.UTF8.GetString(new byte[0])=="" && Encoding.UTF8.GetBytes("").Length==0)bits|=16;
        if(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes("\0A\0"))=="\0A\0")bits|=32;
        if(new UTF8Encoding(false,true).GetString(bytes)==text)bits|=64;
        if(ReferenceEquals(Encoding.UTF8,Encoding.UTF8))bits|=128;
        return bits;
    }
    public static int Malformed()
    {
        int bits=0;
        if(Encoding.UTF8.GetString(new byte[]{0xc0,0xaf})=="\ufffd\ufffd")bits|=1;
        if(Encoding.UTF8.GetString(new byte[]{0xe0,0x80,0x80})=="\ufffd\ufffd\ufffd")bits|=2;
        if(Encoding.UTF8.GetString(new byte[]{0xed,0xa0,0x80})=="\ufffd\ufffd\ufffd")bits|=4;
        if(Encoding.UTF8.GetString(new byte[]{0xe2,0x82})=="\ufffd")bits|=8;
        if(Encoding.UTF8.GetString(new byte[]{0xe2,0x28,0xa1})=="\ufffd(\ufffd")bits|=16;
        if(Encoding.UTF8.GetString(new byte[]{0xf4,0x90,0x80,0x80})=="\ufffd\ufffd\ufffd\ufffd")bits|=32;
        if(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes("\ud800A\udc00"))=="\ufffdA\ufffd")bits|=64;
        if(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes("\ud800\ud800\udc00"))=="\ufffd\U00010000")bits|=128;
        return bits;
    }
    public static int Strict()
    {
        int bits=0;var strict=new UTF8Encoding(false,true);
        try{strict.GetString(new byte[]{0x80});}catch(DecoderFallbackException){bits|=1;}
        try{strict.GetString(new byte[]{0xf0,0x90});}catch(DecoderFallbackException){bits|=2;}
        try{strict.GetByteCount("\ud800");}catch(EncoderFallbackException){bits|=4;}
        try{strict.GetBytes("\udc00");}catch(EncoderFallbackException){bits|=8;}
        if(strict.GetString(new byte[]{0xf4,0x8f,0xbf,0xbf})=="\U0010ffff")bits|=16;
        if(strict.GetString(new byte[]{0xe0,0xa0,0x80})=="\u0800")bits|=32;
        if(strict.GetBytes("\U0010ffff").Length==4)bits|=64;
        if(strict.GetString(new byte[]{0xed,0x9f,0xbf})=="\ud7ff")bits|=128;
        return bits;
    }
    public static int Slices()
    {
        int bits=0;var encoding=Encoding.UTF8;var bytes=new byte[12];bytes[0]=99;
        int count=encoding.GetBytes("xЖ\U00010400y",1,3,bytes,1);
        if(count==6 && bytes[0]==99 && encoding.GetString(bytes,1,count)=="Ж\U00010400")bits|=1;
        var chars=new char[8];chars[0]='!';if(encoding.GetChars(bytes,1,count,chars,2)==3 && chars[0]=='!' && chars[2]=='Ж' && chars[3]=='\ud801' && chars[4]=='\udc00')bits|=2;
        if(encoding.GetString(bytes,1,1)=="\ufffd")bits|=4;
        if(encoding.GetBytes("Ж",0,1,new byte[2],0)==2)bits|=8;
        try{encoding.GetBytes("Ж",0,1,new byte[1],0);}catch(ArgumentException e){if(e.ParamName=="bytes")bits|=16;}
        try{encoding.GetChars(new byte[]{0x41},0,1,new char[0],0);}catch(ArgumentException e){if(e.ParamName=="chars")bits|=32;}
        try{encoding.GetBytes((string)null!);}catch(ArgumentNullException e){if(e.ParamName=="s")bits|=64;}
        try{encoding.GetString(null!);}catch(ArgumentNullException e){if(e.ParamName=="bytes")bits|=128;}
        return bits;
    }
    private static int Mix(int hash,string value){for(int i=0;i<value.Length;i++)hash=unchecked(hash*31+value[i]);return unchecked(hash*31+value.Length);}
    public static int MatrixBytes()
    {
        int hash=17;int[] leads={0x00,0x7f,0x80,0xbf,0xc0,0xc1,0xc2,0xdf,0xe0,0xe1,0xed,0xef,0xf0,0xf1,0xf4,0xf5,0xff};
        int[] tails={0x00,0x7f,0x80,0x8f,0x90,0x9f,0xa0,0xbf,0xc0,0xff};
        foreach(int lead in leads)foreach(int tail in tails){
            var bytes=new byte[]{(byte)lead,(byte)tail,0x80,0x80};
            for(int length=1;length<=4;length++)hash=Mix(hash,Encoding.UTF8.GetString(bytes,0,length));
        }return hash;
    }
    public static int MatrixText()
    {
        string[] inputs={"","ASCII","Реле","Σσς","世界","\u007f\u0080\u07ff\u0800\ud7ff\ue000\uffff","\U00010000\U0010ffff","\ud800","\udc00","\ud800\ud800\udc00","x\udfffy","\0\ufeff"};
        int hash=17;
        foreach(string text in inputs)for(int start=0;start<=text.Length;start++)for(int count=0;count<=text.Length-start;count++){
            var bytes=new byte[Encoding.UTF8.GetByteCount(text,start,count)];Encoding.UTF8.GetBytes(text,start,count,bytes,0);
            foreach(byte value in bytes)hash=unchecked(hash*31+value);hash=Mix(hash,Encoding.UTF8.GetString(bytes));
        }return hash;
    }
}
