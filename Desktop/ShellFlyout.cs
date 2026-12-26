using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Aeris
{
    sealed partial class Shell
    {
        bool flyoutOpen;
        int flyoutRequest;
        Task flyoutSave=Task.CompletedTask;
        FlyoutOptions flyoutOptions;
        Grid flyoutPage;
        UniformGrid flyoutModes;
        CheckBox flyoutMedia, flyoutEdge;
        bool edgeEnabled=true;
        Button flyoutShow;

        void OpenFlyoutPage()
        {
            var host=Get<Grid>("FlyoutPrefs");
            if(flyoutPage==null)
            {
                flyoutPage=(Grid)((DataTemplate)root.Resources["FlyoutPage"]).LoadContent();
                host.Children.Add(flyoutPage);
                flyoutModes=(UniformGrid)flyoutPage.FindName("FlyoutModes");
                flyoutMedia=(CheckBox)flyoutPage.FindName("FlyoutMedia");
                flyoutEdge=(CheckBox)flyoutPage.FindName("FlyoutEdge");
                flyoutShow=(Button)flyoutPage.FindName("FlyoutShow");
                ((Button)flyoutPage.FindName("FlyoutBack")).Click+=(_,__)=>BackFromFlyout();
                foreach(Button mode in flyoutModes.Children)mode.Click+=ChangeFlyout;
                if(!preview){AnimateSwitch(flyoutMedia);AnimateSwitch(flyoutEdge);}
                flyoutEdge.Click+=ChangeEdge;
                flyoutMedia.Click+=ChangeFlyout;
                flyoutShow.Click+=(_,__)=>{
                    if(!flyoutOpen || !flyoutShow.IsEnabled)return;
                    if(flyoutOptions==null){ReadFlyoutSettings();return;}
                    if(preview || flyoutOptions.Mode=="off")return;
                    try { OrbitHost.ShowManual(); }
                    catch(InvalidOperationException ex){ShowMessage(ex.Message);}
                };
            }
            flyoutOpen=true;
            Get<Grid>("Prefs").Visibility=Visibility.Collapsed;
            host.Visibility=Visibility.Visible;
            ((Button)flyoutPage.FindName("FlyoutBack")).Focus();
            ReadFlyoutSettings();
        }

        void CloseFlyoutPage()
        {
            flyoutOpen=false;
            flyoutRequest++;
            Get<Grid>("FlyoutPrefs").Visibility=Visibility.Collapsed;
        }

        void BackFromFlyout()
        {
            CloseFlyoutPage();
            Get<Grid>("Prefs").Visibility=Visibility.Visible;
            Btn("FlyoutPrefsBtn").Focus();
        }

        void ReadFlyoutSettings() => _=UpdateFlyout(null,null);

        void ChangeEdge(object sender,RoutedEventArgs e)
        {
            if(!flyoutOpen || !flyoutEdge.IsEnabled || flyoutOptions?.Mode!="auto")return;
            bool requested=flyoutEdge.IsChecked==true;
            if(requested==edgeEnabled)return;
            try
            {
                if(!preview)OrbitHost.SetEdgeEnabled(requested);
                edgeEnabled=requested;
                if(!preview)OrbitHost.SettingsChanged();
                EnsureEdgeFor(flyoutOptions);
            }
            catch(InvalidOperationException ex){ShowMessage(ex.Message);}
            RefreshFlyoutRows();
        }

        void EnsureEdgeFor(FlyoutOptions options)
        {
            if(preview || !edgeEnabled || options.Mode!="auto" || last.OrbitStream==0 || quitting || closed)return;
            try { OrbitHost.EnsureEdge(); }
            catch(InvalidOperationException ex){ShowMessage(ex.Message);}
        }

        void RefreshFlyoutRows()
        {
            bool enabled=flyoutOptions.Mode!="off";
            bool automatic=flyoutOptions.Mode=="auto";
            bool docked=automatic && edgeEnabled;
            flyoutEdge.IsEnabled=automatic;
            flyoutEdge.IsChecked=docked;
            flyoutMedia.IsChecked=flyoutOptions.Media;
            flyoutMedia.IsEnabled=flyoutShow.IsEnabled=enabled;
            ((Grid)flyoutPage.FindName("EdgeRow")).Opacity=automatic?1:.65;
            ((Grid)flyoutPage.FindName("MediaRow")).Opacity=enabled?1:.65;
            ((TextBlock)flyoutPage.FindName("EdgeHint")).Text=!automatic?"选择「连接时自动显示」后可用":
                docked?"连接后顶部中央显示蓝线，悬停展开，移开收起":"连接提示消失后，顶部不保留蓝线";
            ((TextBlock)flyoutPage.FindName("MediaHint")).Text=docked?
                "手动唤出或悬停展开时显示曲目和播放控制":"手动唤出时显示曲目和播放控制";
        }

        void ChangeFlyout(object sender,RoutedEventArgs e)
        {
            var source=(Control)sender;
            if(!flyoutOpen || !source.IsEnabled || flyoutOptions==null)return;
            string mode=(string)source.Tag??flyoutOptions.Mode;
            bool media=flyoutMedia.IsChecked==true;
            if(mode==flyoutOptions.Mode && media==flyoutOptions.Media)return;
            flyoutSave=UpdateFlyout(new FlyoutOptions { Mode=mode, Media=media },source);
        }

        async Task UpdateFlyout(FlyoutOptions change,Control source)
        {
            // A delayed reply must not repaint a different visit to this page.
            int request=++flyoutRequest;
            bool hadFocus=source!=null && source.IsKeyboardFocused;
            var hint=(TextBlock)flyoutPage.FindName("FlyoutHint");
            var note=(TextBlock)flyoutPage.FindName("MediaNote");
            flyoutModes.IsEnabled=flyoutEdge.IsEnabled=flyoutMedia.IsEnabled=flyoutShow.IsEnabled=false;
            flyoutShow.Content="显示悬浮窗";
            hint.Text=change==null?"正在读取设置…":"正在保存设置…";
            if(change==null)note.Text="";
            FlyoutOptions result;
            try
            {
                if(preview)
                    result=change??flyoutOptions??new FlyoutOptions { Mode="auto", Media=true };
                else if(change==null)
                    result=await bridge.FlyoutSettings();
                else
                {
                    result=await bridge.FlyoutSettings(change.Mode,change.Media);
                    OrbitHost.SettingsChanged();
                }
                // A committed save must also reach the host after navigating away.
                if(!preview && !closed && (change!=null || request==flyoutRequest))
                {
                    edgeEnabled=OrbitHost.EdgeEnabled;
                    EnsureEdgeFor(result);
                }
            }
            catch(Exception ex)
            {
                if(request!=flyoutRequest || closed)return;
                if(flyoutOptions!=null)flyoutMedia.IsChecked=flyoutOptions.Media;
                flyoutOptions=null;
                hint.Text=ex.Message;
                note.Text="";
                flyoutShow.Content="重新读取设置";
                flyoutShow.IsEnabled=true;
                if(hadFocus && IsActive && !IsKeyboardFocusWithin)flyoutShow.Focus();
                return;
            }
            if(request!=flyoutRequest || closed)return;
            flyoutOptions=result;
            foreach(Button mode in flyoutModes.Children)
            {
                bool on=(string)mode.Tag==result.Mode;
                mode.Background=on?selected:Brushes.Transparent;
                mode.Foreground=on?white:gray;
                mode.FontWeight=on?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetItemStatus(mode,on?"已选择":"");
            }
            bool enabled=result.Mode!="off";
            flyoutModes.IsEnabled=true;
            RefreshFlyoutRows();
            hint.Text=!enabled?"停止所有悬浮窗提示，也无法手动唤出。":
                result.Mode=="manual"?"仅从托盘右键菜单或此页面唤出。":
                "连接成功时短暂显示，也可从托盘右键菜单唤出。";
            note.Text=!enabled?"":!result.Media?"已关闭媒体控制，悬浮窗不会读取系统媒体会话。":
                result.Mode=="manual"?"仅在手动唤出时读取系统媒体会话。":
                "自动提示会检查视频播放状态，不读取曲目信息。";
            if(hadFocus && IsActive && !IsKeyboardFocusWithin)source.Focus();
        }
    }
}
