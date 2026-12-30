using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Aeris
{
    public sealed partial class Bridge
    {
        // Only a choice from the latest list/scan can be submitted. Keep IDs
        // inside the bridge and recheck the selected adapter before any UAC.
        internal sealed class Option
        {
            internal readonly string Label, Driver, Id, Radio, Firmware, Model;
            internal readonly bool NeedsRestart;
            internal Option(string label, string driver, string id, string radio = "", string firmware = "", bool needsRestart = false, string model = "")
            { Label = label; Driver = driver; Id = id; Radio = radio; Firmware = firmware; NeedsRestart = needsRestart; Model = model; }
            public override string ToString() => Label;
        }
        Option[] radios = Array.Empty<Option>(), candidates = Array.Empty<Option>();

        async Task<T> Setup<T>(Func<Session,Task<T>> operation)
        {
            if (!await commands.WaitAsync(1000).ConfigureAwait(false))
                throw new InvalidOperationException("上一步仍在进行中，请稍后再试。");
            try
            {
                Session s;
                lock (gate) s = current;
                if (s == null || !s.Ready || stop.IsCancellationRequested)
                    throw new InvalidOperationException(Offline);
                return await operation(s).ConfigureAwait(false);
            }
            catch (IOException) { throw new InvalidOperationException(Offline); }
            catch (ObjectDisposedException) { throw new InvalidOperationException(Offline); }
            finally { commands.Release(); }
        }

        async Task<Json> Idle(Session s)
        {
            var snapshot = Require(await Request(s,"state.snapshot").ConfigureAwait(false),"result");
            string state = Text(Require(snapshot,"stream"),"state");
            if ((state != "idle" && state != "error") || Flag(snapshot,"scanning"))
                throw new InvalidOperationException("请先断开耳机并等待搜索结束。");
            return snapshot;
        }

        static Json[] List(Json reply) =>
            (Get(reply,"result") as object[])?.OfType<Json>().ToArray() ?? throw new InvalidDataException();

        internal Task<Option[]> Adapters() => Setup(async s => {
            candidates = radios = Array.Empty<Option>();
            var devices = List(await Request(s,"adapter.list",null,30000).ConfigureAwait(false));
            return radios = devices.Where(d => Text(d,"instance_id").Length != 0 &&
                (Text(d,"driver") == "winusb" || Text(d,"driver") == "bluetooth"))
                .Select((d,i) => {
                    string name = Text(d,"windows_name");
                    if (name.Length == 0) name = Text(d,"display_name");
                    string driver = Text(d,"driver");
                    string label = (i+1) + "   " + name + "   ·   " + (driver == "winusb" ? "WinUSB" : "Windows 蓝牙");
                    if (Flag(d,"restart_needed")) label += "   ·   请重新插拔";
                    string firmware = RequiredFirmware(d);
                    if (firmware.Length > 0) label += "   ·   缺少固件";
                    return new Option(label,driver,Text(d,"instance_id"),firmware:firmware,needsRestart:Flag(d,"restart_needed"));
                }).ToArray();
        });

        static string RequiredFirmware(Json adapter)
        {
            if (Get(adapter,"firmware_present") is false && Flag(adapter,"firmware_download") &&
                Get(adapter,"firmware_files") is object[] files && files.FirstOrDefault() is string file)
                return file;
            return "";
        }

        internal Task PrepareFirmware(Option adapter) => Setup(async s => {
            await CheckAdapter(s,adapter,"winusb").ConfigureAwait(false);
            await Idle(s).ConfigureAwait(false);
            if (adapter.Firmware.Length == 0) throw new InvalidOperationException("请刷新适配器列表。");
            var list = List(await Request(s,"adapter.download_firmware",new { file = adapter.Firmware },90000).ConfigureAwait(false));
            if (!list.Any(d => Text(d,"instance_id") == adapter.Id && Flag(d,"firmware_present")))
                throw new InvalidOperationException("固件尚未就绪，请刷新列表后重试。");
            return true;
        });

        async Task CheckAdapter(Session s, Option option, string expected)
        {
            if (!radios.Contains(option) || option.Driver != expected || option.NeedsRestart)
                throw new InvalidOperationException("请刷新后重新选择适配器。");
            var list = List(await Request(s,"adapter.list",null,30000).ConfigureAwait(false));
            if (!list.Any(d => Text(d,"instance_id") == option.Id && Text(d,"driver") == expected &&
                !Flag(d,"restart_needed") && (option.Firmware.Length == 0 || option.Firmware == RequiredFirmware(d))))
                throw new InvalidOperationException("适配器状态已改变，请刷新列表。");
        }

        internal Task ConfigureDriver(Option adapter, bool restore) => Setup(async s => {
            await CheckAdapter(s,adapter,restore ? "winusb" : "bluetooth").ConfigureAwait(false);
            await Idle(s).ConfigureAwait(false);
            candidates = radios = Array.Empty<Option>();
            string method = restore ? "adapter.restore_driver" : "adapter.assign_winusb";
            var list = List(await Request(s,method,new { instance_id = adapter.Id },180000).ConfigureAwait(false));
            if (!list.Any(d => Text(d,"instance_id") == adapter.Id && !Flag(d,"restart_needed") &&
                Text(d,"driver") == (restore ? "bluetooth" : "winusb")))
                throw new InvalidOperationException("驱动尚未就绪。请刷新列表，必要时重新插拔适配器或重启电脑。");
            return true;
        });

        internal Task<Option[]> Scan(Option adapter) => Setup(async s => {
            candidates = Array.Empty<Option>();
            await CheckAdapter(s,adapter,"winusb").ConfigureAwait(false);
            var snapshot = await Idle(s).ConfigureAwait(false);
            var settings = Require(snapshot,"settings");
            if (Text(settings,"adapter_id") != adapter.Id)
            {
                settings["adapter_id"] = adapter.Id;
                await Request(s,"settings.set",new { settings },30000).ConfigureAwait(false);
            }
            var list = List(await Request(s,"device.scan",new { seconds = 10 },60000).ConfigureAwait(false));
            return candidates = list.Where(d => !Flag(d,"le_audio") && Number(d,"rssi").HasValue &&
                Supported(Text(d,"name").Trim().ToUpperInvariant()) &&
                Regex.IsMatch(Text(d,"address"),@"\A(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}\z"))
                .OrderByDescending(d => Number(d,"rssi"))
                .Select(d => {
                    string model = Text(d,"name").Trim().ToUpperInvariant();
                    return new Option(model + "   ·   尾号 " + Text(d,"address").Substring(12) +
                        "   ·   " + Number(d,"rssi") + " dBm","",Text(d,"address"),adapter.Id,model:model);
                }).ToArray();
        });

        internal Task Pair(Option device) => Setup(async s => {
            var snapshot = await Idle(s).ConfigureAwait(false);
            var settings = Require(snapshot,"settings");
            if (!candidates.Contains(device) || Text(settings,"adapter_id") != device.Radio)
                throw new InvalidOperationException("列表已过期，请重新搜索耳机。");
            if (!CanProtect(settings)) throw new InvalidOperationException(GuardUnavailable);
            var profile = Require(await Request(s,"aeris.profile").ConfigureAwait(false),"result");
            profile["name"] = profile["device_name"] = device.Model;
            profile["device_address"] = device.Id;
            var previous = FindProfile(snapshot, device.Model);
            await Request(s,"profile.save",new { profile, original_name = previous == null ? device.Model : Text(previous,"name") }).ConfigureAwait(false);
            if (!Flag(settings,"setup_done") || Flag(settings,"auto_codec"))
            {
                if (!Flag(settings,"setup_done"))
                    settings["connect_at_startup"] = settings["auto_reconnect"] = true;
                settings["setup_done"] = true;
                settings["auto_codec"] = false;
                await Request(s,"settings.set",new { settings },30000).ConfigureAwait(false);
            }
            await Request(s,"stream.start",new { profile = device.Model },15000).ConfigureAwait(false);
            candidates = Array.Empty<Option>();
            return true;
        });
    }
}
