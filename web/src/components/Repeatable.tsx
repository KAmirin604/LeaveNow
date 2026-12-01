import { useRef, useState, type ReactNode } from 'react'
import { dangerLink, secondaryButton } from './styles'

/** A list of sub-forms with Add / Remove. Keys stay stable across removals so each item keeps its own input state. */
export function Repeatable<T>({
  title,
  items,
  onChange,
  createItem,
  renderItem,
}: {
  title: string
  items: T[]
  onChange: (items: T[]) => void
  createItem: () => T
  renderItem: (item: T, update: (item: T) => void) => ReactNode
}) {
  const nextKey = useRef(items.length)
  const [keys, setKeys] = useState(() => items.map((_, index) => index))

  return (
    <fieldset className="space-y-3">
      <legend className="font-medium">{title}</legend>
      {items.map((item, index) => (
        <div key={keys[index]} className="space-y-2 rounded-md border border-slate-200 p-3">
          {renderItem(item, (next) => onChange(items.map((existing, i) => (i === index ? next : existing))))}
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
        </div>
      ))}
      <button
        type="button"
        className={secondaryButton}
        onClick={() => {
          setKeys([...keys, nextKey.current++])
          onChange([...items, createItem()])
        }}
      >
        Add
      </button>
    </fieldset>
  )
}
