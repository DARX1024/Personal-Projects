using MiniDownload;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal static class WindowSmoke
{
    public static void Run(string binary, string work, string url)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var output = Path.Combine(work, "窗口");
        using (var engine = new DownloadEngine(binary, Path.Combine(work, "window-state"), false))
        using (var window = new MainWindow(engine, new Preferences { Folder = output }, work))
        using (var tick = new Timer { Interval = 100 })
        {
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            var layout = (TableLayoutPanel)window.Controls[0];
            var input = (TextBox)layout.GetControlFromPosition(1, 0);
            var list = (ListView)layout.GetControlFromPosition(0, 4);
            var start = (Button)window.AcceptButton;
            var status = (Label)layout.GetControlFromPosition(0, 6);
            input.Text = url;
            bool started = false, savedImage = false, complete = false;
            var watch = Stopwatch.StartNew();
            tick.Tick += delegate {
                if (!started && start.Enabled) { started = true; start.PerformClick(); }
                if (!savedImage && list.Items.Count != 0)
                {
                    using (var bmp = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(bmp, new Rectangle(Point.Empty, window.Size));
                        bmp.Save(Path.Combine(work, "window.png"));
                    }
                    savedImage = true;
                }
                complete = list.Items.Cast<ListViewItem>().Any(i => i.SubItems[1].Text == "已完成");
                if (complete || watch.Elapsed.TotalSeconds > 30) { tick.Stop(); window.Close(); }
            };
            tick.Start();
            Application.Run(window);
            if (!complete || !File.Exists(Path.Combine(output, "direct.bin")))
                throw new Exception("Window failed to download test file. " + status.Text);
            Console.WriteLine("Windows form / Start button / task display / clean shutdown: OK");
        }
    }
}
