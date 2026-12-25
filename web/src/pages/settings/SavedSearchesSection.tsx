import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Checkbox, ErrorText, TextInput } from '@/components/form'
import { dangerLink, primaryButton } from '@/components/styles'
import { createSearch, deleteSearch, getSearches, updateSearch } from '@/lib/endpoints'
import type { SavedSearch, SavedSearchInput } from '@/lib/types'

const blankSearch: SavedSearchInput = {
  keywords: '',
  location: '',
  includeLinkedIn: true,
  includeJobStreet: true,
  enabled: true,
}

const toInput = ({ keywords, location, includeLinkedIn, includeJobStreet, enabled }: SavedSearch): SavedSearchInput => ({
  keywords,
  location,
  includeLinkedIn,
  includeJobStreet,
  enabled,
})

export function SavedSearchesSection() {
  const queryClient = useQueryClient()
  const searches = useQuery({ queryKey: ['searches'], queryFn: getSearches })
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['searches'] })
  const update = useMutation({
    mutationFn: ({ id, input }: { id: number; input: SavedSearchInput }) => updateSearch(id, input),
    onSuccess: refresh,
  })
  const remove = useMutation({ mutationFn: deleteSearch, onSuccess: refresh })

  return (
    <section className="space-y-5">
      <h2 className="font-semibold">Saved searches</h2>
      {searches.isPending ? (
        <p>Loading…</p>
      ) : searches.isError ? (
        <ErrorText error={searches.error} />
      ) : searches.data.length === 0 ? (
        <p className="text-sm text-slate-600">No searches yet. Add one below.</p>
      ) : (
        <ul className="divide-y divide-slate-200">
          {searches.data.map((search) => (
            <li key={search.id} className="flex flex-wrap items-center gap-x-4 gap-y-2 py-3 text-sm">
              <span className="font-medium">{search.keywords}</span>
              <span className="text-slate-600">{search.location || 'Any location'}</span>
              <span className="text-slate-600">
                {[search.includeLinkedIn && 'LinkedIn', search.includeJobStreet && 'JobStreet'].filter(Boolean).join(' + ')}
              </span>
              <span className="flex w-full items-center justify-between gap-5 sm:ml-auto sm:w-auto">
                <Checkbox
                  label="Enabled"
                  checked={search.enabled}
                  onChange={(enabled) => update.mutate({ id: search.id, input: { ...toInput(search), enabled } })}
                />
                <button type="button" className={dangerLink} onClick={() => remove.mutate(search.id)}>
                  Delete
                </button>
              </span>
            </li>
          ))}
        </ul>
      )}
      {(update.isError || remove.isError) && <ErrorText error={update.error ?? remove.error} />}
      <NewSearchForm onCreated={refresh} />
    </section>
  )
}

function NewSearchForm({ onCreated }: { onCreated: () => void }) {
  const [input, setInput] = useState(blankSearch)
  const create = useMutation({
    mutationFn: createSearch,
    onSuccess: () => {
      setInput(blankSearch)
      onCreated()
    },
  })

  return (
    <form
      className="space-y-5 border-t border-slate-200 pt-5"
      onSubmit={(e) => {
        e.preventDefault()
        create.mutate(input)
      }}
    >
      <div className="grid gap-5 sm:grid-cols-2">
        <TextInput label="Keywords" value={input.keywords} onChange={(keywords) => setInput({ ...input, keywords })} />
        <TextInput label="Location" value={input.location} onChange={(location) => setInput({ ...input, location })} />
      </div>
      <div className="flex flex-wrap items-center gap-4">
        <Checkbox
          label="LinkedIn"
          checked={input.includeLinkedIn}
          onChange={(includeLinkedIn) => setInput({ ...input, includeLinkedIn })}
        />
        <Checkbox
          label="JobStreet"
          checked={input.includeJobStreet}
          onChange={(includeJobStreet) => setInput({ ...input, includeJobStreet })}
        />
        <button className={`${primaryButton} settings-action`} disabled={create.isPending}>
          Add search
        </button>
      </div>
      {create.isError && <ErrorText error={create.error} />}
    </form>
  )
}
