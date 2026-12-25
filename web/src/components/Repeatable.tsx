import { useState, type ReactNode } from 'react'

export function Repeatable<T>({
  title,
  description,
  inline = false,
  items,
  onChange,
  createItem,
  renderItem,
  rowClassName = 'profile-entry space-y-4',
}: {
  title: string
  description?: string
  inline?: boolean
  items: T[]
  onChange: (items: T[]) => void
  createItem: () => T
  renderItem: (item: T, update: (item: T) => void, index: number) => ReactNode
  rowClassName?: string
}) {
  // Keep placeholder rows local so focus alone never edits the form.
  const [keys, setKeys] = useState(() => Array.from({ length: items.length + 1 }, (_, i) => i))
  const rows = keys.map((_, index) => items[index] ?? createItem())

  function update(index: number, next: T) {
    if (index === keys.length - 1) setKeys([...keys, keys[index] + 1])
    const updated = rows.slice(0, Math.max(items.length, index + 1))
    updated[index] = next
    onChange(updated)
  }

  return (
    <fieldset id={inline ? undefined : title.toLowerCase()} tabIndex={-1} className={inline ? 'min-w-0 space-y-4' : 'profile-section'}>
      <legend className={inline ? 'sr-only' : undefined}>{title}</legend>
      {description && <p className="mb-5 text-sm leading-6 text-slate-600">{description}</p>}
      {rows.map((item, index) => (
        <div
          key={keys[index]}
          className={rowClassName}
          onFocus={() => {
            // Limit the list to two trailing blanks so Tab can leave this section.
            if (index === keys.length - 1 && index === items.length) {
              setKeys([...keys, keys[index] + 1])
            }
          }}
        >
          {renderItem(item, (next) => update(index, next), index)}
          {index < items.length && (
            <button
              type="button"
              className="flex size-10 cursor-pointer items-center justify-center rounded-lg text-slate-500 hover:bg-red-50 hover:text-red-700 focus-visible:outline-2 focus-visible:outline-blue-600"
              title={`Remove ${title.toLowerCase()} row ${index + 1}`}
              aria-label={`Remove ${title.toLowerCase()} row ${index + 1}`}
              onClick={() => {
                setKeys(keys.filter((_, i) => i !== index))
                onChange(items.filter((_, i) => i !== index))
              }}
            >
              <svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">
                <path d="M3 6h18M9 6V3h6v3M5 6l1 14a1 1 0 0 0 1 1h10a1 1 0 0 0 1-1l1-14M10 10v7m4-7v7" />
              </svg>
            </button>
          )}
        </div>
      ))}
    </fieldset>
  )
}
