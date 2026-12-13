using System;
using System.Device.I2c;
using System.Runtime.InteropServices;
using Iot.Device.Ssd13xx;
using Iot.Device.Ssd13xx.Commands;
using Iot.Device.Ssd13xx.Commands.Ssd1306Commands;

namespace SsdTests;
public static class Cases
{
    static int checkNumber;
    static void Check(bool value){checkNumber++;if(!value)throw new InvalidOperationException("SSD1306 assertion "+checkNumber);}
    [DllImport("nilframework",EntryPoint="ssd_reset",CallingConvention=CallingConvention.Cdecl)] static extern void Reset();
    [DllImport("nilframework",EntryPoint="ssd_count",CallingConvention=CallingConvention.Cdecl)] static extern int Count();
    [DllImport("nilframework",EntryPoint="ssd_length",CallingConvention=CallingConvention.Cdecl)] static extern int Length(int frame);
    [DllImport("nilframework",EntryPoint="ssd_byte",CallingConvention=CallingConvention.Cdecl)] static extern int Byte(int frame,int index);
    static I2cDevice Bus()=>I2cDevice.Create(new I2cConnectionSettings(0,0x3c));
    static void Raster(Ssd13xx.DisplayResolution resolution,int width,int height)
    {
        Reset();
        using var display=new Ssd1306(Bus(),resolution,width<height?DisplayOrientation.Portrait:DisplayOrientation.Landscape);
        Check(display.Width==width && display.Height==height && display.Pages==height/8);
        Check(Count()==1 && Byte(0,0)==0 && Byte(0,Length(0)-1)==0xaf);
        Reset();
        display.DrawPixel(0,0);display.DrawPixel(width-1,height-1);
        display.DrawPixel(1,9);display.DrawPixel(1,9,false);
        display.DrawPixel(-1,0);display.DrawPixel(width,height);
        display.Display();
        int pages=height/8;Check(Count()==2*pages);
        for(int page=0;page<pages;page++)
        {
            Check(Length(2*page)==4 && Byte(2*page,0)==0 && Byte(2*page,1)==0xb0+page);
            Check(Length(2*page+1)==width+1 && Byte(2*page+1,0)==0x40);
            for(int x=0;x<width;x++)
                Check(Byte(2*page+1,x+1)==(page==0 && x==0?1:page==pages-1 && x==width-1?128:0));
        }
        Reset();display.ClearScreen();Check(Count()==2*pages);
        for(int page=0;page<pages;page++)for(int x=1;x<=width;x++)Check(Byte(2*page+1,x)==0);
    }
    public static int RasterAll()
    {
        Raster(Ssd13xx.DisplayResolution.OLED128x64,128,64);
        Raster(Ssd13xx.DisplayResolution.OLED128x32,128,32);
        Raster(Ssd13xx.DisplayResolution.OLED64x128,64,128);
        Raster(Ssd13xx.DisplayResolution.OLED96x16,96,16);
        return 255;
    }
    sealed class Guarded : Ssd1306
    {
        public int Depth;
        public Guarded(I2cDevice bus):base(bus){}
        public override void SendCommand(ISharedCommand command)
        {
            if(++Depth==8)throw new InvalidOperationException("bounded recursion");
            base.SendCommand(command);
        }
    }
    public static int SourceRisks()
    {
        checkNumber=0;Reset();using var display=new Guarded(Bus());Reset();
        display.SendCommand(new SetContrastControlForBank0(0x55));
        Check(display.Depth==1 && Count()==1 && Length(0)==1028 && Byte(0,1)==0x81 && Byte(0,2)==0x55);
        Reset();
        display.SendCommand((ISsd1306Command)new NoOperation());
        Check(Count()==1 && Length(0)==1028 && Byte(0,0)==0 && Byte(0,1)==0xe3 && Byte(0,2)==0x55);
        Reset();display.SendData(new byte[]{0x12,0x34});
        Check(Count()==1 && Length(0)==1028 && Byte(0,0)==0x40 && Byte(0,1)==0x12 && Byte(0,2)==0x34);
        Reset();try{display.SendData(SpanByte.Empty);Check(false);}catch(ArgumentNullException){}
        Check(Count()==0);
        return 255;
    }
}
