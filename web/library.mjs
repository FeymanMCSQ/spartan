import { $, message, read, transaction, put } from './app.mjs'
import * as pdfjs from './pdf/pdf.min.mjs'
pdfjs.GlobalWorkerOptions.workerSrc='./pdf/pdf.worker.min.mjs'
let pdf, doc, page, zoom, hits, current, rendering, generation=0, queryId=0
const main=$('main')
const options={cMapUrl:'/pdf/cmaps/',cMapPacked:true,standardFontDataUrl:'/pdf/standard_fonts/',wasmUrl:'/pdf/wasm/',iccUrl:'/pdf/iccs/'}
function load(data) { return pdfjs.getDocument({...options,data}).promise }
export async function start(){
  const last=await read('view','pdf')
  if(last && await read('docs',last.id)) {
    try {await open(last.id,last.page); return} catch {message('Could not reopen PDF.')}
  }
  await library()
}
async function library() {
  ++generation; ++queryId
  rendering?.cancel()
  pdf?.loadingTask.destroy()
  pdf=null
  const study=location.hash==='#study'
  const upload=study?'':'<button class="upload">Import PDFs</button><input id="files" type="file" accept="application/pdf,.pdf" hidden multiple>'
  await put('view','pdf',null)
  const docs=(await read('docs')).sort((a,b)=>a.name.localeCompare(b.name))
  main.innerHTML=`<section id="library">
    <header><h1>PDF library</h1><span id="count" role="status"></span>${docs.length?upload:''}</header>
    <div id="filters" ${docs.length?'':'hidden'}>
      <input id="filter" type="search" placeholder="Search by name" aria-label="Search by name">
      <select aria-label="Collection"><option value="">All collections</option></select>
    </div>
    <div id="list"></div>
    ${docs.length?'':`<div id="empty">
      <svg viewBox="0 0 160 124" fill="none" stroke-linejoin="round" stroke-linecap="round" stroke-width="2" aria-hidden="true">
        <circle cx="80" cy="62" r="58" fill="#1b1f26"/>
        <g transform="rotate(-14 80 62)" stroke="#667080"><rect x="44" y="25" width="61" height="78" rx="7" fill="#272d36"/></g>
        <g transform="rotate(8 80 62)" stroke="currentColor">
          <path d="M66 19h36l18 18v52a6 6 0 0 1-6 6H66a6 6 0 0 1-6-6V25a6 6 0 0 1 6-6Z" fill="#292623"/>
          <path d="M102 19v18h18M73 52h34M73 62h34M73 72h19"/>
          <path d="M72 19v20l6-4 6 4V19" fill="currentColor"/>
        </g>
        <path d="M29 18v12m-6-6h12m97 56v8m-4-4h8" stroke="currentColor"/>
      </svg>
      <h2>Bring your notes here</h2>
      <p>${study?'Import PDFs before starting your next focus session.':'Read and search your PDFs alongside a chat or whiteboard. Copies stay on this computer.'}</p>
      ${upload}
    </div>`}
  </section>`
  const select=$('select')
  for(const folder of new Set(docs.map(d=>d.folder).filter(Boolean))) select.add(new Option(folder,folder))
  function show() {
    const list=$('#list')
    list.replaceChildren()
    for (const d of docs) {
      if (!d.name.toLowerCase().includes($('#filter').value.toLowerCase()) || (select.value && select.value!==d.folder)) continue
      const row=document.createElement('div')
      row.className='row'
      row.innerHTML='<button></button><small></small><input aria-label="Collection name" maxlength="60" placeholder="Collection"><button>Remove</button>'
      const [title,count,folder,remove]=row.children
      title.textContent=d.name
      count.textContent=d.pages+' pp.'
      title.onclick=()=>open(d.id)
      folder.value=d.folder
      folder.onchange=async()=>{
        d.folder=folder.value.trim()
        await put('docs',d.id,d)
        if(d.folder && ![...select.options].some(o=>o.value===d.folder)) select.add(new Option(d.folder,d.folder))
      }
      remove.onclick=async()=>{
        if(!confirm('Remove this copy from Spartan? Your original file will stay where it is.'))return
        await transaction(['docs','files'],s=>{s('docs').delete(d.id);s('files').delete(d.id)})
        await library()
      }
      list.append(row)
    }
    const count=list.childElementCount
    $('#count').textContent=docs.length?count+' of '+docs.length:''
    if(count===docs.length)$('#count').textContent=count===1?'1 document':count?count+' documents':''
    if(!count && docs.length)list.textContent='No matching documents.'
  }
  select.onchange=$('#filter').oninput=show
  show()
  if(study)return
  $('.upload').onclick=()=>$('#files').click()
  $('#files').onchange=async e=>{
    const files=Array.from(e.target.files)
    main.inert=true
    try {
      for(const f of files){
        try {
          const data=await f.arrayBuffer()
          const check=await load(data.slice(0))
          const d={id:crypto.randomUUID(),name:f.name,pages:check.numPages,folder:select.value}
          await check.loadingTask.destroy()
          await transaction(['docs','files'],s=>{s('docs').put(d,d.id);s('files').put(data,d.id)})
        } catch (err){message('Import failed for '+f.name+' · '+err.message)}
      }
      await library()
    } finally {main.inert=false}
  }
}
async function open(id,initial=1) {
  const token=++generation
  doc=await read('docs',id)
  const loaded=await load(await read('files',id))
  if(token!==generation){loaded.loadingTask.destroy();return}
  pdf=loaded;page=initial;zoom=1;hits=[];current=-1
  main.innerHTML=`<nav><button id="back">‹ Library</button><button id="prev" title="Previous page">‹</button>
    <input type="number" id="page" min="1" aria-label="Page"><span id="pages"></span><button id="next" title="Next page">›</button>
    <button id="minus" aria-label="Zoom out">−</button><button id="fit" title="Fit to width">Fit</button><button id="plus" aria-label="Zoom in">+</button>
    <input id="find" type="search" placeholder="Find in PDF" aria-label="Find in PDF">
    <button id="search">Find</button><span id="status"></span><button id="up" title="Previous match">↑</button><button id="down" title="Next match">↓</button></nav>
    <div id="paper"><div id="sheet"></div></div>`
  $('#pages').textContent='/ '+doc.pages
  $('#page').max=doc.pages
  $('#back').onclick=library
  $('#page').onchange=e=>render(Number(e.target.value))
  $('#prev').onclick=()=>render(page-1)
  $('#next').onclick=()=>render(page+1)
  $('#fit').onclick=()=>{zoom=1;render(page)}
  $('#minus').onclick=()=>{zoom=Math.max(.4,zoom-.2);render(page)}
  $('#plus').onclick=()=>{zoom=Math.min(4,zoom+.2);render(page)}
  $('#find').onkeydown=e=>{if(e.key==='Enter')search()}
  $('#search').onclick=search
  $('#up').onclick=()=>jump(-1)
  $('#down').onclick=()=>jump(1)
  await render(page)
}
function jump(step){
  if(!hits.length)return
  current=(current+step+hits.length)%hits.length
  $('#status').textContent=(current+1)+' / '+hits.length
  render(hits[current].page)
}
async function search(){
  const token=++queryId, term=$('#find').value.trim().toLowerCase(),source=pdf
  hits=[];current=-1
  $('#status').textContent=''
  if(!term)return render(page)
  const found=[]
  for (let i=1;i<=source.numPages;i++){
    if(token!==queryId)return
    $('#status').textContent='Searching '+i
    const text=await (await source.getPage(i)).getTextContent()
    if(token!==queryId)return
    let str='', runs=[]
    for(const item of text.items){
      if(!item.str)continue
      runs.push({start:str.length,item})
      str+=item.str.toLowerCase()+(item.hasEOL?' ':'')
    }
    for(let at=str.indexOf(term);at>=0;at=str.indexOf(term,at+term.length)){
      const run=runs.findLast(r=>r.start<=at)
      if(run)found.push({page:i,item:run.item,offset:at-run.start,length:term.length})
    }
  }
  hits=found
  if(hits.length)jump(1)
  else {$('#status').textContent='No matches';render(page)}
}
async function render(n){
  if(!pdf)return
  const token=++generation
  rendering?.cancel()
  page=Math.max(1,Math.min(doc.pages,Math.floor(n)||1))
  $('#page').value=page
  $('#prev').disabled=page===1
  $('#next').disabled=page===doc.pages
  put('view','pdf',{id:doc.id,page})
  try{
    const p=await pdf.getPage(page)
    if(token!==generation)return
    const box=$('#paper'), sheet=$('#sheet'), size=p.getViewport({scale:1})
    const scale=Math.min(4,(Math.max(180,box.clientWidth-54)/size.width)*zoom,Math.sqrt(16000000/(size.width*size.height)))
    const view=p.getViewport({scale}),canvas=document.createElement('canvas')
    const ratio=Math.min(devicePixelRatio,Math.sqrt(16000000/(view.width*view.height)))
    canvas.width=view.width*ratio;canvas.height=view.height*ratio
    canvas.style.width=sheet.style.width=view.width+'px'
    canvas.style.height=view.height+'px'
    rendering=p.render({canvas,viewport:view,transform:[ratio,0,0,ratio,0,0]})
    await rendering.promise
    if(token!==generation)return
    sheet.replaceChildren(canvas)
    box.scrollTop=0
    const hit=hits[current]
    if(hit?.page===page){
      const t=hit.item, [x,y]=view.convertToViewportPoint(t.transform[4],t.transform[5])
      const mark=document.createElement('mark'),w=t.width*scale/t.str.length,h=t.height*scale
      Object.assign(mark.style,{left:x+hit.offset*w+'px',top:y-h+'px',width:w*hit.length+'px',height:h*1.2+'px'})
      sheet.append(mark);mark.scrollIntoView({block:'center',inline:'center'})
    }
  }catch(e){if(token===generation)message(e.message)}
}
let resize
window.onresize=()=>{clearTimeout(resize);resize=setTimeout(()=>{if(pdf)render(page)},150)}
window.addEventListener('keydown',e=>{
  if(!pdf)return
  if(e.ctrlKey && e.key==='f'){e.preventDefault();$('#find').focus();return}
  if(e.target.tagName==='INPUT')return
  if(e.key==='ArrowRight')render(page+1)
  if(e.key==='ArrowLeft')render(page-1)
})
