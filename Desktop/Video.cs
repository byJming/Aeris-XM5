using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Aeris
{
    // Read-only check of the Windows playback endpoint for launch-time safety.
    static class Output
    {
        [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Devices {void Skip(); void GetDefaultAudioEndpoint(int flow,int role,out Device endpoint);}
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Device {void Activate(ref Guid id, uint context,IntPtr parameter, [MarshalAs(UnmanagedType.IUnknown)] out object endpoint);}
        [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Endpoint
        {
            void Register(); void Unregister(); void Channels(); void SetLevel(); void SetScalar();
            void Level(); void Scalar(); void SetChannel(); void SetChannelScalar(); void GetChannel();
            void GetChannelScalar(); void SetMute(); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }

        public static bool Muted()
        {
            try
            {
                var devices=(Devices)new Enumerator();
                foreach(int role in new[]{0,1})
                {
                    devices.GetDefaultAudioEndpoint(0,role,out var device);
                    var id=typeof(Endpoint).GUID;
                    device.Activate(ref id,23,IntPtr.Zero,out object volume);
                    ((Endpoint)volume).GetMute(out bool muted);
                    if(!muted)return false;
                }
                return true;
            }
            catch(COMException){return false;}
        }
    }

    static class Video
    {
        public static int Open(string[] args)
        {
            const string invalid="请选择本地视频文件。";
            var ffplay=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                @"tools\ffmpeg\bin\ffplay.exe");
            if(!File.Exists(ffplay))throw new InvalidOperationException("未找到本机 FFplay，请检查视频播放器路径。");
            int delay=270;
            if(args.Length>1&&(!int.TryParse(args[1],out delay)||delay<0||delay>700))
                throw new ArgumentException("画面延时范围为 0 到 700 毫秒。");
            string path;
            if(args.Length>2)path=args[2];
            else
            {
                var dialog=new OpenFileDialog {Title="选择本地视频 · 画面延后 "+delay+" ms",
                    CheckFileExists=true,Filter="视频|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.ts"};
                if(dialog.ShowDialog()!=true)return 0;
                path=dialog.FileName;
            }
            if(!File.Exists(path)||path.Contains("\"")||
                !Regex.IsMatch(path,@"^[a-z]:\\[^:]+\.(mp4|mkv|mov|webm|avi|m4v|ts)$",RegexOptions.IgnoreCase))
                throw new ArgumentException(invalid);

            var ready=new TaskCompletionSource<Headset>(TaskCreationOptions.RunContinuationsAsynchronously);
            using(var bridge=new Bridge())
            {
                bridge.Changed+=s=>ready.TrySetResult(s);
                bridge.Start();
                if(!ready.Task.Wait(2500)) throw new InvalidOperationException("请先在 Aeris 中连接耳机。");
                var state=ready.Task.Result;
                if(!state.Online||!state.MuteOutput||state.State!="streaming"||
                    state.Codec!="LDAC"||!Output.Muted())
                    throw new InvalidOperationException("请先在 Aeris 中连接耳机，确认 Windows 扬声器已静音。");
            }
            using(var player=Process.Start(new ProcessStartInfo(ffplay,
                "-hide_banner -loglevel error -autoexit -protocol_whitelist file -sync audio -vf settb=1/1000,setpts=PTS+"+
                delay+" -i \""+path+"\"") { UseShellExecute=false, CreateNoWindow=true }))
            {
                if(player.WaitForExit(500)&&player.ExitCode!=0)
                    throw new InvalidOperationException("无法打开视频，请检查文件格式。");
            }
            return 0;
        }
    }
}
