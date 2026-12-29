// Installed before site code, only on Spartan's two study origins.
(() => {
  const gpt = location.origin === 'https://chatgpt.com'
  if (!gpt && location.origin !== 'https://gemini.google.com') return
  const common = '[aria-label*="temporary chat" i],[title*="temporary chat" i],[data-testid*="temporary" i],[data-test-id*="temporary" i]'
  const selector = common + (gpt
    ? ',button:has(use[href*="icon-incognito"]),[role="menuitem"]:has(use[href*="icon-incognito"])'
    : ',.temp-chat-button,button:has([fonticon="gemini_chat_temp"]),button:has([data-mat-icon-name="gemini_chat_temp"])')
  const temp = el => el.matches(selector) || (el.matches('button,[role=menuitem],[role=button]') &&
    /^(?:start |turn on |new )?temporary chat$/i.test(el.textContent.trim()))
  const stop = e => { e.preventDefault(); e.stopImmediatePropagation() }
  function allowed(raw) {
    try {
      const u = new URL(raw, location.href)
      return u.origin === location.origin && u.protocol === 'https:' &&
        !/temporary|temp[-_]?chat|incognito|ephemeral|\/(?:settings|auth|logout)(?:[/?#]|$)/i.test(decodeURIComponent(u.href)) &&
        (gpt ? /^\/(?:$|(?:c|g|share|project|library|search|canvas)(?:\/|$))/.test(u.pathname)
          : /^\/(?:u\/\d+\/)?(?:$|(?:app|gem|share)(?:\/|$))/.test(u.pathname))
    } catch { return false }
  }
  const style = document.createElement('style')
  style.textContent = selector + ',[data-spartan-hidden]{display:none!important;pointer-events:none!important}'
  const controls='button,[role=menuitem],[role=button],.temp-chat-button'
  function restrict(el) {
    if (el && !el.inert && temp(el)) {
      el.inert = true
      el.setAttribute('data-spartan-hidden','')
      el.style.setProperty('display','none','important')
    }
  }
  function scan(node) {
    if (!(node instanceof Element) || !node.isConnected) return
    if (node.matches(controls)) restrict(node)
    node.querySelectorAll(controls).forEach(restrict)
  }
  new MutationObserver(records => {
    if (document.head && !style.isConnected) document.head.append(style)
    const changed=new Set()
    for (const r of records) {
      for (const n of r.addedNodes) if(n instanceof Element) changed.add(n)
      restrict(r.target.closest?.(controls))
    }
    for (const n of changed) {
      let ancestor=n.parentElement
      while(ancestor && !changed.has(ancestor))ancestor=ancestor.parentElement
      if(!ancestor)scan(n)
    }
  }).observe(document, {subtree:true,childList:true,attributes:true,
    attributeFilter:['aria-label','title','fonticon','href','data-testid','data-test-id']})
  scan(document.documentElement)
  for (const type of ['pointerdown','mousedown','click','auxclick','touchstart','submit']) {
    window.addEventListener(type,e=>{
      if (type==='auxclick') return stop(e)
      for (const el of e.composedPath()) {
        if (!(el instanceof Element)) continue
        if (temp(el) || (el.matches('a[href],area[href]') && !allowed(el.getAttribute('href'))) ||
          (type==='submit' && el.matches('form') && !allowed(el.action))) return stop(e)
      }
    },{capture:true,passive:false})
  }
  for (const type of ['contextmenu','dragstart']) window.addEventListener(type,stop,true)
  window.addEventListener('drop',e=>{if(!e.dataTransfer?.files.length) stop(e)},true)
  window.addEventListener('keydown',e=>{
    if (((e.ctrlKey || e.metaKey) && e.shiftKey && ['KeyN','KeyJ','KeyT','KeyP','KeyI','KeyC'].includes(e.code))
        || e.key==='F12' || (e.target instanceof Element && temp(e.target))) stop(e)
  },true)
  window.open = () => null
  window.navigation?.addEventListener('navigate',e=>{
    if (!allowed(e.destination.url) && e.cancelable) e.preventDefault()
  })
  for (const name of ['pushState','replaceState']) {
    const original = history[name]
    history[name] = function(...args) {
      if (args[2] == null || allowed(args[2])) return original.apply(this,args)
    }
  }
})()
