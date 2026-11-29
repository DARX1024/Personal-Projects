using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MiniDownload
{
    internal static class DownloadSource
    {
        public static bool IsTorrentFile(string value)
        {
            return Path.IsPathRooted(value) && value.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase);
        }

        public static string Validate(string value, bool local)
        {
            value = (value ?? "").Trim().Trim('"');
            if (value.Length == 0 || value.Contains('"') || value.Any(char.IsControl))
                throw new ArgumentException("请粘贴一个完整的链接，或选择种子文件。");
            if (IsTorrentFile(value))
            {
                if (!File.Exists(value)) throw new FileNotFoundException("找不到种子文件，请重新选择。");
                return Path.GetFullPath(value);
            }
            if (value.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
            {
                string query = Uri.UnescapeDataString(value.Substring(8));
                if (Regex.IsMatch(query, @"(^|&)xt=urn:btih:([0-9a-f]{40}|[a-z2-7]{32})(&|$)", RegexOptions.IgnoreCase))
                    return value;
                if (Regex.IsMatch(query, @"(^|&)xt=urn:btmh:1220[0-9a-f]{64}(&|$)", RegexOptions.IgnoreCase))
                {
                    if (!local) return value;
                    throw new ArgumentException("本地引擎支持 BT v1 和混合种子。这个磁力链接仅含 v2 哈希，可以尝试用迅雷打开。");
                }
                throw new ArgumentException("磁力链接缺少有效的 BT 信息哈希，请重新复制完整链接。");
            }
            Uri uri;
            if (Uri.TryCreate(value, UriKind.Absolute, out uri) && !string.IsNullOrEmpty(uri.Host)
                && (uri.Scheme == "http" || uri.Scheme == "https")) return value;
            throw new ArgumentException("支持磁力链接、.torrent 文件和 HTTP/HTTPS 链接。");
        }
    }

    internal sealed class DownloadItem
    {
        public string gid { get; set; }
        public string status { get; set; }
        public string dir { get; set; }
        public long totalLength { get; set; }
        public long completedLength { get; set; }
        public long downloadSpeed { get; set; }
        public string errorMessage { get; set; }
        public string infoHash { get; set; }
        public string[] followedBy { get; set; }
        public TorrentDetails bittorrent { get; set; }
        public DownloadFile[] files { get; set; }
        public sealed class DownloadFile { public string path { get; set; } public FileUri[] uris { get; set; } }
        public sealed class FileUri { public string uri { get; set; } }
        public sealed class TorrentDetails { public TorrentInfo info { get; set; } }
        public sealed class TorrentInfo { public string name { get; set; } }
        public bool Terminal { get { return status == "complete" || status == "error"; } }

        public string Name
        {
            get
            {
                if (bittorrent != null && bittorrent.info != null && !string.IsNullOrEmpty(bittorrent.info.name))
                    return bittorrent.info.name;
                var file = files == null ? null : files.FirstOrDefault();
                if (file != null && !string.IsNullOrEmpty(file.path))
                    return Path.GetFileName(file.path).Replace("[METADATA]", "").Trim();
                var source = file == null || file.uris == null ? null : file.uris.FirstOrDefault();
                Uri link;
                if (source != null && Uri.TryCreate(source.uri, UriKind.Absolute, out link) && link.IsAbsoluteUri)
                {
                    if (link.Scheme == "magnet") return infoHash ?? "磁力链接";
                    var name = Path.GetFileName(link.AbsolutePath);
                    return name.Length == 0 ? link.Host : Uri.UnescapeDataString(name);
                }
                return infoHash ?? gid;
            }
        }

        public string StatusText
        {
            get
            {
                switch (status)
                {
                    case "complete": return "已完成";
                    case "paused": return "已暂停";
                    case "waiting": return "排队中";
                    case "error": return "下载失败";
                    case "active":
                        return files != null && files.Any(f => (f.path ?? "").Contains("[METADATA]"))
                            ? "获取种子信息" : "下载中";
                    default: return status;
                }
            }
        }

        public static string Bytes(long size)
        {
            double n = size;
            string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
            int index = 0;
            while (n >= 1024 && index < units.Length - 1) { n /= 1024; index++; }
            return n.ToString(index == 0 ? "0" : "0.#") + " " + units[index];
        }
        public string Progress
        {
            get
            {
                if (status == "complete") return "100%";
                return totalLength == 0 ? Bytes(completedLength) : ((double)completedLength / totalLength).ToString("0.#%");
            }
        }
    }
}
