using System;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SonarEQ
{
    // Read only the fields used by the switcher. Sonar presets include a large DSP payload.
    [DataContract] internal sealed class Core {
        [DataMember] public string ggEncryptedAddress;
    }
    [DataContract] internal sealed class Apps {
        [DataMember] public SubApps subApps;
    }
    [DataContract] internal sealed class SubApps {
        [DataMember] public SonarApp sonar;
    }
    [DataContract] internal sealed class SonarApp {
        [DataMember] public Metadata metadata;
        [DataMember] public bool? isRunning;
    }
    [DataContract] internal sealed class Metadata {
        [DataMember] public string webServerAddress;
    }
    [DataContract] internal sealed class Output {
        [DataMember] public string id;
        [DataMember] public string friendlyName;
        [DataMember] public string dataFlow;
        [DataMember] public bool isVad;
    }
    [DataContract] internal sealed class Route {
        [DataMember] public string id;
        [DataMember] public string deviceId;
    }
    [DataContract] internal sealed class Preset {
        [DataMember] public string id;
        [DataMember] public string name;
        [DataMember] public string virtualAudioDevice;
    }
    [DataContract] internal sealed class Notice {
        [DataMember(Name="event")] public string Kind;
    }

    internal static class Json
    {
        public static T Read<T>(byte[] bytes)
        {
            int start = (bytes.Length>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191) ? 3 : 0;
            using (var data = new MemoryStream(bytes, start, bytes.Length-start, false))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(data);
        }
        public static byte[] Write<T>(T item)
        {
            using (var data = new MemoryStream()) {
                new DataContractJsonSerializer(typeof(T)).WriteObject(data, item);
                return data.ToArray();
            }
        }
    }

    internal interface ISonar
    {
        string Mode();
        Route[] Routes();
        Output[] Outputs();
        Preset[] Presets();
        Preset[] Selected();
        void Select(string id);
    }

    internal sealed class Sonar : ISonar
    {
        internal readonly Uri Root;
        internal Sonar(string address) { Root = Validate(address); }
        internal static Uri Validate(string address)
        {
            Uri u;
            if (!Uri.TryCreate(address, UriKind.Absolute, out u) ||
                (u.Scheme!="http" && u.Scheme!="https") ||
                (u.Host!="127.0.0.1" && u.Host!="localhost" && u.Host!="[::1]") ||
                !u.IsLoopback || u.UserInfo.Length!=0 || u.Port<1 || u.AbsolutePath!="/" ||
                u.Fragment.Length!=0 || u.Query.Length!=0)
                throw new InvalidDataException(L.T("GG 返回的地址不是有效的本机地址。","Invalid GG loopback address."));
            // Reconstruct instead of letting an untrusted path or host name travel further.
            return new UriBuilder(u.Scheme, u.Host=="localhost" ? "127.0.0.1" : u.Host, u.Port).Uri;
        }
        internal static Sonar Discover()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SteelSeries", "GG", "coreProps.json");
            return DiscoverFrom(path);
        }
        internal static Sonar DiscoverFrom(string path)
        {
            if (!File.Exists(path)) throw new IOException(L.T("请打开 SteelSeries GG，并启用 Sonar。","Start SteelSeries GG and enable Sonar."));
            Core core = Json.Read<Core>(File.ReadAllBytes(path));
            string host = core == null ? null : core.ggEncryptedAddress;
            if (String.IsNullOrWhiteSpace(host)) throw new IOException(L.T("GG 尚未就绪。","GG is starting."));
            var gg = Validate(host.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ? host : "https://"+host);
            var apps = Json.Read<Apps>(Request(gg, "subApps", false));
            var app = apps == null || apps.subApps == null ? null : apps.subApps.sonar;
            if (app==null || app.isRunning==false || app.metadata==null ||
                String.IsNullOrWhiteSpace(app.metadata.webServerAddress))
                throw new IOException(L.T("请在 GG 中启用 Sonar。","Enable Sonar in GG."));
            return new Sonar(app.metadata.webServerAddress);
        }
        private static byte[] Request(Uri root, string path, bool put)
        {
            var request = WebRequest.CreateHttp(new Uri(root,path));
            request.AllowAutoRedirect = false;
            request.Proxy = null;
            request.Timeout = 5000;
            request.ReadWriteTimeout = 5000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            // GG issues a self-signed certificate on the loopback port. No system-wide callback.
            if (root.Scheme=="https")
                request.ServerCertificateValidationCallback = delegate { return request.RequestUri.IsLoopback; };
            if (put) { request.Method = "PUT"; request.ContentLength=0; }
            try {
                using (var response = (HttpWebResponse)request.GetResponse()) {
                    int status = (int)response.StatusCode;
                    if (status<200 || status>=300) throw new IOException("HTTP "+status+" /"+path);
                    if (put) return null;
                    using (var input = response.GetResponseStream())
                    using (var data = new MemoryStream()) {
                        var buf = new byte[16384];
                        int n;
                        while ((n=input.Read(buf,0,buf.Length))>0) {
                            if (data.Length+n>32*1024*1024) throw new IOException(L.T("GG 返回内容过大。","GG response too large."));
                            data.Write(buf,0,n);
                        }
                        return data.ToArray();
                    }
                }
            } catch (WebException ex) {
                using (var response=ex.Response as HttpWebResponse) {
                    string reason = response == null ? ex.Status.ToString() : "HTTP "+(int)response.StatusCode;
                    throw new IOException("GG /"+path.Split('/')[0]+" · "+reason,ex);
                }
            }
        }
        private T Get<T>(string path) where T:class
        {
            T result = Json.Read<T>(Request(Root,path,false));
            if (result==null) throw new InvalidDataException("GG /"+path+L.T(" 无数据。"," returned no data."));
            return result;
        }
        public string Mode() { return Get<string>("mode"); }
        public Route[] Routes() { return Get<Route[]>("classicRedirections"); }
        public Output[] Outputs() { return Get<Output[]>("audioDevices"); }
        public Preset[] Presets() { return Get<Preset[]>("configs"); }
        public Preset[] Selected() { return Get<Preset[]>("configs/selected"); }
        public void Select(string id)
        {
            if (String.IsNullOrWhiteSpace(id) || id.Length>160 || id=="." || id==".." ||
                id.IndexOfAny(new[]{'/','\\','?','#','%'})!=-1)
                throw new InvalidDataException(L.T("预设 ID 无效。","Invalid preset ID."));
            Request(Root,"configs/"+Uri.EscapeDataString(id)+"/select",true);
        }
    }

    // Each connection lives for one GG session. No timers or network reads for battery status.
    internal sealed class EventStream : IDisposable
    {
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Action signal;
        readonly Action lost;
        internal EventStream(Action signal, Action lost) { this.signal=signal; this.lost=lost; }
        internal void Start(Uri root)
        {
            var url = new UriBuilder(root) { Scheme=root.Scheme=="https"?"wss":"ws", Port=root.Port, Path="/sock" }.Uri;
            socket.Options.Proxy = new WebProxy();
            socket.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan;
            using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)) {
                timeout.CancelAfter(4500);
                socket.ConnectAsync(url,timeout.Token).GetAwaiter().GetResult();
            }
            Task.Run((Func<Task>)Listen);
        }
        internal static bool Relevant(string key)
        {
            switch(key) {
                case "SONAR_EVENT_REDIRECTION_STATUS_UPDATE":
                case "SONAR_EVENT_DEVICE_STATUS_UPDATE":
                case "SONAR_EVENT_DEVICE_DEFAULT_UPDATE":
                case "SONAR_EVENT_FALLBACK_UPDATED":
                case "EVENT_SONAR_STATUS": return true;
                default: return false;
            }
        }
        async Task Listen()
        {
            try {
                CancellationToken token=stop.Token;
                var buf=new ArraySegment<byte>(new byte[8192]);
                using (var frame=new MemoryStream()) {
                    while (!token.IsCancellationRequested) {
                        var part=await socket.ReceiveAsync(buf,token).ConfigureAwait(false);
                        if (part.MessageType==WebSocketMessageType.Close) return;
                        if (frame.Length+part.Count>4*1024*1024) throw new IOException(L.T("GG 事件过大。","GG event too large."));
                        frame.Write(buf.Array,0,part.Count);
                        if (!part.EndOfMessage) continue;
                        try {
                            var msg=Json.Read<Notice>(frame.ToArray());
                            if (msg!=null && Relevant(msg.Kind)) signal();
                        } catch (SerializationException) { /* tolerate unknown payloads */ }
                        frame.SetLength(0);
                    }
                }
            } catch (Exception) { /* worker owns rediscovery */ }
            finally { if (!stop.IsCancellationRequested) lost(); }
        }
        public void Dispose()
        {
            stop.Cancel();
            socket.Abort();
            socket.Dispose();
            stop.Dispose();
        }
    }
}
