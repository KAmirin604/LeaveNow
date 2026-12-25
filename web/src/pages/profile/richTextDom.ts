export function plain(value: string) {
  return value.replace(/\[\/?[biu]\]/g, '')
}

// Only construct known elements. Pasted or imported HTML is always text.
export function render(field: HTMLElement, value: string) {
  field.replaceChildren()
  const styles = new Set<string>()
  for (const part of value.split(/(\[\/?[biu]\])/g)) {
    if (!part) continue
    if (/^\[\/?[biu]\]$/.test(part)) {
      if (part[1] === '/') styles.delete(part[2])
      else styles.add(part[1])
      continue
    }
    let parent = field
    for (const style of styles) parent = parent.appendChild(document.createElement(style))
    parent.append(part)
  }
  if (value.endsWith('\n')) field.append(document.createElement('br'))
}

export function read(node: Node): string {
  if (node.nodeType === Node.TEXT_NODE) return (node.textContent ?? '').replaceAll('\u00a0', ' ')
  const body = Array.from(node.childNodes, read).join('')
  const tag = node.nodeName.toLowerCase()
  return body && ['b', 'i', 'u'].includes(tag) ? '[' + tag + ']' + body + '[/' + tag + ']' : body
}

export function splitSelection(field: HTMLElement) {
  const range = window.getSelection()!.getRangeAt(0)
  const before = document.createRange()
  before.selectNodeContents(field)
  const after = before.cloneRange()
  before.setEnd(range.startContainer, range.startOffset)
  after.setStart(range.endContainer, range.endOffset)
  return { left: read(before.cloneContents()), right: read(after.cloneContents()), start: before.toString().length, end: before.toString().length + range.toString().length }
}

export function focusAt(field: HTMLElement | undefined, offset: number) {
  if (!field) return
  field.focus()
  const walker = document.createTreeWalker(field, NodeFilter.SHOW_TEXT)
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const length = node.textContent?.length ?? 0
    if (offset <= length) return window.getSelection()?.collapse(node, offset)
    offset -= length
  }
  window.getSelection()?.collapse(field, field.childNodes.length)
}
