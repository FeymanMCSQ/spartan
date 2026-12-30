// Isolated world. Watch visible progress only while the site offers Stop.
// No request interception, transcript storage or background retries.
(() => {
  if (window !== top || location.origin !== 'https://gemini.google.com' ||
      !/^\/(?:u\/\d+\/)?(?:app|gem)(?:\/|$)/.test(location.pathname)) return
  const composer = '[contenteditable="true"][role="textbox"],rich-textarea [contenteditable="true"],textarea[aria-label*="gemini" i]'
  const last = selector => Array.from(document.querySelectorAll(selector)).at(-1)
  const busy = () => Array.from(document.querySelectorAll(
    'button[aria-label*="stop response" i],button[aria-label*="stop generation" i],.stop-icon'
  )).some(el => el.getClientRects().length)
  const saved = () => /^\/(?:u\/\d+\/)?app\/[a-zA-Z0-9_-]+\/?$/.test(location.pathname)
  function emptyComposer() {
    const box = last(composer)
    return box && !(box.value ?? box.textContent).trim() &&
      !document.querySelector('.attachment-preview,.file-preview,[data-test-id*="attachment-preview"]') &&
      !Array.from(document.querySelectorAll('input[type=file]')).some(input => input.files.length)
  }
  let watch, notice
  function hide() {
    notice?.remove()
    notice = null
  }
  function finish() {
    clearInterval(watch)
    watch = null
    hide()
  }
  function offer(query, stillWaiting) {
    const host = document.createElement('div')
    host.style.cssText='position:fixed;z-index:2147483646;top:64px;left:50%;transform:translateX(-50%);width:min(440px,94vw)'
    const root = host.attachShadow({mode:'open'})
    const style = document.createElement('style')
    style.textContent = `
      section { font:14px/1.45 "Segoe UI",sans-serif; padding:14px 16px; color:#f5f5f5;
        background:#242528; border:1px solid #54565b; border-radius:14px; box-shadow:0 6px 28px #0005 }
      p { margin:4px 0 10px; color:#d0d3da }
      button { background:#393b40; color:inherit; border:0; border-radius:8px;
        font:inherit; padding:7px 11px; margin:3px 6px 0 0; cursor:pointer }
      button:first-of-type { background:#c1ddff; color:#142638 }
      button:hover { filter:brightness(1.18) }`
    const panel = document.createElement('section')
    const title = document.createElement('strong')
    const info = document.createElement('p')
    title.textContent = 'Gemini is taking longer than usual'
    info.setAttribute('role','status')
    info.textContent = 'No visible progress for 45 seconds. Gemini may still be working.'
    panel.append(title,info)
    function button(label, action) {
      const b = document.createElement('button')
      b.type='button'
      b.textContent=label
      b.addEventListener('click',e=>{
        if(!e.isTrusted || notice!==host)return
        if(!stillWaiting()){finish();return}
        action(b)
      })
      panel.append(b)
    }
    button('Keep waiting',finish)
    if (query?.querySelector('.query-text')) button('Copy prompt',async b=>{
      try {
        const text=query.querySelector('.query-text')?.innerText
        if(!text)throw new Error()
        await navigator.clipboard.writeText(text)
        b.textContent='Text copied'
      } catch {info.textContent='Could not copy. Select your prompt and use Ctrl+C.'}
    })
    if (saved() && emptyComposer()) {
      const path=location.pathname
      let armed=false
      button('Reload chat…', b=>{
        if (location.pathname!==path || !emptyComposer()){
          info.textContent='Reload paused. Save any draft and attachments first.'
          armed=false
          b.textContent='Reload chat…'
          return
        }
        if (!armed) {
          armed=true
          b.textContent='Confirm reload'
          info.textContent='Reload this chat from Gemini? Unsaved messages, attachments and partial replies may be lost. Nothing will be resent.'
          return
        }
        finish()
        location.reload()
      })
    }
    root.append(style,panel)
    document.body.append(host)
    notice=host
  }
  function start() {
    finish()
    const prior = last('user-query')
    const started=performance.now()
    let since=started, progress=0, query, path, seen=false
    function stillWaiting(){
      return busy() && path===location.pathname && query===last('user-query') && progress===measure()
    }
    function measure() {
      const reply=last('model-response')
      return (reply?.querySelector('message-content,.model-response-text,.markdown')?.textContent.length ?? 0)
    }
    watch=setInterval(()=>{
      const now=performance.now()
      if(!busy()){
        if(seen || now-started>10000)finish()
        return
      }
      seen=true
      const current=last('user-query')
      if(!current || current===prior || (query && query!==current)){
        if(query || now-started>10000)finish()
        return
      }
      if(path && path!==location.pathname){
        if(!/\/app\/?$/.test(path) || !saved()){finish();return}
        hide()
      }
      query=current
      path=location.pathname
      const next=measure()
      if(progress!==next){
        progress=next
        since=now
        hide()
      } else if(!notice && !document.hidden && now-since>=45000)offer(query,stillWaiting)
    },1000)
  }
  addEventListener('click',e=>{
    if(e.isTrusted && e.target.closest?.('button[aria-label*="send" i],button.send-button'))start()
  },true)
  addEventListener('keydown',e=>{
    if(e.isTrusted && e.key==='Enter' && !e.shiftKey && !e.isComposing && !e.repeat &&
        e.target.closest?.(composer) && !busy())start()
  },true)
  addEventListener('pagehide',finish)
})()
