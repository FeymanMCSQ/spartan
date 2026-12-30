import { $, message } from './app.mjs'
import * as store from './board-store.mjs'
import {getStroke} from './ink/index.mjs'
export async function start(){
  $('main').innerHTML=`<nav id="tools" aria-label="Whiteboard tools">
    <div class="group identity">
      <button id="boards" title="Boards and saved versions" aria-haspopup="dialog"><strong></strong> ▾</button>
      <small id="saved" role="status">Loading…</small><button id="retry-save" hidden>Retry</button>
    </div>
    <div class="group drawing">
      <button id="pen"><svg viewBox="0 0 20 20" aria-hidden="true"><path d="M2 18l1-5L14 2l4 4L7 17zM11 5l4 4M12 18h6"/></svg>Pen</button>
      <button id="erase"><svg viewBox="0 0 20 20" aria-hidden="true"><path d="M2 12 12 2l6 6-9 9H7zM6 8l6 6M8 17h10"/></svg>Eraser</button>
      <button id="pan"><svg viewBox="0 0 20 20" aria-hidden="true"><path d="M10 2v16M2 10h16M7 5l3-3 3 3M7 15l3 3 3-3M5 7l-3 3 3 3M15 7l3 3-3 3"/></svg>Pan</button>
      <select id="width" aria-label="Pen width"><option value="2">Fine</option><option value="4">Medium</option><option value="8">Bold</option></select>
    </div>
    <div class="group">
      <button id="undo" title="Undo (Ctrl+Z)" aria-label="Undo">↶</button>
      <button id="redo" title="Redo (Ctrl+Y)" aria-label="Redo">↷</button>
    </div>
    <div class="group viewport">
      <button id="grid" aria-pressed="false">Grid</button><button id="fit" title="Fit all strokes">Fit</button>
      <button id="out" aria-label="Zoom out">−</button><button id="home" title="Return to origin">100%</button><button id="in" aria-label="Zoom in">+</button>
    </div>
    </nav><canvas id="board" aria-label="Drawing surface"></canvas>
    <nav id="pages" aria-label="Whiteboard pages">
      <button id="prev-page" aria-label="Previous page" title="Previous page (Page Up)">‹</button>
      <select id="page" aria-label="Go to page"></select>
      <button id="next-page" aria-label="Next page" title="Next page (Page Down)">›</button>
      <button id="add-page" title="Append a blank page">+ Page</button>
    </nav>
    <dialog id="manager" aria-labelledby="board-heading">
      <header><h1 id="board-heading">Boards</h1><button id="dismiss" aria-label="Close">×</button></header>
      <div id="board-list"></div>
      <form id="create-board"><input maxlength="60" aria-label="New board name" placeholder="New board name"><button>New board</button></form>
      <div class="board-row"><div id="page-info"></div><button id="remove-page">Delete page</button></div>
      <h2>Saved versions</h2>
      <small>Save all pages together. Open a version as a new board to keep your current work intact.</small>
      <form id="save-version"><input maxlength="60" aria-label="Version name" placeholder="Version name (optional)"><button>Save version</button></form>
      <div id="versions"></div>
      <p id="manager-error" role="alert" hidden></p>
    </dialog>`
  $('main').inert=true
  const canvas=$('#board'),ctx=canvas.getContext('2d'), paths=new Map()
  const manager=$('#manager')
  let index=await store.catalog(),strokes,view,history
  const current=(catalog=index)=>catalog.boards.find(b=>b.id===catalog.current)
  const pageId=(catalog=index)=>current(catalog).pages[current(catalog).page]
  const pending=new Set()
  let failed=false,busy=false
  let tool='pen',active,space=false
  function status(){
    $('#saved').textContent=failed?'Unsaved':busy||pending.size?'Saving…':'Saved'
    $('#saved').dataset.state=failed?'failed':busy||pending.size?'pending':'saved'
    $('#retry-save').hidden=!failed
    $('#retry-save').disabled=pending.size>0
    // Keep the visible edit until a complete rewrite can restore consistent history.
    canvas.inert=busy||failed
    $('#tools').inert=busy
    $('#pages').inert=busy||failed
    for(const group of document.querySelectorAll('#tools .group:not(.identity)'))group.inert=failed
  }
  function track(write){
    pending.add(write)
    status()
    write.catch(()=>{
      failed=true
      message('Changes are only in memory. Free up storage and click Retry before closing.')
    }).finally(()=>{pending.delete(write);status()})
  }
  $('#retry-save').onclick=()=>{
    if(active || pending.size)return
    failed=false
    $('output').hidden=true
    track(store.rewrite(pageId(),view,strokes.values(),history))
  }
  function restore(data){
    strokes=new Map(data.ink.map(s=>[s.id,s]))
    history=data.history
    view={x:0,y:0,z:1,grid:false,width:4,...data.view}
    paths.clear()
    $('#width').value=String(view.width)
    $('#boards strong').textContent=current().title
    const {pages,page}=current()
    $('#page').replaceChildren(...pages.map((_,i)=>new Option(`Page ${i+1} of ${pages.length}`,String(i))))
    $('#page').selectedIndex=page
    $('#prev-page').disabled=page===0
    $('#next-page').disabled=page===pages.length-1
    choose('pen')
    paint()
    status()
  }
  function nameFor(input,fallback,ignore){
    const name=input.value.trim()||fallback
    if(!name)throw new Error('Enter a board name.')
    if(index.boards.some(b=>b.id!==ignore && b.title.toLowerCase()===name.toLowerCase()))
      throw new Error('That board name is already in use.')
    return name
  }
  function available(base){
    let name=base
    for(let n=2;index.boards.some(b=>b.title.toLowerCase()===name.toLowerCase());n++)
      name=base.slice(0,53)+' ('+n+')'
    return name
  }
  async function manage(fn){
    if(active||busy)return
    busy=true
    status()
    manager.inert=true
    $('#manager-error').hidden=true
    try{
      await Promise.allSettled([...pending])
      if(failed)throw new Error('Retry saving the current drawing before changing boards.')
      await fn()
    }catch(e){
      const text=e.message || 'Could not save board.'
      if(manager.open){
        $('#manager-error').textContent=text
        $('#manager-error').hidden=false
      }else message(text)
      $('#page').selectedIndex=current().page
    }finally{manager.inert=false;busy=false;status()}
  }
  async function openBoard(next,removed){
    const data=await store.load(pageId(next))
    if(removed)await store.removePage(next,removed)
    else await store.saveCatalog(next)
    index=next
    restore(data)
    manager.close()
  }
  function goTo(page,append=false){
    $('#page').selectedIndex=current().page
    if(active||busy||failed)return
    manage(async()=>{
      const next=structuredClone(index),board=current(next)
      if(append)board.pages.push(crypto.randomUUID())
      if(!board.pages[page]||page===board.page)return
      board.page=page
      await openBoard(next)
    })
  }
  $('#prev-page').onclick=()=>goTo(current().page-1)
  $('#next-page').onclick=()=>goTo(current().page+1)
  $('#page').onchange=e=>goTo(e.target.selectedIndex)
  $('#add-page').onclick=()=>goTo(current().pages.length,true)
  $('#remove-page').onclick=()=>manage(async()=>{
    const next=structuredClone(index),board=current(next)
    if(board.pages.length<=1||!confirm(`Delete page ${board.page+1} and its undo history? Saved versions will stay intact.`))return
    const [removed]=board.pages.splice(board.page,1)
    board.page=Math.min(board.page,board.pages.length-1)
    await openBoard(next,removed)
  })
  function listBoards(){
    $('#page-info').textContent=`Page ${current().page+1} of ${current().pages.length}`
    $('#remove-page').disabled=current().pages.length===1
    $('#board-list').replaceChildren()
    for(const b of index.boards){
      const row=document.createElement('div')
      row.className='board-row'
      row.innerHTML='<button class="board-title"></button><button>Rename</button>'
      const [name,rename]=row.children
      name.textContent=b.title
      if(b.id===index.current)name.setAttribute('aria-current','true')
      name.onclick=()=>manage(()=>openBoard({...index,current:b.id}))
      rename.onclick=()=>{
        const form=document.createElement('form')
        form.innerHTML='<input aria-label="Rename board" maxlength="60" required><button>Save</button><button type="button">Cancel</button>'
        const field=form.firstChild
        field.value=b.title
        form.lastChild.onclick=listBoards
        form.onsubmit=e=>{
          e.preventDefault()
          manage(async()=>{
            const next=structuredClone(index)
            next.boards.find(item=>item.id===b.id).title=nameFor(field,'',b.id)
            await store.saveCatalog(next)
            index=next
            $('#boards strong').textContent=current().title
            listBoards()
          })
        }
        row.replaceWith(form)
        field.select()
      }
      $('#board-list').append(row)
    }
    $('#versions').replaceChildren()
    for(const v of current().versions){
      const row=document.createElement('div')
      row.className='board-row'
      row.innerHTML='<div><strong></strong><small></small></div><button>Open copy</button><button title="Remove saved version" aria-label="Remove saved version">×</button>'
      const [label,copy,remove]=row.children
      label.firstChild.textContent=v.title
      label.lastChild.textContent=new Date(v.time).toLocaleString()+(v.count>1?` · ${v.count} pages`:'')
      copy.onclick=()=>manage(async()=>{
        const title=available(v.title.slice(0,53)+' (copy)')
        await openBoard(await store.create(index,title,v.id))
      })
      remove.onclick=()=>manage(async()=>{
        if(!confirm('Remove this saved version? Your current board will stay intact.'))return
        index=await store.forgetVersion(index,v.id)
        listBoards()
      })
      $('#versions').append(row)
    }
  }
  $('#boards').onclick=()=>{
    if(active||busy)return
    space=false
    $('#manager-error').hidden=true
    $('#create-board').reset()
    $('#save-version').reset()
    listBoards()
    manager.showModal()
  }
  $('#dismiss').onclick=()=>manager.close()
  manager.oncancel=e=>{if(busy)e.preventDefault()}
  $('#create-board').onsubmit=e=>{
    e.preventDefault()
    manage(async()=>{
      const title=nameFor($('#create-board input'),available('Board '+(index.boards.length+1)))
      await openBoard(await store.create(index,title))
    })
  }
  $('#save-version').onsubmit=e=>{
    e.preventDefault()
    manage(async()=>{
      const title=$('#save-version input').value.trim()||current().title
      index=await store.version(index,title,view,[...strokes.values()])
      $('#save-version').reset()
      listBoards()
    })
  }
  function choose(t){
    tool=t
    for(const id of ['pen','erase','pan']){
      $('#'+id).classList.toggle('active',t===id)
      $('#'+id).setAttribute('aria-pressed',t===id)
    }
    canvas.classList.toggle('pan',t==='pan')
  }
  for(const id of ['pen','erase','pan']) $('#'+id).onclick=()=>choose(id)
  function path(s){
    if(paths.has(s.id))return paths.get(s.id)
    const p=new Path2D()
    for(const [x,y] of getStroke(s.points,{size:s.size,simulatePressure:!s.stylus,last:true})) p.lineTo(x,y)
    p.closePath()
    if(s.id)paths.set(s.id,p)
    return p
  }
  function paint(){
    const r=devicePixelRatio
    ctx.setTransform(r,0,0,r,0,0)
    ctx.clearRect(0,0,canvas.clientWidth,canvas.clientHeight)
    $('#grid').setAttribute('aria-pressed',view.grid)
    if(view.grid){
      let step=24*view.z
      while(step<14)step*=2
      while(step>45)step/=2
      ctx.fillStyle='#434b58'
      for(let x=view.x%step;x<canvas.clientWidth;x+=step){
        for(let y=view.y%step;y<canvas.clientHeight;y+=step)ctx.fillRect(x,y,1.5,1.5)
      }
    }
    ctx.translate(view.x,view.y);ctx.scale(view.z,view.z)
    ctx.fillStyle='#ededed'
    for(const s of strokes.values())ctx.fill(path(s))
    if(active?.mode==='pen')ctx.fill(path(active.stroke))
    $('#undo').disabled=!history.actions.some(a=>a.step===history.head)
    $('#redo').disabled=!history.actions.some(a=>a.step===history.head+1)
    $('#fit').disabled=!strokes.size
    $('#home').textContent=Number((view.z*100).toFixed(view.z<.01?1:0))+'%'
  }
  restore(await store.load(pageId()))
  $('main').inert=false
  new ResizeObserver(()=>{
    canvas.width=canvas.clientWidth*devicePixelRatio
    canvas.height=canvas.clientHeight*devicePixelRatio
    paint()
  }).observe(canvas)
  function apply(action,direction='draw'){
    if(!action||active||busy||failed)return
    const backward=direction==='undo'
    const add=backward?action.remove:action.add,remove=backward?action.add:action.remove
    for(const s of remove){strokes.delete(s.id);paths.delete(s.id)}
    for(const s of add)strokes.set(s.id,s)
    track(store.edit(pageId(),history,action,direction))
    paint()
  }
  $('#undo').onclick=()=>apply(history.actions.find(a=>a.step===history.head),'undo')
  $('#redo').onclick=()=>apply(history.actions.find(a=>a.step===history.head+1),'redo')
  function saveView(){track(store.saveView(pageId(),view));paint()}
  $('#width').onchange=e=>{view.width=Number(e.target.value);saveView()}
  $('#grid').onclick=()=>{view.grid=!view.grid;saveView()}
  $('#fit').onclick=()=>{
    if(!strokes.size)return
    let left=Infinity,top=Infinity,right=-Infinity,bottom=-Infinity
    for(const s of strokes.values())for(const [x,y] of s.points){
      left=Math.min(left,x-s.size);right=Math.max(right,x+s.size)
      top=Math.min(top,y-s.size);bottom=Math.max(bottom,y+s.size)
    }
    const w=canvas.clientWidth,h=canvas.clientHeight
    view.z=Math.max(.001,Math.min(2,w*.9/(right-left),h*.9/(bottom-top)))
    view.x=(w-(left+right)*view.z)/2
    view.y=(h-(top+bottom)*view.z)/2
    saveView()
  }
  function zoom(f,x=canvas.clientWidth/2,y=canvas.clientHeight/2){
    const z=Math.max(.001,Math.min(8,view.z*f))
    view.x=x-(x-view.x)*z/view.z;view.y=y-(y-view.y)*z/view.z;view.z=z
    saveView()
  }
  $('#home').onclick=()=>{Object.assign(view,{x:0,y:0,z:1});saveView()}
  $('#out').onclick=()=>zoom(.8)
  $('#in').onclick=()=>zoom(1.25)
  canvas.onwheel=e=>{e.preventDefault();zoom(Math.exp(-e.deltaY*.001),e.offsetX,e.offsetY)}
  function sample(e){
    const x=(e.offsetX-view.x)/view.z,y=(e.offsetY-view.y)/view.z
    if(active.mode==='pen')active.stroke.points.push([x,y,e.pressure||.5])
    if(active.mode==='pan'){view.x+=e.clientX-active.x;view.y+=e.clientY-active.y;active.x=e.clientX;active.y=e.clientY}
    if(active.mode==='erase'){
      ctx.save();ctx.resetTransform();ctx.lineWidth=16/view.z
      for(const s of strokes.values()){
        const p=path(s)
        if(ctx.isPointInPath(p,x,y)||ctx.isPointInStroke(p,x,y)){active.removed.push(s);strokes.delete(s.id)}
      }
      ctx.restore()
    }
  }
  canvas.onpointerdown=e=>{
    if(active||busy||failed)return
    canvas.setPointerCapture(e.pointerId)
    active={pointer:e.pointerId,x:e.clientX,y:e.clientY,removed:[],
      mode:e.button===5||e.button===2?'erase':space||e.button===1||e.pointerType==='touch'?'pan':tool,
      stroke:{size:view.width,stylus:e.pointerType==='pen',points:[]}}
    sample(e);paint()
  }
  canvas.onpointermove=e=>{
    if(active?.pointer!==e.pointerId)return
    sample(e);paint()
  }
  canvas.onlostpointercapture=canvas.onpointerup=canvas.onpointercancel=e=>{
    if(active?.pointer!==e.pointerId)return
    const {mode,stroke,removed}=active
    active=null
    if(mode==='pan')return saveView()
    if(mode==='erase'&&!removed.length)return
    stroke.id=crypto.randomUUID()
    apply({add:mode==='pen'?[stroke]:[],remove:removed})
  }
  window.onkeydown=e=>{
    if(failed || busy || manager.open || e.target.tagName==='INPUT' || e.target.tagName==='SELECT')return
    if(e.key==='PageUp'||e.key==='PageDown'){
      e.preventDefault()
      goTo(current().page+(e.key==='PageUp'?-1:1))
      return
    }
    if(e.code==='Space'){space=true;e.preventDefault()}
    if(e.ctrlKey && ['z','y'].includes(e.key.toLowerCase())){
      e.preventDefault()
      $(e.shiftKey||e.key.toLowerCase()==='y'?'#redo':'#undo').click()
    }
  }
  window.onkeyup=e=>{if(e.code==='Space')space=false}
  window.onblur=()=>{space=false}
}
