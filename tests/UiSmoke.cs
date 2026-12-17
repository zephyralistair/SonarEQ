using System;
using System.Linq;
using System.Windows.Forms;
using System.IO;
using System.Reflection;

namespace SonarEQ
{
    // Use only with a fresh throwaway file. Never calls GG or touches normal user settings.
    internal static class UiTest
    {
        [STAThread] public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            var path=args[0];
            bool first=args.Length>1;
            var stored=Rules.Load(path);
            if (first!=(stored==null)) throw new Exception("wrong start mode");
            int attempts=0;
            using (var w=new Window(stored, ()=>{
                System.Threading.Interlocked.Increment(ref attempts);
                throw new IOException("TEST");
            },path))
            using (var timer=new Timer{Interval=900}) {
                timer.Tick+=delegate {
                    timer.Stop();
                    if (w.Visible!=first || attempts<1) throw new Exception("launch failed");
                    if (!w.Visible) w.Show();
                    if (first) {
                        var fields=w.Controls.OfType<ComboBox>().OrderBy(b=>b.Top).ThenBy(b=>b.Left).ToArray();
                        var values=new[]{"Nova 5","耳机","耳机","Realtek","外放","外放"};
                        if (fields.Length!=values.Length) throw new Exception("missing rule fields");
                        for (int i=0;i<fields.Length;i++) fields[i].Text=values[i];
                    }
                    var save=w.Controls.OfType<Button>().Single(b=>b.Text==L.T("保存并应用","Save and apply"));
                    save.PerformClick();
                    save.PerformClick();
                    if (Rules.Load(path).Headset!="Nova 5") throw new Exception("settings failed");
                    w.Close();
                    if (w.IsDisposed || w.Visible) throw new Exception("close to tray failed");
                    w.Show();
                    var tray=(NotifyIcon)typeof(Window).GetField("tray",BindingFlags.Instance|
                        BindingFlags.NonPublic).GetValue(w);
                    tray.ContextMenuStrip.Items[2].PerformClick();
                    if (!w.Controls.OfType<Label>().Any(l=>l.Text==L.T("已暂停跟随","Following paused")))
                        throw new Exception("pause failed");
                    w.Hide();
                    tray.ContextMenuStrip.Items[4].PerformClick();
                    Console.WriteLine(first ? "PASS initial settings" : "PASS tray startup");
                };
                timer.Start();
                w.RunTray();
            }
        }
    }
}
