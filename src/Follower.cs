using System;
using System.Threading;
using System.IO;
using System.Diagnostics;

namespace SonarEQ
{
    internal sealed class Follower
    {
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Func<Sonar> discover;
        readonly Action<Report> publish;
        readonly Thread worker;
        volatile Rules rules;
        volatile bool paused, stopping;
        int revision;
        int backoff=1;

        internal Follower(Func<Sonar> discover, Action<Report> publish, Rules initial)
        {
            this.discover=discover;
            this.publish=publish;
            rules=initial;
            worker=new Thread(Run) { IsBackground=true, Name="Sonar EQ" };
        }

        internal void Start() { worker.Start(); }
        internal void Configure(Rules next, bool pause)
        {
            rules=next;
            paused=pause;
            Interlocked.Increment(ref revision);
            wake.Set();
        }
        internal void Stop()
        {
            stopping=true;
            wake.Set();
            worker.Join(250);
        }
        bool Current(int version)
        {
            return !stopping && !paused && Volatile.Read(ref revision)==version;
        }
        void Run()
        {
            while (!stopping) {
                int version=Volatile.Read(ref revision);
                if (paused) { wake.WaitOne(); continue; }
                try {
                    Session(version,rules);
                } catch (Exception e) {
                    if (!Current(version)) continue;
                    string reason=e is IOException ? e.Message : e.GetType().Name+" · "+e.Message;
                    publish(new Report{ State=L.T("等待 GG  ·  ","Waiting for GG  ·  ")+reason, Warning=true });
                    wake.WaitOne(backoff*1000);
                    backoff=Math.Min(30,backoff*2);
                }
            }
        }

        // Only the worker writes to GG. Replace the session on resume, new settings, or loss of GG.
        void Session(int version, Rules active)
        {
            Sonar api=discover();
            if (!Current(version)) return;
            var matcher=new Switcher(api);
            int lost=0, signal=0;
            bool watching=true;
            using (var events=new EventStream(
                delegate { Interlocked.Exchange(ref signal,1); wake.Set(); },
                delegate { Interlocked.Exchange(ref lost,1); wake.Set(); })) {
                try { events.Start(api.Root); }
                catch (Exception) { watching=false; }
                if (!Current(version)) return;
                Func<bool> valid=delegate { return Current(version) && Volatile.Read(ref lost)==0; };
                var clock=Stopwatch.StartNew();
                bool fallback=active!=null && active.CheckPeriodically;
                long checkAt=fallback ? 30000 : long.MaxValue;
                long runAt=0,settleAt=long.MaxValue;
                bool first=true;
                while (Current(version)) {
                    if (Volatile.Read(ref lost)!=0) throw new IOException(L.T("Sonar 已断开，正在重新连接。","Reconnecting to Sonar."));
                    long now=clock.ElapsedMilliseconds;
                    if (Interlocked.Exchange(ref signal,0)!=0) {
                        // Coalesce the burst of fallback / device / redirection events.
                        runAt=Math.Min(runAt,now+400);
                        settleAt=now+1700; // some GG builds notify before routing finishes
                    }
                    if (now>=checkAt || now>=runAt || now>=settleAt) {
                        if (now>=checkAt) checkAt=now+30000;
                        if (now>=runAt) runAt=long.MaxValue;
                        if (now>=settleAt) settleAt=long.MaxValue;
                        try {
                            Report report=matcher.Sync(active,first,valid);
                            first=false;
                            backoff=1;
                            if (report!=null && valid()) {
                                if (!watching) {
                                    report.Warning=true;
                                    report.State=fallback ? L.T("通知未连接，正在每 30 秒核对一次","Events offline. Checking GG every 30 seconds.") :
                                        L.T("通知未连接，当前仅手动同步。可启用下方兼容模式。","Events offline. Sync manually or enable compatibility mode.");
                                } else if (!report.Warning && active!=null) {
                                    report.State+="  ·  "+(fallback ? L.T("通知 + 30 秒核对","Events + 30 s checks") : L.T("监听 GG 通知","Listening for events"));
                                }
                                publish(report);
                            }
                        } catch (OperationCanceledException) {
                            if (Current(version)) runAt=clock.ElapsedMilliseconds+400;
                        }
                        continue;
                    }
                    long due=Math.Min(checkAt,Math.Min(runAt,settleAt));
                    wake.WaitOne(due==long.MaxValue ? Timeout.Infinite : (int)Math.Min(30000,due-now));
                }
            }
        }
    }
}
