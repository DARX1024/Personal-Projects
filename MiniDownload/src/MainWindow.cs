using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MiniDownload
{
    internal sealed class MainWindow : Form
    {
        readonly DownloadEngine engine;
        readonly Preferences preferences;
        readonly string state;
        readonly TextBox source = new TextBox(), folder = new TextBox { ReadOnly = true };
        readonly ListView list = new ListView { View = View.Details, FullRowSelect = true,
            HideSelection = false, MultiSelect = false, ShowItemToolTips = true, BorderStyle = BorderStyle.FixedSingle };
        readonly Label message = new Label { AutoEllipsis = true };
        readonly Button start = ButtonFor("开始下载"), thunder = ButtonFor("用迅雷打开"), toggle = ButtonFor("暂停"),
            remove = ButtonFor("移出列表"), open = ButtonFor("打开目录");
        readonly SemaphoreSlim gate = new SemaphoreSlim(1);
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        bool ready, busy, closing, stopped;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, string lParam);

        static Button ButtonFor(string text)
        {
            return new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 3, 10, 3), UseVisualStyleBackColor = true };
        }

        public MainWindow(DownloadEngine engine, Preferences preferences, string state)
        {
            this.engine = engine;
            this.preferences = preferences;
            this.state = state;
            Text = "轻下载";
            Font = new Font("Microsoft YaHei UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(760, 465);
            MinimumSize = new Size(620, 400);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = SystemColors.Window;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 3, RowCount = 7 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < layout.RowCount; i++)
                layout.RowStyles.Add(new RowStyle(i == 4 ? SizeType.Percent : SizeType.AutoSize, i == 4 ? 100 : 0));
            Controls.Add(layout);
            var pick = ButtonFor("选种子…");
            var browse = ButtonFor("更改…");
            AddField(layout, 0, "下载来源", source, pick);
            AddField(layout, 1, "保存到", folder, browse);
            folder.Text = preferences.Folder;
            start.BackColor = Color.FromArgb(28, 90, 168);
            start.ForeColor = Color.White;
            start.FlatStyle = FlatStyle.Flat;
            start.FlatAppearance.BorderSize = 0;
            start.UseVisualStyleBackColor = false;
            var actions = ButtonRow(start, thunder);
            layout.Controls.Add(actions, 1, 2);
            layout.SetColumnSpan(actions, 2);
            var heading = new Label { Text = "下载任务", AutoSize = true, Margin = new Padding(3, 14, 3, 6) };
            layout.Controls.Add(heading, 0, 3);
            layout.SetColumnSpan(heading, 3);
            list.Dock = DockStyle.Fill;
            foreach (string title in new[] { "名称", "状态", "进度", "速度" }) list.Columns.Add(title);
            layout.Controls.Add(list, 0, 4);
            layout.SetColumnSpan(list, 3);
            var controls = ButtonRow(toggle, open, remove);
            layout.Controls.Add(controls, 0, 5);
            layout.SetColumnSpan(controls, 3);
            message.Height = 24;
            message.Dock = DockStyle.Top;
            message.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(message, 0, 6);
            layout.SetColumnSpan(message, 3);

            AcceptButton = start;
            pick.Click += delegate {
                using (var dialog = new OpenFileDialog { Filter = "种子文件 (*.torrent)|*.torrent", Title = "选择种子文件" })
                    if (dialog.ShowDialog(this) == DialogResult.OK) source.Text = dialog.FileName;
            };
            browse.Click += async delegate { await ActAsync(() => {
                using (var dialog = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "选择本地下载的保存目录" })
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        folder.Text = preferences.Folder = dialog.SelectedPath;
                        preferences.Save(state);
                    }
                return Task.FromResult(0);
            }); };
            start.Click += async delegate { await ActAsync(async () => {
                string input = source.Text;
                await engine.AddAsync(input, folder.Text);
                if (source.Text == input) source.Clear();
                SetMessage("已加入本地下载队列。");
                await RefreshListAsync();
            }); };
            thunder.Click += async delegate { await ActAsync(() => {
                OpenInThunder();
                return Task.FromResult(0);
            }); };
            toggle.Click += async delegate {
                var item = Selected;
                if (item != null) await ActAsync(async () => {
                    await engine.PauseAsync(item.gid, item.status == "paused");
                    await RefreshListAsync();
                });
            };
            remove.Click += async delegate {
                var item = Selected;
                if (item != null) await ActAsync(async () => {
                    await engine.RemoveAsync(item);
                    await RefreshListAsync();
                    SetMessage("任务已移出，磁盘上的文件已保留。");
                });
            };
            open.Click += async delegate { await ActAsync(() => {
                if (Selected != null && Directory.Exists(Selected.dir))
                    using (Process.Start(new ProcessStartInfo(Selected.dir) { UseShellExecute = true })) { }
                else throw new DirectoryNotFoundException("保存目录已移动或删除。");
                return Task.FromResult(0);
            }); };
            list.SelectedIndexChanged += delegate {
                UpdateButtons();
                if (Selected != null && Selected.status == "error") SetMessage(Selected.errorMessage, true);
            };
            list.SizeChanged += delegate { SizeColumns(); };
            source.TextChanged += delegate { UpdateButtons(); };
            Shown += async delegate {
                SizeColumns();
                SendMessage(source.Handle, 0x1501, new IntPtr(1), "粘贴磁力链接或 HTTP/HTTPS 链接");
                source.Focus();
                await ActAsync(async () => {
                    SetMessage("正在打开下载引擎…");
                    await engine.StartAsync();
                    ready = true;
                    SetMessage("");
                    await RefreshListAsync();
                    timer.Start();
                });
            };
            timer.Tick += async delegate {
                if (closing || !gate.Wait(0)) return;
                try { await RefreshListAsync(); }
                catch (Exception ex) { SetMessage("读取任务失败：" + ex.Message, true); }
                finally { gate.Release(); }
            };
            FormClosing += OnClosing;
            FormClosed += delegate { timer.Dispose(); };
            UpdateButtons();
        }

        static void AddField(TableLayoutPanel layout, int row, string text, TextBox field, Button button)
        {
            layout.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            field.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            field.AccessibleName = text;
            layout.Controls.Add(field, 1, row);
            button.Dock = DockStyle.Fill;
            layout.Controls.Add(button, 2, row);
        }

        static FlowLayoutPanel ButtonRow(params Button[] buttons)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
            row.Controls.AddRange(buttons);
            return row;
        }

        void SizeColumns()
        {
            if (list.Columns.Count != 4) return;
            int unit = Math.Max(1, TextRenderer.MeasureText("速", Font).Width - 4);
            list.Columns[1].Width = unit * 7;
            list.Columns[2].Width = unit * 5;
            list.Columns[3].Width = unit * 7;
            list.Columns[0].Width = Math.Max(unit * 6, list.ClientSize.Width - unit * 19 - SystemInformation.VerticalScrollBarWidth - 3);
        }

        DownloadItem Selected { get { return list.SelectedItems.Count == 0 ? null : (DownloadItem)list.SelectedItems[0].Tag; } }

        void UpdateButtons()
        {
            var item = Selected;
            bool hasInput = !string.IsNullOrWhiteSpace(source.Text);
            start.Enabled = ready && !busy && hasInput;
            thunder.Enabled = !busy && hasInput;
            toggle.Enabled = ready && !busy && item != null && !item.Terminal;
            toggle.Text = item != null && item.status == "paused" ? "继续" : "暂停";
            open.Enabled = !busy && item != null;
            remove.Enabled = ready && !busy && item != null;
        }

        void SetMessage(string text, bool error = false)
        {
            message.ForeColor = error ? Color.Firebrick : SystemColors.GrayText;
            message.Text = text;
        }

        async Task ActAsync(Func<Task> action)
        {
            if (closing || busy) return;
            busy = true;
            UpdateButtons();
            await gate.WaitAsync();
            try { await action(); }
            catch (Exception ex) { SetMessage(ex.Message, true); }
            finally { gate.Release(); busy = false; UpdateButtons(); }
        }

        async Task RefreshListAsync()
        {
            var items = await engine.ListAsync();
            var keep = new HashSet<string>(items.Select(i => i.gid));
            list.BeginUpdate();
            try
            {
                foreach (ListViewItem old in list.Items.Cast<ListViewItem>().Where(r => !keep.Contains(r.Name)).ToArray())
                    list.Items.Remove(old);
                foreach (var item in items)
                {
                    var row = list.Items[item.gid];
                    if (row == null)
                    {
                        row = new ListViewItem(new[] { "", "", "", "" }) { Name = item.gid, Tag = item };
                        list.Items.Add(row);
                    }
                    row.Tag = item;
                    row.Text = item.Name;
                    row.SubItems[1].Text = item.StatusText;
                    row.SubItems[2].Text = item.Progress;
                    row.SubItems[3].Text = item.status == "active" ? DownloadItem.Bytes(item.downloadSpeed) + "/s" : "—";
                    row.ToolTipText = item.status == "error" ? item.errorMessage : item.Name + Environment.NewLine + item.dir;
                }
            }
            finally { list.EndUpdate(); }
            UpdateButtons();
        }

        void OpenInThunder()
        {
            var input = DownloadSource.Validate(source.Text, false);
            var client = Thunder.IsClient(preferences.Client) ? preferences.Client : Thunder.FindClient();
            if (client == null)
            {
                using (var dialog = new OpenFileDialog { Filter = "迅雷 (Thunder.exe)|Thunder.exe", Title = "选择已安装的迅雷客户端" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    client = dialog.FileName;
                }
                if (!Thunder.IsClient(client)) throw new IOException("请选择迅雷客户端 Thunder.exe。");
                preferences.Client = client;
                preferences.Save(state);
            }
            using (Process.Start(Thunder.Prepare(client, input))) { }
            SetMessage("已调用迅雷，请在迅雷窗口确认任务、保存位置和会员加速状态。");
        }

        async void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (stopped) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            Enabled = false;
            timer.Stop();
            SetMessage("正在保存任务…");
            await gate.WaitAsync();
            try { await engine.StopAsync(); }
            catch (Exception ex) {
                if (MessageBox.Show(this, ex.Message + "\n仍要关闭窗口吗？", "保存任务", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    closing = false;
                    Enabled = true;
                    if (ready) timer.Start();
                    return;
                }
            }
            finally { gate.Release(); }
            stopped = true;
            BeginInvoke(new Action(Close));
        }
    }
}
