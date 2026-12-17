const article = document.querySelector('main')
const sidebar = document.querySelector('#sidebar')
const nav = sidebar.querySelector('nav')
const search = document.querySelector('#search')
const toggle = document.querySelector('#toggle')
const empty = document.querySelector('#empty')

function showMenu(open) {
  sidebar.classList.toggle('open', open)
  toggle.setAttribute('aria-expanded', open)
}
toggle.addEventListener('click', () => showMenu(!sidebar.classList.contains('open')))
document.addEventListener('click', event => {
  if (toggle.contains(event.target) || event.target.closest('#theme')) return
  if (!sidebar.contains(event.target) || event.target.closest('a')) showMenu(false)
})
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && sidebar.classList.contains('open')) {
    showMenu(false)
    toggle.focus()
  }
})

// Index each heading and its own paragraphs, including table cells and captions.
const topics = []
for (const node of article.children) {
  if (node.matches('h1,h2,h3')) {
    const link = document.createElement('a')
    link.href = '#' + node.id
    link.textContent = node.tagName === 'H1' ? 'はじめに' : node.textContent
    link.className = node.tagName === 'H3' ? 'sub' : 'section'
    nav.append(link)
    topics.push({node, link, text: link.textContent.toLowerCase()})
  }
  if (topics.length) topics.at(-1).text += ' ' + node.textContent.toLowerCase()
}
search.addEventListener('input', () => {
  const keywords = search.value.trim().toLowerCase().split(/\s+/)
  for (const topic of topics) topic.link.hidden = !keywords.every(word => topic.text.includes(word))
  empty.hidden = topics.some(topic => !topic.link.hidden)
})
search.addEventListener('keydown', event => {
  if (event.key === 'Enter') nav.querySelector('a:not([hidden])')?.click()
})

let current
function highlight() {
  const selected = topics.findLast(topic => topic.node.getBoundingClientRect().top <= 110) || topics[0]
  if (!selected || selected === current) return
  current?.link.removeAttribute('aria-current')
  current = selected
  current.link.setAttribute('aria-current', 'location')
  if (!sidebar.matches(':focus-within, :hover') && !search.value && sidebar.clientHeight) {
    const offset = current.link.offsetTop - sidebar.scrollTop
    if (offset < 0 || offset > sidebar.clientHeight - 48) {
      sidebar.scrollTop = current.link.offsetTop - sidebar.clientHeight / 2
    }
  }
}
document.addEventListener('scroll', highlight, { passive: true })
highlight()

// Keep the source as regular Markdown for the offline reader and GitHub.
for (const image of article.querySelectorAll('p > img:only-child')) {
  const paragraph = image.parentElement
  const figure = document.createElement('figure')
  const link = document.createElement('a')
  link.href = image.src
  image.loading = 'lazy'
  if (image.src.endsWith('/start.png')) {
    image.width = 1170
    image.height = 591
  } else if (image.src.endsWith('/presence.png')) {
    image.width = 1170
    image.height = 1020
  } else {
    image.width = 1260
    image.height = 1068
  }
  link.append(image)
  figure.append(link)
  paragraph.replaceWith(figure)
}

const dialog = document.querySelector('dialog')
const zoom = dialog.querySelector('img')
const viewport = dialog.querySelector('.viewport')
const sizeButton = document.querySelector('#size')
function resize(fit) {
  viewport.classList.toggle('fit', fit)
  sizeButton.textContent = fit ? '原寸で表示' : '全体を表示'
  viewport.scrollTo(0, 0)
}
sizeButton.addEventListener('click', () => resize(!viewport.classList.contains('fit')))
for (const link of article.querySelectorAll('figure a')) {
  link.addEventListener('click', event => {
    if (event.ctrlKey || event.metaKey || event.shiftKey) return
    event.preventDefault()
    zoom.src = link.href
    zoom.alt = link.querySelector('img').alt
    dialog.showModal()
    resize(false)
  })
}
dialog.addEventListener('click', event => {
  if (event.target === dialog || event.target === zoom) dialog.close()
})
