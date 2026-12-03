"""Render the actual OBS HTML in Edge and check overflow/font behaviour without OBS."""
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import hashlib, html, json, re, subprocess, threading, base64, os, uuid

repo = Path(__file__).resolve().parents[1]
out = repo / '.build' / 'obs-browser-checks'
out.mkdir(parents=True, exist_ok=True)
font = (repo / 'Source/Fonts/Onest-Bold.ttf').read_bytes()
font_id = hashlib.sha256(font).hexdigest() + '.ttf'
source = (repo / 'Launcher/Source/ObsBridge.cs').read_text(encoding='utf-8')
page = source[source.index('<!doctype html>'):source.index('</html>') + 7]
parts = {'cover':(12,12,80,80,16), 'title':(104,12,244,22,16), 'artist':(104,35,244,20,12), 'elapsed':(104,67,90,14,10), 'duration':(258,67,90,14,10), 'bar':(104,86,244,4,16)}
appearance = dict(Width=360, Height=106, Radius=18, Opacity=.97, BorderWidth=1, Shape='rounded', Background='#191821', Border='#494051', Text='#F5F3FA', Secondary='#AAA5B9', Accent='#C4A9F4', Font='Segoe UI', FontId=font_id, GridEnabled=True, GridSize=8,
    Parts={k:dict(zip(('X','Y','Width','Height','FontSize'),v),Visible=True) for k,v in parts.items()})
state = dict(Title='Очень длинное название композиции — полная версия с продолжением', Subtitle='Исполнитель с длинным именем и приглашённые музыканты', Progress=.39, Position=83, Duration=214, Appearance=appearance)
gif = base64.b64decode('R0lGODlhQAAgAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQACgAAACwAAAAAQAAgAAAISwABCBxIsKDBgwgTKlzIsKHDhxAjSpxIsaLFixgzatzIsaPHjyBDihxJsqTJkyhTqlzJsqXLlzBjypxJs6bNmzhz6tzJs6fPnyADAgAh+QQBCgABACwAAAAAQAAgAIEAAP8AAAAAAAAAAAAISwABCBxIsKDBgwgTKlzIsKHDhxAjSpxIsaLFixgzatzIsaPHjyBDihxJsqTJkyhTqlzJsqXLlzBjypxJs6bNmzhz6tzJs6fPnyADAgA7')
photo = (repo / 'player-icon.png').read_bytes()
video_path = Path(os.environ.get('OBS_TEST_VIDEO', out / 'clip.webm'))
video = video_path.read_bytes() if video_path.exists() else None
media = {'a'*64+'.png': (photo,'image/png'), 'b'*64+'.gif': (gif,'image/gif'), 'b'*64+'.gif.poster.png': (photo,'image/png')}
if video: media['c'*64+'.webm'] = (video,'video/webm')
page = page.replace('<script>', '<script>let fixture='+json.dumps(state,ensure_ascii=False)+';window.fetch=async()=>({ok:true,json:async()=>fixture});', 1)
checks = r'''
<script>
setTimeout(async()=>{const results=[];function check(ok,label){if(!ok)throw Error(label);results.push(label);}try{
 await document.fonts.ready;
 check(activeFont?.status==='loaded'&&document.fonts.has(activeFont),'Custom font loads in Chromium from local route');
 const t=title.firstElementChild,s=sub.firstElementChild;
 check(t.getAnimations().length===1&&s.getAnimations().length===1,'Long title and artist both animate');
 const animation=t.getAnimations()[0];animation.pause();animation.currentTime=3000;const transform=getComputedStyle(t).transform;
 check(transform!=='none'&&Number(transform.split(',')[4])<0,'Long text actually moves left');
 await refresh();check(t===title.firstElementChild&&t.getAnimations()[0]===animation&&animation.currentTime===3000,'Polling preserves animation and position');
 const frames=animation.effect.getKeyframes(),overflow=Math.ceil(t.getBoundingClientRect().width-title.clientWidth);
 check(frames[2].transform===`translateX(-${overflow}px)`&&frames[3].transform===frames[2].transform,'Full end of text is revealed with a pause');
 fixture.Title='Коротко';fixture.Subtitle='Автор';await refresh();check(title.firstElementChild.getAnimations().length===0&&sub.firstElementChild.getAnimations().length===0,'Short replacements stop scrolling');
 fixture.Title='Совсем новое очень длинное название — другой трек в музыкальном плеере';await refresh();check(title.firstElementChild.getAnimations().length===1&&title.firstElementChild.getAnimations()[0]!==animation,'New track restarts scrolling');
 fixture.Appearance.Parts.title.Width=850;await refresh();check(title.firstElementChild.getAnimations().length===0,'Wider title stops unnecessary scrolling');
 fixture.Appearance.Parts.title.Width=150;await refresh();check(title.firstElementChild.getAnimations().length===1,'Narrower title restarts scrolling');
 fixture.Appearance.Parts.title.Visible=false;await refresh();check(title.firstElementChild.getAnimations().length===0,'Hidden text does not animate');
 fixture.Appearance.Parts.title.Visible=true;fixture.Appearance.Parts.title.Width=244;fixture.Subtitle='Исполнитель с длинным именем и приглашённые музыканты';await refresh();
 check(!document.querySelector('canvas,svg'),'Editor grid is absent from overlay');
 fixture.Appearance.Shape='circle';fixture.Appearance.Width=360;fixture.Appearance.Height=200;await refresh();check(getComputedStyle(card).borderTopLeftRadius==='50%'&&card.clientWidth===360&&card.clientHeight===200,'Stretched circle renders as ellipse');
 fixture.Appearance.Shape='rounded';fixture.Appearance.Height=106;await refresh();
 fixture.Appearance.MediaId='a'.repeat(64)+'.png';fixture.Appearance.MediaOpacity=.4;fixture.Appearance.Opacity=.35;fixture.Appearance.MediaFit='contain';fixture.Appearance.MediaScale=1.5;fixture.Appearance.MediaX=.2;fixture.Appearance.MediaY=.8;await refresh();
 await new Promise((resolve,reject)=>{if(mediaNode.complete)resolve();else{mediaNode.onload=resolve;mediaNode.onerror=reject;}});
 check(mediaNode.naturalWidth>0,'Imported image actually decodes');layoutMedia();
 check(getComputedStyle(document.getElementById('custom-background')).opacity==='0.35'&&getComputedStyle(mediaNode).opacity==='0.4'&&getComputedStyle(title).opacity==='1','Background opacity is independent from track text');
 const imageNode=mediaNode;await refresh();check(mediaNode===imageNode,'Track polling reuses media node');
 fixture.Appearance.MediaId='b'.repeat(64)+'.gif';fixture.Appearance.MediaAnimate=true;await refresh();
 check(mediaNode.src.endsWith('.gif'),'GIF uses animated source');
 window.dispatchEvent(new CustomEvent('obsSourceVisibleChanged',{detail:{visible:false}}));check(mediaNode.src.endsWith('.poster.png'),'Hidden OBS source replaces GIF with static poster');
 window.dispatchEvent(new CustomEvent('obsSourceVisibleChanged',{detail:{visible:true}}));check(mediaNode.src.endsWith('.gif'),'Visible OBS source resumes GIF');
 fixture.Appearance.MediaAnimate=false;await refresh();check(mediaNode.src.endsWith('.poster.png'),'GIF animation can be disabled');
 if(VIDEO_FIXTURE){
  fixture.Appearance.MediaId='c'.repeat(64)+'.webm';fixture.Appearance.MediaAnimate=true;await refresh();
  await new Promise((resolve,reject)=>{if(mediaNode.readyState>=1)resolve();else{mediaNode.addEventListener('loadedmetadata',resolve,{once:true});mediaNode.addEventListener('error',()=>reject(Error('Video decoder failed')),{once:true});}});
  await mediaNode.play();check(mediaNode.videoWidth>0&&!mediaNode.paused&&mediaNode.loop&&mediaNode.muted,'Real WebM video decodes, plays muted and loops');
  const videoNode=mediaNode;await refresh();check(mediaNode===videoNode,'Track refresh never reloads video');
  window.dispatchEvent(new CustomEvent('obsSourceVisibleChanged',{detail:{visible:false}}));check(mediaNode.paused,'Hidden OBS source pauses video');
  window.dispatchEvent(new CustomEvent('obsSourceVisibleChanged',{detail:{visible:true}}));await mediaNode.play();check(!mediaNode.paused,'Returning OBS source resumes video');
  fixture.Appearance.MediaAnimate=false;await refresh();check(mediaNode.paused,'Video animation can be paused in appearance settings');
 }
 fixture.Appearance.MediaId='';await refresh();check(mediaNode===null&&!document.getElementById('background-media'),'Removing file restores plain background');
 document.body.dataset.test='passed';
 }catch(e){document.body.dataset.test='failed';results.push('FAIL '+e.message);}
 const report=document.createElement('pre');report.id='test-results';report.style.display='none';report.textContent=JSON.stringify(results);document.body.appendChild(report);
},1800);
</script>
'''
page = page.replace('</html>',checks.replace('VIDEO_FIXTURE','true' if video else 'false')+'</html>').encode('utf-8')
class Handler(BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def do_GET(self):
        if self.path.startswith('/font/') and self.path.endswith(font_id): data, mime = font, 'font/ttf'
        elif self.path.startswith('/media/') and self.path.rsplit('/',1)[-1] in media: data,mime = media[self.path.rsplit('/',1)[-1]]
        else: data, mime = page, 'text/html; charset=utf-8'
        self.send_response(200);self.send_header('Content-Type',mime);self.send_header('Content-Length',str(len(data)))
        self.send_header('Content-Security-Policy',"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; media-src 'self'; font-src 'self'; connect-src 'self'; frame-ancestors 'none'")
        self.end_headers();self.wfile.write(data)
server=ThreadingHTTPServer(('127.0.0.1',0),Handler)
threading.Thread(target=server.serve_forever,daemon=True).start()
edge=Path(os.environ.get('OBS_TEST_BROWSER',r'C:\Program Files\Google\Chrome\Application\chrome.exe'))
if not edge.exists(): edge=Path(r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe')
# Video needs a real clock: Chromium's virtual-time budget can outrun native decoding.
import time, urllib.request, websocket
profile=out/('profile-'+uuid.uuid4().hex)
log=(out/'browser.log').open('w',encoding='utf-8')
process=subprocess.Popen([str(edge),'--headless=new','--disable-gpu','--no-first-run','--no-proxy-server','--autoplay-policy=no-user-gesture-required','--remote-debugging-port=0','--user-data-dir='+str(profile),'--window-size=400,180',f'http://127.0.0.1:{server.server_port}/overlay/token/mini-player'],stdout=subprocess.DEVNULL,stderr=log)
connection=None
serial=0
def call(method,params=None):
    global serial
    serial+=1
    connection.send(json.dumps(dict(id=serial,method=method,params=params or {})))
    while True:
        value=json.loads(connection.recv())
        if value.get('id')==serial:
            if 'error' in value: raise RuntimeError(value['error'])
            return value.get('result',{})
def evaluate(expression):
    return call('Runtime.evaluate',dict(expression=expression,returnByValue=True))['result'].get('value')
try:
    deadline=time.monotonic()+15
    port_file=profile/'DevToolsActivePort'
    while True:
        try: port=port_file.read_text().splitlines()[0];break
        except (OSError,IndexError):
            if time.monotonic()>deadline: raise RuntimeError('Browser did not start')
            time.sleep(.1)
    tabs=json.load(urllib.request.build_opener(urllib.request.ProxyHandler({})).open('http://127.0.0.1:'+port+'/json'))
    tab=next(x for x in tabs if x.get('type')=='page')
    connection=websocket.create_connection(tab['webSocketDebuggerUrl'],suppress_origin=True,timeout=10,http_no_proxy=['127.0.0.1','localhost'])
    deadline=time.monotonic()+20
    while time.monotonic()<deadline:
        status=evaluate('document.body?.dataset.test')
        if status in ('passed','failed'): break
        time.sleep(.2)
    rendered=evaluate('document.documentElement.outerHTML')
    (out/'rendered.html').write_text(rendered,encoding='utf-8')
    report=evaluate("document.getElementById('test-results')?.textContent")
    if report:
        for line in json.loads(report): print(('' if line.startswith('FAIL') else 'PASS ')+line)
    shot=call('Page.captureScreenshot',dict(format='png'))
    (out/'overlay.png').write_bytes(base64.b64decode(shot['data']))
    if status!='passed': raise SystemExit('Browser checks failed; see '+str(out/'rendered.html'))
    if not video: print('SKIP real video: set OBS_TEST_VIDEO to a WebM test clip')
finally:
    if connection:
        try: call('Browser.close')
        except Exception: pass
        connection.close()
    try: process.wait(timeout=5)
    except subprocess.TimeoutExpired: process.kill();process.wait()
    log.close();server.shutdown()
