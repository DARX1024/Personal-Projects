using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MiniDownload
{
    internal sealed class Preferences
    {
        public string Folder { get; set; }
        public string Client { get; set; }

        public static Preferences Load(string state)
        {
            var path = Path.Combine(state, "settings.json");
            var value = File.Exists(path) ? new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path)) : null;
            value = value ?? new Preferences();
            if (string.IsNullOrWhiteSpace(value.Folder))
                value.Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            return value;
        }

        public void Save(string state)
        {
            var path = Path.Combine(state, "settings.json");
            File.WriteAllText(path + ".tmp", new JavaScriptSerializer().Serialize(this));
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
        }
    }

    internal static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                var state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniDownload");
                Directory.CreateDirectory(state);
                FileStream instance;
                try { instance = File.Open(Path.Combine(state, "instance.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
                catch (IOException ex)
                {
                    if ((ex.HResult & 0xffff) != 32) throw;
                    MessageBox.Show("轻下载已经打开，请切换到现有窗口。", "轻下载");
                    return;
                }
                using (instance)
                using (var engine = new DownloadEngine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DownloadEngine.RelativeBinary), state))
                using (var window = new MainWindow(engine, Preferences.Load(state), state))
                    Application.Run(window);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "轻下载", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }
}
