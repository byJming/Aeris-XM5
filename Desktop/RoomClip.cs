using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using WpfPath=System.Windows.Shapes.Path;

namespace Aeris
{
    internal sealed partial class Studio
    {
        CancellationTokenSource cancelClip;
        string localTrack;
        double trackSeconds=8, loopSeconds=8;
        readonly RectangleGeometry progressClip=new RectangleGeometry();
        readonly Geometry playShape=Geometry.Parse("M 2,1 Q 2,-1 4,0 L 17,8 Q 19,9 17,10 L 4,18 Q 2,19 2,17 Z");
        readonly Geometry stopShape=new RectangleGeometry(new Rect(0,0,15,15),3,3);
        static string StampSeconds(double x)=>((int)x/60)+":"+((int)x%60).ToString("00");
        // The bundled eight-second clip has a fixed PCM layout. Local songs
        // continue to use LocalClip's separate decoder and validation.
        static float[] Glimmer()
        {
            const int bytes=48000*8*2*2;
            using(var stream=typeof(Studio).Assembly.GetManifestResourceStream("Glimmer")){
                if(stream==null||stream.Length!=44+bytes)throw new InvalidDataException("内置片段不完整。");
                using(var reader=new BinaryReader(stream)){
                    if(reader.ReadUInt32()!=0x46464952||reader.ReadInt32()!=36+bytes||reader.ReadUInt32()!=0x45564157||
                        reader.ReadUInt32()!=0x20746D66||reader.ReadInt32()!=16||reader.ReadUInt16()!=1||
                        reader.ReadUInt16()!=2||reader.ReadInt32()!=48000||reader.ReadInt32()!=192000||
                        reader.ReadUInt16()!=4||reader.ReadUInt16()!=16||reader.ReadUInt32()!=0x61746164||
                        reader.ReadInt32()!=bytes)throw new InvalidDataException("内置片段格式无效。");
                    var raw=reader.ReadBytes(bytes);
                    if(raw.Length!=bytes)throw new EndOfStreamException();
                    var pcm=new float[bytes/2];
                    for(int i=0;i<pcm.Length;i++)pcm[i]=(short)(raw[2*i]|raw[2*i+1]<<8)/32768f;
                    return pcm;
                }
            }
        }
        void InitialWave()
        {
            var pcm=Glimmer();
#if QA
            if(pcm.Length!=768000||!pcm.Any(x=>Math.Abs(x)>.001f))throw new InvalidDataException("Empty built-in clip");
#endif
            DrawWave(pcm);
        }
        internal static string EncodeClip(ToneCurve curve,float[] pcm)
        {
            if(pcm.Length<96000||pcm.Length>768000||pcm.Length%2!=0)throw new InvalidDataException();
            var bytes=new byte[pcm.Length*4];
            Buffer.BlockCopy(pcm,0,bytes,0,bytes.Length);
            return new JavaScriptSerializer().Serialize(curve)+"|"+Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
        }
        void SetupClip()
        {
            Click("RoomPlay",()=>{
                if(cancelClip!=null){EndRoom();DrawRoom();return;}
                if(clipOn){EndRoom();DrawRoom();if(modified)ScheduleRoom();}else PlayClip();
            });
            Click("RoomFile",PickFile);
            B("RoomClear").Content="微光";
            B("RoomClear").ToolTip="切回内置试听片段";
            Click("RoomClear",()=>{
                if(clipOn)EndRoom();
                localTrack=null;trackSeconds=8;Dial("ClipSeek").Value=0;
                InitialWave();DrawRoom();if(modified)ScheduleRoom();
            });
            Click("RoomReplay",async()=>{
                if(!clipOn){PlayClip();return;}
                try{await Call("restart");if(clipOn)AlignWave(0);}
                catch(Exception ex){EndRoom();DrawRoom();notify(ex.Message);}
            });
            Dial("ClipSeek").ValueChanged+=(_,__)=>{if(!paintingRoom)DrawClip();};
            InitialWave();
        }
        void DrawWave(float[] samples)
        {
            var canvas=Get<Canvas>("RoomWave");canvas.Children.Clear();
            var bars=new StreamGeometry();
            const int count=71;
            var levels=new double[count];
            double max=1e-8;
            for(int i=0;i<count;i++){
                int start=i*samples.Length/count,end=(i+1)*samples.Length/count;
                double sum=0;
                for(int n=start;n<end;n++)sum+=samples[n]*samples[n];
                max=Math.Max(max,levels[i]=Math.Sqrt(sum/(end-start)));
            }
            using(var path=bars.Open()){
                for(int i=0;i<count;i++){
                    double dy=1.4+18*levels[i]/max;
                    path.BeginFigure(new Point(2+i*4,23-dy),false,false);
                    path.LineTo(new Point(2+i*4,23+dy),true,false);
                }
            }
            bars.Freeze();
            foreach(bool lit in new[]{false,true})
                canvas.Children.Add(new WpfPath{Data=bars,Stroke=lit?mint:Artwork.Brush("#8880B2"),StrokeThickness=2.4,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Clip=lit?progressClip:null});
        }
        void StopWave()
        {
            progressClip.BeginAnimation(RectangleGeometry.RectProperty,null);
            progressClip.Rect=new Rect(0,0,0,46);
        }
        void AlignWave(int cursor)
        {
            double phase=cursor/48000d%loopSeconds;
            double old=progressClip.Rect.Width/284*loopSeconds;
            if(cursor>0&&old>0&&Math.Abs(old-phase)<.18)return;
            var animation=new RectAnimation(new Rect(0,0,0,46),new Rect(0,0,284,46),TimeSpan.FromSeconds(loopSeconds))
                {RepeatBehavior=RepeatBehavior.Forever,BeginTime=TimeSpan.FromSeconds(-phase)};
            Timeline.SetDesiredFrameRate(animation,15);
            progressClip.BeginAnimation(RectangleGeometry.RectProperty,animation);
        }
        void DrawClip()
        {
            var seek=Dial("ClipSeek");
            bool local=localTrack!=null;
            T("ClipTitle").Text=local?Path.GetFileNameWithoutExtension(localTrack):"微光";
            T("ClipCaption").Text=clipOn?("循环试听   ·   "+loopSeconds.ToString("0.#")+" 秒"):
                local?("从 "+StampSeconds(seek.Value)+" 开始   /   "+StampSeconds(trackSeconds)):"内置试听   ·   8 秒循环";
            B("RoomFile").IsEnabled=!roomBusy&&!simulated;
            B("RoomClear").Visibility=local?Visibility.Visible:Visibility.Collapsed;
            B("RoomClear").IsEnabled=!roomBusy;
            B("RoomPlay").IsEnabled=(!roomBusy||cancelClip!=null)&&RoomOnline&&!simulated;
            B("RoomReplay").IsEnabled=clipOn&&!roomBusy;
            B("RoomReplay").ToolTip="从同一个起点重新听";
            string label=cancelClip!=null?"取消加载":clipOn?"停止试听，回到电脑声音":"播放片段，暂时代替电脑声音";
            B("RoomPlay").ToolTip=label;AutomationProperties.SetName(B("RoomPlay"),label);
            Get<WpfPath>("RoomGlyph").Data=clipOn||cancelClip!=null?stopShape:playShape;
            Get<WpfPath>("RoomGlyph").Margin=new Thickness(clipOn?0:3,0,0,0);
            seek.Visibility=local&&!clipOn?Visibility.Visible:Visibility.Collapsed;
            seek.IsEnabled=trackSeconds>8&&!roomBusy;
            Get<Canvas>("RoomWave").Visibility=seek.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        }
        async void PickFile()
        {
            if(roomBusy||simulated)return;
            var open=new OpenFileDialog{Title="选择一首熟悉的歌",Filter=LocalClip.Filter,CheckFileExists=true,
                Multiselect=false,DereferenceLinks=false,AddExtension=false,RestoreDirectory=true};
            if(open.ShowDialog(Window.GetWindow(View))!=true||!visible||page!="Room")return;
            EndRoom();
            int session=roomSession;roomBusy=true;DrawRoom();
            using(var cancel=new CancellationTokenSource()){
                cancelClip=cancel;DrawRoom();
                try{
                    double length=await LocalClip.Duration(open.FileName,cancel.Token);
                    if(session!=roomSession)return;
                    localTrack=open.FileName;trackSeconds=length;
                    Dial("ClipSeek").Maximum=Math.Max(0,length-8);
                    Dial("ClipSeek").Value=Math.Min(Math.Floor(length*.35),Math.Max(0,length-8));
                }
                catch(OperationCanceledException){}
                catch(Exception ex){if(session==roomSession)notify(ex.Message);}
                finally{
                    cancelClip=null;roomBusy=false;DrawRoom();
                    if(session==roomSession&&modified)ScheduleRoom();
                }
            }
        }
        async void PlayClip()
        {
            if(roomBusy||!RoomOnline||clipOn||held||simulated)return;
            int session=roomSession;
            roomBusy=true;roomDue=false;DrawRoom();
            using(var cancel=new CancellationTokenSource()){
                cancelClip=cancel;DrawRoom();
                try{
                    string file=localTrack;double offset=Dial("ClipSeek").Value;
                    float[] samples=file==null?await Task.Run(Glimmer,cancel.Token):await LocalClip.Read(file,offset,cancel.Token);
                    cancel.Token.ThrowIfCancellationRequested();
                    if(!modified&&config.enabled&&config.mode=="auto"&&!simulated)
                    {
                        var current=await Call("get");
                        cancel.Token.ThrowIfCancellationRequested();
                        report=current;
                    }
                    var choice=MonitorCurve.Copy();
                    string payload=await Task.Run(()=>EncodeClip(choice,samples),cancel.Token);
                    cancel.Token.ThrowIfCancellationRequested();
                    if(!RoomOnline||session!=roomSession)return;
                    // Start the request on this dispatcher so a close or Stop is
                    // ordered after it. Bridge moves large serialization off it.
                    ToneState state=
                        json.Deserialize<ToneState>(await bridge.Tone("clip",payload));
                    if(session!=roomSession){Release();return;}
                    if(!state.clip)throw new InvalidOperationException("无法开始试听，请检查耳机连接。");
                    roomLive=clipOn=true;loopSeconds=samples.Length/96000d;
                    DrawWave(samples);AlignWave(state.cursor);
                    if(!MonitorCurve.Same(choice))roomDue=true;
                }
                catch(OperationCanceledException){}
                catch(Exception ex){if(session==roomSession){EndRoom();notify(ex.Message);}}
                finally{
                    roomBusy=false;cancelClip=null;DrawRoom();
                    if(session==roomSession&&roomDue)ScheduleRoom();
                }
            }
        }
    }
}
