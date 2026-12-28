using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Aeris
{
    sealed partial class Shell
    {
        string welcomeMarker;
        Grid welcomePage;
        bool welcomeFromSettings;
        bool WaitingForPairing => last.Online && last.NeedsPairing && !Active && !Connecting;
        bool WelcomeVisible => Get<Grid>("Welcome").Visibility==Visibility.Visible;

        // Reuse the device page's live status and pairing button. Opening this
        // guide alone must never enumerate adapters or change a driver.
        void ShowWelcome(bool fromSettings)
        {
            var host=Get<Grid>("Welcome");
            if(welcomePage==null)
            {
                welcomePage=(Grid)((DataTemplate)root.Resources["WelcomePage"]).LoadContent();
                host.Children.Add(welcomePage);
                ((Button)welcomePage.FindName("GuideBack")).Click+=(_,__)=>DismissWelcome();
            }
            welcomeFromSettings=fromSettings;
            Get<Grid>(fromSettings?"Prefs":"Home").Visibility=Visibility.Collapsed;
            host.Visibility=Visibility.Visible;
            var back=(Button)welcomePage.FindName("GuideBack");
            back.Content=fromSettings?"返回设置":"跳过";
            if(fromSettings)back.Focus();
        }

        void DismissWelcome()
        {
            bool settings=welcomeFromSettings;
            // Only explicit dismissal of the automatic guide is persistent.
            // Never create the profile folder or overwrite existing files.
            if(!settings && welcomeMarker!=null && !File.Exists(welcomeMarker))
            {
                try { using(new FileStream(welcomeMarker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){} }
                catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
                {
                    ShowMessage("未能保存跳过选择，下次启动时可能再次显示指南。");
                }
            }
            Page(settings);
            if(settings)Btn("GuideBtn").Focus();
            else connect.Focus();
        }
    }
}
