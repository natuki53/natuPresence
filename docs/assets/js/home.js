const styles = document.querySelector('.styles')
styles.hidden = false
for (const button of styles.children) {
  button.addEventListener('click', () => {
    for (const choice of styles.children) choice.setAttribute('aria-pressed', choice === button)
    const key = button.dataset.style
    document.querySelector('#large').src = './discord-assets~/' + key + '_main.png'
    document.querySelector('#small').src = './discord-assets~/' + key + '_edit.png'
  })
}

// The demo uses a local clock and never connects to Discord.
const timer = document.querySelector('.timer span')
const start = performance.now()
if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
  setInterval(() => {
    const elapsed = 1448000 + performance.now() - start
    timer.textContent = new Date(elapsed).toISOString().slice(11, 19)
  }, 1000)
}
