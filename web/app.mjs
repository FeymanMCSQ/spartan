export const $ = s => document.querySelector(s)
let timer
export function message(text) {
  const out=$('output')
  out.textContent=text
  out.hidden=false
  clearTimeout(timer)
  timer=setTimeout(()=>out.hidden=true,5500)
}
window.addEventListener('unhandledrejection',e=>message(e.reason?.message || 'Could not save changes.'))
window.addEventListener('contextmenu',e=>e.preventDefault())
window.addEventListener('dragover',e=>e.preventDefault())
window.addEventListener('drop',e=>e.preventDefault())
const db = await new Promise((resolve,reject)=>{
  const req=indexedDB.open('spartan',1)
  req.onupgradeneeded=()=>['docs','files','ink','view'].forEach(k=>req.result.createObjectStore(k))
  req.onsuccess=()=>resolve(req.result)
  req.onerror=()=>reject(req.error)
})
export function transaction(stores,fn,mode='readwrite') {
  return new Promise((resolve,reject)=>{
    const tx=db.transaction(stores,mode)
    let request
    try {request=fn(name=>tx.objectStore(name))}
    catch(error){tx.abort();reject(error);return}
    tx.oncomplete=()=>resolve(request?.result)
    tx.onabort=()=>reject(tx.error)
  })
}
export const read=(store,key)=>transaction(store,s=>key===undefined?s(store).getAll():s(store).get(key),'readonly')
export const put=(store,key,value)=>transaction(store,s=>s(store).put(value,key))
const page=location.hash==='#whiteboard'?'board':'library'
import('./'+page+'.mjs').then(mod=>mod.start()).catch(err=>message(err.message))
