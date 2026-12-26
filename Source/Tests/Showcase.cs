using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Aeris
{
    // Render the offline demo using its own in-memory device and scene examples.
    static class Showcase
    {
        internal static void Attach(Shell shell)
        {
            shell.ShowActivated=false; shell.ShowInTaskbar=false;
            shell.WindowStartupLocation=WindowStartupLocation.Manual;
            shell.Left=-4000; shell.Top=-4000;
            shell.ContentRendered+=(_,__) => {
                var root=(Grid)((Viewbox)shell.Content).Child;
                var studio=shell.studio;
                void Click(string id){
                    var b=studio.Get<Button>(id);
                    if(!b.IsVisible||!b.IsEnabled)throw new InvalidOperationException(id);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    shell.UpdateLayout();
                }
                void Capture(string name){
                    shell.UpdateLayout();
                    var image=new RenderTargetBitmap(896,588,96,96,PixelFormats.Pbgra32);
                    image.Render(root);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using(var file=File.Create(name+".png"))png.Save(file);
                }
                Capture("start");
                Click("FlowAction");
                studio.AdvanceDemo();
                if(studio.Get<TextBlock>("FlowTitle").Text!="低音已收紧")throw new InvalidOperationException("Simulated music");
                Capture("auto");
                Click("FlowMore");Click("FlowRoom");
                Capture("room");
                Click("RoomAdvanced");Capture("equalizer");
                shell.ShowTone(false);
                Capture("device");
                shell.Close();
            };
        }
    }
}
