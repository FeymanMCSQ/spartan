import {read,put,transaction} from './app.mjs'

// Keep the original UUID stroke keys and viewport for the first board.
// Compound keys partition subsequent boards without rewriting existing ink.
const first='main'
const strokeKey=(id,key)=>id===first?key:[id,key]
const range=(...prefix)=>IDBKeyRange.bound(prefix,[...prefix,[]])
const inkRange=id=>id===first?IDBKeyRange.bound('','\uffff'):range(id)
const viewKey=id=>id===first?'board':['board',id]
const actionKey=(id,step)=>['action',id,step]
const stateKey=id=>['cursor',id]
const all=(store,keys)=>transaction([store],s=>s(store).getAll(keys),'readonly')
const indexKey='board-index'
const historyLimit=150

export async function catalog(){
  const index=await read('view',indexKey)??{current:first,boards:[{id:first,title:'Board 1',versions:[]}]}
  // An existing board is already a complete first page, including its history.
  for(const board of index.boards){
    board.pages??=[board.id]
    board.page??=0
  }
  return index
}
export const saveCatalog=index=>put('view',indexKey,index)
export const saveView=(id,view)=>put('view',viewKey(id),view)
export async function load(id){
  const [ink,view,actions,head]=await Promise.all([
    all('ink',inkRange(id)),read('view',viewKey(id)),
    all('view',range('action',id)),read('view',stateKey(id))
  ])
  return {ink,view,history:{actions,head:head??0}}
}

// Store only the changed strokes and the new operation. Undo/redo moves the
// cursor in the same transaction as the ink so a restart sees a consistent pair.
export function edit(id,history,action,direction){
  const {actions}=history
  const fresh=direction==='draw'
  const backward=direction==='undo'
  const add=backward?action.remove:action.add
  const remove=backward?action.add:action.remove
  const discarded=[]
  if(fresh){
    action.step=history.head+1
    while(actions.length && actions.at(-1).step>history.head)discarded.push(actions.pop().step)
    actions.push(action)
    if(actions.length>historyLimit)discarded.push(actions.shift().step)
  }
  history.head+=backward?-1:1
  return transaction(['ink','view'],s=>{
    for(const stroke of remove)s('ink').delete(strokeKey(id,stroke.id))
    for(const stroke of add)s('ink').put(stroke,strokeKey(id,stroke.id))
    for(const step of discarded)s('view').delete(actionKey(id,step))
    if(fresh)s('view').put(action,actionKey(id,action.step))
    s('view').put(history.head,stateKey(id))
  })
}

export function rewrite(id,view,ink,history){
  return transaction(['ink','view'],s=>{
    s('ink').delete(inkRange(id))
    for(const stroke of ink)s('ink').put(stroke,strokeKey(id,stroke.id))
    s('view').delete(range('action',id))
    for(const action of history.actions)s('view').put(action,actionKey(id,action.step))
    s('view').put(history.head,stateKey(id))
    s('view').put(view,viewKey(id))
  })
}

export async function create(index,title,version){
  const id=crypto.randomUUID()
  const copy=version?await read('view',['version',version]):null
  if(version&&!copy)throw new Error('This version could not be opened.')
  const snapshots=copy?.pages??(copy?[copy]:[])
  const pages=[id,...snapshots.slice(1).map(()=>crypto.randomUUID())]
  const next={current:id,boards:[{id,title,versions:[],pages,page:copy?.page??0},...index.boards]}
  await transaction(['ink','view'],s=>{
    snapshots.forEach(({ink,view},i)=>{
      for(const stroke of ink)s('ink').put(stroke,strokeKey(pages[i],stroke.id))
      if(view)s('view').put(view,viewKey(pages[i]))
    })
    s('view').put(next,indexKey)
  })
  return next
}

export async function version(index,title,view,ink){
  const next=structuredClone(index)
  const id=crypto.randomUUID()
  const board=next.boards.find(b=>b.id===next.current)
  const pages=await Promise.all(board.pages.map(async(key,i)=>{
    if(i===board.page)return {ink,view}
    const [otherInk,otherView]=await Promise.all([all('ink',inkRange(key)),read('view',viewKey(key))])
    return {ink:otherInk,view:otherView}
  }))
  board.versions.unshift({id,title,time:Date.now(),count:pages.length})
  await transaction(['view'],s=>{
    s('view').put({pages,page:board.page},['version',id])
    s('view').put(next,indexKey)
  })
  return next
}

export function removePage(next,id){
  return transaction(['ink','view'],s=>{
    s('ink').delete(inkRange(id))
    s('view').delete(range('action',id))
    s('view').delete(stateKey(id))
    s('view').delete(viewKey(id))
    s('view').put(next,indexKey)
  })
}

export async function forgetVersion(index,id){
  const next=structuredClone(index)
  const board=next.boards.find(b=>b.id===next.current)
  board.versions=board.versions.filter(v=>v.id!==id)
  await transaction(['view'],s=>{
    s('view').delete(['version',id])
    s('view').put(next,indexKey)
  })
  return next
}
