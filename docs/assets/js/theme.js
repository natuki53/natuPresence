(() => {
  const key = 'natuPresence-theme'
  const system = matchMedia('(prefers-color-scheme: dark)')
  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)')
  const root = document.documentElement
  let preference
  let fadeTimer

  function isDark() {
    return preference === 'dark' || (preference !== 'light' && system.matches)
  }

  function restore() {
    try { preference = localStorage.getItem(key) } catch {}
    apply()
  }

  function apply() {
    const dark = isDark()
    root.style.colorScheme = dark ? 'dark' : 'light'

    const button = document.querySelector('#theme')
    if (!button) return
    button.hidden = false
    button.dataset.mode = root.style.colorScheme
    button.title = dark ? 'ライトモードに切り替える' : 'ダークモードに切り替える'
    button.setAttribute('aria-label', button.title)
    for (const source of document.querySelectorAll('.brand source, h1 source')) {
      source.media = dark ? 'all' : 'not all'
    }
  }

  function toggleTheme(event) {
    preference = isDark() ? 'light' : 'dark'
    try { localStorage.setItem(key, preference) } catch {}
    if (reducedMotion.matches) return apply()

    if (!document.startViewTransition) {
      root.classList.add('theme-fade')
      clearTimeout(fadeTimer)
      fadeTimer = setTimeout(() => root.classList.remove('theme-fade'), 260)
      return apply()
    }

    // Use the button center for both pointer and keyboard activation.
    const { left, top, width, height } = event.currentTarget.getBoundingClientRect()
    const x = left + width / 2
    const y = top + height / 2
    const radius = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y))
    root.style.setProperty('--theme-origin', `${x}px ${y}px`)
    root.style.setProperty('--theme-radius', `${Math.ceil(radius)}px`)
    const transition = document.startViewTransition(() => {
      apply()
      return Promise.allSettled(Array.from(document.querySelectorAll('picture img'), img => img.decode()))
    })
    // A second toggle may cancel the animation before the first frame.
    transition.ready.catch(error => {
      if (error.name !== 'AbortError') console.warn(error)
    })
  }

  restore()
  document.addEventListener('DOMContentLoaded', () => {
    apply()
    document.querySelector('#theme').addEventListener('click', toggleTheme)
  })
  system.addEventListener('change', apply)
  window.addEventListener('pageshow', restore)
  window.addEventListener('storage', event => {
    if (event.key === key || event.key === null) restore()
  })
})()
