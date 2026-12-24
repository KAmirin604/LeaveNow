import { useMutation } from '@tanstack/react-query'
import { ErrorText } from '@/components/form'
import { uploadResume } from '@/lib/endpoints'
import type { ProfileResponse } from '@/lib/types'

export function ResumeUpload({
  hasProfile,
  onUploaded,
}: {
  hasProfile: boolean
  onUploaded: (profile: ProfileResponse) => void
}) {
  const upload = useMutation({ mutationKey: ['profile', 'upload'], scope: { id: 'profile-write' }, mutationFn: uploadResume, onSuccess: onUploaded })

  return (
    <section id="resume" tabIndex={-1} className="profile-section">
      <div className="flex flex-col items-start gap-4 sm:flex-row sm:items-center sm:justify-between">
        <div>
          <h2 className="text-lg font-semibold tracking-tight">
            {hasProfile ? 'Add from a resume' : 'Upload your resume'}
          </h2>
          <p className="mt-1 text-sm leading-6 text-slate-600">
            PDF up to 5 MB. {hasProfile
              ? 'Claude adds missing details and keeps your existing information.'
              : 'Claude fills in your profile using the details in your resume.'}
          </p>
        </div>
        <label className="relative inline-flex shrink-0 items-center gap-2 rounded-lg bg-slate-900 px-4 py-2.5 text-sm font-semibold text-white hover:bg-slate-700 focus-within:ring-2 focus-within:ring-blue-500 focus-within:ring-offset-2 has-disabled:opacity-50">
          <svg aria-hidden="true" width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <path d="M12 16V3m-5 5 5-5 5 5M4 15v5h16v-5" />
          </svg>
          Choose file
          <input
            type="file"
            accept="application/pdf,.pdf"
            disabled={upload.isPending}
            className="absolute inset-0 size-full cursor-pointer opacity-0 disabled:cursor-wait"
            onChange={(e) => {
              const file = e.target.files?.[0]
              e.target.value = ''
              if (!file) return
              upload.mutate(file)
            }}
          />
        </label>
      </div>
      {upload.isPending && <p role="status" className="mt-4 text-sm text-slate-600">Reading your resume. This takes about 20–40 seconds…</p>}
      {upload.isError && <ErrorText error={upload.error} />}
    </section>
  )
}
