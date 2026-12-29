// Only installed in the isolated setup world. Ask the shell to open the
// selected service's fixed home page. No URLs or page data cross this bridge.
(() => {
  if (window !== window.top || !['https://chatgpt.com','https://gemini.google.com'].includes(location.origin)) return
  const action = /^(?:(?:log|sign)\s*in(?:\s+(?:to (?:chatgpt|gemini)|with google))?|continue with google|sign up with google)$/i
  function loginControl(el) {
    if (el.matches('[data-testid="login-button"],[data-testid="login-with-google"],[data-test-id="sign-in-button"]')) return true
    if (!el.matches('a,button,[role="button"],[role="link"],input[type="submit"]')) return false
    const labels=[el.getAttribute('aria-label'),el.getAttribute('title'),el.textContent,el.getAttribute('value')]
    if (labels.some(text=>text && action.test(text.replace(/\s+/g,' ').trim()))) return true
    if (!el.matches('a[href]')) return false
    try {
      const url = new URL(el.getAttribute('href'),location.href)
      return url.protocol==='https:' && (
        ['accounts.google.com','auth.openai.com'].includes(url.hostname) ||
        (url.origin===location.origin && /^\/auth\/(?:login|signin)(?:\/|$)/.test(url.pathname)))
    } catch { return false }
  }
  window.addEventListener('click',event=>{
    if (!event.isTrusted || event.button!==0 || typeof window.spartanSignIn!=='function') return
    if (!event.composedPath().some(el=>el instanceof Element && loginControl(el))) return
    event.preventDefault()
    event.stopImmediatePropagation()
    window.spartanSignIn('login')
  },true)
})()
