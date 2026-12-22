using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MbtlTitleUnlocker
{
    /// <summary>
    /// Double-click front end. It does not touch the save itself: every button runs the
    /// command line tool (same directory or a sibling bin folder) in a child process and
    /// shows its output. That keeps the tested safety rules (dry-run, backup, verify, lock)
    /// in exactly one place.
    /// </summary>
    internal static class GuiProgram
    {
        internal const string ToolVersion = "1.1.0";
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase)));
            return 0;
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly TextBox _savePath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        private readonly TextBox _log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 9f) };
        private readonly Label _status = new Label { Dock = DockStyle.Fill, Text = "准备就绪", TextAlign = ContentAlignment.MiddleLeft };
        private readonly Button _preview = new Button { Text = "① 预览", AutoSize = true };
        private readonly Button _unlock = new Button { Text = "② 一键解锁", AutoSize = true };
        private readonly Button _restore = new Button { Text = "还原最近备份", AutoSize = true };
        private readonly Button _info = new Button { Text = "查看当前进度", AutoSize = true };
        private readonly Button _browse = new Button { Text = "选择存档…", AutoSize = true };
        private readonly Button _openBackups = new Button { Text = "打开备份目录", AutoSize = true };
        private readonly bool _selfTestOnly;
        private string _exe = "";

        public MainForm(bool selfTestOnly)
        {
            _selfTestOnly = selfTestOnly;
            Text = "MBTL 称号解锁器 (图形界面)";
            Size = new Size(820, 620);
            MinimumSize = new Size(680, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.5f);

            _exe = LocateExe();
            _savePath.Text = LocateSave();

            TableLayoutPanel top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 92, ColumnCount = 4, Padding = new Padding(8) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.RowCount = 3;
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label pathLabel = new Label { Text = "存档：", AutoSize = true, Anchor = AnchorStyles.Left };
            top.Controls.Add(pathLabel, 0, 0);
            top.Controls.Add(_savePath, 1, 0);
            top.SetColumnSpan(_savePath, 3);
            top.Controls.Add(new Label { Text = "当前版本：" + GuiProgram.ToolVersion, AutoSize = true, ForeColor = SystemColors.GrayText }, 0, 1);
            top.SetColumnSpan(top.GetControlFromPosition(0, 1), 4);

            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(8, 2, 8, 2), AutoScroll = true };
            buttons.Controls.AddRange(new Control[] { _preview, _unlock, _restore, _info, _browse, _openBackups });
            foreach (Button b in new[] { _preview, _unlock, _restore, _info, _browse, _openBackups }) b.Margin = new Padding(0, 3, 8, 3);

            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(8, 3, 8, 3) };
            bottom.Controls.Add(_status);

            Controls.Add(_log);
            Controls.Add(bottom);
            Controls.Add(buttons);
            Controls.Add(top);

            _preview.Click += (s, e) => RunTool("预览（不写盘）", new[] { "unlock", _savePath.Text, "--dry-run", "--table", TablePath() });
            _unlock.Click += (s, e) => Unlock();
            _restore.Click += (s, e) => Restore();
            _info.Click += (s, e) => RunTool("当前进度", new[] { "info", _savePath.Text, "--table", TablePath() });
            _browse.Click += (s, e) => Browse();
            _openBackups.Click += (s, e) => { try { Directory.CreateDirectory(Backup.Root(null)); Process.Start("explorer.exe", Backup.Root(null)); } catch (Exception ex) { Append("无法打开备份目录：" + ex.Message); } };

            if (_selfTestOnly)
            {
                Load += delegate { Append("selftest: gui controls ok, exe=" + _exe + ", save=" + (_savePath.Text.Length > 0 ? "found" : "not found")); Application.Exit(); };
            }
        }

        private static string LocateExe()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new[]
            {
                Path.Combine(dir, "MBTLSave.exe"),
                Path.Combine(dir, "bin", "MBTLSave.exe"),
                Path.Combine(dir, "..", "bin", "MBTLSave.exe"),
                Path.Combine(dir, "..", "..", "bin", "MBTLSave.exe")
            };
            foreach (string c in candidates) if (File.Exists(c)) return Path.GetFullPath(c);
            return Path.Combine(dir, "MBTLSave.exe");
        }

        private static string TablePath()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new[]
            {
                Path.Combine(dir, "data", "achievement-slots.csv"),
                Path.Combine(dir, "..", "data", "achievement-slots.csv"),
                Path.Combine(dir, "..", "..", "data", "achievement-slots.csv")
            };
            foreach (string c in candidates) if (File.Exists(c)) return Path.GetFullPath(c);
            return Path.Combine(dir, "data", "achievement-slots.csv");
        }

        /// <summary>
        /// Finds the save the same way the PowerShell launcher does: look in every Steam
        /// library, take the newest _savedata1.dat under a numeric (account) folder.
        /// </summary>
        private static string LocateSave()
        {
            List<string> libraries = new List<string>();
            foreach (string root in new[] { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam", @"D:\Steam", @"D:\SteamLibrary", @"E:\Steam", @"E:\SteamLibrary", @"F:\Steam", @"F:\SteamLibrary", @"G:\SteamLibrary" })
                if (Directory.Exists(root)) libraries.Add(root);
            try
            {
                foreach (string key in new[] { @"Software\Valve\Steam", @"Software\WOW6432Node\Valve\Steam" })
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key))
                    {
                        if (k != null)
                        {
                            object v = k.GetValue("SteamPath");
                            if (v != null && Directory.Exists(v.ToString())) libraries.Add(v.ToString());
                        }
                    }
                }
            }
            catch (Exception) { }

            List<string> all = new List<string>(libraries);
            foreach (string lib in libraries.ToArray())
            {
                string vdf = Path.Combine(lib, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                try
                {
                    foreach (string line in File.ReadAllLines(vdf))
                    {
                        int i = line.IndexOf("\"path\"");
                        if (i < 0) continue;
                        int q1 = line.IndexOf('"', i + 6);
                        int q2 = line.IndexOf('"', q1 + 1);
                        if (q1 > 0 && q2 > q1) all.Add(line.Substring(q1 + 1, q2 - q1 - 1).Replace(@"\\", @"\"));
                    }
                }
                catch (Exception) { }
            }

            string best = "";
            DateTime bestTime = DateTime.MinValue;
            foreach (string lib in all)
            {
                string game = Path.Combine(lib, "steamapps", "common", "MELTY BLOOD TYPE LUMINA", "winsave");
                if (!Directory.Exists(game)) continue;
                foreach (string account in Directory.GetDirectories(game))
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(account), @"^\d+$")) continue;
                    string file = Path.Combine(account, "_savedata1.dat");
                    if (!File.Exists(file)) continue;
                    DateTime t = File.GetLastWriteTime(file);
                    if (t > bestTime) { best = file; bestTime = t; }
                }
            }
            return best;
        }

        private void Browse()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "MBTL 存档 (*.dat)|*.dat|所有文件|*.*";
                d.Title = "选择 _savedata1.dat";
                if (d.ShowDialog(this) == DialogResult.OK) _savePath.Text = d.FileName;
            }
        }

        private void Unlock()
        {
            if (_savePath.Text.Length == 0) { MessageBox.Show(this, "没找到存档，请先点「选择存档…」。", "MBTL 称号解锁器"); return; }
            if (Process.GetProcessesByName("MBTL").Length > 0)
            {
                MessageBox.Show(this, "MBTL.exe 正在运行。请先完全退出游戏（它退出时会覆盖存档）。", "MBTL 称号解锁器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this, "即将修改存档，并先自动备份。\n\n建议先点「① 预览」确认会改什么。\n\n确认执行？", "MBTL 称号解锁器", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RunTool("一键解锁", new[] { "unlock", _savePath.Text, "--table", TablePath() });
        }

        private void Restore()
        {
            if (_savePath.Text.Length == 0) { MessageBox.Show(this, "没找到存档，请先点「选择存档…」。", "MBTL 称号解锁器"); return; }
            if (MessageBox.Show(this, "用最近一份备份还原存档？\n当前状态会先另存一份安全副本。", "MBTL 称号解锁器", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RunTool("还原最近备份", new[] { "restore", _savePath.Text });
        }

        private void RunTool(string title, string[] arguments)
        {
            if (!File.Exists(_exe))
            {
                Append("找不到 " + _exe + "，请把整个压缩包解压后再运行（不要单独拖出 exe）。");
                return;
            }
            if (!File.Exists(TablePath()))
            {
                Append("找不到成就表 " + TablePath() + "。");
                return;
            }
            _status.Text = "正在运行：" + title + " …";
            Application.DoEvents();
            StringBuilder sb = new StringBuilder();
            int code = 1;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(_exe, JoinArguments(arguments))
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (Process p = Process.Start(psi))
                {
                    sb.Append(p.StandardOutput.ReadToEnd());
                    sb.Append(p.StandardError.ReadToEnd());
                    p.WaitForExit();
                    code = p.ExitCode;
                }
            }
            catch (Exception ex) { sb.AppendLine("启动失败：" + ex.Message); }

            Append("──────── " + title + "（" + DateTime.Now.ToString("HH:mm:ss") + "，退出码 " + code + "）────────");
            Append(sb.ToString().TrimEnd());
            _status.Text = code == 0 ? ("完成：" + title) : ("失败（退出码 " + code + "）：" + title);

            if (title == "一键解锁" && code == 0)
                MessageBox.Show(this, "解锁完成。\n\n接下来：启动游戏 → 先进「单人游戏 / SINGLE PLAY」打一局（进模式即可），\n游戏会在这一步重新判定并发放称号 → 再去「收藏 / 称号」查看。\n\n直接在主菜单翻收藏是看不到的。", "MBTL 称号解锁器", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static string JoinArguments(string[] arguments)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string a in arguments)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(a.IndexOf(' ') >= 0 || a.IndexOf('\t') >= 0 ? "\"" + a.Replace("\"", "\\\"") + "\"" : a);
            }
            return sb.ToString();
        }

        private void Append(string text)
        {
            if (text == null) text = "";
            if (_log.TextLength > 0) _log.AppendText(Environment.NewLine + Environment.NewLine);
            _log.AppendText(text);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }
    }
}
