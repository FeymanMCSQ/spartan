// Isolated toolbar action. Optional diagnostics only check availability.
// Let the site's own control handle audio. Never open a microphone here.
(async () => {
  if (window !== top || !['https://chatgpt.com','https://gemini.google.com'].includes(location.origin)) return 'unavailable'
  if (!navigator.mediaDevices?.getUserMedia) return 'device'
  const permission = await navigator.permissions.query({name:'microphone'})
  if (permission.state !== 'granted') return permission.state
  const gpt = location.hostname === 'chatgpt.com'
  const label = gpt ? /^(?:start|use|open|enter) (?:advanced )?voice(?: mode| chat| conversation)?$/i
    : /^(?:(?:use |turn on |start |enable )?(?:the )?(?:mic(?:rophone)?|voice input|voice search|dictation|speech recognition)|speak|talk to gemini|start (?:gemini )?live)$/i
  const visible = el => el.checkVisibility({visibilityProperty:true}) && !el.closest('[inert],[aria-hidden="true"]')
  const startControl = el => {
    const name=(el.getAttribute('aria-label') || el.title || '').trim()
    if(label.test(name)) return true
    if(gpt || /stop|off|mute|send|submit|end |cancel/i.test(name)) return false
    return !!el.querySelector('[fonticon="mic"],[fonticon="mic_none"],[data-mat-icon-name="mic"]') ||
      el.matches('[data-test-id="speech-dictation-mic-button"],[data-test-id="microphone-button"]')
  }
  const matches = [...document.querySelectorAll('button,[role=button]')]
    .filter(el => startControl(el) && visible(el))
  if (matches.length !== 1) return 'missing'
  const button = matches[0]
  if (button.matches(':disabled,[aria-disabled="true"]')) return 'disabled'
  if (button.closest('a[href]') || button.matches('[aria-pressed="true"]')) return 'unavailable'
  if (globalThis.spartanCheckOnly) return 'available'
  button.focus({preventScroll:true})
  if (!document.hasFocus()) return 'focus'
  button.click()
  // Do not retry clicks. A second activation can stop an in-progress call.
  for (let i=0;i<16;i++) {
    await new Promise(resolve=>setTimeout(resolve,250))
    if (!button.isConnected || !visible(button) || button.matches('[aria-pressed="true"]') ||
        !startControl(button) ||
        document.querySelector('dialog[open],[role=dialog][aria-modal=true]')) return 'changed'
  }
  return 'unchanged'
})()
