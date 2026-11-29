using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using MiniDownload;

internal static class Transfers
{
    static async Task<DownloadItem> WaitFor(DownloadEngine engine, Func<DownloadItem, bool> predicate, string step)
    {
        var wait = Stopwatch.StartNew();
        string seen = "";
        while (wait.Elapsed.TotalSeconds < 60)
        {
            var list = await engine.ListAsync();
            seen = string.Join(", ", list.Select(i => i.Name + " " + i.status + " " + i.Progress));
            var error = list.FirstOrDefault(i => i.status == "error");
            if (error != null) throw new Exception(step + ": " + error.errorMessage);
            var match = list.FirstOrDefault(predicate);
            if (match != null) return match;
            await Task.Delay(140);
        }
        throw new Exception("Timed out at " + step + ": " + seen);
    }

    static void CheckFile(string expected, string actual)
    {
        using (var hash = SHA256.Create())
        using (var source = File.OpenRead(expected))
        using (var result = File.OpenRead(actual))
            if (!hash.ComputeHash(source).SequenceEqual(hash.ComputeHash(result)))
                throw new Exception("Output mismatch: " + actual);
    }

    static async Task Run(string[] args)
    {
        string binary = args[0], work = args[1], url = args[2], magnet = args[3];
        string state = Path.Combine(work, "state"), output = Path.Combine(work, "直链");
        string gid;
        using (var engine = new DownloadEngine(binary, state, false))
        {
            await engine.StartAsync();
            gid = await engine.AddAsync(url, output);
            await WaitFor(engine, i => i.gid == gid && i.completedLength > 65536 && !i.Terminal, "HTTP progress");
            await engine.PauseAsync(gid, false);
            await WaitFor(engine, i => i.gid == gid && i.status == "paused", "pause");
            await engine.StopAsync();
        }
        using (var engine = new DownloadEngine(binary, state, false))
        {
            await engine.StartAsync();
            await WaitFor(engine, i => i.gid == gid && i.status == "paused", "restore paused task");
            await engine.PauseAsync(gid, true);
            var done = await WaitFor(engine, i => i.gid == gid && i.status == "complete", "HTTP resume");
            CheckFile(Path.Combine(work, "seed", "direct.bin"), Path.Combine(output, "direct.bin"));
            await engine.RemoveAsync(done);
            if ((await engine.ListAsync()).Any(i => i.gid == gid)) throw new Exception("Remove failed");
            Console.WriteLine("HTTP range / pause / restart / resume / file digest / remove: OK");

            await engine.StopAsync();
        }

        string seed = Path.Combine(work, "seed", "fixture.bin");
        foreach (var source in new[] { Path.Combine(work, "fixture.torrent"), magnet })
        {
            bool isMagnet = source == magnet;
            string dir = Path.Combine(work, isMagnet ? "磁力" : "种子");
            using (var engine = new DownloadEngine(binary, state, false))
            {
                await engine.StartAsync();
                await engine.AddAsync(source, dir);
                var partial = await WaitFor(engine, i => i.Name == "fixture.bin" && !i.Terminal
                    && i.completedLength > 0, "BT payload progress");
                gid = partial.gid;
                await engine.PauseAsync(gid, false);
                await WaitFor(engine, i => i.gid == gid && i.status == "paused", "BT pause");
                await engine.StopAsync();
            }
            using (var engine = new DownloadEngine(binary, state, false))
            {
                await engine.StartAsync();
                // Restoring a magnet can assign a new GID when aria2 reloads its cached metadata.
                var restored = await WaitFor(engine, i => i.status == "paused" && i.dir == dir, "BT restore");
                await engine.PauseAsync(restored.gid, true);
                var done = await WaitFor(engine, i => i.status == "complete" && i.Name == "fixture.bin", isMagnet ? "magnet" : "torrent");
                CheckFile(seed, Path.Combine(dir, "fixture.bin"));
                if ((await engine.ListAsync()).Count != 1) throw new Exception("Unexpected metadata row");
                await engine.RemoveAsync(done);
                await engine.StopAsync();
                Console.WriteLine((isMagnet ? "Magnet metadata + payload" : "Torrent payload") + " / restart / file digest: OK");
            }
        }
        string client = Thunder.FindClient();
        if (client != null)
        {
            foreach (var input in new[] { url, magnet, Path.Combine(work, "fixture.torrent") })
            {
                var launch = Thunder.Prepare(client, input);
                if (!File.Exists(launch.FileName) || launch.UseShellExecute) throw new Exception("Invalid handoff");
                if (!launch.Arguments.Contains(input == url ? "thunder://" : input)) throw new Exception("Missing source");
            }
            Console.WriteLine("Installed Thunder handoff for three source types (dry run): OK");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            Run(args).GetAwaiter().GetResult();
            WindowSmoke.Run(args[0], args[1], args[2]);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
