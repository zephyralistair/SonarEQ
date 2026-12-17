using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace SonarEQ
{
    [DataContract] internal sealed class Rules
    {
        [DataMember] public string Headset = "Nova 5";
        [DataMember] public string Speakers = "Realtek";
        [DataMember] public string GameHeadset = "Arctis";
        [DataMember] public string ChatHeadset = "Arctis";
        [DataMember] public string GameSpeakers = "Edifier";
        [DataMember] public string ChatSpeakers = "Edifier";
        [DataMember] public bool CheckPeriodically;
        public static readonly string FileName = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SonarEQ","settings.json");
        public static Rules Load(string path)
        {
            if (!File.Exists(path)) return null;
            Rules value=Json.Read<Rules>(File.ReadAllBytes(path));
            if (value==null) throw new InvalidDataException(L.T("设置为空。","Empty settings."));
            value.Validate();
            return value;
        }
        public void Validate()
        {
            if (String.IsNullOrWhiteSpace(Headset) || String.IsNullOrWhiteSpace(Speakers) ||
                String.Equals(Headset,Speakers,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("请填写两个不同的设备名称关键词。","Enter two different device keywords."));
            if (new[]{GameHeadset,ChatHeadset,GameSpeakers,ChatSpeakers}.All(String.IsNullOrWhiteSpace))
                throw new InvalidDataException(L.T("请至少选择一个预设。","Select at least one preset."));
        }
        public void Save(string path)
        {
            Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllBytes(temp,Json.Write(this));
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public string Match(string device, int channel)
        {
            bool a=device.IndexOf(Headset,StringComparison.OrdinalIgnoreCase)>=0;
            bool b=device.IndexOf(Speakers,StringComparison.OrdinalIgnoreCase)>=0;
            if (a==b) return null; // skip unknown or ambiguous devices
            return channel==0 ? (a ? GameHeadset : GameSpeakers) : (a ? ChatHeadset : ChatSpeakers);
        }
    }

    internal sealed class Report
    {
        public string State;
        public string[] Lines = new[]{"",""};
        public string[] Devices;
        public string[][] Names;
        public bool Warning;
        public int Verified;
        public int Unconfirmed;
    }

    // Only the worker owns this state. Successful routes stay latched so a subsequent
    // manual EQ edit in GG survives unrelated or duplicate hardware notifications.
    internal sealed class Switcher
    {
        readonly ISonar api;
        readonly string[] previous = new string[2];
        readonly Action<int> wait;
        readonly bool[] unconfirmed = new bool[2];
        static readonly string[] channels = { "game","chat" };
        Preset[] catalog;
        public Switcher(ISonar api) : this(api, System.Threading.Thread.Sleep) {}
        internal Switcher(ISonar api, Action<int> wait) { this.api=api; this.wait=wait; }

        static bool Eq(string a,string b) { return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
        internal static int Channel(string name)
        {
            if (Eq(name,"game")) return 0;
            if (Eq(name,"chat")||Eq(name,"chatRender")) return 1;
            return -1;
        }
        static Preset[] Filter(Preset[] items,int index)
        {
            return items.Where(c=>c!=null && Channel(c.virtualAudioDevice)==index &&
                !String.IsNullOrEmpty(c.id)).ToArray();
        }
        static string[] DeviceIds(Route[] routes)
        {
            return channels.Select(ch=>{
                var matches=routes.Where(r=>r!=null && (Eq(r.id,ch) ||
                    (ch=="chat" && Eq(r.id,"chatRender")))).ToArray();
                return matches.Length==1 ? matches[0].deviceId??"" : "";
            }).ToArray();
        }

        static Preset Selected(Preset[] selected, int channel)
        {
            var found=Filter(selected,channel);
            return found.Length==1 ? found[0] : null;
        }
        static string CurrentName(Preset preset)
        {
            return preset==null || String.IsNullOrWhiteSpace(preset.name) ?
                L.T("未返回预设","No preset reported") : preset.name;
        }
        Output[] Outputs()
        {
            return api.Outputs().Where(o=>o!=null && !o.isVad && Eq(o.dataFlow,"render") &&
                !String.IsNullOrWhiteSpace(o.friendlyName) && !String.IsNullOrEmpty(o.id)).ToArray();
        }
        static string Name(Output[] outputs,string id)
        {
            var device=outputs.FirstOrDefault(o=>Eq(o.id,id));
            return device==null ? null : device.friendlyName;
        }
        static Report WrongMode()
        {
            return new Report{ State=L.T("请切回 Sonar 经典模式，再点击「立即同步」。",
                "Switch Sonar to Classic mode, then click Sync now."),Warning=true };
        }

        // Explicit inspection does not write, reconnect the event stream, or change the route latch.
        internal Report Inspect()
        {
            if (!Eq(api.Mode(),"classic")) return WrongMode();
            var ids=DeviceIds(api.Routes());
            var outputs=Outputs();
            var selected=api.Selected();
            var result=new Report{State=L.T("GG 当前返回的预设","Presets reported by GG")};
            for (int i=0;i<2;i++) {
                var name=Name(outputs,ids[i])??L.T("未识别输出","Unknown output");
                result.Lines[i]=name+"   →   "+CurrentName(Selected(selected,i));
            }
            if (!ids.SequenceEqual(DeviceIds(api.Routes())) || !Eq(api.Mode(),"classic"))
                return new Report{Warning=true,State=L.T("设备正在切换，请稍后再查看。","Output changed. Check again in a moment.")};
            return result;
        }

        void Guard(string[] expected,Func<bool> valid)
        {
            if (!valid() || !Eq(api.Mode(),"classic") || !DeviceIds(api.Routes()).SequenceEqual(expected) || !valid())
                throw new OperationCanceledException("Routing changed");
        }

        // Both channels share one readback. If GG is slow, retry the read once, never the write.
        Preset[] Verify(string[] ids, Preset[] targets, bool[] sent, Func<bool> valid)
        {
            Preset[] snapshot=null;
            foreach (int delay in new[]{180,520}) {
                wait(delay);
                if (!valid()) throw new OperationCanceledException();
                try {
                    snapshot=api.Selected();
                    Guard(ids,valid);
                } catch (IOException) { snapshot=null; continue; }
                  catch (SerializationException) { snapshot=null; continue; }
                bool ok=true;
                for (int i=0;i<2;i++) {
                    if (!sent[i]) continue;
                    var actual=Selected(snapshot,i);
                    if (actual==null || !Eq(actual.id,targets[i].id)) ok=false;
                }
                if (ok) break;
            }
            return snapshot;
        }

        internal Report Sync(Rules rules, bool force, Func<bool> valid)
        {
            if (!Eq(api.Mode(),"classic")) {
                Array.Clear(previous,0,2);
                return WrongMode();
            }
            string[] ids=DeviceIds(api.Routes());
            if (!force && ids.SequenceEqual(previous)) return null;
            var outputs=Outputs();
            var report=new Report();
            if (catalog==null || force) {
                catalog=api.Presets();
                report.Names=new[]{0,1}.Select(i=>Filter(catalog,i).Select(p=>p.name)
                    .Where(n=>!String.IsNullOrWhiteSpace(n)).Distinct().OrderBy(n=>n).ToArray()).ToArray();
            }
            report.Devices=outputs.Select(o=>o.friendlyName).Distinct().OrderBy(n=>n).ToArray();
            var selected=api.Selected();
            var targets=new Preset[2];
            var names=new string[2];
            var sent=new bool[2];
            var unchanged=new bool[2];
            var notes=new string[2];
            for (int i=0;i<2;i++) {
                string name=Name(outputs,ids[i]);
                names[i]=name??L.T("未识别输出","Unknown output");
                unchanged[i]=!force && Eq(ids[i],previous[i]);
                if (rules==null) continue;
                string desired=name==null ? null : rules.Match(name,i);
                if (String.IsNullOrWhiteSpace(desired)) {
                    notes[i]=desired==null ? L.T("未匹配","Unmatched") : L.T("保持原样","Unmanaged");
                    continue;
                }
                var options=Filter(catalog,i).Where(c=>Eq(c.name,desired)).ToArray();
                if (options.Length!=1) {
                    notes[i]=(options.Length==0 ? L.T("找不到预设 ","Missing preset ") : L.T("预设重名 ","Duplicate preset "))+desired;
                    report.Warning=true;
                    continue;
                }
                targets[i]=options[0];
                var current=Selected(selected,i);
                if (unchanged[i] || (current!=null && Eq(current.id,targets[i].id))) continue;
                Guard(ids,valid);
                api.Select(targets[i].id);
                sent[i]=true;
            }

            if (sent.Any(x=>x)) selected=Verify(ids,targets,sent,valid);
            if (!valid()) throw new OperationCanceledException();
            for (int i=0;i<2;i++) {
                var actual=selected==null ? null : Selected(selected,i);
                string current=selected==null ? L.T("回读失败","Readback failed") : CurrentName(actual);
                if (targets[i]!=null) {
                    bool matches=actual!=null && Eq(actual.id,targets[i].id);
                    if (matches) {
                        notes[i]=L.T("已核实","Verified");
                        report.Verified++;
                    } else if (!unchanged[i] || unconfirmed[i] || selected==null) {
                        notes[i]=L.T("未确认，目标 ","Unconfirmed, expected ")+targets[i].name;
                        report.Warning=true;
                        report.Unconfirmed++;
                    } else {
                        notes[i]=L.T("保留手动选择","Manual choice kept");
                    }
                    unconfirmed[i]=!matches && (!unchanged[i] || unconfirmed[i] || selected==null);
                } else unconfirmed[i]=false;
                // Avoid fighting a user's manual change, even after an inconclusive readback.
                previous[i]=Name(outputs,ids[i])==null ? null : ids[i];
                report.Lines[i]=names[i]+"   →   "+current+(notes[i]==null ? "" : "   ·   "+notes[i]);
            }
            report.State=rules==null ? L.T("已连接 GG，保存后开始跟随","Connected to GG. Save to start following.") :
                report.Unconfirmed>0 ? L.T("预设未确认，请查看当前预设","Unconfirmed preset. Check GG's current selection.") :
                report.Warning ? L.T("请检查下方预设名称","Check the preset names below") :
                report.Verified>0 ? L.T("GG 已确认预设","Verified by GG") :
                L.T("未更改预设","No preset changes");
            return report;
        }
    }
}
