"""Optional end-to-end harness. Requires Python 3.10+, aiohttp, openssl, and the compiled test driver.
Run: python tests/integration.py path/to/Test.exe [--slow]. No live GG server needed.
"""
import asyncio, json, os, pathlib, ssl, subprocess, sys, tempfile, shutil
from aiohttp import web

async def serve(handler, tls=None):
    app=web.Application()
    app.router.add_route('*','/{tail:.*}',handler)
    runner=web.AppRunner(app,shutdown_timeout=0.3)
    await runner.setup()
    site=web.TCPSite(runner,'127.0.0.1',0,ssl_context=tls)
    await site.start()
    return runner, '127.0.0.1:'+str(runner.addresses[0][1])

async def wait_for(predicate, message, seconds=8):
    for _ in range(round(seconds*20)):
        if predicate():
            print('PASS',message,flush=True)
            return
        await asyncio.sleep(0.05)
    raise AssertionError(message)

async def test(folder, testexe, slow):
    directory=pathlib.Path(folder)
    cert=directory/'test.crt'
    key=directory/'test.key'
    subprocess.run(['openssl','req','-x509','-newkey','rsa:2048','-nodes','-keyout',str(key),
                    '-out',str(cert),'-days','1','-subj','/CN=localhost'],stderr=subprocess.DEVNULL,check=True)
    tls=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain(cert,key)
    core=directory/'coreProps.json'
    endpoints={'game':'h','chat':'h','media':'s','mic':'i'}
    selected={'game':'hg','chatRender':'hc','media':'other'}
    devices=[dict(id=k, friendlyName=v, dataFlow='render', isVad=False)
             for k,v in [('s','扬声器 (Realtek(R) Audio)'),('h','耳机 (Arctis Nova 5)'),('tv','HDMI')]]
    configs=[dict(id=x+y,name=label,virtualAudioDevice=ch,data={'EQ':{'gain':0.5}})
             for x,label in [('h','Arctis'),('s','Edifier')] for y,ch in [('g','game'),('c','chatRender')]]
    calls,changes,sockets=[],[],[]
    async def sonar(req):
        path=req.path
        calls.append((req.method,path))
        if path=='/sock':
            ws=web.WebSocketResponse()
            await ws.prepare(req)
            sockets.append(ws)
            async for _ in ws: pass
            return ws
        if path=='/mode': return web.json_response('classic')
        if path=='/audioDevices':return web.json_response(devices)
        if path=='/classicRedirections':
            return web.json_response([dict(id=c,deviceId=d,isRunning=True) for c,d in endpoints.items()])
        if path=='/configs':return web.json_response(configs)
        if path=='/configs/selected':
            return web.json_response([x for x in configs if x['id'] in selected.values()])
        if req.method=='PUT' and path.endswith('/select'):
            target=path.split('/')[2]
            preset=next(p for p in configs if p['id']==target)
            selected[preset['virtualAudioDevice']]=target
            changes.append(target)
            return web.Response(status=204)
        raise web.HTTPNotFound()
    async def discovery(req):
        assert req.path=='/subApps'
        return web.json_response({'subApps':{'sonar':{'isRunning':True,'metadata':{'webServerAddress':'http://'+port}}}})
    async def push(event='SONAR_EVENT_REDIRECTION_STATUS_UPDATE'):
        await sockets[-1].send_json({'event':event,'data':None})
    gg,address=await serve(discovery,tls)
    core.write_text(json.dumps({'ggEncryptedAddress':address}),encoding='utf-8')
    server,port=await serve(sonar)
    cmd=[testexe] if os.name=='nt' else [shutil.which('mono-sgen') or 'mono',testexe]
    proc=await asyncio.create_subprocess_exec(*cmd,str(core),stdin=asyncio.subprocess.PIPE)
    try:
        await wait_for(lambda: sockets and ('GET','/configs/selected') in calls,'TLS discovery, WebSocket, initial sync')
        await asyncio.sleep(.2)
        assert not changes
        baseline=len(calls)
        for _ in range(12): await push('SONAR_EVENT_VOLUME_DATA')
        await asyncio.sleep(3.4)
        assert baseline==len(calls),calls
        print('PASS idle, no HTTP reads or writes for volume events')
        endpoints.update(game='s',chat='s')
        for _ in range(10): await push('SONAR_EVENT_FALLBACK_UPDATED')
        await wait_for(lambda: changes==['sg','sc'],'speaker transition and burst suppression')
        await asyncio.sleep(1.9)
        assert len(changes)==2 and calls.count(('GET','/configs'))==1
        last_put=max(i for i,c in enumerate(calls) if c[0]=='PUT')
        assert calls[last_put+1:].count(('GET','/configs/selected'))==1,calls
        print('PASS grouped readback after both writes')
        baseline=len(calls)
        await asyncio.sleep(3.2)
        assert len(calls)==baseline, calls
        print('PASS no idle HTTP after settling')
        await push('SONAR_EVENT_DEVICE_STATUS_UPDATE')
        await asyncio.sleep(.73)
        endpoints.update(game='h',chat='h')
        await wait_for(lambda: changes[-2:]==['hg','hc'],'late route after early device event')
        await asyncio.sleep(.35)
        old=server
        server,port=await serve(sonar)
        endpoints.update(game='s',chat='s')
        await sockets[-1].close()
        await old.cleanup()
        await wait_for(lambda: len(sockets)>=2 and changes[-2:]==['sg','sc'],'rediscovery after GG port change',12)
        proc.stdin.write(b'pause\n')
        await proc.stdin.drain()
        await asyncio.sleep(.6)
        baseline=len(calls)
        endpoints.update(game='h',chat='h')
        await asyncio.sleep(.6)
        assert baseline==len(calls)
        proc.stdin.write(b'resume\n')
        await proc.stdin.drain()
        await wait_for(lambda: len(sockets)>=3 and changes[-2:]==['hg','hc'],'pause and resume')
        if slow:
            proc.stdin.write(b'fallback\n')
            await proc.stdin.drain()
            await wait_for(lambda:len(sockets)>=4,'compatibility mode')
            await asyncio.sleep(.8)
            endpoints.update(game='s',chat='s') # simulate a missed event
            await wait_for(lambda:changes[-2:]==['sg','sc'],'30 s fallback for missed notifications',34)
        assert selected['media']=='other'
        print('PASS media untouched, writes:',changes)
    finally:
        if proc.returncode is None:
            proc.stdin.write(b'stop\n')
            await proc.stdin.drain()
            await asyncio.wait_for(proc.wait(),8)
        await server.cleanup()
        await gg.cleanup()

if __name__=='__main__':
    with tempfile.TemporaryDirectory() as tmp:
        asyncio.run(test(tmp,sys.argv[1],'--slow' in sys.argv))
