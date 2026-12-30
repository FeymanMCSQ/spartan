import {chromium} from 'playwright-core'
import {test,before,after} from 'node:test'
import assert from 'node:assert/strict'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'

let browser
const root=process.env.SPARTAN_WEB || 'bin/Debug/net9.0-windows/win-x64/web'
before(async()=>{browser=await chromium.launch({channel:'chrome',headless:true})})
after(async()=>await browser?.close())
test('Gemini offers recovery only for a stalled response and never retries automatically',async()=>{
  const p=await browser.newPage()
  let loads=0
  await p.clock.install()
  await p.addInitScript({path:path.join(root,'gemini-recovery.js')})
  await p.addInitScript({path:path.join(root,'guard.js')})
  await p.route('**/*',r=>{
    if(r.request().isNavigationRequest())loads++
    return r.fulfill({contentType:'text/html',body:`<div contenteditable="true" role="textbox"></div>
      <button aria-label="Send message">Send</button><button hidden aria-label="Stop response">Stop</button>
      <script>
        window.sent=0
        const [send,stop]=document.querySelectorAll('button')
        send.onclick=()=>{
          sent++
          stop.hidden=false
          document.body.insertAdjacentHTML('beforeend','<user-query><span class="query-text">example</span></user-query><model-response><message-content></message-content></model-response>')
        }
      </script>`})
  })
  try {
    await p.goto('https://gemini.google.com/app')
    const wait=p.getByRole('button',{name:'Keep waiting'})
    const reload=p.getByRole('button',{name:'Reload chat…'})
    const confirm=p.getByRole('button',{name:'Confirm reload'})
    await p.getByText('Send',{exact:true}).click()
    await p.clock.runFor(43000)
    assert.equal(await wait.count(),0)
    await p.clock.runFor(5000)
    assert.equal(await wait.count(),1)
    assert.equal(await reload.count(),0)
    await p.evaluate(()=>Object.defineProperty(navigator,'clipboard',{value:{
      writeText:async text=>{window.copied=text}
    }}))
    await p.getByRole('button',{name:'Copy prompt'}).click()
    assert.equal(await p.evaluate(()=>window.copied),'example')
    await wait.click()
    await p.clock.runFor(70000)
    assert.equal(await wait.count(),0)
    await p.evaluate(()=>history.pushState({},'','/app/abc123'))
    await p.getByText('Send',{exact:true}).click()
    await p.clock.runFor(47000)
    await reload.click()
    await p.getByRole('textbox').fill('unfinished draft')
    await confirm.click()
    assert.equal(loads,1)
    assert.equal(await p.evaluate(()=>sent),2)
    await p.getByRole('textbox').fill('')
    await p.locator('message-content').last().evaluate(el=>el.textContent='stream resumes')
    await p.clock.runFor(1500)
    assert.equal(await wait.count(),0)
    await p.clock.runFor(47000)
    await reload.click()
    await confirm.click()
    await p.waitForLoadState()
    assert.equal(loads,2)
    assert.equal(await p.evaluate(()=>sent),0)
    await p.evaluate(()=>{
      document.querySelector('[role=textbox]').onkeydown=()=>document.querySelector('button').click()
    })
    await p.getByRole('textbox').press('Enter')
    await p.clock.runFor(47000)
    assert.equal(await wait.count(),1)
    await p.evaluate(()=>history.pushState({},'','/app/new-chat'))
    await p.clock.runFor(1500)
    assert.equal(await wait.count(),0)
  } finally {await p.close()}
})
for (const [site,label] of [['chatgpt.com','Start Voice'],['gemini.google.com','Use microphone']]) {
  test(site+' Voice uses only the visible start control after permission, never sends text or double clicks',async()=>{
    const p=await browser.newPage()
    const voice=fs.readFileSync(path.join(root,'voice.js'),'utf8')
    await p.addInitScript({path:path.join(root,'guard.js')})
    await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:
      '<button>New chat</button><button id="start" aria-label="'+label+'"></button>'+
      '<button hidden aria-label="'+label+'"></button><button aria-label="Send"></button><button aria-label="Stop voice"></button>'}))
    await p.goto('https://'+site+(site==='chatgpt.com'?'/':'/app'))
    await p.evaluate(()=>{
      window.hits=[]
      navigator.permissions.query=async()=>({state:window.access})
      window.access='prompt'
      document.addEventListener('click',e=>{
        window.hits.push(e.target.id)
        e.target.setAttribute('aria-label','Stop voice')
      })
    })
    assert.equal(await p.evaluate(voice),'prompt')
    await p.evaluate(()=>window.access='denied')
    assert.equal(await p.evaluate(voice),'denied')
    await p.evaluate(()=>{window.access='granted';document.querySelector('#start').disabled=true})
    assert.equal(await p.evaluate(voice),'disabled')
    assert.deepEqual(await p.evaluate(()=>window.hits),[])
    await p.evaluate(()=>document.querySelector('#start').disabled=false)
    await p.evaluate(()=>window.spartanCheckOnly=true)
    assert.equal(await p.evaluate(voice),'available')
    assert.deepEqual(await p.evaluate(()=>window.hits),[])
    await p.evaluate(()=>window.spartanCheckOnly=false)
    assert.equal(await p.evaluate(voice),'changed')
    assert.equal(await p.evaluate(voice),'missing')
    assert.deepEqual(await p.evaluate(()=>window.hits),['start'])
    await p.close()
  })
}
test('streamed text and reply subtrees do not trigger control scans, while text-only temporary controls remain blocked',async()=>{
  const p=await browser.newPage()
  await p.addInitScript({path:path.join(root,'guard.js')})
  await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:'<button>New chat</button><model-response><message-content></message-content></model-response><button id="late">Other</button>'}))
  await p.goto('https://gemini.google.com/app')
  const scans=await p.evaluate(async()=>{
    const answer=document.querySelector('message-content')
    let count=0
    const original=Element.prototype.querySelectorAll
    Element.prototype.querySelectorAll=function(...args){count++;return original.apply(this,args)}
    for(let i=0;i<200;i++){
      const block=document.createElement('div')
      block.innerHTML='<p><span>chunk '+i+'</span></p>'
      answer.append(block)
      await Promise.resolve()
    }
    document.querySelector('#late').firstChild.data='Temporary chat'
    return count
  })
  assert.equal(scans,0)
  assert.equal(await p.isVisible('#late'),false)
  await p.close()
})
async function local(hash='',host=browser) {
  const p=await host.newPage()
  p.setDefaultTimeout(15000)
  p.on('pageerror',e=>console.error(e.message))
  p.on('console',m=>{if(m.type()==='error') console.error(m.text())})
  await p.route('**/*',route=>{
    const file=path.join(root,new URL(route.request().url()).pathname)
    return fs.existsSync(file)?route.fulfill({path:file,...(file.endsWith('.mjs')?{contentType:'application/javascript'}:{})}):route.abort()
  })
  await p.goto('https://spartan.test/index.html'+hash)
  return p
}
function sample(){
  const objects=['<< /Type /Catalog /Pages 2 0 R >>','<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>',
    ...[6,7].map(i=>'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 500 700] /Resources << /Font << /F1 5 0 R >> >> /Contents '+i+' 0 R >>'),
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    ...['Preface','Linear algebra'].map(t=>{
      const s='BT /F1 22 Tf 40 560 Td ('+t+') Tj ET\n'
      return '<< /Length '+s.length+' >>\nstream\n'+s+'endstream'
    })]
  let pdf='%PDF-1.4\n',xref='xref\n0 8\n0000000000 65535 f \n'
  for(const [i,obj] of objects.entries()){
    xref+=String(pdf.length).padStart(10,'0')+' 00000 n \n'
    pdf+=(i+1)+' 0 obj\n'+obj+'\nendobj\n'
  }
  return Buffer.from(pdf+xref+'trailer\n<< /Size 8 /Root 1 0 R >>\nstartxref\n'+pdf.length+'\n%%EOF')
}
test('PDF import, collection, rendering, search, resume and removal',async()=>{
  const p=await local()
  await p.waitForSelector('#empty')
  assert.equal(await p.locator('#filter').isVisible(),false)
  const chooser=p.waitForEvent('filechooser')
  await p.getByRole('button',{name:'Import PDFs'}).press('Enter')
  await (await chooser).setFiles({name:'Notes.pdf',mimeType:'application/pdf',buffer:sample()})
  await p.waitForSelector('#filter')
  assert.equal(await p.innerText('#count'),'1 document')
  await p.fill('.row input','Math')
  await p.locator('.row input').blur()
  await p.selectOption('select','Math')
  await p.getByText('Notes.pdf').click()
  await p.waitForSelector('#sheet canvas')
  await p.fill('#find','algebra')
  await p.click('#search')
  await p.waitForSelector('mark')
  assert.equal(await p.inputValue('#page'),'2')
  assert.equal(await p.innerText('#status'),'1 / 1')
  await p.reload()
  await p.waitForSelector('#sheet canvas')
  assert.equal(await p.inputValue('#page'),'2')
  await p.click('#back')
  assert.equal(await p.inputValue('.row input'),'Math')
  p.on('dialog',d=>d.accept())
  await p.getByText('Remove').click()
  await p.waitForSelector('.row',{state:'detached'})
  await p.close()
})
test('focus library cannot open a Windows file dialog',async()=>{
  const p=await local('#study')
  await p.waitForSelector('#empty')
  assert.equal(await p.locator('.upload').count(),0)
  assert.equal(await p.locator('input[type=file]').count(),0)
  await p.close()
})
test('whiteboard strokes persist, erase, undo, redo, pan and zoom',async()=>{
  const p=await local('#whiteboard')
  await p.waitForSelector('#pen.active')
  const ink=async()=>p.evaluate(()=>document.querySelector('canvas').getContext('2d').getImageData(0,0,800,300).data.some(x=>x))
  async function stroke(){
    await p.mouse.move(100,180);await p.mouse.down();await p.mouse.move(350,180,{steps:24});await p.mouse.up()
  }
  await stroke()
  assert.ok(await ink())
  await p.reload()
  await p.waitForSelector('#pen.active')
  await p.waitForFunction(()=>document.querySelector('canvas').width>300)
  assert.ok(await ink())
  await p.click('#erase');await stroke();assert.ok(!await ink())
  await p.click('#undo');assert.ok(await ink())
  await p.click('#redo');assert.ok(!await ink())
  await p.click('#undo');await p.click('#pan');await stroke()
  await p.click('#in');assert.equal(await p.innerText('#home'),'125%')
  await p.click('#home');assert.ok(await ink())
  await p.close()
})
const saved=async p=>p.waitForFunction(()=>document.querySelector('#saved')?.textContent==='Saved')
async function drawLine(p,y=200){
  await p.mouse.move(80,y)
  await p.mouse.down()
  await p.mouse.move(260,y,{steps:12})
  await p.mouse.up()
  await saved(p)
}
const pixels=p=>p.evaluate(()=>{
  const canvas=document.querySelector('#board')
  return canvas.getContext('2d').getImageData(0,0,canvas.width,canvas.height).data.some(x=>x)
})
test('legacy board, saved settings and history reopen independently in split width',async()=>{
  const p=await local('#whiteboard')
  await saved(p)
  await p.setViewportSize({width:510,height:630})
  await p.evaluate(async()=>{
    const {put}=await import('./app.mjs')
    await put('ink','legacy',{id:'legacy',points:[[40,60,.5],[110,60,.5]],size:4,stylus:false})
    await put('view','board',{x:12,y:15,z:1.25})
  })
  await p.reload()
  await saved(p)
  await p.waitForFunction(()=>document.querySelector('canvas').width>300)
  assert.equal(await p.innerText('#boards strong'),'Board 1')
  assert.equal(await p.innerText('#home'),'125%')
  assert.ok(await pixels(p))
  await p.click('#boards')
  await p.getByRole('button',{name:'Rename'}).click()
  await p.fill('[aria-label="Rename board"]','Lecture notes')
  await p.getByRole('button',{name:'Save',exact:true}).click()
  await p.fill('#create-board input','Calculus')
  await p.click('#create-board button')
  await p.waitForSelector('#manager',{state:'hidden'})
  assert.equal(await p.innerText('#boards strong'),'Calculus')
  assert.ok(!await pixels(p))
  await drawLine(p)
  await p.click('#undo')
  await saved(p)
  await p.reload()
  await saved(p)
  assert.equal(await p.innerText('#boards strong'),'Calculus')
  assert.ok(!await pixels(p))
  await p.click('#redo')
  assert.ok(await pixels(p))
  await p.click('#grid')
  await p.selectOption('#width','8')
  await p.click('#in')
  await p.click('#in')
  await saved(p)
  await p.click('#boards')
  await p.getByText('Lecture notes',{exact:true}).click()
  await p.waitForSelector('#manager',{state:'hidden'})
  assert.equal(await p.innerText('#home'),'125%')
  assert.equal(await p.inputValue('#width'),'4')
  assert.equal(await p.getAttribute('#grid','aria-pressed'),'false')
  assert.ok(await pixels(p))
  await p.click('#boards')
  await p.getByText('Calculus',{exact:true}).click()
  await p.waitForSelector('#manager',{state:'hidden'})
  assert.equal(await p.inputValue('#width'),'8')
  assert.equal(await p.innerText('#home'),'156%')
  assert.equal(await p.getAttribute('#grid','aria-pressed'),'true')
  await p.click('#grid')
  await p.keyboard.press('Control+z')
  await saved(p)
  assert.ok(!await pixels(p))
  await drawLine(p,240)
  await p.reload()
  await saved(p)
  assert.ok(await p.isDisabled('#redo'))
  assert.ok(await p.isEnabled('#undo'))
  await p.close()
})
test('a saved version opens as a separate editable copy after a browser restart',async t=>{
  const prefix=path.join(os.tmpdir(),'Spartan-board-check-')
  const profile=fs.mkdtempSync(prefix)
  const launch=()=>chromium.launchPersistentContext(profile,{channel:'chrome',headless:true})
  let context
  t.after(async()=>{
    await context?.close()
    if(profile.startsWith(prefix) && path.dirname(profile)===path.dirname(prefix))
      fs.rmSync(profile,{recursive:true,force:true,maxRetries:6,retryDelay:250})
  })
  context=await launch()
  let p=await local('#whiteboard',context)
  await saved(p)
  await drawLine(p)
  await p.click('#boards')
  await p.fill('#save-version input','First proof')
  await p.click('#save-version button')
  await p.waitForSelector('#versions .board-row')
  await p.click('#dismiss')
  await p.click('#undo')
  await saved(p)
  await context.close()
  context=await launch()
  p=await local('#whiteboard',context)
  await saved(p)
  await p.click('#boards')
  await p.getByRole('button',{name:'Open copy'}).click()
  await p.waitForSelector('#manager',{state:'hidden'})
  assert.equal(await p.innerText('#boards strong'),'First proof (copy)')
  assert.ok(await pixels(p))
  await drawLine(p,280)
  await p.click('#boards')
  await p.getByText('Board 1',{exact:true}).click()
  await p.waitForSelector('#manager',{state:'hidden'})
  assert.ok(!await pixels(p))
  assert.ok(await p.isEnabled('#redo'))
  await p.click('#boards')
  assert.equal(await p.locator('#versions strong').innerText(),'First proof')
  await p.close()
})
test('whiteboard pages retain separate ink, history, views and versions after restart',async()=>{
  const p=await local('#whiteboard')
  await saved(p)
  const page=async n=>{
    await saved(p)
    assert.equal(await p.inputValue('#page'),String(n-1))
  }
  await page(1)
  await drawLine(p)
  await p.click('#in')
  await p.click('#add-page')
  await page(2)
  assert.ok(!await pixels(p))
  assert.equal(await p.innerText('#home'),'100%')
  assert.ok(await p.isDisabled('#undo'))
  await drawLine(p,280)
  await p.click('#undo')
  await p.keyboard.press('PageUp')
  await page(1)
  assert.ok(await pixels(p))
  assert.equal(await p.innerText('#home'),'125%')
  await p.keyboard.press('PageDown')
  await page(2)
  await p.reload()
  await page(2)
  assert.ok(!await pixels(p))
  await p.click('#redo')
  assert.ok(await pixels(p))
  await p.click('#add-page')
  await page(3)
  await p.selectOption('#page','1')
  await page(2)
  await p.click('#boards')
  await p.click('#save-version button')
  await p.waitForSelector('#versions .board-row')
  p.once('dialog',d=>d.accept())
  await p.click('#remove-page')
  await p.waitForSelector('#manager',{state:'hidden'})
  await page(2)
  assert.ok(!await pixels(p))
  assert.equal(await p.locator('#page option').count(),2)
  await p.click('#boards')
  await p.getByRole('button',{name:'Open copy'}).click()
  await p.waitForSelector('#manager',{state:'hidden'})
  await page(2)
  assert.equal(await p.locator('#page option').count(),3)
  assert.ok(await pixels(p))
  await p.click('#next-page')
  await page(3)
  assert.ok(!await pixels(p))
  await p.selectOption('#page','0')
  await page(1)
  assert.equal(await p.innerText('#home'),'125%')
  assert.ok(await pixels(p))
  await p.close()
})
test('history keeps the latest 150 edits and drops abandoned redo actions',async()=>{
  const p=await local('#whiteboard')
  await saved(p)
  const result=await p.evaluate(async()=>{
    const {edit,load}=await import('./board-store.mjs')
    const id='limit-test'
    const {history}=await load(id)
    for(let n=1;n<=151;n++)await edit(id,history,{add:[{id:String(n)}],remove:[]},'draw')
    const before=await load(id)
    await edit(id,history,history.actions.at(-1),'undo')
    await edit(id,history,{add:[{id:'branch'}],remove:[]},'draw')
    const after=await load(id)
    return [before.history.actions.length,before.history.actions[0].step,before.ink.length,
      after.history.head,after.history.actions.at(-1).add[0].id,after.ink.some(s=>s.id==='151')]
  })
  assert.deepEqual(result,[150,2,151,151,'branch',false])
  await p.close()
})
test('Fit brings off-screen ink into view and persists the new position',async()=>{
  const p=await local('#whiteboard')
  await p.setViewportSize({width:450,height:600})
  await saved(p)
  await drawLine(p)
  await p.click('#pan')
  await p.mouse.move(320,250)
  await p.mouse.down()
  await p.mouse.move(10,250)
  await p.mouse.up()
  await saved(p)
  assert.ok(!await pixels(p))
  await p.click('#fit')
  await saved(p)
  assert.ok(await pixels(p))
  await p.reload()
  await saved(p)
  await p.waitForFunction(()=>document.querySelector('canvas').width>300)
  assert.ok(await pixels(p))
  await p.close()
})
test('failed whiteboard write reports unsaved and retry preserves ink and undo',async()=>{
  const p=await local('#whiteboard')
  await saved(p)
  await p.evaluate(()=>{
    const put=IDBObjectStore.prototype.put
    IDBObjectStore.prototype.put=function(...args){
      if(this.name==='ink'){
        IDBObjectStore.prototype.put=put
        throw new DOMException('Full','QuotaExceededError')
      }
      return put.apply(this,args)
    }
  })
  await p.mouse.move(80,200)
  await p.mouse.down()
  await p.mouse.move(260,200,{steps:8})
  await p.mouse.up()
  await p.waitForSelector('#retry-save:enabled')
  assert.equal(await p.innerText('#saved'),'Unsaved')
  assert.ok(await pixels(p))
  await p.click('#retry-save')
  await saved(p)
  await p.reload()
  await saved(p)
  await p.waitForFunction(()=>document.querySelector('canvas').width>300)
  assert.ok(await pixels(p))
  await p.click('#undo')
  await saved(p)
  assert.ok(!await pixels(p))
  await p.close()
})
test('board toolbar stays usable from narrow split panes to full screen',async()=>{
  const p=await local('#whiteboard')
  await saved(p)
  for(const width of [240,320,380,420,510,650,780,1040]){
    await p.setViewportSize({width,height:640})
    const clipped=await p.evaluate(()=>Array.from(document.querySelectorAll('#tools button:not([hidden]),#tools select,#pages button,#pages select'))
      .filter(el=>el.getBoundingClientRect().right>innerWidth || el.scrollWidth>el.clientWidth+1 || el.clientWidth<18).map(el=>el.id))
    assert.deepEqual(clipped,[],'clipped tools at '+width+'px')
  }
  await p.close()
})
test('pen pressure samples and eraser tip through Chromium pointer events',async()=>{
  const p=await local('#whiteboard')
  await p.waitForSelector('#pen.active')
  const cdp=await p.context().newCDPSession(p)
  const event=(type,x,force,button='left')=>cdp.send('Input.dispatchMouseEvent',
    {type,x,y:200,button,force,buttons:type==='mouseReleased'?0:(button==='left'?1:2),pointerType:'pen',clickCount:1})
  await event('mousePressed',50,.2)
  for(let i=1;i<=12;i++)await event('mouseMoved',50+i*10,.2+i/20)
  await event('mouseReleased',170,0)
  await p.waitForSelector('#undo:enabled')
  const stroke=await p.evaluate(async()=>(await (await import('./app.mjs')).read('ink'))[0])
  assert.ok(stroke.stylus && stroke.points.at(-1)[2]>stroke.points[0][2])
  await event('mousePressed',130,.5,'right')
  await event('mouseReleased',130,0,'right')
  assert.equal(await p.evaluate(async()=>(await (await import('./app.mjs')).read('ink')).length),0)
  await p.close()
})
for(const site of ['chatgpt.com','gemini.google.com']) test(site+' setup hands trusted login clicks to Chrome only',async()=>{
  const p=await browser.newPage()
  p.setDefaultTimeout(5000)
  const cdp=await p.context().newCDPSession(p)
  const calls=[]
  cdp.on('Runtime.bindingCalled',e=>calls.push([e.name,e.payload]))
  await cdp.send('Page.enable')
  await cdp.send('Runtime.enable')
  await cdp.send('Runtime.addBinding',{name:'spartanSignIn',executionContextName:'SpartanSetup'})
  for(const file of ['signin.js','guard.js']){
    await cdp.send('Page.addScriptToEvaluateOnNewDocument',{
      ...(file==='signin.js'?{worldName:'SpartanSetup'}:{}),source:fs.readFileSync(path.join(root,file),'utf8')})
  }
  await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:
    '<button id="google"><span>Continue with Google</span></button><button id="chat" data-testid="login-button">Log in</button>'+
    '<a id="account" href="https://accounts.google.com/ServiceLogin">Sign in</a><button id="ordinary">New chat</button>'+
    '<a id="external" href="https://example.org">External</a>'}))
  const url='https://'+site+'/'
  await p.goto(url)
  assert.equal(await p.evaluate(()=>typeof window.spartanSignIn),'undefined')
  await p.evaluate(()=>document.querySelector('#google').click())
  await p.click('#ordinary')
  await p.click('#external')
  assert.equal(calls.length,0)
  for(const selector of ['#google span','#chat','#account']){
    const next=new Promise(resolve=>cdp.once('Runtime.bindingCalled',resolve))
    await p.click(selector)
    await Promise.race([next,new Promise((_,reject)=>setTimeout(()=>reject(new Error('Missing sign-in handoff '+selector)),1500))])
  }
  assert.deepEqual(calls,Array(3).fill(['spartanSignIn','login']))
  assert.equal(p.url(),url)
  await p.close()
})
test('Gemini helper keeps its own history while the chat pane stays restricted',async()=>{
  const p=await browser.newPage()
  try {
    await p.addInitScript({path:path.join(root,'guard.js')})
    await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:
      r.request().frame()===p.mainFrame()?'<iframe src="/_/bscframe?test=1"></iframe>':'<body></body>'}))
    await p.goto('https://gemini.google.com/app')
    const paths=await p.evaluate(()=>{
      const child=window.frames[0]
      child.history.replaceState(null,'','?test=2')
      history.pushState(null,'','/_/bscframe')
      return [child.location.search,location.pathname]
    })
    assert.deepEqual(paths,['?test=2','/app'])
  } finally { await p.close() }
})
for(const site of ['chatgpt.com','gemini.google.com']) test(site+' guard allows text and clipboard image events in the composer',async()=>{
  const p=await browser.newPage()
  await p.addInitScript({path:path.join(root,'guard.js')})
  await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:
    '<button aria-label="Temporary chat"></button><div id="prompt-textarea" role="textbox" contenteditable="true"></div>'}))
  await p.goto('https://'+site+(site==='chatgpt.com'?'/':'/app'))
  assert.equal(await p.isVisible('button'),false)
  await p.click('[role=textbox]')
  await p.keyboard.type('Check step 2')
  assert.equal(await p.innerText('[role=textbox]'),'Check step 2')
  const result=await p.evaluate(async()=>{
    const target=document.activeElement
    const data=new DataTransfer()
    const png=await new Promise(resolve=>document.createElement('canvas').toBlob(resolve,'image/png'))
    data.items.add(new File([png],'example.png',{type:'image/png'}))
    let received=false
    target.addEventListener('paste',e=>{received=e.clipboardData.files[0]?.type==='image/png'})
    const keys=target.dispatchEvent(new KeyboardEvent('keydown',{ctrlKey:true,key:'v',code:'KeyV',bubbles:true,cancelable:true}))
    const paste=target.dispatchEvent(new ClipboardEvent('paste',{clipboardData:data,bubbles:true,cancelable:true}))
    return {keys,paste,received}
  })
  assert.deepEqual(result,{keys:true,paste:true,received:true})
  await p.close()
})
test('ChatGPT verification is separate from a usable composer and keeps browser defaults',async()=>{
  const p=await browser.newPage()
  const status=fs.readFileSync(path.join(root,'chatgpt-state.js'),'utf8')
  await p.addInitScript({path:path.join(root,'guard.js')})
  await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:
    '<title>Just a moment...</title><form id="challenge-form" action="/cdn-cgi/challenge-platform/check"><button>Verify</button></form>'}))
  await p.goto('https://chatgpt.com/')
  assert.equal(await p.evaluate(status),'verify')
  assert.ok(await p.evaluate(()=>document.querySelector('form').dispatchEvent(new Event('submit',{bubbles:true,cancelable:true}))))
  await p.evaluate(()=>{
    document.title='ChatGPT'
    document.body.innerHTML='<h1>Stuck looping?</h1><a href="https://help.openai.com/">troubleshoot</a>'
  })
  assert.equal(await p.evaluate(status),'loop')
    for(const editor of ['<div contenteditable="plaintext-only" role="textbox">Ask ChatGPT</div>',
        '<form><div class="ProseMirror" contenteditable></div></form>',
        '<textarea placeholder="Ask ChatGPT"></textarea>']){
      await p.evaluate(html=>{document.body.innerHTML=html},editor)
      assert.equal(await p.evaluate(status),'ready')
    }
    await p.evaluate(()=>{document.body.innerHTML='<div contenteditable="false" role="textbox"></div><textarea placeholder="Ask ChatGPT" readonly></textarea>'})
    assert.equal(await p.evaluate(status),'loading')
  await p.evaluate(()=>{document.body.innerHTML='<button>Continue</button><textarea id="prompt-textarea" hidden></textarea>'})
  assert.equal(await p.evaluate(status),'loading')
  await p.evaluate(()=>document.body.insertAdjacentHTML('beforeend','<textarea id="mobile-composer-prompt"></textarea>'))
  assert.equal(await p.evaluate(status),'ready')
  await p.evaluate(()=>{document.body.innerHTML='<div id="prompt-textarea" contenteditable="true">Stuck looping?</div><button aria-label="Temporary chat">Temporary chat</button>'})
  assert.equal(await p.evaluate(status),'ready')
  assert.equal(await p.isVisible('[aria-label="Temporary chat"]'),false)
  assert.equal(await p.evaluate(()=>window.open('https://example.org')===null),true)
  await p.close()
})
for(const site of ['chatgpt.com','gemini.google.com']) test(site+' temporary controls, dynamic replacements, SPA routes and outbound links',async()=>{
  const p=await browser.newPage()
  await p.addInitScript({path:path.join(root,'guard.js')})
  const url='https://'+site+(site==='chatgpt.com'?'/':'/app')
  await p.route('**/*',r=>r.fulfill({contentType:'text/html',body:'<button id="normal">New chat</button><a href="https://example.org">External</a>'}))
  await p.goto(url)
  await p.evaluate(()=>{
    const icon=location.host==='chatgpt.com'?'<svg><use href="#codex-icon-incognito-light-16"></use></svg>':'<mat-icon fonticon="gemini_chat_temp"></mat-icon>'
    document.body.insertAdjacentHTML('beforeend','<button id="temp">'+icon+'</button><button id="toggle" aria-label="Turn on temporary chat"></button>')
    history.pushState(null,'','?temporary-chat=true')
  })
  assert.equal(p.url(),url)
  for(const id of ['temp','toggle'])assert.equal(await p.isVisible('#'+id),false)
  assert.ok(await p.isVisible('#normal'))
  assert.ok(await p.evaluate(()=>!window.dispatchEvent(new KeyboardEvent('keydown',{ctrlKey:true,shiftKey:true,code:'KeyN',cancelable:true}))))
  const ordinary=site==='chatgpt.com'?'/c/123':'/app/123'
  await p.evaluate(path=>history.pushState(null,'',path),ordinary)
  assert.equal(new URL(p.url()).pathname,ordinary)
  assert.equal(await p.evaluate(()=>window.open('https://example.org')===null),true)
  assert.equal(await p.evaluate(()=>typeof window.spartanSignIn),'undefined')
  await p.click('a')
  assert.equal(new URL(p.url()).pathname,ordinary)
  await p.close()
})
