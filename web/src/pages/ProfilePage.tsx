import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText } from '@/components/form'
import { getProfile } from '@/lib/endpoints'
import type { ProfileResponse } from '@/lib/types'
import { ProfileForm } from './profile/ProfileForm'
import { ResumeUpload } from './profile/ResumeUpload'

export default function ProfilePage() {
  const queryClient = useQueryClient()
  const profile = useQuery({ queryKey: ['profile'], queryFn: getProfile })
  // Bumped after an upload so the form reloads from the newly parsed profile; normal saves keep the form as typed.
  const [formVersion, setFormVersion] = useState(0)
  const store = (data: ProfileResponse) => queryClient.setQueryData(['profile'], data)

  if (profile.isPending) return <p>Loading…</p>
  if (profile.isError) return <ErrorText error={profile.error} />

  return (
    <div className="space-y-6">
      <ResumeUpload
        hasProfile={profile.data !== null}
        onUploaded={(data) => {
          store(data)
          setFormVersion((version) => version + 1)
        }}
      />
      {profile.data && <ProfileForm key={formVersion} initial={profile.data.data} onSaved={store} />}
    </div>
  )
}
