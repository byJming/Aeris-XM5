// Isolated named pipe and disposable settings under .build only. No real
// service, adapter, registry changes or driver installer are involved.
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

        static void CheckFirstRun()
        {
            var root = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            Check(root.Name == ".build" && (root.Attributes & FileAttributes.ReparsePoint) == 0, "isolated build directory");
            string data = Path.Combine(root.FullName, "mock-profile-" + Guid.NewGuid().ToString("N"));
            Check(!Directory.Exists(data), "fresh fixture");
            Directory.CreateDirectory(data);
            string path = Path.Combine(data, "settings.json");
            string marker = Path.Combine(data, "mock-entry.txt");
            void Refuse(string reason)
            {
                try { EngineHost.CheckProfile(data); }
                catch (InvalidOperationException ex) when (ex.Message.Contains(reason)) { return; }
                throw new Exception("invalid profile accepted");
            }
            try
            {
                File.WriteAllText(marker, "placeholder");
                Refuse("缺少设置");
                Check(!File.Exists(path) && File.ReadAllText(marker) == "placeholder", "partial directory preserved");
                File.Delete(marker);
                EngineHost.CheckProfile(data);
                var defaults = (Json)JsonCodec.DeserializeObject(File.ReadAllText(path));
                Check((int)defaults["schema_version"] == 10 && (string)defaults["le_mode"] == "classic", "classic defaults");
                foreach (string key in new[] { "debug_mode", "volume_mixer", "output_mute" })
                    Check((bool)defaults[key], "guard default " + key);
                foreach (string key in new[] { "setup_done", "start_with_windows", "auto_codec", "volume_sync",
                        "auto_reconnect", "connect_at_startup", "check_updates_on_startup" })
                    Check(!(bool)defaults[key], "safe default " + key);
                Check((string)defaults["away_reconnect_mode"] == "off", "no repeated out-of-range pages");
                Check(!defaults.ContainsKey("adapter_id") && Directory.GetFiles(data).Length == 1, "no preselected device");
                defaults["setup_done"] = true;
                defaults["mock_extra"] = "preserved";
                string saved = JsonCodec.Serialize(defaults);
                File.WriteAllText(path, saved);
                EngineHost.CheckProfile(data);
                Check(File.ReadAllText(path) == saved, "existing settings preserved");
                defaults["start_with_windows"] = true;
                File.WriteAllText(path, JsonCodec.Serialize(defaults));
                Refuse("登录启动");
                defaults["start_with_windows"] = false;
                defaults["output_mute"] = false;
                File.WriteAllText(path, JsonCodec.Serialize(defaults));
                EngineHost.CheckProfile(data);
                defaults["output_mute"] = "true";
                File.WriteAllText(path, JsonCodec.Serialize(defaults));
                Refuse("不完整");
                defaults.Remove("output_mute");
                File.WriteAllText(path, JsonCodec.Serialize(defaults));
                Refuse("不完整");
                File.WriteAllText(path, "{broken");
                Refuse("无法读取");
                Check(File.ReadAllText(path) == "{broken", "damaged settings preserved");
            }
            finally
            {
                File.Delete(marker);
                File.Delete(path);
                Directory.Delete(data);
            }
        }

        static void CheckSetup()
        {
            const string radio = "MOCK-RADIO-A", other = "MOCK-RADIO-B";
            const string target = "WH-1000XM5", six = "WH-1000XM6", address = "02:00:00:00:00:11";
            object Classic(string name) => new {
                name, device_name = name, codec = "ldac", quality = "hq", abr = name == target, le_audio = false
            };
            object[] Devices(string driver, bool restart = false) => new object[] {
                new { instance_id = "", driver = "winusb", windows_name = "No ID" },
                new { instance_id = "MOCK-UNSUPPORTED", driver = "other", windows_name = "Unused" },
                new { instance_id = radio, driver, windows_name = "Test radio A", restart_needed = restart },
                new { instance_id = other, driver = "winusb", display_name = "Test radio B", restart_needed = true }
            };
            object Snapshot(string adapter = radio, string state = "idle", bool scanning = false,
                            bool mixer = true, bool done = false, object[] profiles = null, string active = null) => new {
                stream = new { state }, scanning, profiles = profiles ?? Array.Empty<object>(), active_profile = active,
                settings = new { adapter_id = adapter, setup_done = done, developer_mode = true, volume_mixer = mixer,
                    mute_output = true, auto_codec = !done, auto_reconnect = false, connect_at_startup = false,
                    mock_extra = "preserved" }
            };
            Headset ReceiveSnapshot(object value)
            {
                Write(new { type = "snapshot", rev = 8, state = value });
                return Next();
            }
            Bridge.Option Refresh(string driver)
            {
                var read = bridge.Adapters();
                Request("adapter.list", Devices(driver));
                var radios = read.GetAwaiter().GetResult();
                Check(radios.Length == 2 && radios[0].Label.Contains("Test radio A") && !radios[0].Label.Contains(radio) &&
                    radios[1].Label.Contains("Test radio B") && radios[1].Label.Contains("重新插拔"), "adapter filtering");
                return radios[0];
            }

            Check(ReceiveSnapshot(Snapshot()).NeedsPairing, "blank setup needs pairing");
            Check(ReceiveSnapshot(Snapshot(profiles: Profiles())).NeedsPairing, "unfinished pairing");
            Check(ReceiveSnapshot(Snapshot(done:true, profiles:new object[] {
                new { name = target, le_audio = true }, new { name = "Mock headphones", le_audio = false }
            })).NeedsPairing, "classic XM5 required");
            Check(!ReceiveSnapshot(Snapshot(done:true, profiles:Profiles())).NeedsPairing, "paired");
            ReceiveSnapshot(State());

            var initialRead = bridge.Adapters();
            Request("adapter.list", Array.Empty<object>());
            Check(initialRead.GetAwaiter().GetResult().Length == 0, "no adapter");
            var withFirmware = new[] { new { instance_id = radio, driver = "winusb", firmware_present = false,
                firmware_download = true, firmware_files = new[]{"mock_fw.bin","mock_config.bin"} } };
            var firmwareList = bridge.Adapters();
            Request("adapter.list", withFirmware);
            var missing = firmwareList.GetAwaiter().GetResult()[0];
            Check(missing.Firmware == "mock_fw.bin", "firmware must be requested separately");
            var prepare = bridge.PrepareFirmware(missing);
            Request("adapter.list", withFirmware);
            Request("state.snapshot", Snapshot());
            var firmwareParams = Request("adapter.download_firmware",new[] { new { instance_id = radio, firmware_present = true } });
            Check((string)firmwareParams["file"] == "mock_fw.bin", "firmware for selected adapter");
            prepare.GetAwaiter().GetResult();

            var stale = Refresh("bluetooth");
            var selected = Refresh("bluetooth");
            Rejected(bridge.ConfigureDriver(stale, false), "刷新");
            Rejected(bridge.Scan(selected), "刷新");
            var operation = bridge.ConfigureDriver(selected, false);
            Request("adapter.list", Devices("winusb"));
            Rejected(operation, "已改变");
            operation = bridge.ConfigureDriver(selected, false);
            Request("adapter.list", Devices("bluetooth"));
            Request("state.snapshot", Snapshot(state:"streaming"));
            Rejected(operation, "断开");
            operation = bridge.ConfigureDriver(selected, false);
            Request("adapter.list", Devices("bluetooth"));
            Request("state.snapshot", Snapshot());
            var cancelled = Request("adapter.assign_winusb", fail:true, code:"adapter.uac_cancelled");
            Check((string)cancelled["instance_id"] == radio, "driver request target");
            Rejected(operation, "取消");
            Rejected(bridge.ConfigureDriver(selected, false), "刷新");

            void Driver(bool restore, bool restart)
            {
                string from = restore ? "winusb" : "bluetooth";
                var change = bridge.ConfigureDriver(Refresh(from), restore);
                Request("adapter.list", Devices(from));
                Request("state.snapshot", Snapshot(state:"error"));
                var request = Request(restore ? "adapter.restore_driver" : "adapter.assign_winusb",
                    Devices(restore ? "bluetooth" : "winusb", restart));
                Check((string)request["instance_id"] == radio, "only change selected radio");
                if (restart) Rejected(change, "未就绪");
                else change.GetAwaiter().GetResult();
            }
            Driver(false, true);
            Driver(false, false);
            Driver(true, false);

            selected = Refresh("winusb");
            var busy = bridge.Scan(selected);
            Request("adapter.list", Devices("winusb"));
            Request("state.snapshot", Snapshot(scanning:true));
            Rejected(busy, "搜索");
            var scan = bridge.Scan(selected);
            Request("adapter.list", Devices("winusb"));
            Request("state.snapshot", Snapshot(adapter:other));
            var switched = (Json)Request("settings.set")["settings"];
            Check((string)switched["adapter_id"] == radio && !(bool)switched["setup_done"] &&
                (bool)switched["mute_output"] && (string)switched["mock_extra"] == "preserved", "switch only radio");
            var query = Request("device.scan", new object[] {
                new { name = "Mock headphones", address, rssi = -10 },
                new { name = target, address, le_audio = true, rssi = -11 },
                new { name = target, address = "invalid", rssi = -12 },
                new { name = target, address },
                new { name = target, address = "02:00:00:00:00:22", rssi = -82 },
                new { name = "WF-1000XM6", address, rssi = -30 },
                new { name = "WH-1000XM6", address, le_audio = true, rssi = -35 },
                new { name = " wh-1000xm6 ", address, rssi = -41 }
            });
            var found = scan.GetAwaiter().GetResult();
            Check((int)query["seconds"] == 10 && found.Length == 2 && found[0].Id == address &&
                found[0].Model == "WH-1000XM6" && found[1].Model == target && found[0].Label.Contains("00:11") && !found[0].Label.Contains(address), "classic scan filter, sort and mask");

            operation = bridge.Pair(found[0]);
            Request("state.snapshot", Snapshot(adapter:other));
            Rejected(operation, "过期");
            operation = bridge.Pair(found[0]);
            Request("state.snapshot", Snapshot(mixer:false));
            Rejected(operation, "保护");
            void Pair(Bridge.Option device, object before, string original, bool first = false)
            {
                var pairing = bridge.Pair(device);
                Request("state.snapshot", before);
                Request("aeris.profile", Classic(target));
                var save = Request("profile.save");
                var profile = (Json)save["profile"];
                Check((string)save["original_name"] == original && (string)profile["device_address"] == device.Id &&
                    (string)profile["name"] == device.Model && (string)profile["device_name"] == device.Model &&
                    (string)profile["codec"] == "ldac" && (bool)profile["abr"] && !(bool)profile["le_audio"],
                    "save selected classic profile " + original + " -> " + device.Model);
                if (first)
                {
                    var changed = (Json)Request("settings.set")["settings"];
                    Check((bool)changed["setup_done"] && !(bool)changed["auto_codec"] && (bool)changed["auto_reconnect"] &&
                        (bool)changed["connect_at_startup"] && (bool)changed["mute_output"] &&
                        (string)changed["mock_extra"] == "preserved", "commit first setup");
                }
                Check((string)Request("stream.start")["profile"] == device.Model, "connect saved profile");
                pairing.GetAwaiter().GetResult();
                var paired = ReceiveSnapshot(Snapshot(done:true, profiles:new object[] { profile }));
                Check(!paired.NeedsPairing && paired.Model == device.Model, "recognize saved " + device.Model);
            }
            Pair(found[0], Snapshot(), six, first:true);
            operation = bridge.Pair(found[0]);
            Request("state.snapshot", Snapshot(done:true));
            Rejected(operation, "过期");

            void RePair(string model, string active, object[] profiles, string original)
            {
                var before = Snapshot(done:true, profiles:profiles, active:active);
                var search = bridge.Scan(selected);
                Request("adapter.list", Devices("winusb"));
                Request("state.snapshot", before);
                Request("device.scan", new[] { new { name = model, address, rssi = -50 } });
                var device = search.GetAwaiter().GetResult()[0];
                Check(device.Model == model, "scan " + model);
                Pair(device, before, original);
            }
            RePair(target, six, new[] { Classic(six) }, six);
            RePair(six, target, new[] { Classic(target) }, target);
            var both = new[] { Classic(six), Classic(target) };
            RePair(target, six, both, target);

            // A restored Data folder can contain both profiles in either order.
            var live = new {
                stream = new { state = "streaming", profile = target, info = new { codec = "LDAC" } },
                profiles = both, active_profile = six, settings = Settings()
            };
            var playing = ReceiveSnapshot(live);
            Check(playing.Model == target && playing.Quality == "abr" && playing.OrbitStream != 0,
                "stream takes precedence over active profile and list order");
            var quality = bridge.Command("quality", text:"sq");
            Request("state.snapshot", live);
            var update = Request("profile.save");
            var updated = (Json)update["profile"];
            Check((string)update["original_name"] == target && (string)updated["name"] == target && (string)updated["quality"] == "sq",
                "write quality to streaming profile");
            quality.GetAwaiter().GetResult();

            var idle = Snapshot(done:true, profiles:both, active:target);
            var ready = ReceiveSnapshot(idle);
            Check(ready.Model == target && ready.Quality == "abr" && ready.OrbitStream == 0, "idle active profile");
            var start = bridge.Command("start");
            Request("state.snapshot", idle);
            Check((string)Request("stream.start")["profile"] == target, "connect active profile");
            start.GetAwaiter().GetResult();
            Write(new { type = "event", rev = 9, @event = new { kind = "profiles",
                value = new { profiles = both, active_profile = six } } });
            var switchedModel = Next();
            Check(switchedModel.Model == six && switchedModel.Quality == "hq" && switchedModel.OrbitStream == 0,
                "profiles event changes idle selection");
            Write(new { type = "event", rev = 10, @event = new { kind = "stream",
                value = new { state = "streaming", profile = six, info = new { codec = "LDAC" } } } });
            var connected = Next();
            Check(connected.Model == six && connected.OrbitStream != 0 && connected.OrbitStream != playing.OrbitStream,
                "new flyout volume binding after model change");
            var directSwitch = ReceiveSnapshot(live);
            Check(directSwitch.OrbitStream != 0 && directSwitch.OrbitStream != connected.OrbitStream,
                "invalidate the old volume binding even without an idle event");
            Rejected(bridge.FlyoutVolume(connected.OrbitStream, 44), "连接");
            ReceiveSnapshot(State());
            Console.WriteLine("Offline first-run, adapter, driver and pairing checks passed.");
        }

        static void Run()
        {
            CheckFirstRun();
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
                CheckSetup();
                var fly = bridge.FlyoutSettings();
                Check((string)Request("aeris.flyout",new {mode="auto",media=true})["action"]=="get","flyout get");
                Check(fly.Result.Mode=="auto" && fly.Result.Media,"flyout initial");
                fly=bridge.FlyoutSettings("manual",false);
                var opts=Request("aeris.flyout",new {mode="manual",media=false});
                Check((string)opts["action"]=="set" && (string)opts["mode"]=="manual" && !(bool)opts["media"],"flyout set");
                Check(fly.Result.Mode=="manual" && !fly.Result.Media,"flyout saved");
                Rejected(bridge.FlyoutSettings("invalid"),"模式");
                fly=bridge.FlyoutSettings();
                Request("aeris.flyout",new {mode="other",media=true});
                Rejected(fly,"无效");
                fly=bridge.FlyoutSettings("off");
                Request("aeris.flyout",fail:true,code:"flyout.damaged");
                Rejected(fly,"损坏");
                Rejected(bridge.FlyoutVolume(0,32),"连接");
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
                Check(first.OrbitStream!=0,"flyout bound stream");
                var slider=bridge.FlyoutVolume(first.OrbitStream,0);
                Check((int)Request("stream.set_volume")["volume"]==0,"flyout zero");
                slider.GetAwaiter().GetResult();
                Rejected(bridge.FlyoutVolume(first.OrbitStream,128),"范围");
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

                Rejected(bridge.FlyoutVolume(first.OrbitStream,44),"连接");
                // Only this model's current classic stream may accept a slider write.
                long revision = 13;
                long Stream(object value)
                {
                    Write(new { type = "event", rev = ++revision, @event = new { kind = "stream", value } });
                    return Next().OrbitStream;
                }
                const string target = "WH-1000XM5";
                Check(Stream(new { state="streaming", profile=target, info=new { le=true } })==0, "ignore LE stream");
                Check(Stream(new { state="streaming", profile=target, broadcast=true, info=new {} })==0, "ignore broadcast");
                Check(Stream(new { state="streaming", profile="Another", info=new { codec="LDAC" } })==0, "ignore non-target");
                var current = Stream(new { state="streaming", profile=target, info=new { codec="LDAC" } });
                Check(current!=0 && current!=first.OrbitStream, "new volume binding on reconnect");
                Rejected(bridge.FlyoutVolume(first.OrbitStream,44),"连接");
                slider = bridge.FlyoutVolume(current,44);
                Check((int)Request("stream.set_volume")["volume"]==44, "reconnected volume");
                slider.GetAwaiter().GetResult();
                // A missed revision must not let stale settings survive.
                Write(new { type = "event", rev = revision+2, @event = new { kind = "settings", value = Settings() } });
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
