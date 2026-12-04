import { useState, type ReactNode } from 'react'
import { ApiError } from '@/lib/api'
import { inputClass } from './styles'

export function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <label className="block text-sm text-slate-700">
      {label}
      {children}
    </label>
  )
}

export function TextInput({
  label,
  value,
  onChange,
  type = 'text',
}: {
  label: string
  value: string
  onChange: (value: string) => void
  type?: string
}) {
  return (
    <Field label={label}>
      <input type={type} value={value} onChange={(e) => onChange(e.target.value)} className={inputClass} />
    </Field>
  )
}

export function TextArea({
  label,
  value,
  onChange,
  rows = 4,
}: {
  label: string
  value: string
  onChange: (value: string) => void
  rows?: number
}) {
  return (
    <Field label={label}>
      <textarea rows={rows} value={value} onChange={(e) => onChange(e.target.value)} className={inputClass} />
    </Field>
  )
}

export function NumberInput({
  label,
  value,
  onChange,
}: {
  label: string
  value: number | null
  onChange: (value: number | null) => void
}) {
  return (
    <Field label={label}>
      <input
        type="number"
        min={0}
        value={value ?? ''}
        onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}
        className={inputClass}
      />
    </Field>
  )
}

export function Checkbox({
  label,
  checked,
  onChange,
}: {
  label: string
  checked: boolean
  onChange: (checked: boolean) => void
}) {
  return (
    <label className="flex items-center gap-2 text-sm">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      {label}
    </label>
  )
}

/**
 * Edits a string list as text. Keeps its own text so blank lines and trailing commas survive while typing;
 * remount it (change its parent's key) to load a new list.
 */
export function ListTextArea({
  label,
  value,
  onChange,
  separator = 'lines',
  rows = 3,
}: {
  label: string
  value: string[]
  onChange: (value: string[]) => void
  separator?: 'lines' | 'commas'
  rows?: number
}) {
  const [text, setText] = useState(() => value.join(separator === 'lines' ? '\n' : ', '))
  const split = (raw: string) =>
    raw
      .split(separator === 'lines' ? '\n' : ',')
      .map((item) => item.trim())
      .filter(Boolean)

  return (
    <Field label={label}>
      <textarea
        rows={rows}
        value={text}
        onChange={(e) => {
          setText(e.target.value)
          onChange(split(e.target.value))
        }}
        className={inputClass}
      />
    </Field>
  )
}

export function ErrorText({ error }: { error: unknown }) {
  if (!(error instanceof Error)) return null
  const fieldErrors = error instanceof ApiError ? Object.values(error.fieldErrors).flat() : []
  return (
    <div role="alert" className="mt-2 text-sm text-red-700">
      <p>{error.message}</p>
      {fieldErrors.length > 0 && (
        <ul className="list-disc pl-5">
          {fieldErrors.map((message) => (
            <li key={message}>{message}</li>
          ))}
        </ul>
      )}
    </div>
  )
}

export function Select<T extends string>({
  label,
  value,
  options,
  onChange,
  emptyLabel,
}: {
  label: string
  value: T | null
  options: readonly T[]
  onChange: (value: T | null) => void
  emptyLabel: string
}) {
  return (
    <Field label={label}>
      <select
        value={value ?? ''}
        onChange={(e) => onChange(e.target.value === '' ? null : (e.target.value as T))}
        className={inputClass}
      >
        <option value="">{emptyLabel}</option>
        {options.map((option) => (
          <option key={option} value={option}>
            {option}
          </option>
        ))}
      </select>
    </Field>
  )
}
