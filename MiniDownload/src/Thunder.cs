using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniDownload
{
    internal static class Thunder
    {
        static string RegistryText(string key, string name = null)
        {
            return Registry.GetValue(key, name, null) as string;
        }

        static string Executable(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var match = Regex.Match(Environment.ExpandEnvironmentVariables(command.Trim()),
                @"^(?:""([^""]+\.exe)""|(.+?\.exe)(?:\s|$))", RegexOptions.IgnoreCase);
            return match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        }

        public static bool IsClient(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path)
                && string.Equals(Path.GetFileName(path), "Thunder.exe", StringComparison.OrdinalIgnoreCase);
        }

        public static string FindClient()
        {
            foreach (var hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
            {
                var path = Executable(RegistryText(hive + @"\Software\Microsoft\Windows\CurrentVersion\App Paths\Thunder.exe"));
                if (IsClient(path)) return path;
            }
            var torrentChoice = RegistryText(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.torrent\UserChoice", "ProgId");
            foreach (var type in new[] { "thunder", torrentChoice, RegistryText(@"HKEY_CLASSES_ROOT\.torrent"), "magnet" })
            {
                if (string.IsNullOrEmpty(type)) continue;
                var path = Executable(RegistryText(@"HKEY_CLASSES_ROOT\" + type + @"\shell\open\command"));
                if (IsClient(path)) return path;
            }
            return null;
        }

        public static ProcessStartInfo Prepare(string client, string input)
        {
            input = DownloadSource.Validate(input, false);
            if (!IsClient(client)) throw new FileNotFoundException("请选择已安装的 Thunder.exe。");
            if (input.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                input = "thunder://" + Convert.ToBase64String(Encoding.UTF8.GetBytes("AA" + input + "ZZ"));
            // Sources cannot contain quotes. A magnet may end in a literal backslash.
            string argument = "\"" + Regex.Replace(input, @"\\+$", m => m.Value + m.Value) + "\"";
            var boxed = Regex.Match(client, @"\\(?<box>[\w-]+)\\drive\\(?<drive>[A-Z])\\(?<file>.+)$", RegexOptions.IgnoreCase);
            if (boxed.Success)
            {
                var service = Executable(RegistryText(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SbieSvc", "ImagePath"));
                if (string.IsNullOrEmpty(service)) throw new IOException("请先启动安装此迅雷的 Sandboxie 沙箱。");
                var launcher = Path.Combine(Path.GetDirectoryName(service), "Start.exe");
                if (!File.Exists(launcher)) throw new FileNotFoundException("找不到 Sandboxie 的 Start.exe。");
                var virtualPath = boxed.Groups["drive"].Value + @":\" + boxed.Groups["file"].Value;
                return new ProcessStartInfo(launcher, "/box:" + boxed.Groups["box"].Value + " \"" + virtualPath + "\" " + argument)
                    { UseShellExecute = false };
            }
            return new ProcessStartInfo(client, argument) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(client) };
        }
    }
}
