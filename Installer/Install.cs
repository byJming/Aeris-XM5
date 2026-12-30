using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Aeris.Setup
{
    // Only the files in the embedded index participate. Data is owned by
    // the player and never enumerated, moved or written by setup.
    sealed class Install
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Aeris.XM5";
        const string Uninstaller = "Uninstall.exe";
        readonly RegistryKey user;
        readonly string menuLink, temp;
        internal readonly string Root, DesktopLink;
        string Player => Path.Combine(Root, "App", "bluecaster.exe");
        string Command => "\"" + Path.Combine(Root, Uninstaller) + "\"";
        internal bool Installed => ReadRegistration() != null;

#if SETUP_QA
        internal bool FailRegistration;
        internal Install(string sandbox, RegistryKey privateHive)
        {
            user = privateHive;
            Root = Path.Combine(sandbox, "Programs", "Aeris XM5");
            temp = Path.Combine(sandbox, "Temp");
            menuLink = Path.Combine(sandbox, "Menu", "Aeris XM5.lnk");
            DesktopLink = Path.Combine(sandbox, "Desktop", "Aeris XM5.lnk");
        }
#else
        internal Install()
        {
            user = Registry.CurrentUser;
            string Folder(Environment.SpecialFolder folder)
            {
                var path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
                if (string.IsNullOrEmpty(path)) throw new IOException("当前用户的系统目录不可用。");
                return path;
            }
            var local = Folder(Environment.SpecialFolder.LocalApplicationData);
            Root = Path.Combine(local, "Programs", "Aeris XM5");
            temp = Path.Combine(local, "Temp");
            menuLink = Path.Combine(Folder(Environment.SpecialFolder.Programs), "Aeris XM5.lnk");
            DesktopLink = Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), "Aeris XM5.lnk");
        }
#endif

        bool AutoStart
        {
            get
            {
                using (var key = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    return string.Equals(key?.GetValue("AerisXM5Preview") as string,
                        "\"" + Player + "\" --background", StringComparison.OrdinalIgnoreCase);
            }
        }

        string[] ReadRegistration()
        {
            using (var key = user.OpenSubKey(Key))
            {
                if (key == null) return null;
                if (!string.Equals(key.GetValue("UninstallString") as string, Command, StringComparison.OrdinalIgnoreCase) ||
                    !(key.GetValue("AerisFiles") is string[] files))
                    throw new InvalidOperationException("安装记录与当前目录不匹配，请保留原目录和 Data。");
                if (Version.TryParse(key.GetValue("DisplayVersion") as string, out var previous) &&
                    previous > Version.Parse(Program.Release))
                    throw new InvalidOperationException("已安装更高版本的 Aeris。");
                return files;
            }
        }

        void Register(string[] previous, string[] files)
        {
            var current = ReadRegistration();
            if (previous == null ? current != null : current == null || !current.SequenceEqual(previous))
                throw new IOException("安装记录已变更，请重新打开安装程序。");
            if (files == null)
            {
#if SETUP_QA
                if (FailRegistration) throw new IOException("模拟注册失败");
#endif
                user.DeleteSubKey(Key);
                return;
            }
            using var key = user.CreateSubKey(Key);
            var version = key.GetValue("DisplayVersion") as string;
            try
            {
                if (previous == null)
                {
                    key.SetValue("DisplayName", "Aeris XM5");
                    key.SetValue("DisplayIcon", "\"" + Player + "\",0");
                    key.SetValue("InstallLocation", Root);
                    key.SetValue("UninstallString", Command);
                    key.SetValue("NoModify", 1);
                    key.SetValue("NoRepair", 1);
                }
                key.SetValue("DisplayVersion", Program.Release);
                key.SetValue("AerisFiles", files);
#if SETUP_QA
                if (FailRegistration) throw new IOException("模拟注册失败");
#endif
            }
            catch
            {
                if (previous == null)
                {
                    key.Dispose();
                    user.DeleteSubKey(Key, false);
                }
                else
                {
                    if (version != null) key.SetValue("DisplayVersion", version);
                    key.SetValue("AerisFiles", previous);
                }
                throw;
            }
        }

        static string Hash(string path)
        {
            using (var file = File.OpenRead(path))
            using (var algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(file)).Replace("-", "");
        }

        static Dictionary<string,string> Index(IEnumerable<string> lines)
        {
            var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines) files.Add(line.Substring(65), line.Substring(0,64));
            return files;
        }

        static Dictionary<string,string> Payload()
        {
            using (var reader = new StreamReader(Program.Resource("Files")))
                return Index(reader.ReadToEnd().Split(new[] {'\n','\r'}, StringSplitOptions.RemoveEmptyEntries));
        }

        static void Stage(string folder, Dictionary<string,string> files)
        {
            using (var archive = new ZipArchive(Program.Resource("Archive"), ZipArchiveMode.Read))
            {
                foreach (var file in files)
                {
                    string path = Path.Combine(folder, file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var source = archive.GetEntry("Aeris/" + file.Key).Open())
                    using (var dest = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        source.CopyTo(dest);
                    if (Hash(path) != file.Value) throw new InvalidDataException("安装包校验失败，请重新下载。");
                }
            }
            string helper = Path.Combine(folder, Uninstaller);
            using (var source = Program.Resource("Uninstall"))
            using (var dest = new FileStream(helper, FileMode.CreateNew, FileAccess.Write))
                source.CopyTo(dest);
            files.Add(Uninstaller, Hash(helper));
        }

        static void RejectRedirect(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("安装路径中存在链接，请先核对原位置。");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        void CheckPlayer()
        {
            foreach (var name in new[] {"bluecaster", "bluecaster-core", "bluecaster-driver"})
            foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                string path;
                try { path = process.MainModule.FileName; }
                catch (InvalidOperationException) { continue; }
                catch (System.ComponentModel.Win32Exception) { throw new IOException("无法确认蓝牙服务状态，请先从托盘退出 Aeris。"); }
                if (string.Equals(Path.Combine(Root, "App", name + ".exe"), path, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请先暂停播放，从托盘退出 Aeris，再重试。");
            }
        }

        // Keep foreign shortcuts intact, including a same-name link from
        // another installation. Save through a new file, never overwrite.
        void Link(string path, bool wanted, Changes changes)
        {
            RejectRedirect(path);
            bool exists = File.Exists(path);
            if (!wanted && !exists) return;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            if (exists)
            {
                dynamic link = shell.CreateShortcut(path);
                bool ours = string.Equals(link.TargetPath, Player, StringComparison.OrdinalIgnoreCase) &&
                            string.IsNullOrEmpty(link.Arguments);
                if (wanted && !ours) throw new IOException("同名快捷方式已存在，请先将原快捷方式改名。\n" + path);
                if (!wanted && ours) changes.Retire(path);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string scratch = changes.Sibling(path, ".lnk");
                dynamic link = shell.CreateShortcut(scratch);
                link.TargetPath = Player;
                link.WorkingDirectory = Path.GetDirectoryName(Player);
                link.Description = "Aeris · WH-1000XM5 / XM6";
                link.Save();
                changes.Move(scratch, path);
            }
        }

        internal void Apply(bool remove, bool desktop)
        {
            var previous = ReadRegistration();
            if (remove)
            {
                if (previous == null) throw new InvalidOperationException("找不到当前安装记录。");
                if (AutoStart) throw new InvalidOperationException("请先在 Aeris 设置中关闭开机自启，再从托盘退出。");
#if !SETUP_QA
                if (!string.Equals(System.Reflection.Assembly.GetExecutingAssembly().Location,
                    Path.Combine(Root, Uninstaller), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请从 Windows 已安装的应用中卸载 Aeris。");
#endif
            }
            CheckPlayer();
            var files = Payload();
            var old = Index(previous ?? Array.Empty<string>());
            var parent = Path.GetDirectoryName(Root);
            RejectRedirect(parent);
            RejectRedirect(Root);
            RejectRedirect(Path.Combine(Root, "Data"));
            var directories = new HashSet<string>();
            var replace = new List<string>();
            foreach (var name in files.Keys.Concat(new[] {Uninstaller}))
            {
                string path = Path.GetFullPath(Path.Combine(Root, name));
                if (!path.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("安装包目录无效。");
                for (var dir = Path.GetDirectoryName(path); dir != Root; dir = Path.GetDirectoryName(dir))
                    if (directories.Add(dir)) RejectRedirect(dir);
                RejectRedirect(path);
                if (!File.Exists(path)) continue;
                if (!old.TryGetValue(name, out var hash) || Hash(path) != hash)
                {
                    if (remove && name != Uninstaller) continue; // Preserve local edits.
                    throw new IOException("文件已更改或不属于此安装，请先另存并移出目录。\n" + path);
                }
                replace.Add(path);
            }

            // Stage the entire release and validate it before moving one
            // existing file. User documents never enter the staging folder.
            string staged = Path.Combine(parent, ".Aeris-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var changes = new Changes();
                if (!remove) Stage(staged, files);
                CheckPlayer();
                foreach (var path in replace)
                {
                    if (remove && path == Path.Combine(Root, Uninstaller))
                    {
                        // A running image can be renamed but not deleted. Put
                        // only this small helper in the user's Temp directory.
                        Directory.CreateDirectory(temp);
                        changes.Move(path, changes.Sibling(Path.Combine(temp, "Aeris"), ".tmp"));
                    }
                    else changes.Retire(path);
                }
                if (!remove)
                {
                    foreach (var name in files.Keys)
                    {
                        string target = Path.Combine(Root, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        changes.Move(Path.Combine(staged, name), target);
                    }
                }
                Link(menuLink, !remove, changes);
                Link(DesktopLink, !remove && desktop, changes);
                Register(previous, remove ? null : files.Select(pair => pair.Value + " " + pair.Key).ToArray());
                changes.Commit();
            }
            finally
            {
                if (!remove && Directory.Exists(staged))
                {
                    try { Directory.Delete(staged, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            if (remove)
            {
                foreach (var dir in directories.OrderByDescending(d => d.Length).Concat(new[] {Root}))
                    try { Directory.Delete(dir, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // Renames stay on the original volume, even for a redirected desktop.
        sealed class Changes : IDisposable
        {
            readonly Stack<Action> undo = new Stack<Action>();
            readonly List<string> scratch = new List<string>();
            internal string Sibling(string path, string suffix)
            {
                string name = path + "." + Guid.NewGuid().ToString("N") + suffix;
                scratch.Add(name);
                return name;
            }
            internal void Move(string from, string to)
            {
                File.Move(from, to);
                undo.Push(() => File.Move(to, from));
            }
            internal void Retire(string path) => Move(path, Sibling(path, ".tmp"));
            internal void Commit() => undo.Clear();
            public void Dispose()
            {
                Exception failure = null;
                while (undo.Count != 0)
                    try { undo.Pop()(); } catch (Exception e) { failure = failure ?? e; }
                if (failure != null) throw new IOException("部分文件未能恢复，请保留临时备份。\n" + failure.Message);
                foreach (string path in scratch)
                    try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
