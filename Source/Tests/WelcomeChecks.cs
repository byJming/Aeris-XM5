using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Aeris
{
    sealed partial class Shell
    {
        internal void VerifyWelcome()
        {
            var fresh=new Headset{Online=true,State="idle",NeedsPairing=true,GuardAvailable=true,MuteOutput=true};
            var paired=new Headset{Online=true,State="idle",GuardAvailable=true,MuteOutput=true};
            void Click(Button b)
            {
                if(!b.IsVisible || !b.IsEnabled)throw new InvalidOperationException("Guide control unavailable: "+b.Name);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UpdateLayout();
            }
            var folder=Directory.CreateDirectory("guide-"+Guid.NewGuid().ToString("N"));
            welcomeMarker=Path.Combine(folder.FullName,"welcome.seen");
            try
            {
                Apply(new Headset());
                if(WelcomeVisible)throw new InvalidOperationException("Guide during startup");
                Apply(fresh);
                UpdateLayout();
                if(!WelcomeVisible || !connect.IsEnabled || Text("ConnectLabel").Text!="配对耳机" ||
                    Get<Grid>("Home").IsVisible || File.Exists(welcomeMarker))
                    throw new InvalidOperationException("Guide must preserve the explicit pairing action");
                var back=(Button)welcomePage.FindName("GuideBack");
                Click(back);
                if(WelcomeVisible || !Get<Grid>("Home").IsVisible || new FileInfo(welcomeMarker).Length!=0)
                    throw new InvalidOperationException("Guide dismissal");
                var again=new Shell(true){welcomeMarker=this.welcomeMarker};
                again.Apply(fresh);
                if(again.WelcomeVisible)throw new InvalidOperationException("Guide repeated after restart");
                again.Close();
                File.Delete(welcomeMarker);

                Apply(paired);
                Click(Btn("SettingsBtn"));
                Click(Btn("GuideBtn"));
                if(!WelcomeVisible || (string)back.Content!="返回设置")throw new InvalidOperationException("Guide replay");
                var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),0,Key.Escape)
                    {RoutedEvent=Keyboard.PreviewKeyDownEvent};
                RaiseEvent(escape);
                if(!escape.Handled || WelcomeVisible || !Get<Grid>("Prefs").IsVisible || File.Exists(welcomeMarker))
                    throw new InvalidOperationException("Guide keyboard return");
                Click(Btn("Back"));

                var upgrade=new Shell(true){welcomeMarker=this.welcomeMarker};
                upgrade.Apply(paired);
                if(upgrade.WelcomeVisible)throw new InvalidOperationException("Already paired");
                upgrade.Close();
                var auto=new Shell(true){welcomeMarker=this.welcomeMarker};
                auto.Apply(fresh);
                auto.Apply(paired);
                if(auto.WelcomeVisible || File.Exists(welcomeMarker))throw new InvalidOperationException("Guide after pairing");
                auto.Close();
                var late=new Shell(true){welcomeMarker=this.welcomeMarker};
                late.Page(true);
                late.Apply(fresh);
                if(late.WelcomeVisible)throw new InvalidOperationException("Guide replaced open settings");
                late.Close();
                var missing=new Shell(true){welcomeMarker=Path.Combine(folder.FullName,"missing","welcome.seen")};
                missing.Apply(fresh);
                missing.DismissWelcome();
                if(missing.WelcomeVisible || missing.Get<Border>("Toast").Visibility!=Visibility.Visible ||
                    Directory.Exists(Path.GetDirectoryName(missing.welcomeMarker)))
                    throw new InvalidOperationException("Missing profile must be left intact");
                missing.Close();
            }
            finally
            {
                File.Delete(welcomeMarker);
                folder.Delete();
                welcomeMarker=null;
            }
        }
    }
}
