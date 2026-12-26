using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Aeris
{
    internal static class LocalClip
    {
        internal const string Filter = "本地音频|*.wav;*.flac;*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.aif;*.aiff";
        const string LocalOnly = "请选择本地磁盘上的音频文件，网络文件、链接和播放列表不可用。";
        const string Invalid = "无法读取这段音频，请检查文件格式或换一首。";
        const string Short = "片段不足 1 秒，请提前开始位置或换一首。";
        const int Rate = 48000;
        const int FrameBytes = 2 * sizeof(float);
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        internal static Task<double> Duration(string path, CancellationToken token)
        {
            return Task.Run(() =>
            {
                var info = Encoding.UTF8.GetString(Extract(path, null, token));
                // The first audio stream's duration comes before the container
                // fallback. Some demuxers only know the latter.
                if (info.Contains("codec_type=audio"))
                    foreach (string line in info.Split('\n'))
                        if (line.StartsWith("duration=", StringComparison.Ordinal) &&
                            double.TryParse(line.Substring(9), NumberStyles.Float, Invariant, out double length) &&
                            !double.IsInfinity(length) && length >= 0)
                        {
                            if (length < 1) throw new InvalidOperationException(Short);
                            return length;
                        }
                throw new InvalidOperationException(Invalid);
            }, token);
        }

        internal static Task<float[]> Read(string path, double start, CancellationToken token)
        {
            return Task.Run(() =>
            {
                if (double.IsNaN(start) || double.IsInfinity(start) || start < 0)
                    throw new InvalidOperationException("请选择有效的片段起点。");
                var bytes = Extract(path, start, token);
                if (bytes.Length % FrameBytes != 0) throw new InvalidOperationException(Invalid);
                if (bytes.Length < Rate * FrameBytes) throw new InvalidOperationException(Short);
                var samples = new float[bytes.Length / sizeof(float)];
                Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
                // Reject silence and constant DC per channel. The returned
                // samples stay untouched for the engine's level matching.
                double left = 0, right = 0, squares = 0;
                for (int i = 0; i < samples.Length; i += 2)
                {
                    double l = samples[i], r = samples[i + 1];
                    left += l;
                    right += r;
                    squares += l * l + r * r;
                }
                token.ThrowIfCancellationRequested();
                double energy = squares - (left * left + right * right) / (samples.Length / 2);
                if (double.IsNaN(energy) || double.IsInfinity(energy))
                    throw new InvalidOperationException(Invalid);
                if (energy / samples.Length < 1e-8)
                    throw new InvalidOperationException("片段接近静音，请选择有声音的位置。");
                return samples;
            }, token);
        }

        // Force the demuxer even for a mislabelled file. In particular, never
        // auto-detect a playlist that may reference other files or URLs.
        static string Demuxer(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".wav": return "wav";
                case ".flac": return "flac";
                case ".mp3": return "mp3";
                case ".m4a": return "mov -enable_drefs 0 -use_absolute_path 0";
                case ".aac": return "aac";
                case ".ogg": case ".opus": return "ogg";
                case ".wma": return "asf";
                case ".aif": case ".aiff": return "aiff";
                default: throw new InvalidOperationException(LocalOnly);
            }
        }

        static string LocalPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                    path.IndexOf(':', 2) >= 0 || path.IndexOf('"') >= 0 || path.IndexOf('/') >= 0 ||
                    path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) throw new IOException();
                string full = Path.GetFullPath(path);
                string current = Path.GetPathRoot(full);
                var type = new DriveInfo(current).DriveType;
                if (type != DriveType.Fixed && type != DriveType.Removable &&
                    type != DriveType.CDRom && type != DriveType.Ram) throw new IOException();
                // Check ancestors first, before following a directory link.
                foreach (var part in full.Substring(current.Length).Split('\\'))
                {
                    current = Path.Combine(current, part);
                    var flags = File.GetAttributes(current);
                    if ((flags & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                        throw new IOException();
                }
                if (!File.Exists(full)) throw new IOException();
                return full;
            }
            catch (Exception) { throw new InvalidOperationException(LocalOnly); }
        }

        static void Stop(Process child)
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // Run on a pool thread. Cancellation kills only this child, so a
        // synchronous read waiting on its pipe also returns on .NET 4.8.
        static byte[] Extract(string path, double? start, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string full = LocalPath(path);
            string input = "-hide_banner -v quiet -protocol_whitelist file -f " + Demuxer(full);
            bool decode = start.HasValue;
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                @"tools\ffmpeg\bin", decode ? "ffmpeg.exe" : "ffprobe.exe");
            if (!File.Exists(exe)) throw new InvalidOperationException("未找到 FFmpeg 或 FFprobe，请检查本机工具目录。");
            string args = decode
                ? "-nostdin " + input + " -ss " + start.Value.ToString("0.######", Invariant) +
                    " -i \"" + full + "\" -map 0:a:0 -vn -sn -dn -t 8 -ac 2 -ar 48000 -c:a pcm_f32le -f f32le pipe:1"
                : input + " -i \"" + full + "\" -select_streams a:0 -show_entries stream=codec_type,duration:format=duration -of default=nw=1";
            var info = new ProcessStartInfo(exe, args)
            {
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            info.EnvironmentVariables.Remove("FFREPORT");
            using (var child = new Process { StartInfo = info })
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(12));
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (!child.Start()) throw new IOException();
                    using (limit.Token.Register(() => Stop(child)))
                    {
                        child.BeginErrorReadLine(); // Drain diagnostics without retaining them.
                        var output = child.StandardOutput.BaseStream;
                        var data = new byte[decode ? 8 * Rate * FrameBytes : 4096];
                        int count = 0;
                        while (count < data.Length)
                        {
                            int n = output.Read(data, count, data.Length - count);
                            if (n == 0) break;
                            count += n;
                        }
                        if (count == data.Length && output.ReadByte() != -1) throw new IOException();
                        if (!child.WaitForExit(1500) || child.ExitCode != 0) throw new IOException();
                        limit.Token.ThrowIfCancellationRequested();
                        if (count != data.Length) Array.Resize(ref data, count);
                        return data;
                    }
                }
                catch (Exception)
                {
                    Stop(child);
                    token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException(limit.IsCancellationRequested
                        ? "读取片段超时，请换一个本地音频文件。" : Invalid);
                }
            }
        }
    }
}
