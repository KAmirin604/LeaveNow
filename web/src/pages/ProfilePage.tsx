import { useIsMutating, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { ErrorText } from '@/components/form'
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
        <h1 className="text-3xl font-semibold tracking-tight">Profile</h1>
        <button
          type="button"
          className="cursor-pointer rounded-lg border border-slate-200 bg-white px-4 py-2 text-sm font-medium text-slate-600 hover:border-red-200 hover:bg-red-50 hover:text-red-700 disabled:cursor-default disabled:opacity-50"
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
      <ProfileNavigation />
      {clear.isError && <ErrorText error={clear.error} />}
      {snapshot && !profile.data && (
        <div className="flex items-center justify-between gap-4 rounded-xl border border-blue-100 bg-blue-50 px-5 py-4 text-sm leading-6 text-slate-700">
          <p role="status">Profile cleared. You can undo until you save, upload, reload or leave this page.</p>
          <button
            type="button"
            className="cursor-pointer rounded-lg px-3 py-2 font-semibold text-blue-800 hover:bg-blue-100 disabled:opacity-50"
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
      {undo.isSuccess && <p role="status" className="text-sm font-medium text-emerald-700">Previous profile restored.</p>}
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

const sections = [
  ['resume', 'Resume'],
  ['contact', 'Contact'],
  ['skills', 'Skills'],
  ['experience', 'Experience'],
  ['education', 'Education'],
  ['projects', 'Projects'],
  ['achievements', 'Achievements & certs'],
  ['languages', 'Languages'],
  ['other', 'Other facts'],
] as const

function ProfileNavigation() {
  const bar = useRef<HTMLElement>(null)
  const [active, setActive] = useState<string>('resume')
  const target = useRef<string | null>(null)

  useEffect(() => {
    function sync() {
      const bottom = window.scrollY + window.innerHeight >= document.documentElement.scrollHeight - 2
      const offset = (bar.current?.offsetHeight ?? 0) + 24
      const current = sections.findLast(([id]) => {
        const section = document.getElementById(id)
        return section && section.getBoundingClientRect().top <= offset
      })
      // Several short sections can share the same final scroll position.
      if (bottom) {
        setActive(target.current ?? 'other')
      } else {
        target.current = null
        setActive(current?.[0] ?? 'resume')
      }
    }

    sync()
    window.addEventListener('scroll', sync, { passive: true })
    window.addEventListener('resize', sync)
    const observer = new ResizeObserver(sync)
    observer.observe(document.body)
    return () => {
      window.removeEventListener('scroll', sync)
      window.removeEventListener('resize', sync)
      observer.disconnect()
    }
  }, [])

  useEffect(() => {
    const nav = bar.current
    const button = nav?.querySelector<HTMLElement>('[aria-current]')
    if (nav && button) nav.scrollLeft = button.offsetLeft - (nav.clientWidth - button.offsetWidth) / 2
  }, [active])

  return (
    <nav
      ref={bar}
      aria-label="Profile sections"
      className="sticky top-0 z-10 flex justify-between overflow-x-auto border-b border-slate-200 bg-slate-50 [scrollbar-width:none]"
    >
      {sections.map(([id, label]) => (
        <button
          key={id}
          type="button"
          aria-current={active === id ? 'location' : undefined}
          className="shrink-0 cursor-pointer border-b-2 border-transparent px-3 py-3 text-sm font-medium text-slate-600 hover:text-slate-950 focus-visible:outline-offset-[-3px] aria-[current]:border-slate-900 aria-[current]:font-semibold aria-[current]:text-slate-950"
          onClick={() => {
            const section = document.getElementById(id)
            target.current = id
            setActive(id)
            section?.focus({ preventScroll: true })
            section?.scrollIntoView({ block: 'start' })
          }}
        >
          {label}
        </button>
      ))}
    </nav>
  )
}

function MergeSummary({ added }: { added: string[] }) {
  return (
    <section className="rounded-xl border border-emerald-100 bg-emerald-50 px-5 py-4 text-emerald-900" aria-label="What the resume added">
      {added.length === 0 ? (
        <p className="text-sm">Your profile already includes everything from this resume.</p>
      ) : (
        <details open={added.length <= 10}>
          <summary className="cursor-pointer text-sm font-medium">
            The resume added {added.length} {added.length === 1 ? 'item' : 'items'} to your profile
          </summary>
          <ul className="mt-3 list-disc space-y-1 pl-5 text-sm leading-6">
            {added.map((line) => (
              <li key={line}>{line}</li>
            ))}
          </ul>
        </details>
      )}
    </section>
  )
}
