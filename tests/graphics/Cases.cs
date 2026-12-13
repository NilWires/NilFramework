using System;
using System.Drawing;
using System.Runtime.InteropServices;
using nanoFramework.UI;
using nanoFramework.UI.GraphicDrivers;
namespace GraphicsTests;
// The model of tests/shiftregister records every GPIO write and every SPI byte.
public static class Cases
{
    // Bus 0 of the model owns pins 16, 18 and 19; 17 is its chip select.
    const int Bus=0,ChipSelect=17,DataCommand=20,ResetPin=21,BackLight=12;
    static void Check(bool value){if(!value)throw new InvalidOperationException("Graphics assertion");}
    [DllImport("nilframework",EntryPoint="shift_trace_reset",CallingConvention=CallingConvention.Cdecl)] static extern void Reset();
    [DllImport("nilframework",EntryPoint="shift_trace_count",CallingConvention=CallingConvention.Cdecl)] static extern int Count();
    [DllImport("nilframework",EntryPoint="shift_trace_pin",CallingConvention=CallingConvention.Cdecl)] static extern int Pin(int index);
    [DllImport("nilframework",EntryPoint="shift_trace_value",CallingConvention=CallingConvention.Cdecl)] static extern int Value(int index);
    [DllImport("nilframework",EntryPoint="shift_spi_count",CallingConvention=CallingConvention.Cdecl)] static extern int SpiCount();
    [DllImport("nilframework",EntryPoint="shift_spi_byte",CallingConvention=CallingConvention.Cdecl)] static extern int SpiByte(int index);

    // What a command table puts on the wire, and how many commands it holds, worked out apart from the driver code.
    static int Expect(byte[] table,int at,ref int commands)
    {
        for(int i=0;i<table.Length;)
        {
            byte kind=table[i++],size=table[i++];
            if(kind==(byte)GraphicDriverCommandType.Sleep)continue;
            commands++;
            for(int k=0;k<size;k++)Check(SpiByte(at++)==table[i+k]);
            i+=size;
        }
        return at;
    }
    static int PinWrites(int pin){int n=0;for(int i=0;i<Count();i++)if(Pin(i)==pin)n++;return n;}
    static void Bytes(params int[] expected)
    {
        Check(SpiCount()==expected.Length);
        for(int i=0;i<expected.Length;i++)Check(SpiByte(i)==expected[i]);
    }
    static bool Refused(Action action)
    {
        try{action();}catch(ArgumentOutOfRangeException){return true;}catch(InvalidOperationException){return true;}catch(NotSupportedException){return true;}catch(ArgumentException){return true;}
        return false;
    }
    static int Count(Bitmap b,Color c){int n=0;for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++)if(b.GetPixel(x,y).ToBgr565()==c.ToBgr565())n++;return n;}
    static bool Is(Bitmap b,int x,int y,Color c)=>b.GetPixel(x,y).ToBgr565()==c.ToBgr565();
    // The display is initialized with an offset of (5,7) when this runs.
    static void Drawing()
    {
        var b=new Bitmap(16,12);
        Check(b.Width==16 && b.Height==12 && Bitmap.MaxWidth==320 && Bitmap.MaxHeight==240 && Bitmap.CenterX==159);
        Check(Refused(()=>new Bitmap(0,4)));
        b.SetPixel(3,4,Color.Red);var red=b.GetPixel(3,4);
        Check(red.R==255 && red.G==0 && red.B==0 && Count(b,Color.Red)==1);
        b.SetPixel(-1,0,Color.Red);b.SetPixel(16,0,Color.Red);b.SetPixel(0,12,Color.Red);
        Check(Count(b,Color.Red)==1 && Is(b,16,0,Color.Black) && Is(b,-1,-1,Color.Black));
        b.FillRectangle(1,1,4,3,Color.Blue);Check(Count(b,Color.Blue)==12 && Is(b,1,1,Color.Blue) && Is(b,4,3,Color.Blue) && Is(b,5,3,Color.Black));
        b.Clear();Check(Count(b,Color.Black)==16*12);
        // An outline one pixel thick lies on the sides of the rectangle; a thicker one lies half outside.
        b.DrawRectangle(2,2,6,5,1,Color.White);Check(Count(b,Color.White)==18 && Is(b,2,2,Color.White) && Is(b,7,6,Color.White) && Is(b,3,3,Color.Black));
        b.Clear();b.DrawRectangle(4,4,6,4,2,Color.White);Check(Count(b,Color.White)==40 && Is(b,3,3,Color.White) && Is(b,10,8,Color.White) && Is(b,5,5,Color.Black));
        b.Clear();b.DrawLine(Color.White,1,0,0,5,5);Check(Count(b,Color.White)==6 && Is(b,3,3,Color.White));
        b.Clear();b.DrawLine(Color.White,1,6,2,1,2);Check(Count(b,Color.White)==6 && Is(b,1,2,Color.White) && Is(b,6,2,Color.White));
        b.Clear();b.DrawLine(Color.White,3,2,5,6,5);Check(Count(b,Color.White)==21 && Is(b,1,4,Color.White) && Is(b,7,6,Color.White));
        // An ellipse is the same on both sides of both axes; its inside takes the fill unless the opacity is 0.
        b.Clear();b.DrawEllipse(Color.White,1,8,6,4,3,Color.Red,0,0,Color.Red,0,0,Bitmap.OpacityOpaque);
        Check(Is(b,4,6,Color.White) && Is(b,12,6,Color.White) && Is(b,8,3,Color.White) && Is(b,8,9,Color.White) && Is(b,8,6,Color.Red) && Is(b,4,3,Color.Black) && Is(b,3,6,Color.Black));
        for(int y=0;y<12;y++)for(int x=0;x<16;x++)
        {
            int mx=16-x,my=12-y;
            if(mx<16)Check(b.GetPixel(x,y).ToBgr565()==b.GetPixel(mx,y).ToBgr565());
            if(my<12)Check(b.GetPixel(x,y).ToBgr565()==b.GetPixel(x,my).ToBgr565());
        }
        int outline=Count(b,Color.White);
        b.Clear();b.DrawEllipse(Color.White,1,8,6,4,3,Color.Red,0,0,Color.Red,0,0,Bitmap.OpacityTransparent);
        Check(Count(b,Color.White)==outline && Count(b,Color.Red)==0);
        b.Clear();b.FillRoundRectangle(0,0,16,12,3,3,Color.White);
        Check(Is(b,0,0,Color.Black) && Is(b,15,11,Color.Black) && Is(b,3,0,Color.White) && Is(b,0,3,Color.White) && Is(b,8,6,Color.White));
        // Clipping.
        b.Clear();b.SetClippingRectangle(1,1,4,4);b.FillRectangle(0,0,16,12,Color.White);b.DrawLine(Color.White,1,0,8,15,8);
        Check(Count(b,Color.White)==16 && Is(b,1,1,Color.White) && Is(b,4,4,Color.White));
        b.SetClippingRectangle(0,0,16,12);
        // Half opacity over black gives half of every channel.
        b.Clear();b.FillRectangle(0,0,1,1,Color.White,128);var half=b.GetPixel(0,0);
        Check(half.R==123 && half.G==125 && half.B==123);
        // A gradient from black at the left to white at the right.
        b.FillGradientRectangle(0,2,16,1,Color.Black,0,2,Color.White,15,2);
        Check(Is(b,0,2,Color.Black) && Is(b,15,2,Color.White));
        for(int x=1;x<16;x++)Check(b.GetPixel(x,2).R>=b.GetPixel(x-1,2).R);
        Check(b.GetPixel(8,2).R>100 && b.GetPixel(8,2).R<160);
        // Another bitmap, with one color left out, then stretched to twice its size.
        var small=new Bitmap(2,2);small.SetPixel(0,0,Color.Red);small.SetPixel(1,0,Color.Blue);
        small.MakeTransparent(Color.Black);
        b.Clear();b.FillRectangle(0,0,16,12,Color.White);b.DrawImage(5,5,small,0,0,2,2);
        Check(Is(b,5,5,Color.Red) && Is(b,6,5,Color.Blue) && Is(b,5,6,Color.White) && Is(b,6,6,Color.White) && Count(b,Color.White)==16*12-2);
        b.StretchImage(0,0,small,4,4);
        Check(Is(b,0,0,Color.Red) && Is(b,1,1,Color.Red) && Is(b,2,0,Color.Blue) && Is(b,3,1,Color.Blue) && Is(b,0,2,Color.White));
        b.Clear();b.TileImage(0,0,small,5,2);Check(Count(b,Color.Red)==3 && Count(b,Color.Blue)==2);
        // To the display: the window carries the offset of the visible area, the pixels go high byte first.
        b.Clear();b.SetPixel(2,1,Color.Red);b.SetPixel(3,1,Color.Blue);
        Reset();b.Flush(2,1,2,1);
        Bytes(0x2a,0,7,0,8, 0x2b,0,8,0,8, 0x2c, 0xf8,0x00,0x00,0x1f);
        Reset();b.Flush(2,1,2,1,318,0);
        Bytes(0x2a,1,0x43,1,0x44, 0x2b,0,7,0,7, 0x2c, 0xf8,0x00,0x00,0x1f);
        // What does not fit on the screen is left out.
        Reset();b.Flush(2,1,2,1,319,239);
        Bytes(0x2a,1,0x44,1,0x44, 0x2b,0,0xf6,0,0xf6, 0x2c, 0xf8,0x00);
        Reset();b.Flush(0,0,16,12,320,0);Check(SpiCount()==0);
        small.Dispose();b.Dispose();
        Check(Refused(()=>b.Clear()));
    }
    // The font is made by tooling/test-graphics.py: a space 2 wide, 'A' 3 wide, 'B' 4 wide, any other character 1 wide.
    static void Text()
    {
        Check(Resource.GetString(Resource.StringResources.Hello)=="AB");
        Font font=Resource.GetFont(Resource.FontResources.Test);
        Check(font.Height==5 && font.Ascent==4 && font.Descent==1 && font.ExternalLeading==1 && font.InternalLeading==0 && font.AverageWidth==3 && font.MaxWidth==4);
        Check(font.CharWidth('A')==3 && font.CharWidth('B')==4 && font.CharWidth(' ')==2 && font.CharWidth('z')==1);
        font.ComputeExtent("AB A",out int width,out int height);Check(width==12 && height==5);
        var b=new Bitmap(16,14);
        // 'A' is "#.", ".#", "##" after a margin of 1; 'B' is "###", "#.#", "###". The rows start 1 below the top of the line.
        b.DrawText("AB",font,Color.White,1,2);
        Check(Count(b,Color.White)==12);
        Check(Is(b,2,3,Color.White) && Is(b,3,3,Color.Black) && Is(b,2,4,Color.Black) && Is(b,3,4,Color.White) && Is(b,2,5,Color.White) && Is(b,3,5,Color.White));
        Check(Is(b,4,3,Color.White) && Is(b,6,3,Color.White) && Is(b,4,4,Color.White) && Is(b,5,4,Color.Black) && Is(b,6,4,Color.White) && Is(b,5,5,Color.White) && Is(b,7,3,Color.Black));
        b.Clear();b.DrawChar('B',0,0,Color.Red,font);Check(Count(b,Color.Red)==8 && Is(b,0,1,Color.Red));
        b.Clear();b.DrawText("z",font,Color.White,0,0);Check(Count(b,Color.White)==3 && Is(b,0,1,Color.White) && Is(b,0,3,Color.White));
        // A subset font must use its replacement glyph for omitted punctuation.
        Check(font.CharWidth('/')==1 && font.CharWidth('-')==1);
        b.Clear();b.DrawText("/-",font,Color.White,0,0);Check(Count(b,Color.White)==6);
        // The final line needs glyph height, not trailing inter-line spacing.
        b.Clear();string single="A";int sx=0,sy=0;
        Check(b.DrawTextInRect(ref single,ref sx,ref sy,0,0,8,font.Height,0,Color.Red,font));
        Check(single=="" && Count(b,Color.Red)==4);
        // Clipping applies to text.
        b.Clear();b.SetClippingRectangle(0,0,3,14);b.DrawText("AB",font,Color.White,0,0);Check(Count(b,Color.White)==4);
        b.SetClippingRectangle(0,0,16,14);
        // Eight pixels hold "AB" (7) but not the space after it: the second word goes to the next line, 6 lower.
        b.Clear();string text="AB AB";int x=0,y=0;
        Check(b.DrawTextInRect(ref text,ref x,ref y,0,0,8,14,(uint)DrawTextOptions.WordWrap,Color.White,font));
        Check(text=="" && x==7 && y==6 && Count(b,Color.White)==24 && Is(b,1,1,Color.White) && Is(b,1,7,Color.White) && Is(b,3,9,Color.White));
        // A height of one line: the rest of the text comes back.
        b.Clear();text="AB AB";x=0;y=0;
        Check(!b.DrawTextInRect(ref text,ref x,ref y,0,0,8,6,(uint)DrawTextOptions.WordWrap,Color.White,font));
        Check(text=="AB" && y==6 && x==0 && Count(b,Color.White)==12);
        // Without wrapping at words the line is cut where it is full.
        b.Clear();b.DrawTextInRect("AAAA",0,0,8,14,(uint)DrawTextOptions.None,Color.White,font);
        Check(Count(b,Color.White)==16 && Is(b,1,1,Color.White) && Is(b,4,1,Color.White) && Is(b,1,7,Color.White) && Is(b,7,7,Color.Black));
        // A line feed ends a line; right and center alignment.
        b.Clear();b.DrawTextInRect("A\nA",0,0,8,14,(uint)DrawTextOptions.AlignmentRight,Color.White,font);
        Check(Count(b,Color.White)==8 && Is(b,6,1,Color.White) && Is(b,6,7,Color.White));
        b.Clear();b.DrawTextInRect("A",new Rectangle(2,0,8,14),(uint)DrawTextOptions.AlignmentCenter,Color.White,font);
        Check(Count(b,Color.White)==4 && Is(b,5,1,Color.White));
        font.ComputeTextInRect("AB AB",out width,out height,8);Check(width==7 && height==12);
        font.ComputeTextInRect("AB AB",out width,out height);Check(width==16 && height==6);
        Check(Refused(()=>b.DrawText(null,font,Color.White,0,0)) && Refused(()=>b.DrawText("A",null,Color.White,0,0)));
        b.Dispose();
    }
    static bool Near(Bitmap b,int x,int y,int red,int green,int blue)
    {
        var c=b.GetPixel(x,y);int r=c.R-red,g=c.G-green,l=c.B-blue;
        return r>-20 && r<20 && g>-20 && g<20 && l>-20 && l<20;
    }
    // The picture of both files: red top left, green bottom left, blue bottom right, white top right with a black box at (14,1), 4 x 3.
    static void Picture(Bitmap b)
    {
        Check(b.Width==20 && b.Height==12);
        Check(Near(b,2,2,255,0,0) && Near(b,7,3,255,0,0) && Near(b,2,9,0,255,0) && Near(b,7,10,0,255,0));
        Check(Near(b,13,9,0,0,255) && Near(b,18,10,0,0,255) && Near(b,12,3,255,255,255) && Near(b,19,0,255,255,255) && Near(b,15,2,0,0,0) && Near(b,16,2,0,0,0));
    }
    static void Decoders()
    {
        // JPEG with the colour at half resolution both ways; the pixels checked lie away from the colour edges.
        var jpeg=Resource.GetBitmap(Resource.BitmapResources.Jpeg);Picture(jpeg);
        // GIF gives the colours exactly.
        var gif=Resource.GetBitmap(Resource.BitmapResources.Gif);Picture(gif);
        Check(Is(gif,0,0,Color.Red) && Is(gif,9,5,Color.Red) && Is(gif,10,5,Color.White) && Is(gif,9,6,Color.FromArgb(0,255,0)) && Is(gif,10,6,Color.Blue) && Is(gif,14,1,Color.Black) && Is(gif,17,3,Color.Black) && Is(gif,18,3,Color.White));
        Check(Count(gif,Color.Red)==60 && Count(gif,Color.Blue)==60 && Count(gif,Color.Black)==12 && Count(gif,Color.White)==48);
        // A decoded image is a bitmap like any other.
        var b=new Bitmap(20,12);b.DrawImage(0,0,gif,0,0,20,12);Check(Count(b,Color.Red)==60);
        Check(Refused(()=>new Bitmap(new byte[]{0xff,0xd8,0xff,0xd9},Bitmap.BitmapImageType.Jpeg)));
        Check(Refused(()=>new Bitmap(new byte[]{0xff,0xd8,0xff,0xc2,0,2},Bitmap.BitmapImageType.Jpeg)));
        Check(Refused(()=>new Bitmap(new byte[20],Bitmap.BitmapImageType.Gif)));
        var cut=new byte[40];var whole=new byte[]{(byte)'G',(byte)'I',(byte)'F',(byte)'8',(byte)'9',(byte)'a',4,0,4,0,0,0,0,0x2c,0,0,0,0,4,0,4,0,0};
        for(int i=0;i<whole.Length;i++)cut[i]=whole[i];
        Check(Refused(()=>new Bitmap(cut,Bitmap.BitmapImageType.Gif)));
        jpeg.Dispose();gif.Dispose();b.Dispose();
    }
    static void Images()
    {
        var b=new Bitmap(8,8);
        var corner=new Bitmap(3,3);corner.SetPixel(0,0,Color.Red);
        // Clockwise: the top left pixel goes to the top right, the bottom right, the bottom left.
        b.RotateImage(90,0,0,corner,0,0,3,3);Check(Count(b,Color.Red)==1 && Is(b,2,0,Color.Red));
        b.Clear();b.RotateImage(180,1,1,corner,0,0,3,3);Check(Count(b,Color.Red)==1 && Is(b,3,3,Color.Red));
        b.Clear();b.RotateImage(270,0,0,corner,0,0,3,3);Check(Count(b,Color.Red)==1 && Is(b,0,2,Color.Red));
        b.Clear();b.RotateImage(-90,0,0,corner,0,0,3,3);Check(Count(b,Color.Red)==1 && Is(b,0,2,Color.Red));
        b.Clear();b.RotateImage(360,0,0,corner,0,0,3,3);Check(Count(b,Color.Red)==1 && Is(b,0,0,Color.Red));
        // A turn by 45 degrees keeps the center and loses the corners.
        var full=new Bitmap(5,5);full.FillRectangle(0,0,5,5,Color.White);full.SetPixel(2,2,Color.Red);
        b.Clear();b.RotateImage(45,0,0,full,0,0,5,5);Check(Is(b,2,2,Color.Red) && Is(b,0,0,Color.Black) && Is(b,4,4,Color.Black) && Is(b,2,0,Color.White) && Is(b,0,2,Color.White));
        // Nine slices: the corners keep their size, the rest is stretched.
        var frame=new Bitmap(4,4);frame.FillRectangle(0,0,4,4,Color.White);frame.SetPixel(0,0,Color.Red);frame.SetPixel(3,3,Color.Blue);frame.SetPixel(1,0,Color.Yellow);
        b.Clear();b.Scale9Image(0,0,8,8,frame,1,1,1,1);
        Check(Count(b,Color.Red)==1 && Is(b,0,0,Color.Red) && Count(b,Color.Blue)==1 && Is(b,7,7,Color.Blue) && Count(b,Color.Yellow)==3 && Is(b,1,0,Color.Yellow) && Is(b,3,0,Color.Yellow) && Count(b,Color.White)==59);
        // A .bmp file of 2 x 2 pixels, 24 bits, bottom row first: blue, white; then red, green.
        var bmp=new byte[70];bmp[0]=(byte)'B';bmp[1]=(byte)'M';bmp[2]=70;bmp[10]=54;bmp[14]=40;bmp[18]=2;bmp[22]=2;bmp[26]=1;bmp[28]=24;
        bmp[54]=255; bmp[57]=255;bmp[58]=255;bmp[59]=255;
        bmp[64]=255; bmp[66]=255;
        var image=new Bitmap(bmp,Bitmap.BitmapImageType.Bmp);
        Check(image.Width==2 && image.Height==2 && Is(image,0,0,Color.Red) && Is(image,1,0,Color.FromArgb(0,255,0)) && Is(image,0,1,Color.Blue) && Is(image,1,1,Color.White));
        // The same rows with a negative height are top row first.
        bmp[22]=0xfe;bmp[23]=0xff;bmp[24]=0xff;bmp[25]=0xff;
        image=new Bitmap(bmp,Bitmap.BitmapImageType.Bmp);
        Check(Is(image,0,0,Color.Blue) && Is(image,1,0,Color.White) && Is(image,0,1,Color.Red));
        Check(Refused(()=>new Bitmap(bmp,Bitmap.BitmapImageType.Jpeg)) && Refused(()=>new Bitmap(bmp,Bitmap.BitmapImageType.NanoCLRBitmap)) && Refused(()=>new Bitmap(new byte[60],Bitmap.BitmapImageType.Bmp)));
        bmp[2]=60;var cut=new byte[60];for(int i=0;i<60;i++)cut[i]=bmp[i];
        Check(Refused(()=>new Bitmap(cut,Bitmap.BitmapImageType.Bmp)));
    }
    public static int Display()
    {
        Check(Refused(()=>DisplayControl.Clear()));
        var driver=Ili9341.GraphicDriver;
        var spi=new SpiConfiguration(Bus,ChipSelect,DataCommand,ResetPin,BackLight);
        Reset();
        Check(DisplayControl.Initialize(spi,new ScreenConfiguration(0,0,320,240,driver))==20*1024);
        // The initialization sequence, then the table of the default orientation, and nothing else.
        int commands=0,at=Expect(driver.InitializationSequence,0,ref commands);
        at=Expect(driver.OrientationLandscape,at,ref commands);
        Check(at==SpiCount());
        // Data/command is low for the command byte only: two writes a command. Reset is pulsed low once, the backlight ends high.
        // Opening a pin as an output may write its level once; that write is the same for the three pins.
        int opening=PinWrites(BackLight)-1;
        Check((opening==0 || opening==1) && PinWrites(DataCommand)==commands*2+opening && PinWrites(ResetPin)==2+opening);
        int light=-1,firstCommand=-1;
        for(int i=0;i<Count();i++)
        {
            if(Pin(i)==BackLight)light=i;
        }
        // The last write is the backlight going high, after the last command.
        Check(light==Count()-1 && Value(light)==1);
        // Reset goes low and then high before data/command first changes after being opened.
        int low=-1,high=-1,seen=0;
        for(int i=0;i<Count();i++)
        {
            if(Pin(i)==ResetPin){seen++;if(seen==1+opening){low=i;Check(Value(i)==0);}if(seen==2+opening){high=i;Check(Value(i)==1);}}
        }
        seen=0;
        for(int i=0;i<Count();i++)if(Pin(i)==DataCommand && ++seen==1+opening){firstCommand=i;Check(Value(i)==0);}
        Check(low>=0 && low<high && high<firstCommand);
        Check(DisplayControl.ScreenWidth==320 && DisplayControl.ScreenHeight==240 && DisplayControl.LongerSide==320 && DisplayControl.ShorterSide==240);
        Check(DisplayControl.BitsPerPixel==16 && DisplayControl.Orientation==DisplayOrientation.Landscape && DisplayControl.MaximumBufferSize==20*1024);

        // A rectangle: column window, row window, memory write, then every pixel with its high byte first.
        Reset();DisplayControl.Write(2,3,2,2,new ushort[]{0x1234,0x5678,0x9abc,0xdef0});
        Bytes(0x2a,0,2,0,3, 0x2b,0,3,0,4, 0x2c, 0x12,0x34,0x56,0x78,0x9a,0xbc,0xde,0xf0);
        Check(PinWrites(DataCommand)==6 && PinWrites(ChipSelect)>0);
        Reset();DisplayControl.WritePoint(319,239,Color.White);
        Bytes(0x2a,1,0x3f,1,0x3f, 0x2b,0,0xef,0,0xef, 0x2c, 0xff,0xff);
        // Red is the five high bits of a pixel, blue the five low bits: what the display shows as red and blue.
        Reset();DisplayControl.Write(0,0,1,1,new Color[]{Color.Red});
        Bytes(0x2a,0,0,0,0, 0x2b,0,0,0,0, 0x2c, 0xf8,0x00);
        Reset();DisplayControl.Fill(10,20,3,1,Color.Blue);
        Bytes(0x2a,0,10,0,12, 0x2b,0,20,0,20, 0x2c, 0x00,0x1f,0x00,0x1f,0x00,0x1f);

        Check(Refused(()=>DisplayControl.Write(319,0,2,1,new ushort[2])));
        Check(Refused(()=>DisplayControl.Write(0,239,1,2,new ushort[2])));
        Check(Refused(()=>DisplayControl.Write(0,0,2,2,new ushort[3])));
        Check(Refused(()=>DisplayControl.Write(0,0,1,1,(ushort[])null)));

        // Portrait swaps the sides; the table of that orientation goes out.
        Reset();Check(DisplayControl.ChangeOrientation(DisplayOrientation.Portrait));
        commands=0;Check(Expect(driver.OrientationPortrait,0,ref commands)==SpiCount());
        Check(DisplayControl.ScreenWidth==240 && DisplayControl.ScreenHeight==320 && DisplayControl.Orientation==DisplayOrientation.Portrait);
        Check(Refused(()=>DisplayControl.Write(240,0,1,1,new ushort[1])));
        Reset();DisplayControl.WritePoint(239,319,0xabcd);
        Bytes(0x2a,0,0xef,0,0xef, 0x2b,1,0x3f,1,0x3f, 0x2c, 0xab,0xcd);

        // An offset of the visible area is added to both windows.
        DisplayControl.Close();
        Check(Refused(()=>DisplayControl.Clear()));
        DisplayControl.Initialize(spi,new ScreenConfiguration(5,7,320,240,driver));
        Reset();DisplayControl.WritePoint(1,2,0x0001);
        Bytes(0x2a,0,6,0,6, 0x2b,0,9,0,9, 0x2c, 0,1);

        Drawing();
        Text();
        Images();
        Decoders();
        // Without a driver in the configuration the one the project names is used: NilFrameworkDisplayDriver is Ili9341.
        DisplayControl.Close();Reset();
        DisplayControl.Initialize(spi,new ScreenConfiguration(0,0,320,240));
        commands=0;at=Expect(driver.InitializationSequence,0,ref commands);Check(at>0 && Expect(driver.OrientationLandscape,at,ref commands)==SpiCount());
        // The buffer size asked for decides whether there is a bitmap of the whole screen; it is not created here.
        Check(!DisplayControl.IsFullScreenBufferAvailable && DisplayControl.FullScreen==null);
        Check(Refused(()=>DisplayControl.Initialize(new I2cConfiguration(),new ScreenConfiguration(0,0,320,240,driver))));
        DisplayControl.Close();
        return 255;
    }
}
