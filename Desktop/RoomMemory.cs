using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Aeris
{
    // tone.json, owned by the core, is authoritative. This is editing metadata
    // only. Never restore a recipe over a curve changed by the professional EQ.
    internal sealed class RoomMemory
    {
        public sealed class Recipe
        {
            public int style, origin, issue;
            public double depth, light, body;
            public ToneCurve personal;
            public static Recipe From(RoomSound s)=>new Recipe {
                style=s.Style,origin=s.Origin,issue=s.Issue,depth=s.Depth,light=s.Light,body=s.Body,
                personal=s.Style<0?s.Personal.Copy():null};
            public RoomSound Sound()
            {
                if(style< -1||style>=RoomSound.Names.Length||origin<0||origin>=RoomSound.Names.Length||
                   issue< -1||issue>=RoomSound.Issues.Length||!Knob(depth,0)||!Knob(light,-100)||!Knob(body,-100)||
                   style<0&&!CurveValid(personal))return null;
                return new RoomSound{Style=style,Origin=origin,Issue=issue,Depth=depth,Light=light,Body=body,Personal=personal?.Copy()};
            }
            static bool Knob(double d,int min)=>d>=min&&d<=100&&d==Math.Round(d);
        }
        public sealed class Pending
        {
            public Recipe sound;
            public bool enabled;
            public string mode;
            public ToneCurve curve;
            public bool Matches(ToneConfig c)=>c.enabled==enabled&&c.mode==mode&&Equal(c.curve,curve);
        }
        public sealed class Page
        {
            public int version {get;set;}=1;
            public List<Recipe> saved {get;set;}=new List<Recipe>();
            public Pending draft {get;set;}
            public Pending zero {get;set;}
        }
        readonly string path;
        Page data=new Page();
        readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=128*1024,RecursionLimit=12};
        public bool Damaged{get;private set;}
        public RoomMemory(string file)
        {
            path=file;
            if(file==null||!File.Exists(path))return;
            try{
                if(new FileInfo(path).Length>128*1024)throw new InvalidDataException();
                var read=json.Deserialize<Page>(File.ReadAllText(path,new UTF8Encoding(false,true)));
                if(read==null||read.version!=1||read.saved==null||read.saved.Count>34||
                    read.saved.Any(r=>r?.Sound()==null)||read.draft!=null&&
                    (read.draft.sound?.Sound()==null||!CurveValid(read.draft.curve))||read.zero!=null&&
                    (read.zero.sound?.Sound()==null||!CurveValid(read.zero.curve)))throw new InvalidDataException();
                data=read;
            }
            catch{Damaged=true;}
        }
        static bool CurveValid(ToneCurve c)
        {
            if(c?.db?.Length!=8||c.hz?.Length!=8||c.q?.Length!=8)return false;
            for(int i=0;i<8;i++)
                if(!(Math.Abs(c.db[i])<=8 && c.q[i]>=.35 && c.q[i]<=4 && c.hz[i]>=20 && c.hz[i]<=20000 &&
                     (i==0||c.hz[i-1]<c.hz[i])))return false;
            return true;
        }
        internal static bool Equal(ToneCurve a,ToneCurve b)
        {
            if(!CurveValid(a)||!CurveValid(b))return false;
            for(int i=0;i<8;i++)
                if((float)a.hz[i]!=(float)b.hz[i]||(float)a.db[i]!=(float)b.db[i]||(float)a.q[i]!=(float)b.q[i])return false;
            return true;
        }
        public RoomSound Recall(ToneCurve curve)
        {
            foreach(var recipe in data.saved){
                var original=recipe.Sound();
                if(original!=null&&Equal(original.Render(),curve))return original;
            }
            // v1.2.0 only stored the resulting gains. Recover simple blends
            // using the strongest band as an estimate, then verify ALL bands.
            var direct=RoomSound.Identify(curve);
            if(direct>=0)return new RoomSound{Style=direct};
            for(int i=1;i<RoomSound.Names.Length;i++){
                var src=RoomSound.Stock(i);
                int peak=0;
                for(int j=1;j<8;j++)if(Math.Abs(src.db[j])>Math.Abs(src.db[peak]))peak=j;
                double amount=Math.Round(100*curve.db[peak]/src.db[peak]);
                if(amount<1||amount>100)continue;
                var trial=new RoomSound{Style=i,Depth=amount};
                if(Equal(trial.Render(),curve))return trial;
            }
            return new RoomSound{Style=-1,Personal=curve.Copy()};
        }
        public RoomSound Draft(ToneConfig live)=>data.draft!=null&&data.draft.Matches(live)?data.draft.sound.Sound():null;
        public RoomSound Active(ToneConfig live)=>!live.enabled&&data.zero!=null&&data.zero.Matches(live)?
            data.zero.sound.Sound():Recall(live.curve);
        public bool KeepDraft(ToneConfig live,RoomSound change)
        {
            if(change==null&&data.draft==null)return true;
            var pending=change==null?null:new Pending{sound=Recipe.From(change),curve=live.curve.Copy(),enabled=live.enabled,mode=live.mode};
            if(json.Serialize(data.draft)==json.Serialize(pending))return true;
            data.draft=pending;
            return Write();
        }
        public bool Applied(ToneConfig live,RoomSound sound)
        {
            data.draft=null;
            data.zero=!live.enabled&&sound.Depth==0?new Pending{enabled=false,mode=live.mode,
                curve=live.curve.Copy(),sound=Recipe.From(sound)}:null;
            if(Equal(sound.Render(),live.curve)){
                data.saved.RemoveAll(r=>Equal(r.Sound().Render(),live.curve));
                data.saved.Insert(0,Recipe.From(sound));
                if(data.saved.Count>34)data.saved.RemoveAt(34);
            }
            return Write();
        }
        bool Write()
        {
            if(path==null)return true;
            if(Damaged)return false;
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,json.Serialize(data),new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                return true;
            }
            catch{
                try{if(File.Exists(temp))File.Delete(temp);}catch{}
                return false;
            }
        }
    }
}
