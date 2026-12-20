"""Signal Trace geometry test and standalone import bridge checks using local Edge."""
from test_ui import serve, sync_playwright, BRIDGE, mocked
import json
with serve() as url, sync_playwright() as pw:
    browser=pw.chromium.launch(channel='msedge',headless=True)
    page=browser.new_page(viewport={'width':1080,'height':736})
    errors=[]
    page.on("pageerror",lambda e:errors.append(str(e)))
    page.add_init_script(BRIDGE)
    page.goto(url)
    fixture=mocked('zh',True)
    fixture['state'].update(standalone=True,active=False,sources=[],port=38471,mode='proxy',nodes=[],node='')
    page.evaluate('d=>window.__testHost.send(d)',fixture)
    page.locator('#choose').click()
    page.locator('#feed').fill('http://invalid.example')
    page.locator('#doImport').click()
    assert 'HTTPS' in page.locator('#sourceMsg').inner_text()
    page.locator('#feed').fill('https://example.invalid/profile')
    page.locator('#doImport').click()
    assert page.evaluate('window.__testHost.calls.at(-1).action')=='subscribe'
    page.evaluate("window.__testHost.send({kind:'importError',text:'test'})")
    page.locator('[data-source=paste]').click()
    page.locator('#rawNodes').fill('ss://test')
    page.locator('#doImport').click()
    assert page.evaluate('window.__testHost.calls.at(-1).action')=='paste'
    page.evaluate("window.__testHost.send({kind:'imported'})")
    page.locator('#tab-home').click()
    page.wait_for_timeout(500)
    page.locator('#chart').hover()
    result=page.evaluate("""()=>{
      const old=ctx.arc, curve=Path2D.prototype.bezierCurveTo;
      const run=hover=>{
        const rows=[];clearTrace();startedAt=100;
        live=true;lastX=hover?235:null;lanes=[0,0];lastPaint=0;
        let points=[],arcs=[];
        ctx.arc=function(x,y,r){if(r===3.5)arcs.push([x,y])};
        Path2D.prototype.bezierCurveTo=function(a,b,c,d,x,y){points.push(x);return curve.apply(this,arguments)};
        for(let i=0;i<482;i++){
          const now=100+i*1000/60;
          if(i%60===0)samples.push({at:now,down:2000+i*4,up:3000-i*2,clock:String(i)});
          points=[];arcs=[];nextFrame=0;
          paintTrace(now);cancelAnimationFrame(traceFrame);
          if(i>155)rows.push([points[0],arcs[0][0],arcs[0][1]]);
        }
        return rows;
      };
      const a=run(false),b=run(true);ctx.arc=old;Path2D.prototype.bezierCurveTo=curve;
      return {frames:b.length,identical:JSON.stringify(a)===JSON.stringify(b),
      fixedRight:new Set(b.map(r=>r[1])).size===1,
      scrolling:b.slice(1).every((r,i)=>r[0]<b[i][0]),
      noReverse:b.slice(1).every((r,i)=>r[2]<=b[i][2]+0.001)};
    }""")
    print(json.dumps(result))
    assert result['frames']>300 and all(result.values()) and not errors,errors
    browser.close()

