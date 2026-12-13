using System;
using System.Drawing;
using System.Runtime.InteropServices;
using nanoFramework.UI;
using nanoFramework.UI.GraphicDrivers;
using nanoFramework.Presentation;
using nanoFramework.Presentation.Controls;
using nanoFramework.Presentation.Media;
using nanoFramework.UI.Threading;
namespace GraphicsTests;
public static class PresentationCases {
    [DllImport("nilframework",EntryPoint="shift_trace_reset",CallingConvention=CallingConvention.Cdecl)]private static extern void ResetTrace();
    [DllImport("nilframework",EntryPoint="shift_spi_count",CallingConvention=CallingConvention.Cdecl)]private static extern int SpiCount();
    [DllImport("nilframework",EntryPoint="shift_spi_byte",CallingConvention=CallingConvention.Cdecl)]private static extern int SpiByte(int index);
    private sealed class ProbeWindow:Window {public void RenderInto(DrawingContext context){RenderRecursive(context);}public void Detach(){LogicalChildren.Clear();}}
    private sealed class DrawingProbe:UIElement {
        public override void OnRender(DrawingContext context){context.DrawRectangle(new SolidColorBrush(Color.Red),null,2,2,3,2);}
    }
    private static int Count(Bitmap bitmap,Color color){int count=0;for(int y=0;y<12;y++)for(int x=0;x<16;x++)if(bitmap.GetPixel(x,y).ToBgr565()==color.ToBgr565())count++;return count;}
    private static Bitmap Scene(UIElement child){
        var window=new ProbeWindow{Width=16,Height=12,Child=child,Background=new SolidColorBrush(Color.Black),Visibility=Visibility.Visible};
        window.Measure(16,12);window.Arrange(0,0,16,12);
        var bitmap=new Bitmap(16,12);using(var context=new DrawingContext(bitmap)){window.RenderInto(context);}
        window.Detach();window.Close();return bitmap;
    }
    private static Text Label(string text,Color color)=>new Text(Resource.GetFont(Resource.FontResources.Test),text){ForeColor=color};
    private static void ControlScenes(){
        var vertical=new StackPanel(Orientation.Vertical);vertical.Children.Add(Label("A",Color.Red));vertical.Children.Add(Label("B",Color.Green));
        using(var bitmap=Scene(vertical)){if(Count(bitmap,Color.Red)!=4 || Count(bitmap,Color.Green)!=8)throw new InvalidOperationException("vertical scene");}
        var horizontal=new StackPanel(Orientation.Horizontal);horizontal.Children.Add(Label("A",Color.Red));horizontal.Children.Add(Label("B",Color.Green));
        using(var bitmap=Scene(horizontal)){if(Count(bitmap,Color.Red)!=4 || Count(bitmap,Color.Green)!=8)throw new InvalidOperationException("horizontal scene");}
        var canvas=new Canvas();var text=Label("A",Color.Red);Canvas.SetLeft(text,3);Canvas.SetTop(text,2);canvas.Children.Add(text);
        using(var bitmap=Scene(canvas)){if(Count(bitmap,Color.Red)!=4 || bitmap.GetPixel(4,3).ToBgr565()!=Color.Red.ToBgr565())throw new InvalidOperationException("canvas scene");}
        var content=new StackPanel(Orientation.Vertical);content.Children.Add(Label("A",Color.Red));content.Children.Add(Label("B",Color.Green));
        var scroll=new ScrollViewer{Width=16,Height=5,Child=content,LineHeight=5,VerticalAlignment=VerticalAlignment.Top};
        using(var bitmap=Scene(scroll)){if(Count(bitmap,Color.Red)!=4 || Count(bitmap,Color.Green)!=0)throw new InvalidOperationException("scroll before");}
        scroll.LineDown();
        using(var bitmap=Scene(scroll)){if(scroll.VerticalOffset!=5 || Count(bitmap,Color.Green)!=8 || Count(bitmap,Color.Red)!=0)throw new InvalidOperationException("scroll after");}
        using(var bitmap=Scene(new DrawingProbe())){if(Count(bitmap,Color.Red)!=6)throw new InvalidOperationException("drawing scene");}
    }
    public static int Render(){
        ResetTrace();
        DisplayControl.Initialize(new SpiConfiguration(0,17,20,21,22),new ScreenConfiguration(0,0,16,12,Ili9341.GraphicDriver));
        // Controls may create a media context before the first window exists.
        var media=MediaContext.From(Dispatcher.CurrentDispatcher);
        var text=new Text(Resource.GetFont(Resource.FontResources.Test),"A"){ForeColor=Color.Red};
        var border=new Border{BorderBrush=new SolidColorBrush(Color.White),Background=new SolidColorBrush(Color.Blue),Child=text};
        var window=new ProbeWindow{Width=16,Height=12,Child=border,Visibility=Visibility.Visible};
        window.Measure(16,12);window.Arrange(0,0,16,12);
        using(var bitmap=new Bitmap(16,12)){
            using(var drawing=new DrawingContext(bitmap)){
                window.RenderInto(drawing);
                // Independent oracle: one-pixel frame, blue interior and the tiny A glyph.
                for(int y=0;y<12;y++)for(int x=0;x<16;x++){
                    bool frame=x==0 || y==0 || x==15 || y==11;
                    bool glyph=(y==2 && x==2)||(y==3 && x==3)||(y==4 && (x==2||x==3));
                    var expected=frame?Color.White:glyph?Color.Red:Color.Blue;
                    if(bitmap.GetPixel(x,y).ToBgr565()!=expected.ToBgr565())throw new InvalidOperationException("pixel "+x.ToString()+","+y.ToString()+" actual "+bitmap.GetPixel(x,y).ToBgr565().ToString());
                }
            }
        }
        ResetTrace();
        media.AddDirtyArea(0,0,16,12);
        media.RenderMessageHandler(null);
        if(SpiCount()!=11+16*12*2)throw new InvalidOperationException("render flush size");
        for(int y=0;y<12;y++)for(int x=0;x<16;x++){
            bool frame=x==0 || y==0 || x==15 || y==11;
            bool glyph=(y==2 && x==2)||(y==3 && x==3)||(y==4 && (x==2||x==3));
            int expected=frame?65535:glyph?63488:31;
            int at=11+2*(y*16+x);
            if(SpiByte(at)!=(expected>>8) || SpiByte(at+1)!=(expected&255))throw new InvalidOperationException("render wire pixel");
        }
        window.Close();ControlScenes();DisplayControl.Close();return 255;
    }
}
