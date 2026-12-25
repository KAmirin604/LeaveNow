import { useLayoutEffect, useRef } from 'react'
import { FormatBar, RichLine } from './RichText'
import { focusAt, plain, splitSelection } from './richTextDom'
import { points, serialize } from './projectPoints'

export function BulletEditor({ label, value, onChange, allowHeadings = false, certificateMode = false }: {
  label: string
  allowHeadings?: boolean
  certificateMode?: boolean
  value: string
  onChange: (value: string) => void
}) {
  const rows = points(value)
  const group = useRef<HTMLFieldSetElement>(null)
  const caret = useRef<{ row: number; offset: number } | null>(null)

  const active = useRef<number | null>(null)
  const fieldAt = (i: number) => group.current?.querySelectorAll<HTMLElement>('[contenteditable]')[i]
  const heading = (i: number) => allowHeadings && rows[i]?.text.startsWith('## ')
  const canIndent = (i: number) => i > 0 && !heading(i) && !heading(i - 1) && !hasCourses(i)

  function addHeading() {
    let index = Math.min(active.current ?? 0, rows.length - 1)
    while (index > 0 && rows[index].nested) index--
    const next = [...rows]
    next.splice(index, 0, { nested: false, text: '## ' })
    caret.current = { row: index, offset: 0 }
    onChange(serialize(next))
  }

  useLayoutEffect(() => {
    if (!caret.current) return
    const { row, offset } = caret.current
    focusAt(fieldAt(row), offset)
    caret.current = null
  }, [value])

  function groupEnd(i: number) {
    let end = i + 1
    while (rows[end]?.nested) end++
    return end
  }

  function hasCourses(i: number) {
    return certificateMode && !rows[i].nested && rows[i + 1]?.nested
  }

  function remove(i: number) {
    const end = hasCourses(i) ? groupEnd(i) : i + 1
    if (end > i + 1 && !window.confirm('Remove this certificate and all its courses?')) return
    onChange(serialize([...rows.slice(0, i), ...rows.slice(end)]))
  }

  function addCourse(i: number) {
    const next = [...rows]
    const end = groupEnd(i)
    const index = end > i + 1 && !rows[end - 1].text ? end - 1 : end
    if (index !== end) {
      fieldAt(index)?.focus()
      return
    }
    next.splice(index, 0, { nested: true, text: '' })
    caret.current = { row: index, offset: 0 }
    onChange(serialize(next))
  }

  function toggle(i: number, offset: number) {
    if (hasCourses(i)) return
    if (certificateMode && rows[i].nested && rows[i + 1]?.nested) {
      const next = [...rows]
      const [course] = next.splice(i, 1)
      const index = groupEnd(i) - 1
      next.splice(index, 0, { ...course, nested: false })
      caret.current = { row: index, offset }
      onChange(serialize(next))
      return
    }
    caret.current = { row: i, offset }
    onChange(serialize(rows.with(i, { ...rows[i], nested: !rows[i].nested })))
  }

  function editLine(e: React.KeyboardEvent<HTMLDivElement>, i: number) {
    if (e.nativeEvent.isComposing || e.metaKey || e.ctrlKey || e.altKey) return
    if (!['Tab', 'Enter', 'Backspace', 'ArrowUp', 'ArrowDown'].includes(e.key)) return
    const { start, end, left, right } = splitSelection(e.currentTarget)
    const { text, nested } = rows[i]
    if (e.key === 'Tab' && canIndent(i) && nested === e.shiftKey) {
      e.preventDefault()
      toggle(i, start)
    } else if (e.key === 'Enter') {
      e.preventDefault()
      if (!text && nested) return toggle(i, 0)
      if (heading(i) && !right && rows[i + 1] && !heading(i + 1)) {
        focusAt(fieldAt(i + 1), 0)
        return
      }
      const next = [...rows]
      next[i] = { nested, text: heading(i) ? '## ' + left : left }
      const index = hasCourses(i) && !e.shiftKey ? groupEnd(i) : i + 1
      next.splice(index, 0, { nested: !heading(i) && (nested || e.shiftKey), text: right })
      caret.current = { row: index, offset: 0 }
      onChange(serialize(next))
    } else if (e.key === 'Backspace' && start === 0 && end === 0 && i > 0) {
      e.preventDefault()
      if (heading(i) || heading(i - 1)) return
      if (hasCourses(i)) return
      if (nested) return toggle(i, 0)
      const previous = rows[i - 1]
      caret.current = { row: i - 1, offset: plain(previous.text).length }
      const next = [...rows]
      next.splice(i - 1, 2, { ...previous, text: previous.text + text })
      onChange(serialize(next))
    } else if (start === end && !e.shiftKey) {
      const up = e.key === 'ArrowUp' && start === 0 && i > 0
      const down = e.key === 'ArrowDown' && end === plain(text).length - (heading(i) ? 3 : 0) && i < rows.length - 1
      if (!up && !down) return
      e.preventDefault()
      focusAt(fieldAt(up ? i - 1 : i + 1), up ? plain(rows[i - 1].text).length : 0)
    }
  }

  return (
    <fieldset ref={group} className="min-w-0">
      <legend className="sr-only">{label}</legend>
      <div className="flex flex-wrap items-center justify-between">
        <span className="text-sm font-medium text-slate-600">{label}</span>
        <FormatBar onHeading={allowHeadings ? addHeading : undefined} />
      </div>
      <div className="project-outline mt-1.5 rounded-lg border border-slate-200 bg-slate-50 p-2 focus-within:border-blue-500 focus-within:bg-white focus-within:ring-2 focus-within:ring-blue-100">
        {rows.map(({ nested, text }, i) => (
          <div key={i} className={`flex items-start ${nested ? 'ml-6 sm:ml-8' : ''}`}>
            {heading(i) ? <span className="w-8 py-1 text-center font-semibold text-slate-500">H</span> : <button
              type="button"
              title={i === 0 ? 'Main point' : nested ? 'Make main point' : 'Make sub-point'}
              aria-label={`Make point ${i + 1} ${nested ? 'a main point' : 'a sub-point'}`}
              disabled={!canIndent(i)}
              className="size-8 shrink-0 rounded-md text-lg text-slate-600 enabled:cursor-pointer enabled:hover:bg-slate-200"
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => toggle(i, document.activeElement === fieldAt(i) ? splitSelection(fieldAt(i)!).start : 0)}
            >
              {nested ? <span aria-hidden="true" className="mx-auto block size-1.5 rounded-full border" /> : '•'}
            </button>}
            <RichLine
              heading={heading(i)}
              onFocus={() => { active.current = i }}
              label={heading(i) ? 'Achievement subheading' : `${label} ${i + 1}`}
              placeholder={heading(i) ? 'Subheading' : certificateMode ? (nested ? 'Course or detail' : 'Certificate name, issuer and date') : undefined}
              value={heading(i) ? text.slice(3) : text}
              onChange={(line) => onChange(serialize(rows.with(i, { nested, text: heading(i) ? '## ' + line : line })))}
              onKeyDown={(e) => editLine(e, i)}
            />
            {certificateMode && !nested && text.trim() && (
              <button
                type="button"
                className="shrink-0 cursor-pointer rounded-md px-2 py-2 text-xs font-medium text-slate-600 hover:bg-slate-200"
                aria-label={`Add course to ${plain(text)}`}
                onClick={() => addCourse(i)}
              >
                + Course
              </button>
            )}
            {(rows.length > 1 || heading(i)) && (
              <button
                type="button"
                aria-label={`Remove ${label.toLowerCase()} point ${i + 1}`}
                className="size-8 shrink-0 cursor-pointer rounded-md text-slate-400 hover:bg-red-50 hover:text-red-700"
                onClick={() => remove(i)}
              >×</button>
            )}
          </div>
        ))}
      </div>
    </fieldset>
  )
}
