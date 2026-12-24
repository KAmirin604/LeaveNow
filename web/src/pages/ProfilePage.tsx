import { useIsMutating, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText } from '@/components/form'
import { card } from '@/components/styles'
import { clearProfile, getProfile, saveProfile } from '@/lib/endpoints'
import type { ProfileData, ProfileResponse } from '@/lib/types'
import { ProfileForm } from './profile/ProfileForm'
import { ResumeUpload } from './profile/ResumeUpload'

const emptyProfile: ProfileData = {
  contact: { fullName: '', email: '', phone: '', location: '', linkedInUrl: '' },
  summary: '',
  skills: [],
  roles: [],
  education: [],
  projects: [],
  certifications: [],
  achievements: [],
  languages: [],
  otherFacts: '',
}

type Snapshot = { saved: ProfileData | null; draft: ProfileData | null }

export default function ProfilePage() {
  const queryClient = useQueryClient()
  const profile = useQuery({ queryKey: ['profile'], queryFn: getProfile })
  const [formKey, setFormKey] = useState(0)
  const [added, setAdded] = useState<string[] | null>(null)
  const [draft, setDraft] = useState<ProfileData | null>(null)
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null)
  const store = (data: ProfileResponse | null) => {
    queryClient.setQueryData(['profile'], data)
    setSnapshot(null)
  }
  const busy = useIsMutating({ mutationKey: ['profile'] }) > 0
  const undo = useMutation({
    mutationFn: async ({ saved }: Snapshot) => {
      if (await getProfile()) throw new Error('A profile was saved elsewhere. Reload to see it.')
      return saved ? saveProfile(saved) : null
    },
    onSuccess: (data, previous) => {
      store(data)
      setDraft(previous.draft)
      setFormKey((version) => version + 1)
    },
  })
  const clear = useMutation({
    mutationFn: clearProfile,
    onSuccess: async () => {
      await queryClient.cancelQueries({ queryKey: ['profile'] })
      undo.reset()
      setSnapshot({ saved: profile.data?.data ?? null, draft })
      setDraft(null)
      queryClient.setQueryData(['profile'], null)
      setAdded(null)
      setFormKey((version) => version + 1)
    },
  })

  if (profile.isPending) return <p>Loading…</p>
  if (profile.isError) return <ErrorText error={profile.error} />

  return (
    <fieldset disabled={clear.isPending || undo.isPending} className="min-w-0 space-y-6">
      <div className="flex items-center justify-between gap-3">
        <h1 className="text-xl font-semibold">Profile</h1>
        <button
          type="button"
          className="rounded-md border border-red-300 px-4 py-2 text-sm font-semibold text-red-700 hover:bg-red-50 disabled:opacity-50"
          disabled={busy || (!profile.data && !draft)}
          onClick={() => {
            if (window.confirm('Clear all saved profile fields and unsaved edits? Your original PDF and job history will be kept.')) {
              clear.mutate()
            }
          }}
        >
          {clear.isPending ? 'Clearing…' : 'Clear all'}
        </button>
      </div>
      {clear.isError && <ErrorText error={clear.error} />}
      {snapshot && !profile.data && (
        <div className="flex items-center justify-between gap-3 rounded-lg bg-slate-100 p-3 text-sm">
          <p role="status">Profile cleared. You can undo until you save, upload, reload or leave this page.</p>
          <button
            type="button"
            className="rounded-md bg-slate-900 px-4 py-2 font-semibold text-white hover:bg-slate-700 disabled:opacity-50"
            disabled={busy || undo.isPending}
            onClick={() => {
              if (!draft || window.confirm('Replace your new unsaved edits with the previous form?')) {
                undo.mutate(snapshot)
              }
            }}
          >
            {undo.isPending ? 'Restoring…' : 'Undo'}
          </button>
        </div>
      )}
      {undo.isError && <ErrorText error={undo.error} />}
      {undo.isSuccess && <p role="status">Previous profile restored.</p>}
      <ResumeUpload
        key={formKey}
        hasProfile={profile.data !== null}
        onUploaded={(data) => {
          store(data)
          setDraft(null)
          undo.reset()
          setAdded(data.added)
          setFormKey((version) => version + 1)
        }}
      />
      {added && <MergeSummary added={added} />}
      <ProfileForm
        key={`form-${formKey}`}
        profile={draft ?? profile.data?.data ?? emptyProfile}
        setProfile={setDraft}
        onSaved={(data) => {
          store(data)
          undo.reset()
        }}
      />
    </fieldset>
  )
}

function MergeSummary({ added }: { added: string[] }) {
  return (
    <section className={card} aria-label="What the resume added">
      {added.length === 0 ? (
        <p className="text-sm">The resume had nothing your profile lacks, so nothing changed.</p>
      ) : (
        <details open={added.length <= 10}>
          <summary className="cursor-pointer text-sm font-medium">
            The resume added {added.length} {added.length === 1 ? 'item' : 'items'} to your profile
          </summary>
          <ul className="mt-2 list-disc pl-5 text-sm">
            {added.map((line) => (
              <li key={line}>{line}</li>
            ))}
          </ul>
        </details>
      )}
    </section>
  )
}
