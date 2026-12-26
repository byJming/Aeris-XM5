// Compile with Desktop/Bridge.cs and System.Web.Extensions.dll. Only an
// isolated mock pipe is opened. No profile files or real core are required.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Aeris
{
    static class BridgeTest
    {
        static readonly JavaScriptSerializer JsonCodec = new JavaScriptSerializer {MaxJsonLength=4194304};
        static readonly string Name = "aeris-mock-" + Guid.NewGuid().ToString("N");
        static readonly BlockingCollection<Headset> Views = new BlockingCollection<Headset>();
        static readonly BlockingCollection<string> Errors = new BlockingCollection<string>();
        static NamedPipeServerStream server;
        static Bridge bridge;

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        static Headset Next()
        {
            if (!Views.TryTake(out var state, 2500)) throw new TimeoutException("state event");
            return state;
        }

        static Json Read()
        {
            var reader = new BinaryReader(server);
            int size = reader.ReadInt32();
            Check(size >= 2 && size <= 4194304, "size");
            return (Json)JsonCodec.DeserializeObject(Encoding.UTF8.GetString(reader.ReadBytes(size)));
        }

        static void Write(object value)
        {
            var payload = Encoding.UTF8.GetBytes(JsonCodec.Serialize(value));
            var header = BitConverter.GetBytes(payload.Length);
            server.Write(header, 0, 1);
            server.Write(header, 1, 3);
            server.Write(payload, 0, 5);
            server.Write(payload, 5, payload.Length - 5);
        }

        static object Settings(bool protect = true,bool mixer = true) => new
        {
            auto_codec = false, developer_mode = true, volume_mixer = mixer, mute_output = protect,
            auto_reconnect = true, connect_at_startup = true, hotkeys = new { connect_toggle = "ctrl+alt+b", resync = "alt+f8" },
            dev_overrides = new { idle_suspend_secs = 0 }, locale = "中文"
        };

        static object[] Profiles(bool abr = true) => new object[]
        {
            new { name = "Another", quality = "mq" },
            new { name = "WH-1000XM5", codec = "ldac", quality = "hq", abr, le_audio = false,
                codec_settings = new { sbc = new { flag = true } }, custom = 123.5 }
        };

        static object State(bool protect = true,bool mixer = true) => new
        {
            stream = new { state = "idle", message = new { key = "status.ready" } },
            settings = Settings(protect,mixer), profiles = Profiles(), hotkeys_failed = new string[0]
        };

        static void Handshake()
        {
            server.WaitForConnection();
            var hello = Read();
            Check((string)hello["type"] == "hello" && (int)hello["protocol"] == 1, "hello");
            Write(new { type = "welcome", protocol = 1, server = "bluecaster-core/mock" });
            Write(new { type = "snapshot", rev = 8, state = State() });
            var v = Next();
            Check(v.Online && v.Battery == null && v.Volume == null && v.Message == "status.ready", "snapshot");
            Check(v.AutoConnect && v.AutoReconnect && v.MuteOutput && v.Hotkey == "ctrl+alt+b" && v.Quality == "abr", "settings");
        }

        static Json Request(string method, object result = null, bool fail = false,string code="stream.busy")
        {
            var req = Read();
            Check((string)req["type"] == "request" && (string)req["method"] == method, method);
            object error = fail ? new { code } : null;
            Write(new { type = "response", id = req["id"], result, error });
            return req.TryGetValue("params", out var p) ? (Json)p : null;
        }

        static void Rejected(Task action, string reason)
        {
            try { action.GetAwaiter().GetResult(); }
            catch (InvalidOperationException e) when (e.Message.Contains(reason)) { return; }
            throw new Exception("expected " + reason);
        }

        static void Run()
        {
            using (var other = new Bridge(Name, @"C:\nonexistent-mock\other.exe"))
            using (var pipe = new NamedPipeServerStream(Name))
            {
                other.Failed += Errors.Add;
                other.Start();
                pipe.WaitForConnection();
                Check(Errors.TryTake(out var reason, 2500) && reason.Contains("验证"), "server identity");
                Check(pipe.ReadByte() == -1, "no handshake data for unknown server");
            }
            int exits = 0;
            using (var self = Process.GetCurrentProcess()) bridge = new Bridge(Name, self.MainModule.FileName);
            bridge.Changed += Views.Add;
            bridge.Failed += Errors.Add;
            bridge.Exiting += () => ++exits;
            using (bridge)
            using (server = new NamedPipeServerStream(Name))
            {
                bridge.Start();
                bridge.Start();
                Handshake();
                var follow=JsonCodec.Serialize(new {enabled=true,mode="auto",follow=true});
                var saveTone=bridge.Tone("save",follow);
                var update=Request("aeris.tone",new {config=new {enabled=true,mode="auto",follow=true},profile="bass",scene="music",detection="confirmed"});
                Check((string)update["action"]=="save" && (string)update["data"]==follow,"save follow flag");
                var tone=(Json)JsonCodec.DeserializeObject(saveTone.GetAwaiter().GetResult());
                Check((bool)((Json)tone["config"])["follow"] && (string)tone["profile"]=="bass","follow response");
                Check((string)tone["detection"]=="confirmed","separate scene confirmation");
                var dry=bridge.Tone("listen","{}");
                var pulse=bridge.Tone("pulse");
                var restore=bridge.Tone("release");
                Check((string)Request("aeris.tone",new {preview=true})["action"]=="listen","dry start");
                Check((string)Request("aeris.tone",new {preview=true})["action"]=="pulse","dry extend");
                Check((string)Request("aeris.tone",new {preview=false})["action"]=="release","dry release");
                Check(dry.GetAwaiter().GetResult().Contains("true")&&pulse.GetAwaiter().GetResult().Contains("true")&&
                    restore.GetAwaiter().GetResult().Contains("false"),"dry lease sequence");
                string payload=new string('a',4096000);
                var clip=bridge.Tone("clip","{}|"+payload);
                var release=bridge.Tone("release");
                var received=Request("aeris.tone",new {clip=true,cursor=0});
                Check((string)received["action"]=="clip"&&(string)received["data"]=="{}|"+payload,"full sized clip");
                Check((string)Request("aeris.tone",new {clip=false})["action"]=="release","stop sequence");
                Check(clip.GetAwaiter().GetResult().Contains("true")&&release.GetAwaiter().GetResult().Contains("false"),"clip response");
                Console.WriteLine("8 s pipe round-trip and ordered release passed.");
                Write(new { type = "event", rev = 9, @event = new { kind = "stream", value = new {
                    state = "streaming", volume = 0, battery = 90, profile = "WH-1000XM5",
                    info = new { codec = "LDAC", bits = 24, channels = 2, sample_rate = 48000, bitrate_kbps = 660 }
                } } });
                var first = Next();
                Check(first.Battery == 90 && first.Volume == 0 && first.Codec == "LDAC" && first.Bitrate == 660 &&
                    first.Rate == 48000 && first.Bits == 24 && first.Channels == 2, "stream");
                Write(new { type = "event", rev = 10, @event = new { kind = "profiles", value = new { profiles = Profiles(false) } } });
                Check(Next().Quality == "hq" && first.Quality == "abr", "immutable snapshots");
                Write(new { type = "event", rev = 11, @event = new { kind = "settings", value = Settings(false) } });
                Check(!Next().MuteOutput, "protection");
                Write(new { type = "event", rev = 12, @event = new { kind = "hotkeys_failed", value = new[] { "connect_toggle" } } });
                Check(Next().HotkeyFailed, "hotkey conflict");

                var action = bridge.Command("start");
                Request("state.snapshot", State(false,false));
                Rejected(action, "配置");
                action = bridge.Command("start");
                Request("state.snapshot", State(false));
                Check((string)Request("stream.start")["profile"]=="WH-1000XM5","connect while guard disabled");
                action.GetAwaiter().GetResult();
                action = bridge.Command("hotkey", text: "ctrl+alt+y");
                Request("state.snapshot", State(false));
                var changed=(Json)Request("settings.set")["settings"];
                Check(!(bool)changed["mute_output"] && (string)((Json)changed["hotkeys"])["connect_toggle"]=="ctrl+alt+y","hotkey while guard disabled");
                action.GetAwaiter().GetResult();
                action = bridge.Command("protect", 0);
                Request("state.snapshot", State());
                changed=(Json)Request("settings.set")["settings"];
                Check(!(bool)changed["mute_output"] && (bool)changed["volume_mixer"] && (bool)changed["developer_mode"] &&
                    (bool)changed["auto_reconnect"] && (string)changed["locale"]=="中文","disable only guard");
                action.GetAwaiter().GetResult();
                action=bridge.Command("protect",0);
                Request("state.snapshot",State(false));
                action.GetAwaiter().GetResult();
                action=bridge.Command("protect",2);
                Request("state.snapshot",State());
                Rejected(action,"无效");
                action=bridge.Command("protect",1);
                Request("state.snapshot",State(false));
                Request("settings.set",fail:true,code:"settings.output_mute_failed");
                Rejected(action,"静音失败");
                action = bridge.Command("protect", 1);
                Request("state.snapshot", State(false));
                var settings = (Json)Request("settings.set")["settings"];
                Check((bool)settings["mute_output"] && (string)settings["locale"] == "中文", "repair");
                action.GetAwaiter().GetResult();

                action = bridge.Command("start");
                Request("state.snapshot", State());
                Check((string)Request("stream.start")["profile"] == "WH-1000XM5", "target");
                action.GetAwaiter().GetResult();
                var quality = bridge.Command("quality", text: "sq");
                var automatic = bridge.Command("auto", 0);
                Request("state.snapshot", State(false));
                var save = Request("profile.save");
                var profile = (Json)save["profile"];
                Check((string)save["original_name"] == "WH-1000XM5" && (string)profile["quality"] == "sq" &&
                    !(bool)profile["abr"] && (bool)((Json)((Json)profile["codec_settings"])["sbc"])["flag"], "quality");
                Request("state.snapshot", State());
                settings = (Json)Request("settings.set")["settings"];
                Check(!(bool)settings["auto_reconnect"] && !(bool)settings["connect_at_startup"] &&
                    (int)((Json)settings["dev_overrides"])["idle_suspend_secs"] == 0, "automatic");
                Task.WhenAll(quality, automatic).GetAwaiter().GetResult();

                action = bridge.Command("hotkey", text: "Alt + Ctrl + X");
                Request("state.snapshot", State());
                var keys = (Json)((Json)Request("settings.set")["settings"])["hotkeys"];
                Check((string)keys["connect_toggle"] == "ctrl+alt+x" && (string)keys["resync"] == "alt+f8", "shortcut");
                action.GetAwaiter().GetResult();
                Rejected(bridge.Command("volume", 128), "范围");
                action = bridge.Command("volume", 43);
                Check((int)Request("stream.set_volume")["volume"] == 43, "volume");
                action.GetAwaiter().GetResult();
                action = bridge.Command("stop");
                Request("stream.stop", fail: true);
                Rejected(action, "正在连接");

                Write(new { type = "event", rev = 13, @event = new { kind = "stream", value = new {
                    state = "streaming", slow_link = 330, info = new { codec = "LDAC", bitrate_kbps = 990 }
                } } });
                Check(Next().Bitrate == 330, "slow link bitrate overrides requested rate");

                // A missed revision must not let stale settings survive.
                Write(new { type = "event", rev = 15, @event = new { kind = "settings", value = Settings() } });
                Check(!Next().Online, "revision gap");
                server.Disconnect();
                Handshake();
                action = bridge.Command("stop");
                Read(); // Simulate a hung service.
                Rejected(action, "超时");
                Check(!Next().Online, "timeout");
                server.Disconnect();
                Handshake();
                server.Disconnect();
                Check(!Next().Online && exits == 0, "EOF is not bye");
                Handshake();
                action = bridge.Command("quit");
                Check((string)Read()["method"] == "app.quit", "quit");
                Write(new { type = "event", rev = 8, @event = new { kind = "bye" } });
                action.GetAwaiter().GetResult();
                Check(!Next().Online && Errors.Count == 0 && exits == 1, "shutdown");
            }
        }

        static int Main()
        {
            try
            {
                if (!Task.Run((Action)Run).Wait(22000)) throw new TimeoutException("test timeout");
                Console.WriteLine("Bridge mock IPC checks passed.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.GetBaseException()); return 1; }
        }
    }
}
