// Copyright (c) NilWires Sp. z o.o. Licensed under the MIT license.
using System;
using System.Runtime.InteropServices;
using System.Drawing;
using nanoFramework.UI;
using nanoFramework.UI.Input;
using nanoFramework.UI.Threading;
using nanoFramework.Presentation;
using SimpleWpf;

namespace PresentationSoak;

public static class Harness
{
    private static DispatcherTimer timer;
    private static Window menu;
    private static int phase, demo, cycles, frames, before;
    private static readonly string[] names={"vertical","horizontal","canvas","scroll","drawing"};
    [DllImport("nilframework",EntryPoint="presentation_snapshot",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Snapshot(int cycle,int frames,int pending);

    public static void Start(MySimpleWPFApplication app,Window window)
    {
        menu=window;
        Dispatcher.SetFinalDispatcherExceptionHandler((sender,error)=>{
            Console.WriteLine("PRESENTATION FAIL UI "+error.Message);return false;
        });
        // This font includes punctuation; the Segoe subset used by the earlier
        // probe intentionally omits '/' and '-'. Select the required coverage.
        Font font=MySimpleWPFApplication.NinaBFont;
        WindowManager.Instance.PostRender+=(drawing)=>{
            frames++;drawing.DrawText("ASCII / - : True / False",font,Color.Yellow,4,224);
        };
        using(var punctuation=new Bitmap(40,font.Height)){
            punctuation.DrawText("/-",font,Color.White,0,0);
            int pixels=0;for(int y=0;y<font.Height;y++)for(int x=0;x<40;x++)
                if(punctuation.GetPixel(x,y).ToBgr565()!=Color.Black.ToBgr565())pixels++;
            if(pixels==0)throw new InvalidOperationException("punctuation bitmap empty");
        }
        Console.WriteLine("PRESENTATION START windows=5 interval_ms=1000 cycles=30");
        timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1000)};
        timer.Tick+=Tick;timer.Start();
    }

    private static void Press(Button button)
    {
        UIElement target=Buttons.FocusedElement;
        if(target==null)throw new InvalidOperationException("button focus missing");
        var args=new ButtonEventArgs(Buttons.PrimaryDevice,null,DateTime.UtcNow,button);
        args.RoutedEvent=Buttons.ButtonDownEvent;target.RaiseEvent(args);
    }

    private static void Tick(object sender,EventArgs args)
    {
        if(phase==0){
            if(Buttons.FocusedElement!=menu)throw new InvalidOperationException("menu focus missing");
            if(demo==0){
                int status=Snapshot(cycles,frames,NilFramework.Scheduling.Scheduler.PendingContinuations);
                if(status!=0)throw new InvalidOperationException("soak resources changed "+status);
                if(cycles==30){
                    timer.Stop();timer.Dispose();
                    Console.WriteLine("PRESENTATION PASS cycles=30 windows=150 frames="+frames);
                    return;
                }
            }
            before=frames;Press(Button.VK_SELECT);
        }else if(phase==1){
            if(Buttons.FocusedElement==menu)throw new InvalidOperationException("demo not opened");
            if(demo==3){Press(Button.VK_DOWN);Press(Button.VK_RIGHT);}
            else Buttons.FocusedElement.Invalidate();
        }else if(phase==2){
            if(frames<=before)throw new InvalidOperationException("demo not rendered");
            Console.WriteLine("PRESENTATION WINDOW "+names[demo]+" cycle="+cycles+" frames="+frames);
            Press(demo==3?Button.VK_SELECT:Button.VK_LEFT);
        }else{
            if(Buttons.FocusedElement!=menu)throw new InvalidOperationException("return focus missing");
            Press(Button.VK_RIGHT);demo++;
            if(demo==5){demo=0;cycles++;}
        }
        phase=(phase+1)%4;
    }
}
