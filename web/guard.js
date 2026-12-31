// Installed before site code, only on Spartan's ChatGPT origin.
(() => {
  if (location.origin !== 'https://chatgpt.com') return
  const common = '[aria-label*="temporary chat" i],[title*="temporary chat" i],[data-testid*="temporary" i],[data-test-id*="temporary" i]'
  const selector = common + ',button:has(use[href*="icon-incognito"]),[role="menuitem"]:has(use[href*="icon-incognito"])'
  // A verification document can have the same origin as ChatGPT. Leave its
  // forms, navigation and history alone. Native URL and popup rules stay on.
  if (location.pathname.startsWith('/cdn-cgi/')) return
  const app = '#prompt-textarea,#mobile-composer-prompt,textarea[name="prompt-textarea"],[data-testid="login-button"],[data-testid="send-button"],[data-testid^="conversation-turn-"],#thread,' + selector
  // The sidebar can become interactive before the editor is mounted.
  const chatLabel = el => /^(?:new chat|temporary chat)$/i.test(el.textContent.trim())
  const links = 'button,a,[role="button"]'
  const hasChatUI = node => node.matches(app) || node.querySelector(app) ||
    (node.matches(links) && chatLabel(node)) || Array.from(node.querySelectorAll(links)).some(chatLabel)
  if (!document.documentElement || !hasChatUI(document.documentElement)) {
    const observer = new MutationObserver(records => {
      for (const r of records) {
        for (const node of r.addedNodes) {
          const el=node.nodeType===Node.TEXT_NODE?node.parentElement?.closest(links):node
          if (!(el instanceof Element) || !el.isConnected || !hasChatUI(el)) continue
          observer.disconnect()
          install()
          return
        }
      }
    })
    observer.observe(document,{childList:true,subtree:true})
    return
  }
  install()
  function install() {
    const controls='button,[role=menuitem],[role=button]'
    const tempLabel = el => /^(?:start |turn on |new )?temporary chat$/i.test(el.textContent.trim())
    const temp = el => el.matches(selector) || (el.matches(controls) && tempLabel(el))
    const stop = e => { e.preventDefault(); e.stopImmediatePropagation() }
    function allowed(raw) {
      try {
        const u = new URL(raw, location.href)
        return u.origin === location.origin && u.protocol === 'https:' &&
          !/temporary|temp[-_]?chat|incognito|ephemeral|\/(?:settings|auth|logout)(?:[/?#]|$)/i.test(decodeURIComponent(u.href)) &&
          /^\/(?:$|(?:c|g|share|project|library|search|canvas)(?:\/|$))/.test(u.pathname)
      } catch { return false }
    }
    const style = document.createElement('style')
    style.textContent = selector + ',[data-spartan-hidden]{display:none!important;pointer-events:none!important}'
    const hideLabel = control => {
      if (tempLabel(control)) control.setAttribute('data-spartan-hidden','')
    }
    const replyArea = '[data-testid^="conversation-turn-"]'
    function inspect(node) {
      if (!node.isConnected) return
      if (node.nodeType===Node.TEXT_NODE) {
        if(node.length>80 || !/temporary|chat/i.test(node.data)) return
        const control=node.parentElement?.closest(controls)
        if(control) hideLabel(control)
        return
      }
      if (!(node instanceof Element)) return
      if (node.matches(controls)) hideLabel(node)
      else if (node.closest(replyArea)) return
      else if (!node.firstElementChild && node.firstChild) inspect(node.firstChild)
      if (node.firstElementChild && !node.closest(replyArea)) node.querySelectorAll(controls).forEach(hideLabel)
    }
    if(document.head) document.head.append(style)
    new MutationObserver(records => {
      if (document.head && !style.isConnected) document.head.append(style)
      for (const r of records) {
        if(r.type==='characterData') inspect(r.target)
        else for(const n of r.addedNodes) inspect(n)
      }
    }).observe(document, {subtree:true,childList:true,characterData:true})
    document.querySelectorAll(controls).forEach(hideLabel)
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
          || e.key==='F12' || (e.target instanceof Element && e.target.matches(controls) && temp(e.target))) stop(e)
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
  }
})()
