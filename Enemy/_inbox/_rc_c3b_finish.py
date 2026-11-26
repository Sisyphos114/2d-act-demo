# -*- coding: utf-8 -*-
"""连招3 v2 后续：补确认卡 → 等出片 → 页面内 fetch 落盘"""
import asyncio, sys, os, base64, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp, _gen_ai as G

OUT = r"E:\Unity\Project\2D ACT Demo\Enemy\_outbox\浣熊浪人\_draft\rc_combo3_v2.mp4"
TAG = "rc_combo3b"

JS_SAFE = """(() => {
  const bs=[...document.querySelectorAll('button, [role="button"]')]
    .filter(b=>{const t=(b.innerText||'').trim(); return t==='确认' && b.offsetParent!==null;});
  if(!bs.length) return 'none';
  bs[bs.length-1].click(); return 'clicked';
})()"""

JS_GET_SRC = """(() => { const vs=[...document.querySelectorAll('video')]; for(const v of vs) if(v.currentSrc) return v.currentSrc; return ''; })()"""

JS_FETCH_B64 = """(async () => {
  const v=[...document.querySelectorAll('video')].find(v=>v.currentSrc);
  if(!v) return 'NO_VIDEO';
  const res = await fetch(v.currentSrc);
  if(!res.ok) return 'FETCH_FAIL_'+res.status;
  const buf = await (await res.blob()).arrayBuffer();
  let bin=''; const bytes=new Uint8Array(buf); const CH=0x8000;
  for(let i=0;i<bytes.length;i+=CH){ bin += String.fromCharCode.apply(null, bytes.subarray(i,i+CH)); }
  return 'B64:'+btoa(bin);
})()"""


async def main():
    async with _cdp.CDP() as c:
        t0 = time.time()
        confirmed = False
        while time.time() - t0 < 360:
            txt = await c.js("document.body.innerText") or ""
            if "安全确认" in txt:
                print("safe-confirm modal:", await c.js(JS_SAFE), flush=True)
                await asyncio.sleep(2)
                continue
            if "视频生成参数确认" in txt and not confirmed:
                print("param card -> 补确认", flush=True)
                await c.js("""(() => {const ed=document.querySelector('textarea, [contenteditable="true"]'); if(ed){ed.focus();} return !!ed;})()""")
                await c.js("""(() => {
                  const ed=document.querySelector('textarea, [contenteditable="true"]');
                  if(!ed) return false;
                  if(ed.tagName==='TEXTAREA'){ ed.value='确认'; ed.dispatchEvent(new Event('input',{bubbles:true})); }
                  else { ed.focus(); document.execCommand('insertText', false, '确认'); }
                  return true;
                })()""")
                await asyncio.sleep(1.5)
                await c.js("""(() => {const bs=[...document.querySelectorAll('button')].filter(b=>(b.getAttribute('aria-label')||'')==='发送'); if(!bs.length) return 'no'; bs[bs.length-1].click(); return 'ok';})()""")
                confirmed = True
                await asyncio.sleep(6)
                continue
            if "视频生成好了" in txt:
                print("DONE at", int(time.time() - t0), "s", flush=True)
                break
            print(f"  … {int(time.time()-t0)}s", flush=True)
            await asyncio.sleep(10)
        else:
            print("TIMEOUT", flush=True)
            await c.shot(os.path.join(G.SHOTS, TAG + "_timeout.png"))
            return
        r = await c.js(JS_FETCH_B64, await_=True, timeout=180)
        if str(r).startswith("B64:"):
            data = base64.b64decode(r[4:])
            open(OUT, "wb").write(data)
            print("saved", OUT, len(data), flush=True)
        else:
            print("fetch fail:", str(r)[:120], flush=True)
            print("src:", await c.js(JS_GET_SRC), flush=True)


asyncio.run(main())
