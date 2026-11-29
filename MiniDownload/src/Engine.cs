using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MiniDownload
{
    internal sealed class DownloadEngine : IDisposable
    {
        internal const string RelativeBinary = @"aria2-1.37.0-win-64bit-build1\aria2c.exe";
        readonly string binary, stateDirectory;
        readonly bool enableDht;
        readonly string secret = Guid.NewGuid().ToString("N");
        readonly HttpClient http = new HttpClient(new HttpClientHandler { UseProxy = false });
        Process process;

        public DownloadEngine(string binary, string stateDirectory, bool enableDht = true)
        {
            this.binary = binary;
            this.stateDirectory = stateDirectory;
            this.enableDht = enableDht;
            http.Timeout = TimeSpan.FromSeconds(8);
        }

        public async Task StartAsync()
        {
            Directory.CreateDirectory(stateDirectory);
            var queue = Path.Combine(stateDirectory, "queue.txt");
            using (File.Open(queue, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read)) { }
            var listener = new TcpListener(IPAddress.Loopback, 0);
            int port;
            try { listener.Start(); port = ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
            http.BaseAddress = new Uri("http://127.0.0.1:" + port + "/jsonrpc");
            var args = "--no-conf --enable-rpc --rpc-listen-all=false --rpc-listen-port=" + port
                + " --rpc-secret=" + secret + " --rpc-max-request-size=32M --stop-with-process="
                + Process.GetCurrentProcess().Id
                + " --input-file=queue.txt --save-session=queue.txt --save-session-interval=5"
                + " --auto-save-interval=5 --dht-file-path=dht.dat --dht-file-path6=dht6.dat"
                + " --bt-save-metadata=true --bt-load-saved-metadata=true --seed-time=0"
                + " --follow-torrent=false --follow-metalink=false --allow-overwrite=false"
                + " --file-allocation=none --max-download-result=1000"
                + (enableDht ? " --dht-entry-point=dht.transmissionbt.com:6881" : " --enable-dht=false");
            process = Process.Start(new ProcessStartInfo(binary, args) {
                WorkingDirectory = stateDirectory, UseShellExecute = false, CreateNoWindow = true
            });
            var wait = Stopwatch.StartNew();
            while (!process.HasExited)
            {
                try { await Call<object>("getVersion").ConfigureAwait(false); return; }
                catch (HttpRequestException) { }
                if (wait.Elapsed > TimeSpan.FromSeconds(10)) break;
                await Task.Delay(120).ConfigureAwait(false);
            }
            throw new IOException("下载引擎未能启动，请检查引擎文件和任务目录，然后重新打开程序。");
        }

        sealed class Reply<T>
        {
            public T result { get; set; }
            public RpcError error { get; set; }
        }
        sealed class RpcError { public string message { get; set; } }

        async Task<T> Call<T>(string method, params object[] args)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
            var payload = new { jsonrpc = "2.0", id = "mini", method = "aria2." + method,
                @params = new object[] { "token:" + secret }.Concat(args).ToArray() };
            using (var body = new StringContent(json.Serialize(payload), Encoding.UTF8, "application/json"))
            using (var response = await http.PostAsync("", body).ConfigureAwait(false))
            {
                var value = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var reply = json.Deserialize<Reply<T>>(value);
                if (reply != null && reply.error != null) throw new IOException(reply.error.message);
                response.EnsureSuccessStatusCode();
                if (reply == null) throw new IOException("下载引擎返回了空响应。");
                return reply.result;
            }
        }

        public async Task<string> AddAsync(string input, string directory)
        {
            input = DownloadSource.Validate(input, true);
            Directory.CreateDirectory(directory);
            var options = new Dictionary<string, string> { { "dir", Path.GetFullPath(directory) } };
            string gid;
            if (DownloadSource.IsTorrentFile(input))
            {
                if (new FileInfo(input).Length > 20 * 1024 * 1024)
                    throw new IOException("种子文件超过 20 MiB，可以用迅雷打开。");
                var content = await Task.Run(() => Convert.ToBase64String(File.ReadAllBytes(input))).ConfigureAwait(false);
                gid = await Call<string>("addTorrent", content, new string[0], options).ConfigureAwait(false);
            }
            else gid = await Call<string>("addUri", new[] { input }, options).ConfigureAwait(false);
            await SaveAsync().ConfigureAwait(false);
            return gid;
        }

        static readonly string[] Fields = { "gid", "status", "dir", "files", "bittorrent",
            "totalLength", "completedLength", "downloadSpeed", "infoHash", "followedBy", "errorMessage" };

        public async Task<List<DownloadItem>> ListAsync()
        {
            var items = new List<DownloadItem>();
            items.AddRange(await Call<DownloadItem[]>("tellActive", (object)Fields).ConfigureAwait(false));
            foreach (var method in new[] { "tellWaiting", "tellStopped" })
            {
                int offset = 0;
                DownloadItem[] batch;
                do {
                    batch = await Call<DownloadItem[]>(method, offset, 100, Fields).ConfigureAwait(false);
                    items.AddRange(batch);
                    offset += batch.Length;
                } while (batch.Length == 100);
            }
            return items.Where(i => i.status != "removed" && (i.followedBy == null || i.followedBy.Length == 0))
                .GroupBy(i => i.gid).Select(g => g.Last()).ToList();
        }

        public async Task PauseAsync(string gid, bool resume)
        {
            await Call<string>(resume ? "unpause" : "pause", gid).ConfigureAwait(false);
            await SaveAsync().ConfigureAwait(false);
        }

        public async Task RemoveAsync(DownloadItem item)
        {
            await Call<string>(item.Terminal ? "removeDownloadResult" : "remove", item.gid).ConfigureAwait(false);
            await SaveAsync().ConfigureAwait(false);
        }

        Task<string> SaveAsync() { return Call<string>("saveSession"); }

        public async Task StopAsync()
        {
            if (process == null || process.HasExited) return;
            await Call<string>("shutdown").ConfigureAwait(false);
            if (!await Task.Run(() => process.WaitForExit(15000)).ConfigureAwait(false))
                throw new IOException("下载引擎仍在保存任务，请稍后再关闭。");
        }

        public void Dispose()
        {
            http.Dispose();
            if (process != null) process.Dispose();
        }
    }
}
