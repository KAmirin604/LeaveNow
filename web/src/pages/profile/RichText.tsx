import { useLayoutEffect, useRef } from 'react'

import { focusAt, read, render, splitSelection } from './richTextDom'

export function FormatBar({ onHeading }: { onHeading?: () => void }) {
  return (
    <div className="flex items-center gap-1 text-sm text-slate-600">
      {(['Bold', 'Italic', 'Underline'] as const).map((name) => (
        <button type="button" key={name} aria-label={name} title={name}
          className={'size-8 cursor-pointer rounded hover:bg-slate-100 ' + (name === 'Bold' ? 'font-bold' : name === 'Italic' ? 'italic' : 'underline')}
          onMouseDown={(e) => e.preventDefault()}
          onClick={(e) => {
            const field = window.getSelection()?.anchorNode
            if (field && e.currentTarget.closest('fieldset')?.contains(field))
              document.execCommand(name.toLowerCase())
          }}
        >{name[0]}</button>
      ))}
      {onHeading && <button type="button" className="cursor-pointer rounded px-2 py-1 text-xs font-semibold hover:bg-slate-100"
        onMouseDown={(e) => e.preventDefault()} onClick={onHeading}>+ Subheading</button>}
    </div>
  )
}

export function RichLine({ label, value, placeholder, onChange, onKeyDown, onFocus, heading }: {
  label: string
  value: string
  placeholder?: string
  onChange: (value: string) => void
  onKeyDown?: React.KeyboardEventHandler<HTMLDivElement>
  onFocus?: () => void
  heading?: boolean
}) {
  const ref = useRef<HTMLDivElement>(null)
  const caret = useRef<number | null>(null)
  useLayoutEffect(() => {
    const field = ref.current!
    if (read(field) !== value) render(field, value)
    if (caret.current !== null) {
      focusAt(field, caret.current)
      caret.current = null
    }
  }, [value])

  return <div ref={ref} role="textbox" aria-multiline={!onKeyDown} contentEditable aria-label={label} data-placeholder={placeholder}
    className={'rich-line min-h-8 min-w-0 flex-1 scroll-mt-16 px-1 py-1 text-sm leading-6 whitespace-pre-wrap text-slate-900 outline-none [overflow-wrap:anywhere] ' + (heading ? 'font-semibold' : '')}
    onFocus={onFocus}
    onInput={(e) => onChange(read(e.currentTarget))}
    onDrop={(e) => e.preventDefault()}
    onPaste={(e) => {
      e.preventDefault()
      const lines = e.clipboardData.getData('text/plain').replace(/\r\n?/g, '\n')
      if (!lines.includes('\n')) document.execCommand('insertText', false, lines)
      else {
        const { left, right } = splitSelection(e.currentTarget)
        onChange(left + lines + right)
      }
    }}
    onKeyDown={(e) => {
      if (onKeyDown) onKeyDown(e)
      else if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
        e.preventDefault()
        const field = e.currentTarget
        const { left, right, start } = splitSelection(field)
        caret.current = start + 1
        onChange(left + '\n' + right)
      }
    }}
  />
}

export function SummaryEditor({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  return <fieldset className="min-w-0 sm:col-span-2">
    <legend className="sr-only">Summary</legend>
    <div className="flex items-center justify-between">
      <span className="text-sm font-medium text-slate-600">Summary</span>
      <FormatBar />
    </div>
    <div className="mt-1 min-h-24 rounded-lg border border-slate-200 bg-slate-50 px-2 py-1 focus-within:border-blue-500 focus-within:bg-white focus-within:ring-2 focus-within:ring-blue-100">
      <RichLine label="Summary" value={value} onChange={onChange} />
    </div>
  </fieldset>
}
