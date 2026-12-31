// Isolated toolbar action. Optional diagnostics only check availability.
// Let the site's own control handle audio. Never open a microphone here.
(async () => {
  if (window !== top || location.origin !== 'https://chatgpt.com') return 'unavailable'
  if (!navigator.mediaDevices?.getUserMedia) return 'device'
  const permission = await navigator.permissions.query({name:'microphone'})
  if (permission.state !== 'granted') return permission.state
  const label = /^(?:start|use|open|enter) (?:advanced )?voice(?: mode| chat| conversation)?$/i
  const visible = el => el.checkVisibility({visibilityProperty:true}) && !el.closest('[inert],[aria-hidden="true"]')
  const startControl = el => {
    const name=(el.getAttribute('aria-label') || el.title || '').trim()
    return label.test(name)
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
