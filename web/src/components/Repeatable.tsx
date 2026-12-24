import { useState, type ReactNode } from 'react'
import { dangerLink } from './styles'

export function Repeatable<T extends object>({
  title,
  description,
  items,
  onChange,
  createItem,
  renderItem,
  rowClassName = 'space-y-2 rounded-md border border-slate-200 p-3',
}: {
  title: string
  description?: string
  items: T[]
  onChange: (items: T[]) => void
  createItem: () => T
  renderItem: (item: T, update: (item: T) => void) => ReactNode
  rowClassName?: string
}) {
  // Keep placeholder rows local so focus alone never edits the profile.
  const [keys, setKeys] = useState(() => Array.from({ length: items.length + 1 }, (_, i) => i))
  const rows = keys.map((_, index) => items[index] ?? createItem())

  function update(index: number, next: T) {
    if (index === keys.length - 1) setKeys([...keys, keys[index] + 1])
    const updated = rows.slice(0, Math.max(items.length, index + 1))
    updated[index] = next
    onChange(updated)
  }

  return (
    <fieldset className="space-y-3">
      <legend className="font-medium">{title}</legend>
      {description && <p className="text-sm text-slate-600">{description}</p>}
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
          {renderItem(item, (next) => update(index, next))}
          {index < items.length && (
            <button
              type="button"
              className={dangerLink}
              onClick={() => {
                setKeys(keys.filter((_, i) => i !== index))
                onChange(items.filter((_, i) => i !== index))
              }}
            >
              Remove
            </button>
          )}
        </div>
      ))}
    </fieldset>
  )
}
