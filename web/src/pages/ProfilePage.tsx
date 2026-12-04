import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText } from '@/components/form'
import { card } from '@/components/styles'
import { getProfile } from '@/lib/endpoints'
import type { ProfileData, ProfileResponse } from '@/lib/types'
import { ProfileForm } from './profile/ProfileForm'
import { ResumeUpload } from './profile/ResumeUpload'

// Lets the user type a profile by hand instead of uploading a resume.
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

export default function ProfilePage() {
  const queryClient = useQueryClient()
  const profile = useQuery({ queryKey: ['profile'], queryFn: getProfile })
  // Bumped after an upload so the form reloads from the merged profile; normal saves keep the form as typed.
  const [formVersion, setFormVersion] = useState(0)
  const [added, setAdded] = useState<string[] | null>(null)
  const store = (data: ProfileResponse) => queryClient.setQueryData(['profile'], data)

  if (profile.isPending) return <p>Loading…</p>
  if (profile.isError) return <ErrorText error={profile.error} />

  return (
    <div className="space-y-6">
      <ResumeUpload
        hasProfile={profile.data !== null}
        onUploaded={(data) => {
          store(data)
          setAdded(data.added)
          setFormVersion((version) => version + 1)
        }}
      />
      {added && <MergeSummary added={added} />}
      <ProfileForm key={formVersion} initial={profile.data?.data ?? emptyProfile} onSaved={store} />
    </div>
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
