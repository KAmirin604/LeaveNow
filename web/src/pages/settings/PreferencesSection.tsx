import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Checkbox, ErrorText, ListTextArea, NumberInput, TextInput } from '@/components/form'
import { primaryButton } from '@/components/styles'
import { getPreferences, savePreferences } from '@/lib/endpoints'
import type { JobPreferences } from '@/lib/types'

export function PreferencesSection() {
  const preferences = useQuery({ queryKey: ['preferences'], queryFn: getPreferences })

  if (preferences.isPending) return <p>Loading…</p>
  if (preferences.isError) return <ErrorText error={preferences.error} />
  return <PreferencesForm initial={preferences.data} />
}

function PreferencesForm({ initial }: { initial: JobPreferences }) {
  const queryClient = useQueryClient()
  const [prefs, setPrefs] = useState(initial)
  const save = useMutation({
    mutationFn: savePreferences,
    onSuccess: (saved) => {
      setPrefs(saved)
      queryClient.setQueryData(['preferences'], saved)
    },
  })
  const set = <K extends keyof JobPreferences>(key: K, value: JobPreferences[K]) =>
    setPrefs((current) => ({ ...current, [key]: value }))

  return (
    <form
      className="space-y-5"
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate(prefs)
      }}
    >
      <h2 className="font-semibold">Job preferences</h2>
      <div className="grid gap-5 sm:grid-cols-2">
        <ListTextArea
          label="Companies to skip (comma-separated)"
          separator="commas"
          rows={2}
          initialValue={prefs.excludedCompanies}
          onChange={(v) => set('excludedCompanies', v)}
        />
        <ListTextArea
          label="Skip jobs that mention (comma-separated)"
          separator="commas"
          rows={2}
          initialValue={prefs.bannedKeywords}
          onChange={(v) => set('bannedKeywords', v)}
        />
      </div>
      <div className="grid items-end gap-5 border-t border-slate-200 pt-5 sm:grid-cols-2 lg:grid-cols-3">
        <TextInput label="Currency" value={prefs.salaryCurrency} onChange={(v) => set('salaryCurrency', v)} />
        <NumberInput
          label="Minimum monthly salary"
          value={prefs.minMonthlySalary}
          onChange={(v) => set('minMonthlySalary', v)}
        />
        <NumberInput
          label="Expected monthly salary"
          value={prefs.expectedMonthlySalary}
          onChange={(v) => set('expectedMonthlySalary', v)}
        />
        <NumberInput
          label="Expected monthly salary in SGD (Singapore jobs)"
          value={prefs.expectedMonthlySalarySgd}
          onChange={(v) => set('expectedMonthlySalarySgd', v)}
        />
        <NumberInput
          label="Max years of experience required"
          value={prefs.maxYearsRequired}
          onChange={(v) => set('maxYearsRequired', v)}
        />
        <TextInput label="Notice period" value={prefs.noticePeriod} onChange={(v) => set('noticePeriod', v)} />
      </div>
      <fieldset className="flex flex-wrap gap-x-6 gap-y-3">
        <legend className="mb-3 text-sm font-medium text-slate-600">Work arrangements</legend>
        <Checkbox label="On-site" checked={prefs.allowOnSite} onChange={(v) => set('allowOnSite', v)} />
        <Checkbox label="Hybrid" checked={prefs.allowHybrid} onChange={(v) => set('allowHybrid', v)} />
        <Checkbox label="Remote" checked={prefs.allowRemote} onChange={(v) => set('allowRemote', v)} />
      </fieldset>
      <div className="flex items-center gap-3">
        <button className={`${primaryButton} settings-action`} disabled={save.isPending}>
          {save.isPending ? 'Saving…' : 'Save preferences'}
        </button>
        {save.isSuccess && <span className="text-sm text-green-700">Saved</span>}
      </div>
      {save.isError && <ErrorText error={save.error} />}
    </form>
  )
}
