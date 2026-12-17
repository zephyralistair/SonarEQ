using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace SonarEQ
{
    internal sealed class Fake : ISonar
    {
        public string mode="classic";
        public string Mode() { return mode; }
        public string game="s",chat="s";
        public readonly List<string> writes=new List<string>();
        public int routeReads, catalogReads, selectionReads;
        public string ignored;
        public bool readFailure;
        public Action onSelected;
        public bool duplicate, fail;
        public Action beforeRead;
        public Route[] Routes()
        {
            routeReads++;
            if (beforeRead!=null) beforeRead();
            return new[] {new Route{id="game",deviceId=game},new Route{id="chat",deviceId=chat},
                new Route{id="media",deviceId="h"},new Route{id="mic",deviceId="in"}};
        }
        public Output[] Outputs()
        {
            return new[] {new Output{id="h",friendlyName="耳机 (SteelSeries Arctis Nova 5)",dataFlow="render"},
                new Output{id="s",friendlyName="扬声器 (Realtek(R) Audio)",dataFlow="render"},
                new Output{id="o",friendlyName="HDMI",dataFlow="render"},
                new Output{id="v",friendlyName="Nova 5",isVad=true,dataFlow="render"},
                new Output{id="in",friendlyName="麦克风 Realtek",dataFlow="capture"}};
        }
        static Preset P(string id,string channel,string name)
        {
            return new Preset{id=id,virtualAudioDevice=channel,name=name};
        }
        readonly Preset[] all={P("hg","game","Arctis"),P("hc","chatRender","Arctis"),
            P("sg","game","Edifier"),P("sc","chatRender","Edifier"),
            P("media","media","Custom"),P("mic","chatCapture","Arctis")};
        public Preset[] Presets()
        {
            catalogReads++;
            return duplicate ? all.Concat(new[]{P("dup","game","Arctis")}).ToArray() : all;
        }
        public string g="hg",c="hc";
        public Preset[] Selected()
        {
            selectionReads++;
            if (onSelected!=null) onSelected();
            if (readFailure && writes.Count>0) throw new IOException("mock readback failed");
            return all.Where(p=>p.id==g || p.id==c).ToArray();
        }
        public void Select(string id)
        {
            if (fail) throw new IOException("test failure");
            writes.Add(id);
            if (ignored==id) return;
            if (id.EndsWith("g")) g=id; else if (id.EndsWith("c")) c=id;
            else throw new Exception("wrong channel");
        }
    }

    internal static class Tests
    {
        static int count;
        static void Check(bool ok,string description)
        {
            if (!ok) throw new Exception("FAIL "+description);
            Console.WriteLine("PASS "+description);
            count++;
        }
        static bool Valid() {return true;}
        static void Throws<T>(Action run,string description) where T:Exception
        {
            try { run(); } catch(T) { Check(true,description); return; }
            throw new Exception("Expected "+typeof(T)+" in "+description);
        }
        static void Verification()
        {
            var r=new Rules();
            var f=new Fake();
            var s=new Switcher(f,delegate {});
            Report result=s.Sync(r,true,Valid);
            Check(result.Verified==2 && result.Unconfirmed==0 && f.selectionReads==2,"one grouped readback confirms both IDs");
            s.Sync(r,true,Valid);
            Check(f.selectionReads==3 && f.writes.Count==2,"no redundant readback without changes");
            f.g="hg";
            Check(s.Inspect().Lines[0].Contains("Arctis") && f.writes.Count==2,"snapshot reads actual manual selection without writing");
            Check(s.Sync(r,false,Valid)==null && f.g=="hg","read-only snapshot preserves latch");
            f=new Fake{ignored="sg"};
            s=new Switcher(f,delegate {});
            result=s.Sync(r,true,Valid);
            Check(result.Warning && result.Unconfirmed==1 && result.Verified==1 &&
                result.Lines[0].Contains("Arctis") && result.Lines[0].Contains("Edifier"),
                "successful HTTP with unchanged preset is flagged, actual and expected names shown");
            Check(f.writes.Count==2 && f.selectionReads==3,"one extra read, no extra writes on discrepancy");
            Check(s.Sync(r,false,Valid)==null && f.writes.Count==2,"duplicate events do not fight a failed selection");
            f.ignored=null;
            Check(s.Sync(r,true,Valid).Verified==2 && f.writes.Count==3,"explicit sync retries only the missing channel");
            f=new Fake{ignored="sg"};
            f.onSelected=delegate { if (f.selectionReads==3) f.g="sg"; };
            s=new Switcher(f,delegate {});
            Check(s.Sync(r,true,Valid).Verified==2 && f.selectionReads==3 && f.writes.Count==2,
                "delayed backend acknowledgement");
            f=new Fake{readFailure=true};
            s=new Switcher(f,delegate {});
            result=s.Sync(r,true,Valid);
            Check(result.Warning && result.Verified==0 && result.Unconfirmed==2 && f.writes.Count==2,
                "readback transport error is not success");
            f=new Fake();
            s=new Switcher(f,delegate { f.game="h"; });
            Throws<OperationCanceledException>(()=>s.Sync(r,true,Valid),"route changes during verification");
            f=new Fake{mode="stream"};
            Check(new Switcher(f).Inspect().Warning && f.selectionReads==0,"read-only protects streamer mode");
        }

        static void Startup()
        {
            string dir=Path.Combine(Path.GetTempPath(),"SonarEQ-"+Guid.NewGuid().ToString("N"));
            string path=Path.Combine(dir,"SonarEQ.lnk");
            Directory.CreateDirectory(dir);
            try {
                var link=new StartupLink(dir,"Example.exe",(p,e)=>File.ReadAllText(p)==e,File.WriteAllText);
                Check(link.Read()==StartupState.Off && !File.Exists(path),"first launch creates no shortcut");
                link.Change(true);
                Check(link.Read()==StartupState.Managed && File.ReadAllText(path)=="Example.exe","shortcut opt-in");
                link.Change(false);
                Check(!File.Exists(path),"opt-out removes only the managed link");
                File.WriteAllText(path,"manual link");
                Check(link.Read()==StartupState.External,"detect manual shortcut");
                Throws<IOException>(()=>link.Change(true),"protect existing shortcut from overwrite");
                Throws<IOException>(()=>link.Change(false),"protect existing shortcut from deletion");
                Check(File.ReadAllText(path)=="manual link","external shortcut untouched");
                File.Move(path,Path.Combine(dir,"SonarEQ - Shortcut.lnk"));
                Check(link.Read()==StartupState.External,"detect common manual shortcut names");
                if(Environment.OSVersion.Platform==PlatformID.Win32NT) {
                    // Integration on Windows CI, always confined to the temporary directory.
                    string temp=Directory.CreateDirectory(Path.Combine(dir,"windows")).FullName;
                    var native=new StartupLink(temp,typeof(Tests).Assembly.Location);
                    native.Change(true);
                    Check(native.Read()==StartupState.Managed,"Windows shell link restored via IPersistFile");
                    native.Change(false);
                    Check(native.Read()==StartupState.Off,"Windows shell link removed");
                }
            } finally { Directory.Delete(dir,true); }
        }

        static void Unit()
        {
            var r=new Rules();
            var f=new Fake();
            var s=new Switcher(f);
            var preview=s.Sync(null,true,Valid);
            Check(f.writes.Count==0 && preview.Devices.Length==3 && preview.Names[1].Length==2,"first launch read-only; render devices only");
            s.Sync(r,true,Valid);
            Check(f.writes.SequenceEqual(new[]{"sg","sc"}),"speakers use independent Game and Chat IDs");
            f.writes.Clear();
            f.g="hg"; // user edited Game manually
            Check(s.Sync(r,false,Valid)==null && f.writes.Count==0 && f.g=="hg","duplicate notification preserves manual changes");
            f.g="sg"; f.game="h";
            s.Sync(r,false,Valid);
            Check(f.writes.SequenceEqual(new[]{"hg"}) && f.c=="sc","split routing");
            f.chat="h";
            s.Sync(r,false,Valid);
            Check(f.writes.SequenceEqual(new[]{"hg","hc"}),"chatRender maps to chat");
            Check(f.catalogReads==2,"no catalog reload on normal device events");
            f.writes.Clear();
            s.Sync(r,true,Valid);
            Check(f.writes.Count==0,"skip already-selected presets");
            f.game="v"; f.chat="in"; f.g="sg"; f.c="hc";
            s.Sync(r,false,Valid);
            Check(f.writes.Count==0,"ignore virtual and capture endpoints");
            f.game="o"; f.chat="o";
            s.Sync(r,false,Valid);
            Check(f.writes.Count==0,"unrelated HDMI untouched");
            f.mode="stream"; f.game="h";
            Check(s.Sync(r,true,Valid).Warning && f.writes.Count==0,"streamer mode guard");
            f.mode="classic";
            f.duplicate=true;
            Check(s.Sync(r,true,Valid).Warning && f.writes.Count==0,"ambiguous preset skipped");
            f.duplicate=false; r.GameHeadset="missing";
            Check(s.Sync(r,true,Valid).Warning && f.writes.Count==0,"no substitution on missing preset");
            r.GameHeadset="";
            s.Sync(r,true,Valid);
            Check(f.writes.Count==0,"blank preset leaves channel unmanaged");
            r.GameHeadset="Arctis"; r.Speakers="SteelSeries";
            s.Sync(r,true,Valid);
            Check(f.writes.Count==0,"ambiguous output skipped");
            r.Speakers="Realtek";
            Throws<OperationCanceledException>(()=>s.Sync(r,true,()=>false),"pause cancels pending write");
            f.beforeRead=()=>{if(f.routeReads==2) f.game="s";};
            f.routeReads=0;
            Throws<OperationCanceledException>(()=>s.Sync(r,true,Valid),"re-check route before applying");
            f.beforeRead=null; f.game="h"; f.fail=true;
            Throws<IOException>(()=>s.Sync(r,true,Valid),"failed PUT propagates");
            f.fail=false;
            s.Sync(r,true,Valid);
            Check(f.writes.SequenceEqual(new[]{"hg"}),"retry after failed PUT");
            r.ChatSpeakers="音响 ②";
            Check(Json.Read<Rules>(Json.Write(r)).ChatSpeakers==r.ChatSpeakers,"UTF-8 settings roundtrip");
            Check(Json.Read<Preset[]>(Encoding.UTF8.GetBytes("[{\"id\":\"G\",\"virtualAudioDevice\":\"game\",\"name\":\"你好\",\"data\":{\"large\":[1,2]}}]"))[0].name=="你好","ignore DSP fields");
            Check(!EventStream.Relevant("SONAR_EVENT_VOLUME_DATA") && !EventStream.Relevant("SONAR_EVENT_SELECTED_CONFIG_UPDATED") &&
                EventStream.Relevant("SONAR_EVENT_REDIRECTION_STATUS_UPDATE") && EventStream.Relevant("SONAR_EVENT_FALLBACK_UPDATED"),"event filtering");
            Check(Sonar.Validate("http://localhost:1212").Host=="127.0.0.1","pin localhost");
            foreach(var bad in new[]{"https://example.org:1234","http://127.0.0.1@external.example:80","http://127.0.0.1:1/a",
                "file:///etc/hosts","http://127.0.0.1:8123/?query","http://localhost.example:1234"})
                Throws<InvalidDataException>(()=>Sonar.Validate(bad),"reject "+bad);
            Verification();
            Startup();
            Console.WriteLine(count+" tests passed");
        }
        [STAThread] public static void Main(string[] args)
        {
            if (args.Length==0) { Unit(); return; }
            // For the optional integration harness; never linked into the distributed tray executable.
            var rules=new Rules();
            var worker=new Follower(()=>Sonar.DiscoverFrom(args[0]),x=>{
                Console.WriteLine("STATE "+x.State+" "+String.Join(" | ",x.Lines));
                Console.Out.Flush();
            },rules);
            worker.Start();
            string cmd;
            while ((cmd=Console.ReadLine())!=null && cmd!="stop") {
                if (cmd=="fallback") rules=new Rules{CheckPeriodically=true};
                worker.Configure(rules,cmd=="pause");
            }
            worker.Stop();
        }
    }
}
