using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Reflection;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("Sonar EQ")]
[assembly: AssemblyDescription("Follow SteelSeries Sonar playback devices and select existing presets locally")]
[assembly: AssemblyProduct("Sonar EQ")]
[assembly: AssemblyVersion("0.1.1.0")]
[assembly: AssemblyFileVersion("0.1.1.0")]

namespace SonarEQ
{
    internal static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread] public static void Main()
        {
            if (Environment.OSVersion.Platform==PlatformID.Win32NT) SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool fresh;
            using (var singleton=new Mutex(true,@"Local\SonarEQ_A48DA530",out fresh)) {
                if (!fresh) {
                    MessageBox.Show(L.T("Sonar EQ 已在运行。单击任务栏托盘中的均衡器图标即可打开。","Sonar EQ is already running. Click its tray icon to open settings."),"Sonar EQ");
                    return;
                }
                Rules settings=null;
                try { settings=Rules.Load(Rules.FileName); }
                catch (Exception e) { MessageBox.Show(L.T("设置读取失败，请重新确认后保存。\n","Check your settings and save them again.\n")+e.Message,"Sonar EQ"); }
                using (var form=new Window(settings,Sonar.Discover,Rules.FileName,
                    Environment.OSVersion.Platform==PlatformID.Win32NT ?
                    new StartupLink(Environment.GetFolderPath(Environment.SpecialFolder.Startup),Application.ExecutablePath) : null)) form.RunTray();
                singleton.ReleaseMutex();
            }
        }
    }

    internal sealed class Window : Form
    {
        readonly Color ink=Color.FromArgb(22,40,58), muted=Color.FromArgb(72,91,110);
        readonly Color green=Color.FromArgb(0,105,92);
        readonly Label headline, gameStatus, chatStatus;
        readonly ComboBox[,] boxes=new ComboBox[2,3];
        readonly CheckBox fallback, startup;
        readonly StartupLink startupLink;
        readonly Func<Sonar> discover;
        bool startupOriginal;
        readonly ToolStripMenuItem pause;
        readonly NotifyIcon tray;
        readonly Follower follower;
        readonly ToolTip hints=new ToolTip();
        readonly float scale;
        readonly Button save;
        Rules active;
        bool exiting;
        readonly bool onWindows=Environment.OSVersion.Platform==PlatformID.Win32NT;
        readonly string family=Environment.OSVersion.Platform==PlatformID.Win32NT?"Microsoft YaHei UI":"Noto Sans CJK SC";
        int D(int n) { return (int)Math.Round(n*scale); }
        Font TextFont(float pts,bool bold)
        {
            return new Font(family,pts,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Point);
        }
        T Place<T>(T c,int x,int y,int width,int height) where T:Control
        {
            c.SetBounds(D(x),D(y),D(width),D(height));
            Controls.Add(c);
            return c;
        }
        Label LabelAt(string text,int x,int y,int width,int height,float size,bool bold,Color color)
        {
            return Place(new Label{Text=text,AutoSize=false,AutoEllipsis=true,UseMnemonic=false,
                TextAlign=ContentAlignment.MiddleLeft,Font=TextFont(size,bold),ForeColor=color},x,y,width,height);
        }
        Button ActionButton(string text,int x,int width,bool primary,EventHandler click)
        {
            var btn=Place(new Button{ Text=text,FlatStyle=FlatStyle.Flat,BackColor=primary?green:Color.White,
                ForeColor=primary?Color.White:ink,Cursor=Cursors.Hand },x,437,width,37);
            btn.FlatAppearance.BorderColor=primary?green:Color.FromArgb(199,212,218);
            btn.Click+=click;
            return btn;
        }
        readonly string settingsFile;
        internal Window(Rules initial,Func<Sonar> discover,string settingsFile,StartupLink startupLink=null)
        {
            using (var graphics=Graphics.FromHwnd(IntPtr.Zero)) scale=graphics.DpiX/96f;
            this.settingsFile=settingsFile;
            this.startupLink=startupLink;
            this.discover=discover;
            active=initial;
            var r=initial??new Rules {Headset="",Speakers="",GameHeadset="",ChatHeadset="",GameSpeakers="",ChatSpeakers=""};
            AutoScaleMode=AutoScaleMode.None;
            Font=TextFont(9.5f,false);
            ForeColor=ink;
            Text="Sonar EQ";
            BackColor=Color.White;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            ClientSize=new Size(D(678),D(496));
            MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            try { Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)??SystemIcons.Application; }
            catch { Icon=SystemIcons.Application; }
            LabelAt("Sonar EQ",25,14,187,39,18,true,ink);
            var badge=LabelAt("v0.1.1   /   "+L.T("输出设备跟随","Output presets"),393,20,259,30,9.5f,true,green);
            badge.TextAlign=ContentAlignment.MiddleRight;
            headline=LabelAt(L.T("正在连接本机 GG…","Connecting to GG…"),26,56,627,28,10,true,green);
            gameStatus=LabelAt(L.T("游戏　等待读取输出","Game    Waiting for output"),26,87,627,24,9.5f,false,muted);
            chatStatus=LabelAt(L.T("聊天　等待读取输出","Chat    Waiting for output"),26,113,627,24,9.5f,false,muted);
            Place(new Panel{BackColor=Color.FromArgb(225,232,235)},26,153,626,1);

            int[] x={111,337,501},w={211,150,151};
            string[] columns={L.T("设备名称包含","Device name contains"),L.T("游戏预设","Game preset"),L.T("聊天预设","Chat preset")};
            var values=new string[,]{{r.Headset,r.GameHeadset,r.ChatHeadset},{r.Speakers,r.GameSpeakers,r.ChatSpeakers}};
            for (int col=0;col<3;col++) LabelAt(columns[col],x[col],165,w[col],28,9,false,muted);
            for (int row=0;row<2;row++) {
                int y=200+row*43;
                LabelAt(row==0?L.T("耳机","Headset"):L.T("外放","Speakers"),26,y-1,82,28,10,true,ink);
                for (int col=0;col<3;col++) {
                    var field=Place(new ComboBox { DropDownStyle=ComboBoxStyle.DropDown,
                        MaxDropDownItems=11, DropDownWidth=D(col==0?410:268),MaxLength=256,
                        IntegralHeight=true,Text=values[row,col]??"" },x[col],y,w[col],29);
                    hints.SetToolTip(field,col==0?L.T("可输入关键词，或从列表选取完整设备名。","Enter a keyword or select a full device name."):L.T("选择此频道已有的 Sonar 预设。清空后保留当前设置。","Pick an existing preset. Leave blank to keep the current setting."));
                    boxes[row,col]=field;
                }
            }
            LabelAt(L.T("预设留空时保留原设置。媒体、AUX 和麦克风始终由 GG 管理。","Leave a preset blank to skip it. Media, AUX and Mic stay under GG control."),26,281,630,28,9,false,muted);
            fallback=Place(new CheckBox{Text=L.T("兼容模式　每 30 秒额外核对一次 GG 输出","Compatibility mode    Check GG outputs every 30 seconds"),Checked=r.CheckPeriodically,
                AutoSize=false,FlatStyle=FlatStyle.System},26,315,623,25);
            startup=Place(new CheckBox{AutoSize=false,FlatStyle=FlatStyle.System},26,377,624,26);
            UpdateStartup();
            LabelAt(L.T("默认只监听 GG 通知。若切换偶尔漏报，可开启兼容模式。","Normally Sonar EQ waits for events. Enable this if GG misses a switch."),26,341,623,25,9,false,muted);
            Place(new Panel{BackColor=Color.FromArgb(225,232,235)},26,420,626,1);
            ActionButton(L.T("立即同步","Sync now"),26,110,false,delegate { Reload(); });
            ActionButton(L.T("查看当前预设","Read presets"),147,138,false,Inspect);
            ActionButton(L.T("收起到托盘","Hide to tray"),381,119,false,delegate { Hide(); });
            save=ActionButton(L.T("保存并应用","Save and apply"),513,139,true,Save);
            AcceptButton=save;
            hints.SetToolTip(save,L.T("应用规则并保存登录启动选项。","Apply rules and save the sign-in option."));

            var menu=new ContextMenuStrip();
            menu.Items.Add(L.T("打开设置","Settings"),null,delegate { Open(); });
            menu.Items.Add(L.T("立即同步","Sync now"),null,delegate { Reload(); });
            pause=new ToolStripMenuItem(L.T("暂停跟随","Pause switching")){CheckOnClick=true};
            pause.CheckedChanged+=delegate { Reload(); };
            menu.Items.Add(pause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.T("退出","Exit"),null,delegate { exiting=true; Close(); });
            tray=new NotifyIcon { Icon=Icon,Text="Sonar EQ",ContextMenuStrip=menu,Visible=true };
            tray.MouseClick+=delegate(object sender,MouseEventArgs args){if (args.Button==MouseButtons.Left) Open();};
            follower=new Follower(discover,ReportToUi,active);
            if (onWindows) SystemEvents.PowerModeChanged+=PowerChanged;
        }
        internal void RunTray()
        {
            // A handle is needed for BeginInvoke even when starting directly in the tray.
            var handle=Handle;
            if (active==null) Show();
            follower.Start();
            Application.Run();
        }
        void UpdateStartup()
        {
            var state=startupLink==null ? StartupState.Unavailable : startupLink.Read();
            startupOriginal=state==StartupState.Managed;
            startup.Checked=startupOriginal;
            startup.Enabled=state==StartupState.Off || startupOriginal;
            startup.Text=state==StartupState.External ?
                L.T("检测到已有的启动项，请在 shell:startup 中管理。","Existing startup entry. Manage it in shell:startup.") :
                state==StartupState.Unavailable ?
                L.T("当前无法访问 Windows 启动文件夹。","Windows Startup folder unavailable.") :
                L.T("登录 Windows 时启动 Sonar EQ","Start Sonar EQ when I sign in to Windows");
        }

        async void Inspect(object sender,EventArgs e)
        {
            var button=(Button)sender;
            button.Enabled=false;
            try {
                var snapshot=await Task.Run(()=>new Switcher(discover()).Inspect());
                if (exiting || IsDisposed) return;
                var text=snapshot.State;
                if (!snapshot.Warning) text+="    "+DateTime.Now.ToString("HH:mm:ss")+"\n\n"+
                    L.T("游戏    ","Game    ")+snapshot.Lines[0]+"\n"+L.T("聊天    ","Chat    ")+snapshot.Lines[1];
                MessageBox.Show(this,text,L.T("Sonar EQ · 只读","Sonar EQ · Read only"),MessageBoxButtons.OK,
                    snapshot.Warning ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            } catch (Exception error) {
                if (!exiting && !IsDisposed)
                    MessageBox.Show(this,error.Message,L.T("读取失败","Could not read GG"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally { if (!button.IsDisposed) button.Enabled=true; }
        }

        void PowerChanged(object sender,PowerModeChangedEventArgs e)
        {
            if (e.Mode==PowerModes.Resume && IsHandleCreated && !IsDisposed) {
                try { BeginInvoke((Action)Reload); } catch (InvalidOperationException) {}
            }
        }
        void Open() { Show(); WindowState=FormWindowState.Normal; Activate(); }
        void Save(object unused,EventArgs e)
        {
            var r=new Rules {
                Headset=boxes[0,0].Text.Trim(), Speakers=boxes[1,0].Text.Trim(),
                GameHeadset=boxes[0,1].Text.Trim(), GameSpeakers=boxes[1,1].Text.Trim(),
                ChatHeadset=boxes[0,2].Text.Trim(), ChatSpeakers=boxes[1,2].Text.Trim(),
                CheckPeriodically=fallback.Checked
            };
            try { r.Save(settingsFile); }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,L.T("无法保存","Cannot save settings"),MessageBoxButtons.OK,MessageBoxIcon.Warning); return; }
            if (startup.Enabled && startup.Checked!=startupOriginal) {
                try { startupLink.Change(startup.Checked); }
                catch (Exception ex) {
                    MessageBox.Show(this,ex.Message,L.T("规则已保存，启动项未确认","Rules saved. Startup change not confirmed."),
                        MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
                UpdateStartup();
            }
            active=r;
            if (pause.Checked) pause.Checked=false;
            else Reload();
        }
        void Reload()
        {
            if (exiting) return;
            if (pause.Checked) {
                follower.Configure(active,true);
                SetStatus(L.T("已暂停跟随","Following paused"),false);
                return;
            }
            follower.Configure(active,pause.Checked);
            SetStatus(L.T("正在核对 GG 输出…","Checking GG outputs…"),false);
        }
        void SetStatus(string text,bool warning)
        {
            headline.Text=text;
            hints.SetToolTip(headline,text);
            headline.ForeColor=warning?Color.FromArgb(164,77,13):green;
            string tip="Sonar EQ  ·  "+text;
            tray.Text=tip.Length<=62?tip:tip.Substring(0,61)+"…";
        }
        static void Options(ComboBox box,string[] items)
        {
            string value=box.Text;
            box.BeginUpdate();
            box.Items.Clear();
            box.Items.AddRange(items);
            box.Text=value;
            box.EndUpdate();
        }
        void ReportToUi(Report report)
        {
            try {
                BeginInvoke((Action)delegate {
                    if (exiting || pause.Checked) return;
                    SetStatus(report.State+"   ·   "+DateTime.Now.ToString("HH:mm:ss"),report.Warning);
                    gameStatus.Text=L.T("游戏　","Game    ")+(String.IsNullOrEmpty(report.Lines[0])?"—":report.Lines[0]);
                    chatStatus.Text=L.T("聊天　","Chat    ")+(String.IsNullOrEmpty(report.Lines[1])?"—":report.Lines[1]);
                    hints.SetToolTip(gameStatus,gameStatus.Text);
                    hints.SetToolTip(chatStatus,chatStatus.Text);
                    for (int i=0;i<2;i++) {
                        if (report.Devices!=null) Options(boxes[i,0],report.Devices);
                        if (report.Names!=null) for(int c=0;c<2;c++) Options(boxes[i,c+1],report.Names[c]);
                    }
                });
            } catch (InvalidOperationException) {}
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason==CloseReason.UserClosing && active!=null) {
                e.Cancel=true; Hide(); return;
            }
            exiting=true;
            base.OnFormClosing(e);
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            exiting=true;
            if (onWindows) SystemEvents.PowerModeChanged-=PowerChanged;
            follower.Stop();
            tray.Visible=false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            hints.Dispose();
            base.OnFormClosed(e);
            Application.ExitThread();
        }
    }
}
