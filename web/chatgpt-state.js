// Only the status leaves the page. Never return a message, URL or challenge value.
(() => {
  if (location.origin !== 'https://chatgpt.com') return 'loading'
  const visible = el => el && el.getClientRects().length && getComputedStyle(el).visibility !== 'hidden'
  const composers = document.querySelectorAll([
    '#prompt-textarea','#mobile-composer-prompt','textarea[name="prompt-textarea"]',
    'form [contenteditable].ProseMirror','[data-testid*="composer"] [contenteditable]',
    '[contenteditable][role="textbox"]','textarea[placeholder*="Ask ChatGPT" i]'
  ].join(','))
  if (Array.from(composers).some(el=>visible(el) && (el.isContentEditable || el instanceof HTMLTextAreaElement) &&
    !el.disabled && !el.readOnly && !el.closest('[inert],[aria-disabled="true"],[aria-readonly="true"]'))) return 'ready'
  const heading = document.querySelector('h1,h2,[role="heading"]')
  if (/^stuck looping\??$/i.test(heading?.textContent.trim() || '') ||
      (!document.querySelector('#thread') && document.body?.innerText.trim().startsWith('Stuck looping?'))) return 'loop'
  if (/just a moment|checking your browser|verify you are human/i.test(document.title) ||
      document.querySelector('#challenge-running,#challenge-form,.cf-turnstile,iframe[src^="https://challenges.cloudflare.com/"]')) return 'verify'
  return 'loading'
})()
